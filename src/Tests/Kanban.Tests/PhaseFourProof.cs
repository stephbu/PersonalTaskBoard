using System.Security.Cryptography;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.WebUtilities;
using ModelContextProtocol.Client;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kanban.Application;
using Kanban.Server;
using Microsoft.Data.Sqlite;

internal static class PhaseFourProof {
    static int checks;
    static void Check(bool condition,string name) {if(!condition)throw new Exception("OAuth foundation: "+name);checks++;Console.WriteLine("PASS OAuth "+name);}
    static MutationData Data(CommandResult result)=>JsonSerializer.Deserialize<MutationData>(result.Payload!)!;
    public static async Task RunAsync() {
        foreach (var (_, run) in Suites()) await run();
        Console.WriteLine($"Phase 4 foundation checks: {checks}");
    }
    public static (string Name, Func<Task> Run)[] Suites() => [
        ("oauth-rules", () => { Rules(); return Task.CompletedTask; }),
        ("oauth-credentials-access", CredentialsAndCurrentAccess),
        ("oauth-expiry-generation", ExpiryAndGeneration),
        ("oauth-delegation-code", DelegationAndCode),
        ("oauth-refresh", RefreshCandidate),
        ("oauth-legacy-retirement", LegacyRetirement),
        ("oauth-client-deletion", ClientDeletion),
        ("oauth-private-agent-permissions", PrivateAgentPermissionsProof),
        ("oauth-http-mcp", () => HttpAndMcp(false)),
        ("oauth-http-mcp-refresh", () => HttpAndMcp(true))
    ];
    static void Rules() {
        const string verifier="dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk",challenge="E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM";
        Check(OAuthRules.VerifyPkce(challenge,verifier),"RFC 7636 S256 vector");
        Check(!OAuthRules.VerifyPkce(challenge,verifier+"x") && !OAuthRules.VerifyPkce(challenge,"") && !OAuthRules.VerifyPkce("plain",verifier),"PKCE rejects mismatch, missing and non-S256 inputs");
        var uri=new RegisteredRedirect("http://127.0.0.1/callback/client",true);
        Check(OAuthRules.RedirectMatches(uri,"http://127.0.0.1:51823/callback/client"),"native loopback permits dynamic port only");
        foreach(var wrong in new[]{"http://localhost:51823/callback/client","http://127.0.0.1.evil.test:51823/callback/client","http://127.0.0.1:51823/callback/other","http://127.0.0.1:51823/callback/%63lient","http://127.0.0.1:51823/callback/client?other=1","http://127.0.0.1:0/callback/client","http://127.0.0.1:51823/callback/client#fragment"})
            Check(!OAuthRules.RedirectMatches(uri,wrong),"loopback rejects nonmatching host/path/query/port/fragment");
        Check(OAuthRules.RedirectMatches(new("http://[::1]/callback",true),"http://[::1]:53000/callback"),"IPv6 loopback maintains exact host/path");
        var exact=new RegisteredRedirect("https://client.example/callback");
        Check(OAuthRules.RedirectMatches(exact,exact.Uri) && !OAuthRules.RedirectMatches(exact,"https://client.example:443/callback"),"web callback requires exact registered string");
        Check(!OAuthRules.ValidRegistration(new("http://evil.test/callback")) && !OAuthRules.ValidRegistration(new("https://user:secret@client.example/callback")) && !OAuthRules.ValidRegistration(new("https://client.example/callback#x")),"unsafe callback registrations reject");
        Check(OAuthRules.NormalizeScopes("kanban.write kanban.read kanban.read")=="kanban.read kanban.write" && OAuthRules.NormalizeScopes("offline_access kanban.read") is null && OAuthRules.NormalizeScopes("kanban.write") is null,"minimal scopes canonicalize without offline or implicit read");
    }
    static async Task CredentialsAndCurrentAccess() {
        using var f=new PhaseOneProof.Fixture();var security=new OAuthApplication(f.Store.Transactions,f.Pipeline);
        async Task<CommandResult> Admin(Func<string,string,BoardMutation> make)=>await security.AdministerAsync(f.Owner,make(await f.Context(),PhaseOneProof.Fixture.Nonce()));
        var (board,column)=await f.Board();
        var registration=new RegisterAgentMutation(await f.Context(),PhaseOneProof.Fixture.Nonce(),"proof agent");
        var created=await security.AdministerAsync(f.Owner,registration);
        var registered=Data(created).Security!;
        var principal=registered.PrincipalId!;
        var replayedAgent=await security.AdministerAsync(f.Owner,registration);
        Check(replayedAgent.Replayed && Data(replayedAgent).Security!.PrincipalId==principal &&
            registered.Agent?.Id==principal && f.Number("SELECT COUNT(*) FROM OAuthClients")==0 &&
            f.Number("SELECT COUNT(*) FROM BoardGrants")==0,
            "standalone agent registration replays one identity without creating a client or board grant");
        var clientRequest=new RegisterClientMutation(await f.Context(),PhaseOneProof.Fixture.Nonce(),"proof-client","proof",principal,true,[]);
        var client=Data(await security.AdministerAsync(f.Owner,clientRequest)).Security!;
        var original=client.IssuedCredential!;
        var replayedClient=await security.AdministerAsync(f.Owner,clientRequest);
        Check(client.Client!.PrincipalId==principal && original.Secret.Length==43 && replayedClient.Replayed &&
            Data(replayedClient).Security!.IssuedCredential!.Secret==original.Secret &&
            f.Number("SELECT COUNT(*) FROM OAuthClients")==1 && f.Number("SELECT COUNT(*) FROM BoardGrants")==0,
            "standalone confidential client retries return the same credential without adding board access");
        Check((await Admin((e,n)=>new RegisterClientMutation(e,n,"proof-public","public",principal,false,[new("https://client.example/callback")]))).Outcome==Outcome.InvalidInput &&
            f.Number("SELECT COUNT(*) FROM OAuthClients")==1,"standalone interactive clients cannot be registered");
        Check(await security.ClientCredentialsAsync("proof-client","wrong","https://localhost:7443/mcp/v3","kanban.read") is null,"wrong client secret denies token issuance");
        Check(await security.ClientCredentialsAsync("proof-client",original.Secret,"https://evil.test/mcp","kanban.read") is null,"wrong resource denies token issuance");
        f.Sql("UPDATE OAuthClients SET Resource='https://localhost:7443/mcp/v2' WHERE Id='proof-client'");
        var token=(await security.ClientCredentialsAsync("proof-client",original.Secret,"https://localhost:7443/mcp/v3","kanban.read kanban.write"))!;
        var actor=new BearerActor(principal,new(OAuthRules.AccessTokenHash(token.AccessToken)));
        Check(token.ExpiresIn==3600 && await f.Store.Transactions.TransactAsync(tx=>tx.IsActorActive(actor)),"legacy client registration issues a current-resource token");
        var oldHash=OAuthRules.Hash(token.AccessToken);
        f.Sql($"INSERT INTO AccessTokens SELECT '{oldHash}',Generation,Issuer,Resource,PrincipalId,ClientId,CredentialId,GrantId,Scopes,ExpiresAt,Revoked,CodeHash,FamilyId FROM AccessTokens WHERE Hash='{actor.Authorization!.TokenHash}'");
        Check(!await f.Store.Transactions.TransactAsync(tx=>tx.IsActorActive(new BearerActor(principal,new(oldHash)))),"previously issued service tokens require renewal");
        var card=await f.Card(board.Id,column.Id);
        Check(await f.App.ReadCardAsync(actor,card.Id) is null,"valid bearer has no implicit private-board access");
        await f.Command((e,n)=>new GrantBoardMutation(e,n,principal,board.Id,BoardRole.Contributor,null));
        Check((await f.App.ReadCardAsync(actor,card.Id))?.Id==card.Id,"explicit current board grant permits bearer read");
        var readonlyToken=(await security.ClientCredentialsAsync("proof-client",original.Secret,"https://localhost:7443/mcp/v3","kanban.read"))!;
        var reader=new BearerActor(principal,new(OAuthRules.AccessTokenHash(readonlyToken.AccessToken)));
        Check(!await f.Store.Transactions.TransactAsync(tx=>tx.CanAccess(reader,new(board.Id,column.Id,card.Id),BoardRole.Contributor)),"read-only scope caps existing Contributor grants");
        var workers=new WorkerApplication(f.Store.Transactions,f.Pipeline);
        var context=await workers.IssueStartContextAsync(reader,"Read-1",TimeSpan.FromHours(24));
        var session=Data(await workers.ExecuteAsync(reader,new StartSessionMutation(context,PhaseOneProof.Fixture.Nonce(),"Read-1"))).Worker!;
        var workerContext=await workers.IssueContextAsync(reader,session.SessionHandle!,TimeSpan.FromHours(24));
        var denied=await workers.ExecuteBoardAsync(reader,session.SessionHandle!,new CreateCardMutation(workerContext,PhaseOneProof.Fixture.Nonce(),board.Id,column.Id,"denied"));
        Check(denied.Outcome==Outcome.PermissionDenied,"worker handle resolution preserves read-only token ceiling");
        var first=new RotateCredentialMutation(await f.Context(),PhaseOneProof.Fixture.Nonce(),"proof-client",client.Client!.Administration);
        var competing=first with {OperationNonce=PhaseOneProof.Fixture.Nonce()};
        var race=await Task.WhenAll(security.AdministerAsync(f.Owner,first),security.AdministerAsync(f.Owner,competing));
        Check(race.Count(r=>r.Outcome==Outcome.Success)==1 && race.Count(r=>r.Outcome==Outcome.StalePrecondition)==1,"credential rotation race has one revision winner");
        var replacement=Data(race.Single(r=>r.Outcome==Outcome.Success)).Security!.IssuedCredential!;
        var replay=await security.AdministerAsync(f.Owner,race[0].Outcome==Outcome.Success?first:competing);
        Check(replay.Replayed && Data(replay).Security!.IssuedCredential!.Secret==replacement.Secret,"lost credential response replays the original protected result");
        var replacementToken=(await security.ClientCredentialsAsync("proof-client",replacement.Secret,"https://localhost:7443/mcp/v3","kanban.read kanban.write"))!;
        var replacementActor=new BearerActor(principal,new(OAuthRules.AccessTokenHash(replacementToken.AccessToken)));
        Check(await f.Store.Transactions.TransactAsync(tx=>tx.IsActorActive(actor)&&tx.IsActorActive(replacementActor)),"old and replacement credentials coexist during controlled overlap");
        var revoke=await Admin((e,n)=>new RevokeCredentialMutation(e,n,original.Credential.Id,original.Credential.Administration));
        Check(revoke.Outcome==Outcome.Success && !await f.Store.Transactions.TransactAsync(tx=>tx.IsActorActive(actor)) && await f.Store.Transactions.TransactAsync(tx=>tx.IsActorActive(replacementActor)),"revoking old secret invalidates only its issued-token lineage");
        Check(await security.ClientCredentialsAsync("proof-client",original.Secret,"https://localhost:7443/mcp/v3","kanban.read") is null,"revoked credential cannot issue another token");
        var blocked=false;try{await workers.IssueContextAsync(reader,session.SessionHandle!,TimeSpan.FromHours(24));}catch(UnauthorizedAccessException){blocked=true;}
        Check(blocked,"revoked token cannot issue context through an existing session handle");
        Check((await security.AdministerAsync(replacementActor,new RegisterAgentMutation(workerContext,PhaseOneProof.Fixture.Nonce(),"bad"))).Outcome==Outcome.PermissionDenied,"agent token cannot invoke human administration");
        var fakeHuman=new BearerActor(f.Owner.PrincipalId,new(OAuthRules.AccessTokenHash(replacementToken.AccessToken)),true);
        Check(!await f.Store.Transactions.TransactAsync(tx=>tx.IsActorActive(fakeHuman)||tx.IsHumanAdministrator(fakeHuman)),"bearer binding cannot become human Admin authority");
        var stored=Encoding.UTF8.GetString(File.ReadAllBytes(f.Database));
        if(File.Exists(f.Database+"-wal"))stored+=Encoding.UTF8.GetString(File.ReadAllBytes(f.Database+"-wal"));
        Check(!stored.Contains(original.Secret,StringComparison.Ordinal)&&!stored.Contains(replacement.Secret,StringComparison.Ordinal)&&!stored.Contains(token.AccessToken,StringComparison.Ordinal),"SQLite and WAL contain no plaintext credentials or access tokens");
        Check(await security.RevokeAsync("proof-client",replacement.Secret,replacementToken.AccessToken) && !await f.Store.Transactions.TransactAsync(tx=>tx.IsActorActive(replacementActor)),"authenticated token revocation is immediately authoritative");
        Check(await security.RevokeAsync("proof-client",replacement.Secret,"unknown-token"),"revocation does not disclose unknown token existence");
    }
    static async Task ExpiryAndGeneration() {
        using var f=new PhaseOneProof.Fixture();var app=new OAuthApplication(f.Store.Transactions,f.Pipeline);
        async Task<CommandResult> Admin(Func<string,string,BoardMutation> make)=>await app.AdministerAsync(f.Owner,make(await f.Context(),PhaseOneProof.Fixture.Nonce()));
        var principal=Data(await Admin((e,n)=>new RegisterAgentMutation(e,n,"expiry"))).Security!.PrincipalId!;
        var registered=Data(await Admin((e,n)=>new RegisterClientMutation(e,n,"expiry","expiry",principal,true,[]))).Security!;
        var secret=registered.IssuedCredential!.Secret;
        var token=(await app.ClientCredentialsAsync("expiry",secret,"https://localhost:7443/mcp/v3","kanban.read"))!;
        var actor=new BearerActor(principal,new(OAuthRules.AccessTokenHash(token.AccessToken)));
        f.Clock.Utc=f.Clock.Utc.AddHours(1);
        Check(!await f.Store.Transactions.TransactAsync(tx=>tx.IsActorActive(actor)),"token expires at the exact authoritative boundary");
        var second=(await app.ClientCredentialsAsync("expiry",secret,"https://localhost:7443/mcp/v3","kanban.read"))!;
        var fresh=new BearerActor(principal,new(OAuthRules.AccessTokenHash(second.AccessToken)));
        f.Sql("UPDATE Identities SET Enabled=0 WHERE Kind='Agent'");
        Check(!await f.Store.Transactions.TransactAsync(tx=>tx.IsActorActive(fresh)) && await app.ClientCredentialsAsync("expiry",secret,"https://localhost:7443/mcp/v3","kanban.read") is null,"disabled agent loses all credentials and issued access");
        f.Sql("UPDATE Identities SET Enabled=1 WHERE Kind='Agent'");
        f.Sql("UPDATE Installation SET Generation='"+Guid.NewGuid()+"'");
        Check(!await f.Store.Transactions.TransactAsync(tx=>tx.IsActorActive(fresh)),"restore generation invalidates all pre-generation access tokens");
    }
    static async Task ClientDeletion() {
        using var f=new PhaseOneProof.Fixture();
        var security=new OAuthApplication(f.Store.Transactions,f.Pipeline);
        var refreshGate=new ProbeRefreshGate();
        var delegation=new OAuthDelegation(f.Store.Transactions,refreshGate);
        var refresh=new OAuthRefresh(f.Store.Transactions,refreshGate);
        async Task<CommandResult> Admin(Func<string,string,BoardMutation> make)=>await security.AdministerAsync(f.Owner,make(await f.Context(),PhaseOneProof.Fixture.Nonce()));
        var (board,column)=await f.Board();
        var card=await f.Card(board.Id,column.Id);
        var created=Data(await Admin((e,n)=>new ProvisionClientMutation(e,n,"delete-private","private",board.Id,BoardRole.Contributor,false,
            [new("http://127.0.0.1:7777/",true)],null,true))).Security!;
        var client=created.Client!;
        var verifier=OAuthRules.Encode(RandomNumberGenerator.GetBytes(32));
        f.Sql("UPDATE OAuthClients SET Resource='https://localhost:7443/mcp/v2' WHERE Id='"+client.Id+"'");
        var request=new AuthorizationRequest(client.Id,"http://127.0.0.1:12345/",OAuthRules.Resource,"kanban.read kanban.write","code",
            OAuthRules.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))),"S256","state");
        var start=await delegation.BeginAsync(request);
        var view=await delegation.InspectAsync(f.Owner,start.Continuation!);
        var approval=await delegation.ApproveAsync(f.Owner,start.Continuation!,[new(board.Id,BoardRole.Contributor)],true,view.Review!);
        var issued=(await delegation.ExchangeAsync(client.Id,null,approval.Code!,request.RedirectUri,request.Resource,verifier)).Issued!;
        var actor=new BearerActor(client.PrincipalId,new(OAuthRules.AccessTokenHash(issued.AccessToken)));
        var pending=await delegation.BeginAsync(request);
        var binding=new WorkerBinding(client.PrincipalId,"DELETE-WORKER",Guid.NewGuid());
        f.Session(binding);var claim=f.Claim(binding,card.Id);
        f.Identity("other");var other=new PhaseOneProof.Actor("other",true,"other-session");
        var deletion=new DeleteClientMutation(await f.Context(),PhaseOneProof.Fixture.Nonce(),client.Id,client.Administration);
        Check((await security.AdministerAsync(other,deletion with{OperationContext=await f.Context(other)})).Outcome==Outcome.PermissionDenied &&
            (await security.AdministerAsync(f.Owner,deletion with{OperationNonce=PhaseOneProof.Fixture.Nonce(),ExpectedAdministration=null})).Outcome==Outcome.MissingPrecondition,
            "deletion requires the private owner and current revision");
        var result=await security.AdministerAsync(f.Owner,deletion);
        var replay=await security.AdministerAsync(f.Owner,deletion);
        Check(result.Outcome==Outcome.Success && Data(result).Security!.DeletedClientId==client.Id && replay.Replayed &&
            Data(replay).Security!.DeletedClientId==client.Id,"private deletion safely replays after its registration is removed");
        Check(issued.RefreshToken is not null && (await delegation.BeginAsync(request)).Error=="unauthorized_client" &&
            (await delegation.InspectAsync(f.Owner,pending.Continuation!)).Error=="invalid_request" &&
            (await refresh.RotateAsync(client.Id,null,issued.RefreshToken,request.Resource)).Error=="invalid_client" &&
            !await f.Store.Transactions.TransactAsync(tx=>tx.IsActorActive(actor)) &&
            f.Number("SELECT COUNT(*) FROM OAuthClients WHERE Id='delete-private'")==0,
            "private deletion removes the registration and invalidates tokens and pending authorization");
        Check(f.Number("SELECT COUNT(*) FROM Claims WHERE Status='Live' AND CardId='"+card.Id+"'")==1 &&
            await f.Store.Transactions.TransactAsync(tx=>tx.IsPrivateAgent(client.PrincipalId) && !tx.IsAgent(client.PrincipalId)) &&
            !(await f.App.ListAgentsAsync(f.Owner,50,null,default)).Entries.Any(a=>a.Id==client.PrincipalId),
            "private deletion retains live claims and prevents the former private identity becoming a service account");
        var workers=new WorkerApplication(f.Store.Transactions,f.Pipeline);
        Check((await workers.ExecuteAsync(f.Owner,new RecoverClaimMutation(await f.Context(),PhaseOneProof.Fixture.Nonce(),claim.Id,claim.Lease,"recover deleted client"))).Outcome==Outcome.Success,
            "an administrator can recover a claim after client deletion");
        Check((await Admin((e,n)=>new ProvisionClientMutation(e,n,client.Id,"replacement",board.Id,BoardRole.Reader,false,
            [new("http://127.0.0.1:7777/",true)],null,true))).Outcome==Outcome.OperationConflict,
            "deleted client IDs cannot be reused");
        var agent=Data(await Admin((e,n)=>new RegisterAgentMutation(e,n,"shared"))).Security!.Agent!;
        var first=Data(await Admin((e,n)=>new RegisterClientMutation(e,n,"delete-service","first",agent.Id,true,[]))).Security!;
        var second=Data(await Admin((e,n)=>new RegisterClientMutation(e,n,"keep-service","second",agent.Id,true,[]))).Security!;
        var token=(await security.ClientCredentialsAsync(first.Client!.Id,first.IssuedCredential!.Secret,OAuthRules.Resource,"kanban.read"))!;
        var keep=(await security.ClientCredentialsAsync(second.Client!.Id,second.IssuedCredential!.Secret,OAuthRules.Resource,"kanban.read"))!;
        await Admin((e,n)=>new RotateCredentialMutation(e,n,first.Client.Id,first.Client.Administration));
        Check((await Admin((e,n)=>new DeleteClientMutation(e,n,first.Client.Id,first.Client.Administration))).Outcome==Outcome.StalePrecondition,
            "stale client revisions cannot delete a changed service account");
        var current=await f.Store.Transactions.TransactAsync(tx=>tx.ReadOAuthClient(first.Client.Id)!);
        f.Sql("CREATE TRIGGER FailClientDelete BEFORE DELETE ON OAuthClients BEGIN SELECT RAISE(ABORT,'proof'); END");
        var failed=false;
        try { await Admin((e,n)=>new DeleteClientMutation(e,n,first.Client.Id,current.Administration)); }
        catch(SqliteException) { failed=true; }
        f.Sql("DROP TRIGGER FailClientDelete");
        Check(failed && await f.Store.Transactions.TransactAsync(tx=>tx.IsActorActive(new BearerActor(agent.Id,new(OAuthRules.AccessTokenHash(token.AccessToken)))) &&
            tx.ReadOAuthClient(first.Client.Id) is not null),"failed deletion rolls back credential and token removal");
        var versionBefore=await f.Store.Transactions.TransactAsync(tx=>tx.ConfidentialClientVersion());
        var removed=await Admin((e,n)=>new DeleteClientMutation(e,n,first.Client.Id,current.Administration));
        Check(removed.Outcome==Outcome.Success && await security.ClientCredentialsAsync(first.Client.Id,first.IssuedCredential.Secret,OAuthRules.Resource,"kanban.read") is null &&
            !await f.Store.Transactions.TransactAsync(tx=>tx.IsActorActive(new BearerActor(agent.Id,new(OAuthRules.AccessTokenHash(token.AccessToken))))) &&
            await f.Store.Transactions.TransactAsync(tx=>tx.IsActorActive(new BearerActor(agent.Id,new(OAuthRules.AccessTokenHash(keep.AccessToken)))) &&
                tx.IsAgent(agent.Id) && tx.ConfidentialClientVersion()>versionBefore),
            "service-account deletion invalidates only the selected client and advances directory version");
        Check((await Admin((e,n)=>new RegisterClientMutation(e,n,first.Client.Id,"replacement",agent.Id,true,[]))).Outcome==Outcome.OperationConflict,
            "deleted confidential client IDs cannot be reused");
        f.Sql("UPDATE Installation SET Generation='"+Guid.NewGuid()+"'");
        Check(await f.Store.Transactions.TransactAsync(tx=>tx.IsPrivateAgent(client.PrincipalId) && tx.WasClientDeleted(client.Id)) &&
            !(await f.App.ListAgentsAsync(f.Owner,50,null,default)).Entries.Any(a=>a.Id==client.PrincipalId),
            "deleted private identity remains retired across a generation change");
    }
    static async Task PrivateAgentPermissionsProof() {
        using var f=new PhaseOneProof.Fixture();
        var security=new OAuthApplication(f.Store.Transactions,f.Pipeline);
        var delegation=new OAuthDelegation(f.Store.Transactions);
        async Task<CommandResult> Admin(Func<string,string,BoardMutation> make)=>await security.AdministerAsync(f.Owner,make(await f.Context(),PhaseOneProof.Fixture.Nonce()));
        var (board,ready)=await f.Board();
        var columns=await f.App.ListColumnsAsync(f.Owner,board.Id);
        var doing=columns.Single(c=>c.Kind=="Intermediate");var done=columns.Single(c=>c.Kind=="Done");
        var request=new ProvisionClientMutation(await f.Context(),PhaseOneProof.Fixture.Nonce(),"granular-private","private",board.Id,BoardRole.Contributor,false,
            [new("http://127.0.0.1:7777/",true)],null,true);
        var provision=await security.AdministerAsync(f.Owner,request);
        var client=Data(provision).Security!.Client!;
        var grants=Data(provision).Grants!;
        Check(provision.Outcome==Outcome.Success && grants.Single() is {ClaimSources:null,MoveDestinations:null} &&
            (await security.AdministerAsync(f.Owner,request)).Replayed,"private provisioning grants a board role and replays");
        f.Sql($"""
            UPDATE BoardGrants SET AllColumns=0,ClaimAllColumns=0,DestinationAllColumns=0 WHERE PrincipalId='{client.PrincipalId}' AND BoardId='{board.Id}';
            INSERT INTO ColumnGrants VALUES('{client.PrincipalId}','{board.Id}','{ready.Id}');
            INSERT INTO ClaimSourceGrants VALUES('{client.PrincipalId}','{board.Id}','{ready.Id}');
            INSERT INTO MoveDestinationGrants VALUES('{client.PrincipalId}','{board.Id}','{done.Id}');
            """);
        var verifier=OAuthRules.Encode(RandomNumberGenerator.GetBytes(32));
        var auth=new AuthorizationRequest(client.Id,"http://127.0.0.1:12345/",OAuthRules.Resource,"kanban.read kanban.write","code",
            OAuthRules.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))),"S256","state");
        var oldReview=await delegation.BeginAsync(auth);
        var oldView=await delegation.InspectAsync(f.Owner,oldReview.Continuation!);
        f.Sql("UPDATE OAuthPending SET ReviewedBoards=replace(ReviewedBoards,'\"AllStates\":true','\"AllStates\":false') WHERE Hash='"+OAuthRules.Hash(oldReview.Continuation!)+"'");
        Check((await delegation.ApproveAsync(f.Owner,oldReview.Continuation!,[new(board.Id,BoardRole.Contributor)],true,oldView.Review!)).Error=="access_denied",
            "a state-scoped review cannot approve board-wide authority");
        async Task<BearerActor> Connect() {
            var start=await delegation.BeginAsync(auth);
            var view=await delegation.InspectAsync(f.Owner,start.Continuation!);
            var approved=await delegation.ApproveAsync(f.Owner,start.Continuation!,[new(board.Id,BoardRole.Contributor)],true,view.Review!);
            var issued=(await delegation.ExchangeAsync(client.Id,null,approved.Code!,auth.RedirectUri,auth.Resource,verifier)).Issued!;
            return new(client.PrincipalId,new(OAuthRules.AccessTokenHash(issued.AccessToken)));
        }
        var agent=await Connect();
        var accessHash=agent.Authorization!.TokenHash;
        var delegatedId=await f.Store.Transactions.TransactAsync(tx=>tx.ReadAccessToken(accessHash)!.GrantId!);
        f.Sql($"UPDATE DelegatedGrants SET Boards=replace(Boards,'\"AllStates\":true','\"AllStates\":false') WHERE Id='{delegatedId}'");
        Check(!await f.Store.Transactions.TransactAsync(tx=>tx.IsActorActive(agent)),"state-scoped connections require fresh authorization");
        agent=await Connect();
        Check(await f.Store.Transactions.TransactAsync(tx=>
            tx.CanAccess(agent,new(board.Id,ready.Id),BoardRole.Contributor,ColumnCapability.ClaimSource) &&
            tx.CanAccess(agent,new(board.Id,doing.Id),BoardRole.Contributor,ColumnCapability.ClaimSource) &&
            tx.CanAccess(agent,new(board.Id,ready.Id),BoardRole.Contributor,ColumnCapability.MoveDestination) &&
            tx.CanAccess(agent,new(board.Id,done.Id),BoardRole.Contributor,ColumnCapability.MoveDestination)),
            "legacy state selections do not restrict newly authorized board roles");
        var workers=new WorkerApplication(f.Store.Transactions,f.Pipeline);
        var startContext=await workers.IssueStartContextAsync(agent,"permission-proof",TimeSpan.FromDays(1));
        var started=Data(await workers.ExecuteAsync(agent,new StartSessionMutation(startContext,PhaseOneProof.Fixture.Nonce(),"permission-proof"))).Worker!;
        var handle=started.SessionHandle!;
        var workerContext=await workers.IssueContextAsync(agent,handle,TimeSpan.FromDays(1));
        var card=await f.Card(board.Id,ready.Id);
        Check((await workers.ExecuteAsync(agent,new ClaimNextMutation(workerContext,PhaseOneProof.Fixture.Nonce(),handle,doing.Id))).Outcome==Outcome.NoWork &&
            (await workers.ExecuteBoardAsync(agent,handle,new CreateCardMutation(workerContext,PhaseOneProof.Fixture.Nonce(),board.Id,ready.Id,"allowed"))).Outcome==Outcome.Success &&
            (await workers.ExecuteBoardAsync(agent,handle,new CreateCardMutation(workerContext,PhaseOneProof.Fixture.Nonce(),board.Id,done.Id,"allowed"))).Outcome==Outcome.Success,
            "delegated worker claim and creation use the board role");
        var acquired=Data(await workers.ExecuteAsync(agent,new ClaimNextMutation(workerContext,PhaseOneProof.Fixture.Nonce(),handle,ready.Id))).Worker!.Claim!;
        Check((await workers.ExecuteAsync(agent,new FinishClaimMutation(workerContext,PhaseOneProof.Fixture.Nonce(),handle,acquired.Claim.Id,card.Id,doing.Id,card.ContentState))).Outcome==Outcome.Success,
            "delegated worker may finish in any board state");
        var owned=(await f.App.ListOwnedClientsAsync(f.Owner,50,null,default)).Entries.Single();
        Check(owned.Boards.Single().ClaimSources is {All:true} && owned.Boards.Single().MoveDestinations is {All:true},
            "owner sees board-wide permissions");
        var oldClient=client;
        var unchanged=await Admin((e,n)=>new SetPrivateAgentAccessMutation(e,n,client.Id,[new(board.Id,BoardRole.Contributor)],client.Administration));
        Check(Data(unchanged).Security!.Client!.Administration==client.Administration &&
            await f.Store.Transactions.TransactAsync(tx=>tx.IsActorActive(agent)),
            "unchanged board roles preserve the existing connection");
        var same=await Admin((e,n)=>new SetPrivateAgentAccessMutation(e,n,client.Id,
            [new(board.Id,BoardRole.Contributor,new(false,[ready.Id]),new(false,[done.Id]))],client.Administration));
        Check(same.Outcome==Outcome.InvalidInput,"legacy selected-state updates are rejected");
        var limited=new PhaseOneProof.Actor("limited-owner",true,"limited-session");f.Identity(limited.PrincipalId);
        _=await f.Command((e,n)=>new GrantBoardMutation(e,n,limited.PrincipalId,board.Id,BoardRole.Contributor,null));
        var limitedRequest=new ProvisionClientMutation(await f.Context(limited),PhaseOneProof.Fixture.Nonce(),"limited-private","limited",
            board.Id,BoardRole.Contributor,false,[new("http://127.0.0.1:7777/",true)],null,true,new(false,[doing.Id]));
        Check((await security.AdministerAsync(limited,limitedRequest)).Outcome==Outcome.InvalidInput,
            "legacy state selections are rejected");
        var foreign=await f.Board();
        Check((await Admin((e,n)=>new SetPrivateAgentAccessMutation(e,n,client.Id,
            [new(board.Id,BoardRole.Contributor,new(false,[foreign.Item2.Id]))],client.Administration))).Outcome==Outcome.InvalidInput,
            "selections cannot include a different board");
        Check((await Admin((e,n)=>new SetPrivateAgentAccessMutation(e,n,client.Id,
            [new(board.Id,BoardRole.Contributor,new(true,[ready.Id]))],client.Administration))).Outcome==Outcome.InvalidInput,
            "all mode cannot include selected IDs");
        var command=new SetPrivateAgentAccessMutation(await f.Context(),PhaseOneProof.Fixture.Nonce(),client.Id,
            [new(board.Id,BoardRole.Reader)],client.Administration);
        var updated=await security.AdministerAsync(f.Owner,command);var replay=await security.AdministerAsync(f.Owner,command);
        client=Data(updated).Security!.Client!;
        Check(updated.Outcome==Outcome.Success && replay.Replayed &&
            !await f.Store.Transactions.TransactAsync(tx=>tx.IsActorActive(agent)),
            "changed board role revokes the prior connection and replays exactly");
        var after=(await f.App.ListOwnedClientsAsync(f.Owner,50,null,default)).Entries.Single().Boards.Single();
        Check(after.Role==BoardRole.Reader,"updated board role is visible");
        Check((await Admin((e,n)=>new SetPrivateAgentAccessMutation(e,n,client.Id,[],oldClient.Administration))).Outcome==Outcome.StalePrecondition,
            "stale access revisions cannot replace newer restrictions");
        var legacy=new SetPrivateAgentAccessMutation(await f.Context(),PhaseOneProof.Fixture.Nonce(),client.Id,[new(board.Id,BoardRole.Reader)],client.Administration);
        var serialized=JsonSerializer.Serialize(legacy);
        var downgraded=Data(await security.AdministerAsync(f.Owner,legacy));
        Check(!serialized.Contains("ClaimSources",StringComparison.Ordinal) && !serialized.Contains("MoveDestinations",StringComparison.Ordinal) &&
            downgraded.Grants!.Single() is {Role:BoardRole.Reader,ClaimSources:null,MoveDestinations:null},
            "board role requests omit state selections");
    }
    static async Task DelegationAndCode() {
        using var f=new PhaseOneProof.Fixture();var security=new OAuthApplication(f.Store.Transactions,f.Pipeline);var delegation=new OAuthDelegation(f.Store.Transactions);
        async Task<CommandResult> Admin(Func<string,string,BoardMutation> make)=>await security.AdministerAsync(f.Owner,make(await f.Context(),PhaseOneProof.Fixture.Nonce()));
        var callback="http://127.0.0.1:51234/callback/proof";
        var (first,ready)=await f.Board();var (second,_)=await f.Board();var (privateBoard,_)=await f.Board();
        var principal=Data(await Admin((e,n)=>new ProvisionClientMutation(e,n,"public-client","public client",first.Id,BoardRole.Contributor,false,
            [new("http://127.0.0.1/callback/proof",true)],[new(second.Id,BoardRole.Contributor)],true))).Security!.PrincipalId!;
        var verifier=OAuthRules.Encode(RandomNumberGenerator.GetBytes(32));var challenge=OAuthRules.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var request=new AuthorizationRequest("public-client",callback,"https://localhost:7443/mcp/v3","kanban.read kanban.write","code",challenge,"S256","client-state");
        var unsafeRedirect=await delegation.BeginAsync(request with{RedirectUri="https://evil.test/callback"});
        Check(unsafeRedirect.Error=="invalid_request" && unsafeRedirect.SafeRedirect is null,"invalid callback never becomes an OAuth error redirect");
        Check((await delegation.BeginAsync(request with{Resource="https://evil.test/mcp"})).Error=="invalid_target" && (await delegation.BeginAsync(request with{CodeChallengeMethod="plain"})).Error=="invalid_request","authorization rejects wrong resource and PKCE downgrade");
        var begin=await delegation.BeginAsync(request);var view=await delegation.InspectAsync(f.Owner,begin.Continuation!);
        Check(view.Error is null && view.Boards!.Length==2 && !view.Boards.Any(b=>b.Board.Id==privateBoard.Id),"human Admin consent includes only the agent's explicitly granted boards");
        var otherSession=f.Owner with{HumanSessionId="different-browser"};
        Check((await delegation.InspectAsync(otherSession,begin.Continuation!)).Error=="access_denied" && (await delegation.ApproveAsync(otherSession,begin.Continuation!,[new(first.Id,BoardRole.Reader)],true,view.Review!)).Error is not null,"consent is bound to the original verified browser session");
        Check((await delegation.ApproveAsync(f.Owner,begin.Continuation!,[new(privateBoard.Id,BoardRole.Contributor)],true,view.Review!)).Error=="access_denied","consent cannot add an unregistered private board");
        var beforeApproval=Guid.NewGuid().ToString("N");f.Sql("INSERT INTO Columns(Id,BoardId,Name,Kind) VALUES('"+beforeApproval+"','"+first.Id+"','between review and approval','Intermediate')");
        var approved=await delegation.ApproveAsync(f.Owner,begin.Continuation!,[new(first.Id,BoardRole.Reader)],true,view.Review!);
        Check(approved.Code is {Length:43} && approved.State=="client-state" && approved.RedirectUri==callback,"approval issues short-lived bound code and preserves client state");
        Check((await delegation.ExchangeAsync("public-client",null,approved.Code!,callback,request.Resource,verifier+"wrong")).Error=="invalid_grant","wrong PKCE verifier cannot consume a code");
        Check((await delegation.ExchangeAsync("public-client",null,approved.Code!,callback.Replace("51234","51235",StringComparison.Ordinal),request.Resource,verifier)).Error=="invalid_grant","exchange uses the exact authorized callback including dynamic port");
        Check((await delegation.ExchangeAsync("public-client","unexpected-secret",approved.Code!,callback,request.Resource,verifier)).Error=="invalid_client","public client cannot use an alternate client-authentication method");
        var exchanged=await delegation.ExchangeAsync("public-client",null,approved.Code!,callback,request.Resource,verifier);
        var actor=new BearerActor(principal,new(OAuthRules.AccessTokenHash(exchanged.Issued!.AccessToken)));
        Check(exchanged.Error is null && exchanged.Issued.Scope==OAuthRules.ReadScope &&
            await f.Store.Transactions.TransactAsync(tx=>tx.IsActorActive(actor)),
            "Reader-only approval narrows a write request to a read-only token");
        Check(await f.Store.Transactions.TransactAsync(tx=>tx.CanAccess(actor,new(first.Id,ready.Id),BoardRole.Reader) && !tx.CanAccess(actor,new(first.Id,ready.Id),BoardRole.Contributor) && !tx.CanAccess(actor,new(second.Id),BoardRole.Reader)),"delegated token is capped to the selected board and Reader role");
        async Task<IssuedAccessToken> Issue(AuthorizationRequest value,ConsentSelection[] selected) {
            var start=await delegation.BeginAsync(value);
            var review=await delegation.InspectAsync(f.Owner,start.Continuation!);
            var approval=await delegation.ApproveAsync(f.Owner,start.Continuation!,selected,true,review.Review!);
            return (await delegation.ExchangeAsync(value.ClientId,null,approval.Code!,callback,value.Resource,verifier)).Issued!;
        }
        var readRequested=await Issue(request with{Scope=OAuthRules.ReadScope},[new(first.Id,BoardRole.Reader)]);
        Check(readRequested.Scope==OAuthRules.ReadScope,"the server never adds write scope that the client did not request");
        var mixed=await Issue(request,[new(first.Id,BoardRole.Reader),new(second.Id,BoardRole.Contributor)]);
        var mixedActor=new BearerActor(principal,new(OAuthRules.AccessTokenHash(mixed.AccessToken)));
        Check(mixed.Scope=="kanban.read kanban.write" &&
            await f.Store.Transactions.TransactAsync(tx=>!tx.CanAccess(mixedActor,new(first.Id),BoardRole.Contributor) &&
                tx.CanAccess(mixedActor,new(second.Id),BoardRole.Contributor)),
            "mixed board roles retain write scope without elevating Reader boards");
        Check(await f.Store.Transactions.TransactAsync(tx=>tx.CanAccess(actor,new(first.Id,beforeApproval),BoardRole.Reader)),"board approval includes states created before approval");
        var added=Guid.NewGuid().ToString("N");f.Sql("INSERT INTO Columns(Id,BoardId,Name,Kind) VALUES('"+added+"','"+first.Id+"','new','Intermediate')");
        Check(await f.Store.Transactions.TransactAsync(tx=>tx.CanAccess(actor,new(first.Id,added),BoardRole.Reader)),"board approval includes newly created states");
        var grant=await f.Store.Transactions.TransactAsync(tx=>tx.ReadGrant(principal,first.Id)!);
        await f.Store.Transactions.TransactAsync(tx=>tx.WriteGrant(principal,first.Id,BoardRole.Reader,[],null,null,grant));
        Check(await f.Store.Transactions.TransactAsync(tx=>tx.CanAccess(actor,new(first.Id,ready.Id),BoardRole.Reader)),"legacy column selections do not restrict board access");
        Check((await delegation.ExchangeAsync("public-client",null,approved.Code!,callback,request.Resource,verifier)).Error=="invalid_grant" && !await f.Store.Transactions.TransactAsync(tx=>tx.IsActorActive(actor)),"code replay rejects and revokes the code's previously issued tokens");
        grant=await f.Store.Transactions.TransactAsync(tx=>tx.ReadGrant(principal,first.Id)!);
        await f.Store.Transactions.TransactAsync(tx=>tx.WriteGrant(principal,first.Id,BoardRole.Contributor,null,null,null,grant));
        async Task<AuthorizationApproval> Approve() {
            var started=await delegation.BeginAsync(request);var shown=await delegation.InspectAsync(f.Owner,started.Continuation!);
            return await delegation.ApproveAsync(f.Owner,started.Continuation!,[new(first.Id,BoardRole.Contributor)],true,shown.Review!);
        }
        var tabBegin=await delegation.BeginAsync(request);var oldTab=await delegation.InspectAsync(f.Owner,tabBegin.Continuation!);var newTab=await delegation.InspectAsync(f.Owner,tabBegin.Continuation!);
        Check((await delegation.ApproveAsync(f.Owner,tabBegin.Continuation!,[new(first.Id,BoardRole.Reader)],true,oldTab.Review!)).Error=="invalid_request", "a second rendered review invalidates the older consent form");
        Check((await delegation.ApproveAsync(f.Owner,tabBegin.Continuation!,[new(first.Id,BoardRole.Reader)],true,newTab.Review!)).Code is not null,"the currently reviewed consent form remains usable");
        var racedCode=(await Approve()).Code!;
        var race=await Task.WhenAll(delegation.ExchangeAsync("public-client",null,racedCode,callback,request.Resource,verifier),delegation.ExchangeAsync("public-client",null,racedCode,callback,request.Resource,verifier));
        Check(race.Count(r=>r.Error is null)==1 && race.Count(r=>r.Error=="invalid_grant")==1,"real SQLite code-consumption race has exactly one issuance");
        var next=await Approve();var issued=(await delegation.ExchangeAsync("public-client",null,next.Code!,callback,request.Resource,verifier)).Issued!;
        Check(issued.Scope=="kanban.read kanban.write","Contributor approval retains the requested write scope");
        var active=new BearerActor(principal,new(OAuthRules.AccessTokenHash(issued.AccessToken)));
        var delegated=await f.Store.Transactions.TransactAsync(tx=>tx.ReadDelegation(tx.ReadAccessToken(OAuthRules.AccessTokenHash(issued.AccessToken))!.GrantId!)!);
        Check((await Admin((e,n)=>new RevokeDelegationMutation(e,n,delegated.Id,delegated.Administration))).Outcome==Outcome.Success && !await f.Store.Transactions.TransactAsync(tx=>tx.IsActorActive(active)),"grant revocation immediately invalidates its access tokens");
        var expiring=await Approve();f.Clock.Utc=f.Clock.Utc.AddSeconds(60);
        Check((await delegation.ExchangeAsync("public-client",null,expiring.Code!,callback,request.Resource,verifier)).Error=="invalid_grant","code expires at the exact 60-second boundary");
        var stale=await Approve();f.Sql("UPDATE Installation SET Generation='"+Guid.NewGuid()+"'");
        Check((await delegation.ExchangeAsync("public-client",null,stale.Code!,callback,request.Resource,verifier)).Error=="invalid_grant","restore generation invalidates pending code authority");
    }
    static async Task RefreshCandidate() {
        using var f=new PhaseOneProof.Fixture();var gate=new ProbeRefreshGate();var security=new OAuthApplication(f.Store.Transactions,f.Pipeline);
        var delegation=new OAuthDelegation(f.Store.Transactions,gate);var refresh=new OAuthRefresh(f.Store.Transactions,gate);
        async Task<CommandResult> Admin(Func<string,string,BoardMutation> make)=>await security.AdministerAsync(f.Owner,make(await f.Context(),PhaseOneProof.Fixture.Nonce()));
        var (board,_)=await f.Board();
        var principal=Data(await Admin((e,n)=>new ProvisionClientMutation(e,n,"refresh-probe","refresh probe",board.Id,BoardRole.Contributor,false,
            [new("http://127.0.0.1:7444/callback")],null,true))).Security!.PrincipalId!;
        var verifier=OAuthRules.Encode(RandomNumberGenerator.GetBytes(32));var pkce=OAuthRules.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var request=new AuthorizationRequest("refresh-probe","http://127.0.0.1:7444/callback","https://localhost:7443/mcp/v3","kanban.read kanban.write","code",pkce,"S256","refresh-state");
        var closedDelegation=new OAuthDelegation(f.Store.Transactions,new ClosedRefreshGate());
        var prior=await closedDelegation.BeginAsync(request);var priorView=await closedDelegation.InspectAsync(f.Owner,prior.Continuation!);
        Check(priorView.Pending is {RefreshAllowed:false},"short-lived consent records that renewable access was not shown");
        var priorApproval=await delegation.ApproveAsync(f.Owner,prior.Continuation!,[new(board.Id,BoardRole.Contributor)],true,priorView.Review!);
        var priorExchange=await delegation.ExchangeAsync("refresh-probe",null,priorApproval.Code!,request.RedirectUri,request.Resource,verifier);
        Check(priorExchange.Issued is {RefreshToken:null},"enabling refresh after review cannot upgrade an earlier short-lived consent");
        async Task<IssuedAccessToken> Connection(IAuthenticatedActor? person=null,string clientId="refresh-probe") {
            person??=f.Owner;
            var start=await delegation.BeginAsync(request with {ClientId=clientId});var view=await delegation.InspectAsync(person,start.Continuation!);
            var approved=await delegation.ApproveAsync(person,start.Continuation!,[new(board.Id,BoardRole.Contributor)],true,view.Review!);
            return (await delegation.ExchangeAsync(clientId,null,approved.Code!,request.RedirectUri,request.Resource,verifier)).Issued!;
        }
        Task<CodeExchange> Rotate(string token,string? scope=null)=>refresh.RotateAsync("refresh-probe",null,token,request.Resource,scope);
        Task<RefreshFamily> Family(string token)=>f.Store.Transactions.TransactAsync(tx=>tx.ReadRefreshFamily(tx.ReadRefresh(OAuthRules.Hash(token))!.FamilyId)!);
        f.Identity("person");
        await f.Command((e,n)=>new GrantBoardMutation(e,n,"person",board.Id,BoardRole.Contributor,null));
        var person=new PhaseOneProof.Actor("person",true,"separate-session");
        var personContext=await f.Pipeline.IssueAsync(person,TimeSpan.FromHours(24));
        Check((await security.AdministerAsync(person,new ProvisionClientMutation(personContext,PhaseOneProof.Fixture.Nonce(),"person-probe","person probe",
            board.Id,BoardRole.Contributor,false,[new("http://127.0.0.1:7444/callback")],null,true))).Outcome==Outcome.Success,"member creates their own refresh client");
        var humanToken=await Connection(person,"person-probe");
        var ownerToken=await Connection();
        foreach(var enabled in new[]{false,true}) {
            var human=await f.Store.Transactions.TransactAsync(tx=>tx.ReadHuman("person")!);
            Check((await f.Command((e,n)=>new SetHumanStatusMutation(e,n,"person",enabled,human.Administration))).Outcome==Outcome.Success,
                "human status update succeeds");
        }
        var revokedFamily=await Family(humanToken.RefreshToken!);
        Check(revokedFamily.Revoked && (await refresh.RotateAsync("person-probe",null,humanToken.RefreshToken!,request.Resource)).Error=="invalid_grant" &&
            await f.Store.Transactions.TransactAsync(tx=>tx.ReadAccessToken(OAuthRules.AccessTokenHash(humanToken.AccessToken))!.Revoked &&
                tx.ReadDelegation(revokedFamily.GrantId)!.Revoked) && !(await Family(ownerToken.RefreshToken!)).Revoked,
            "human disable permanently revokes only that person's delegation, access token and refresh family");
        var codeStart=await delegation.BeginAsync(request);var codeView=await delegation.InspectAsync(f.Owner,codeStart.Continuation!);
        var codeApproval=await delegation.ApproveAsync(f.Owner,codeStart.Continuation!,[new(board.Id,BoardRole.Contributor)],true,codeView.Review!);
        var codeTokens=(await delegation.ExchangeAsync("refresh-probe",null,codeApproval.Code!,request.RedirectUri,request.Resource,verifier)).Issued!;
        var descendant=(await Rotate(codeTokens.RefreshToken!)).Issued!;
        Check((await delegation.ExchangeAsync("refresh-probe",null,codeApproval.Code!,request.RedirectUri,request.Resource,verifier)).Error=="invalid_grant" && (await Family(descendant.RefreshToken!)).Revoked,
            "authorization-code replay revokes its refresh family and descendant access lineage");
        var a=await Connection();var b=await Connection();
        Check(a.RefreshToken is not null && b.RefreshToken is not null && (await Family(a.RefreshToken)).Id!=(await Family(b.RefreshToken!)).Id,"probe profile gives each authorization connection a separate family");
        var before=await Family(a.RefreshToken!);f.Clock.Utc=f.Clock.Utc.AddDays(1);
        var a2=(await Rotate(a.RefreshToken!)).Issued!;
        Check(a2.RefreshToken!=a.RefreshToken && (await Family(a2.RefreshToken!)).IdleExpiresAt==f.Clock.Utc.AddDays(30) && (await Family(a2.RefreshToken!)).IdleExpiresAt>before.IdleExpiresAt,"successful refresh rotates and resets the 30-day idle deadline");
        Check((await Rotate(a.RefreshToken!)).Error=="invalid_grant" && (await Family(a2.RefreshToken!)).Revoked && !await f.Store.Transactions.TransactAsync(tx=>tx.IsActorActive(new BearerActor(principal,new(OAuthRules.AccessTokenHash(a2.AccessToken))))),"lost-response retry revokes only the reused candidate family and its access");
        var b2=await Rotate(b.RefreshToken!);
        Check(b2.Error is null && !(await Family(b2.Issued!.RefreshToken!)).Revoked,"another connection continues after unrelated family reuse");
        var race=await Task.WhenAll(Rotate(b2.Issued!.RefreshToken!),Rotate(b2.Issued.RefreshToken!));
        Check(race.Count(r=>r.Error is null)==1 && race.Count(r=>r.Error=="invalid_grant")==1 && (await Family(b2.Issued.RefreshToken!)).Revoked,"simultaneous refresh has one consumption and fail-closed family replay recovery");
        var c=await Connection();var narrow=(await Rotate(c.RefreshToken!,"kanban.read")).Issued!;
        Check(narrow.Scope=="kanban.read" && await f.Store.Transactions.TransactAsync(tx=>tx.IsActorActive(new BearerActor(principal,new(OAuthRules.AccessTokenHash(narrow.AccessToken))))),"narrowed refresh token remains usable within original consent");
        var idleBefore=(await Family(narrow.RefreshToken!)).IdleExpiresAt;
        Check((await Rotate(narrow.RefreshToken!,"kanban.read kanban.write")).Error=="invalid_scope" && (await Family(narrow.RefreshToken!)).IdleExpiresAt==idleBefore,"scope expansion fails without consuming or extending idle life");
        Check((await Rotate(narrow.RefreshToken!)).Issued?.Scope=="kanban.read","replacement refresh credentials retain their narrowed scope ceiling");
        var d=await Connection();var idle=(await Family(d.RefreshToken!)).IdleExpiresAt;f.Clock.Utc=idle;
        Check((await Rotate(d.RefreshToken!)).Error=="invalid_grant","refresh expires at the exact idle boundary");
        var longLived=await Connection();var initial=f.Clock.Utc;var current=longLived.RefreshToken!;
        for(var step=0;step<4;step++){f.Clock.Utc=f.Clock.Utc.AddDays(20);current=(await Rotate(current)).Issued!.RefreshToken!;}
        Check(f.Clock.Utc>initial.AddDays(60) && !(await Family(current)).Revoked,"active rotation has no absolute family expiry");
        Check((await new OAuthRefresh(f.Store.Transactions).RotateAsync("refresh-probe",null,current,request.Resource)).Error=="unsupported_grant_type","production gate remains closed despite tested candidate mechanics");
        var fresh=await Connection();
        Check(await security.RevokeAsync("refresh-probe",null,fresh.RefreshToken!) && (await Rotate(fresh.RefreshToken!)).Error=="invalid_grant","client refresh-token revocation invalidates the connection family");
        var old=await Connection();f.Sql("UPDATE Installation SET Generation='"+Guid.NewGuid()+"'");
        Check((await Rotate(old.RefreshToken!)).Error=="invalid_grant","restore generation invalidates refresh authority");
    }
    internal sealed class ProbeRefreshGate:IRefreshIssuanceGate {public bool Enabled=>true;}
    static async Task LegacyRetirement() {
        using var f=new PhaseOneProof.Fixture();
        var security=new OAuthApplication(f.Store.Transactions,f.Pipeline);
        var gate=new ProbeRefreshGate();
        var delegation=new OAuthDelegation(f.Store.Transactions,gate);
        var refresh=new OAuthRefresh(f.Store.Transactions,gate);
        var (board,_)=await f.Board();
        async Task<CommandResult> Admin(Func<string,string,BoardMutation> make)=>await security.AdministerAsync(f.Owner,make(await f.Context(),PhaseOneProof.Fixture.Nonce()));
        Check((await Admin((e,n)=>new ProvisionClientMutation(e,n,"legacy-new","legacy",board.Id,BoardRole.Reader,false,
            [new(OAuthRules.CodexCallback)]))).Outcome==Outcome.InvalidInput,"legacy public provisioning is rejected even for Admin");
        var created=Data(await Admin((e,n)=>new ProvisionClientMutation(e,n,"retired-public","private",board.Id,BoardRole.Reader,false,
            [new(OAuthRules.CodexCallback)],null,true))).Security!;
        var verifier=OAuthRules.Encode(RandomNumberGenerator.GetBytes(32));
        var request=new AuthorizationRequest("retired-public",OAuthRules.CodexCallback,OAuthRules.Resource,OAuthRules.ReadScope,"code",
            OAuthRules.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))),"S256","state");
        async Task<AuthorizationApproval> Approve() {
            var start=await delegation.BeginAsync(request);
            var view=await delegation.InspectAsync(f.Owner,start.Continuation!);
            return await delegation.ApproveAsync(f.Owner,start.Continuation!,[new(board.Id,BoardRole.Reader)],true,view.Review!);
        }
        var accessCode=await Approve();
        var access=(await delegation.ExchangeAsync(request.ClientId,null,accessCode.Code!,request.RedirectUri,request.Resource,verifier)).Issued!;
        var pending=await delegation.BeginAsync(request);
        var reviewed=await delegation.InspectAsync(f.Owner,pending.Continuation!);
        var unexchanged=await Approve();
        var actor=new BearerActor(created.PrincipalId!,new(OAuthRules.AccessTokenHash(access.AccessToken)));
        Check(await f.Store.Transactions.TransactAsync(tx=>tx.IsActorActive(actor)),"private bearer is active before retirement");
        f.Sql("UPDATE OAuthClients SET Preauthorized=0,OwnerId=NULL WHERE Id='retired-public'");
        Check((await delegation.BeginAsync(request)).Error=="unauthorized_client" &&
            (await delegation.InspectAsync(f.Owner,pending.Continuation!)).Error=="unauthorized_client" &&
            (await delegation.ApproveAsync(f.Owner,pending.Continuation!,[new(board.Id,BoardRole.Reader)],true,reviewed.Review!)).Error=="unauthorized_client",
            "existing legacy registrations cannot begin or complete browser authorization");
        Check((await delegation.ExchangeAsync(request.ClientId,null,unexchanged.Code!,request.RedirectUri,request.Resource,verifier)).Error=="invalid_client" &&
            (await refresh.RotateAsync(request.ClientId,null,access.RefreshToken!,request.Resource)).Error=="invalid_client" &&
            !await f.Store.Transactions.TransactAsync(tx=>tx.IsActorActive(actor)),
            "existing legacy codes, refresh credentials and bearer tokens stop working");
        f.Sql("UPDATE OAuthClients SET Confidential=1 WHERE Id='retired-public'");
        var oldCredential=await f.Store.Transactions.TransactAsync(tx=>tx.IssueCredential(tx.ReadOAuthClient("retired-public")!));
        f.Sql("UPDATE AccessTokens SET CredentialId='"+oldCredential.Credential.Id+"' WHERE Hash='"+OAuthRules.AccessTokenHash(access.AccessToken)+"'");
        var serviceToken=(await security.ClientCredentialsAsync("retired-public",oldCredential.Secret,OAuthRules.Resource,OAuthRules.ReadScope))!;
        Check(!await f.Store.Transactions.TransactAsync(tx=>tx.IsActorActive(actor)) &&
            await f.Store.Transactions.TransactAsync(tx=>tx.IsActorActive(new BearerActor(created.PrincipalId!,new(OAuthRules.AccessTokenHash(serviceToken.AccessToken))))) &&
            (await delegation.BeginAsync(request)).Error=="unauthorized_client",
            "legacy confidential delegated tokens are denied while client-credentials tokens remain active");
        var workload=Data(await Admin((e,n)=>new RegisterAgentMutation(e,n,"service account"))).Security!.PrincipalId!;
        var credential=Data(await Admin((e,n)=>new RegisterClientMutation(e,n,"workload","service account",workload,true,
            [new(OAuthRules.CodexCallback)]))).Security!.IssuedCredential!;
        Check((await delegation.BeginAsync(request with {ClientId="workload"})).Error=="unauthorized_client" &&
            await security.ClientCredentialsAsync("workload",credential.Secret,OAuthRules.Resource,OAuthRules.ReadScope) is not null,
            "confidential service accounts retain client credentials but cannot use browser authorization");
    }
    static async Task HttpAndMcp(bool refreshEnabled) {
        await using var host=await PhaseThreeProof.Harness.Start("owner",checkTls:false,enableRefresh:refreshEnabled);
        var owner=new PhaseThreeProof.Browser(host);await owner.Login("owner");
        Check((await owner.Get("/api/v1/session")).StatusCode==HttpStatusCode.NotFound &&
            (await host.Client.PostAsJsonAsync("/mcp/v2",new {jsonrpc="2.0",id=0,method="tools/list"})).StatusCode==HttpStatusCode.NotFound &&
            (await host.Client.GetAsync("/.well-known/oauth-protected-resource/mcp/v2")).StatusCode==HttpStatusCode.NotFound,
            "retired HTTP and MCP versions are not served in parallel");
        var metadata=await (await host.Client.GetAsync("/.well-known/oauth-authorization-server")).Content.ReadFromJsonAsync<JsonElement>();
        Check(metadata.GetProperty("grant_types_supported").EnumerateArray().Select(v=>v.GetString()).SequenceEqual(refreshEnabled?new[]{"authorization_code","client_credentials","refresh_token"}:new[]{"authorization_code","client_credentials"}),"metadata reflects the production or explicitly closed refresh profile");
        var challenge=await host.Client.PostAsJsonAsync("/mcp/v3",new {jsonrpc="2.0",id=1,method="tools/list"});
        var challengeHeader=challenge.Headers.WwwAuthenticate.ToString();
        Check(challenge.StatusCode==HttpStatusCode.Unauthorized && challengeHeader.Contains("oauth-protected-resource/mcp",StringComparison.Ordinal) &&
            challengeHeader.Contains("scope=\"kanban.read kanban.write\"",StringComparison.Ordinal),
            "MCP Bearer challenge requests both scopes without an HTML redirect");
        Check((await owner.Post("/mcp/v3",new {jsonrpc="2.0",id=2,method="tools/list"})).StatusCode==HttpStatusCode.Unauthorized,"human Google cookie cannot authenticate the bot-only MCP endpoint");
        var principal=Data(await owner.Mutate("/api/v2/admin/agents",(e,n)=>new RegisterAgentMutation(e,n,"transport agent"))).Security!.PrincipalId!;
        var clientContext=await (await owner.Post("/api/v2/operation-contexts",new{})).Content.ReadFromJsonAsync<JsonElement>();
        var registerRequest=new RegisterClientMutation(clientContext.GetProperty("operationContext").GetString()!,
            Guid.NewGuid().ToString("N"),"transport-client","transport client",principal,true,[]);
        Check((await owner.Post("/api/v2/admin/oauth-clients",registerRequest,csrf:false)).StatusCode==HttpStatusCode.BadRequest,
            "client registration requires CSRF protection");
        using var registerResponse=await owner.Post("/api/v2/admin/oauth-clients",registerRequest);
        var registeredBody=await registerResponse.Content.ReadFromJsonAsync<JsonElement>();
        var issuedRegistration=registeredBody.GetProperty("data").GetProperty("security").GetProperty("issuedCredential");
        using var registerReplay=await owner.Post("/api/v2/admin/oauth-clients",registerRequest);
        var registerReplayBody=await registerReplay.Content.ReadFromJsonAsync<JsonElement>();
        Check(registerResponse.IsSuccessStatusCode && registerResponse.Headers.CacheControl?.NoStore==true &&
            registerReplay.Headers.CacheControl?.NoStore==true && registerReplayBody.GetProperty("replayed").GetBoolean() &&
            registerReplayBody.GetProperty("data").GetProperty("security").GetProperty("issuedCredential").GetRawText()==issuedRegistration.GetRawText(),
            "confidential client registration returns a non-cacheable credential and replays its exact issuance");
        var registered=registeredBody.GetProperty("data").GetProperty("security").Deserialize<SecurityData>(JsonSerializerOptions.Web)!;
        var board=Data(await owner.Mutate("/api/v2/setup",(e,n)=>new SetupBoardMutation(e,n,"transport board")));
        var bundleContext=await (await owner.Post("/api/v2/operation-contexts",new{})).Content.ReadFromJsonAsync<JsonElement>();
        var bundleRequest=new ProvisionClientMutation(bundleContext.GetProperty("operationContext").GetString()!,Guid.NewGuid().ToString("N"),
            "codex-bundle","public proof",board.Board!.Id,BoardRole.Reader,false,[new("http://127.0.0.1:7444/callback")],null,true);
        var bundle=await owner.Post("/api/v2/admin/oauth-clients/provision",bundleRequest);
        var bundleWire=await bundle.Content.ReadFromJsonAsync<JsonElement>();
        var bundleData=bundleWire.GetProperty("data").Deserialize<MutationData>(JsonSerializerOptions.Web)!;
        var wireSecurity=bundleWire.GetProperty("data").GetProperty("security");
        var wireClient=wireSecurity.GetProperty("client");
        var wireGrant=bundleWire.GetProperty("data").GetProperty("grant");
        Check(bundle.IsSuccessStatusCode && bundleWire.GetProperty("outcome").GetString()=="success" &&
            wireClient.GetProperty("id").GetString()==bundleRequest.ClientId && !wireClient.GetProperty("confidential").GetBoolean() &&
            wireClient.GetProperty("principalId").GetString()==wireSecurity.GetProperty("principalId").GetString() &&
            wireSecurity.GetProperty("agent").GetProperty("id").GetString()==wireSecurity.GetProperty("principalId").GetString() &&
            wireSecurity.GetProperty("issuedCredential").ValueKind==JsonValueKind.Null &&
            wireGrant.GetProperty("principalId").GetString()==wireSecurity.GetProperty("principalId").GetString() &&
            wireGrant.GetProperty("boardId").GetString()==board.Board.Id && wireGrant.GetProperty("role").GetInt32()==1 &&
            wireClient.GetProperty("redirects")[0].GetProperty("uri").GetString()==OAuthRules.CodexCallback &&
            !wireClient.GetProperty("redirects")[0].GetProperty("dynamicLoopbackPort").GetBoolean(),
            "provision response exposes the matching public identity, grant and redirect for confirmation");
        var setup=await (await owner.Get("/api/v2/boards/"+board.Board!.Id+"/states?includeClients=true")).Content.ReadFromJsonAsync<JsonElement>();
        Check(setup.GetProperty("canManageDeletedCards").GetBoolean(),"Admin receives deleted-card controls");
        Check(!setup.TryGetProperty("codexClients",out _) && !setup.TryGetProperty("copilotClients",out _),
            "board settings no longer expose legacy interactive registrations");
        var otherBoard=Data(await owner.Mutate("/api/v2/boards",(e,n)=>new CreateBoardMutation(e,n,"other board"))).Board!;
        Check(bundle.IsSuccessStatusCode && bundleData.Security!.Client is {Confidential:false} && bundleData.Grant!.Role==BoardRole.Reader,"human Admin atomically provisions a public client, separate identity and bounded board grant");
        var verifier=OAuthRules.Encode(RandomNumberGenerator.GetBytes(32));
        var pkce=OAuthRules.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var authorize=QueryHelpers.AddQueryString("/oauth/authorize",new Dictionary<string,string?>{{"client_id","codex-bundle"},{"redirect_uri","http://127.0.0.1:7444/callback"},{"response_type","code"},
            {"resource","https://localhost:7443/mcp/v3"},{"scope","kanban.read kanban.write"},{"code_challenge",pkce},{"code_challenge_method","S256"},{"state","http-state"}});
        var pending=await owner.Get(authorize);
        Check(pending.StatusCode==HttpStatusCode.Redirect && pending.Headers.Location!.OriginalString.StartsWith("/oauth/consent?id=",StringComparison.Ordinal),"HTTP authorization keeps downstream state in a separate pending transaction");
        var consent=await owner.Get(pending.Headers.Location!.OriginalString);
        Check((await owner.PostForm("/oauth/consent",new Dictionary<string,string>())).StatusCode==HttpStatusCode.MethodNotAllowed,"legacy consent POST is removed");
        var callbackQuery=QueryHelpers.ParseQuery(consent.Headers.Location!.Query);
        Check(consent.StatusCode==HttpStatusCode.Redirect && callbackQuery["state"]=="http-state" && callbackQuery["iss"]=="https://localhost:7443","private authorization response preserves client state and identifies the issuer");
        var exchange=await host.Client.PostAsync("/oauth/token",new FormUrlEncodedContent(new Dictionary<string,string>{{"grant_type","authorization_code"},{"client_id","codex-bundle"},{"code",callbackQuery["code"].ToString()},
            {"redirect_uri","http://127.0.0.1:7444/callback"},{"resource","https://localhost:7443/mcp/v3"},{"code_verifier",verifier}}));
        var delegatedAccess=await exchange.Content.ReadFromJsonAsync<JsonElement>();
        Check(exchange.StatusCode==HttpStatusCode.OK && delegatedAccess.GetProperty("token_type").GetString()=="Bearer" &&
            delegatedAccess.GetProperty("scope").GetString()=="kanban.read" && delegatedAccess.TryGetProperty("refresh_token",out _)==refreshEnabled,
            "HTTP code exchange narrows Reader scope and respects the active issuance profile");
        if(refreshEnabled) {
            var originalRefresh=delegatedAccess.GetProperty("refresh_token").GetString()!;
            async Task<HttpResponseMessage> Rotate(string value)=>await host.Client.PostAsync("/oauth/token",new FormUrlEncodedContent(new Dictionary<string,string>{{"grant_type","refresh_token"},{"client_id","codex-bundle"},{"refresh_token",value},{"resource",OAuthRules.Resource}}));
            var rotated=await Rotate(originalRefresh);var replacement=await rotated.Content.ReadFromJsonAsync<JsonElement>();
            Check(rotated.StatusCode==HttpStatusCode.OK && replacement.GetProperty("refresh_token").GetString()!=originalRefresh &&
                replacement.GetProperty("expires_in").GetInt32()==3600 && replacement.GetProperty("scope").GetString()=="kanban.read",
                "production HTTP refresh preserves narrowed Reader scope and the default access lifetime");
            Check((await Rotate(originalRefresh)).StatusCode==HttpStatusCode.BadRequest,"production HTTP spent refresh is rejected");
            Check((await Rotate(replacement.GetProperty("refresh_token").GetString()!)).StatusCode==HttpStatusCode.BadRequest,"production HTTP replay revokes the affected replacement family");
        }
        var stranger=new PhaseThreeProof.Browser(host);await stranger.Login("non-admin");
        Check((await stranger.Mutate("/api/v2/admin/agents",(e,n)=>new RegisterAgentMutation(e,n,"forbidden"))).Outcome==Outcome.PermissionDenied,"non-Admin Google human cannot provision an agent");
        Check((await stranger.Mutate("/api/v2/admin/oauth-clients",(e,n)=>new RegisterClientMutation(e,n,"forbidden-client","forbidden",principal,true,[]))).Outcome==Outcome.PermissionDenied,
            "non-Admin Google human cannot register a client");
        Check((await owner.Get("/setup/agent")).StatusCode==HttpStatusCode.NotFound,"legacy interactive enrollment form is removed");
        await owner.Mutate("/api/v2/grants",(e,n)=>new GrantBoardMutation(e,n,principal,board.Board!.Id,BoardRole.Contributor,null));
        async Task<HttpResponseMessage> Token(string grant) {
            var request=new HttpRequestMessage(HttpMethod.Post,"/oauth/token") {Content=new FormUrlEncodedContent(new Dictionary<string,string>{{"grant_type",grant},{"resource","https://localhost:7443/mcp/v3"},{"scope","kanban.read kanban.write"}})};
            request.Headers.Authorization=new("Basic",Convert.ToBase64String(Encoding.UTF8.GetBytes("transport-client:"+registered.IssuedCredential!.Secret)));
            return await host.Client.SendAsync(request);
        }
        var response=await Token("client_credentials");
        var body=await response.Content.ReadFromJsonAsync<JsonElement>();var access=body.GetProperty("access_token").GetString()!;
        Check(response.StatusCode==HttpStatusCode.OK && response.Headers.CacheControl?.NoStore==true && body.GetProperty("expires_in").GetInt32()==3600,"form/basic token endpoint issues no-store opaque bearer response");
        var refresh=await Token("refresh_token");
        Check(refresh.StatusCode==HttpStatusCode.BadRequest && (await refresh.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString()==(refreshEnabled?"invalid_grant":"unsupported_grant_type"),"refresh endpoint respects profile and rejects missing refresh credentials");
        using var adminRequest=new HttpRequestMessage(HttpMethod.Get,"/api/v2/admin/oauth-clients/transport-client");adminRequest.Headers.Authorization=new("Bearer",access);
        Check((await host.Client.SendAsync(adminRequest)).StatusCode==HttpStatusCode.Unauthorized,"valid agent token cannot enter human Admin API");
        using var originRequest=new HttpRequestMessage(HttpMethod.Post,"/mcp/v3"){Content=JsonContent.Create(new {jsonrpc="2.0",id=3,method="tools/list"})};originRequest.Headers.Authorization=new("Bearer",access);originRequest.Headers.Add("Origin","https://evil.test");
        Check((await host.Client.SendAsync(originRequest)).StatusCode==HttpStatusCode.BadRequest,"MCP rejects untrusted browser Origin");
        await using var transport=new HttpClientTransport(new HttpClientTransportOptions {Endpoint=new Uri("https://localhost:7443/mcp/v3"),TransportMode=HttpTransportMode.StreamableHttp,
            AdditionalHeaders=new Dictionary<string,string>{{"Authorization","Bearer "+access}}},host.Client,loggerFactory:null,ownsHttpClient:false);
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var client=await McpClient.CreateAsync(transport,cancellationToken:deadline.Token);
        var tools=await client.ListToolsAsync(cancellationToken:deadline.Token);
        var contract=await client.CallToolAsync("contract_info",new Dictionary<string,object?>(),cancellationToken:deadline.Token);
        Check(client.ServerInfo?.Version=="3.0.0" && contract.Meta?["com.personaltaskboard/application-contract"]?.GetValue<string>()=="3", "SDK server version and namespaced result metadata identify application contract 3");
        Check(contract.StructuredContent!.Value.GetProperty("operationNonceFormat").GetString()!.StartsWith("32 ASCII hexadecimal",StringComparison.Ordinal),"contract discovery explains the required operation nonce format");
        Check(contract.StructuredContent!.Value.GetProperty("schemaSha256").GetString() is {Length:64},"contract discovery returns the embedded schema digest");
        if(Environment.GetEnvironmentVariable("PTB_TOOL_SCHEMA_EXPORT") is {} exportPath) {
            var publicContract=new {applicationContract="3",status="implemented-pre-release",endpoint="/mcp/v3",sdkVersion="2.4.1",protocolVersion=client.NegotiatedProtocolVersion,
                tools=tools.OrderBy(t=>t.Name,StringComparer.Ordinal).Select(t=>t.ProtocolTool).ToArray()};
            File.WriteAllText(exportPath,JsonSerializer.Serialize(publicContract,new JsonSerializerOptions(JsonSerializerDefaults.Web){WriteIndented=true})+"\n");
        }
        Check(tools.Any(t=>t.Name=="claim_finish") && !tools.Any(t=>t.Name is "claim_recover" or "protected_override" or "settings" or "snapshots" || t.Name.StartsWith("admin",StringComparison.Ordinal)),"official SDK registry includes worker tools and excludes human-only tools");
        async Task<JsonElement> Call(string name,Dictionary<string,object?> input) {
            var result=await client.CallToolAsync(name,input,cancellationToken:deadline.Token);
            Check(result.IsError!=true,"official HTTP tool call succeeds: "+name);
            return result.StructuredContent!.Value;
        }
        var discovered=await Call("columns_list",new(){{"boardId",board.Board!.Id}});
        Check(discovered.GetProperty("columns").GetArrayLength()==board.Columns!.Length,"MCP discovers granted column IDs without external database knowledge");
        Check((await Call("columns_list",new(){{"boardId","missing-board"}})).GetProperty("columns").GetArrayLength()==0,"column discovery does not disclose inaccessible boards");
        var context=(await Call("operation_context",new(){{"workerName","Quality-1"}})).GetProperty("operationContext").GetString()!;
        var started=await Call("session_start",new(){{"operationContext",context},{"operationNonce",Guid.NewGuid().ToString("N")},{"workerName","Quality-1"}});
        var handle=started.GetProperty("data").GetProperty("worker").GetProperty("sessionHandle").GetString()!;
        var workerContext=(await Call("operation_context",new(){{"sessionHandle",handle}})).GetProperty("operationContext").GetString()!;
        var ready=board.Columns!.Single(c=>c.Kind=="Ready");
        var create=new Dictionary<string,object?>{{"operationContext",workerContext},{"operationNonce",Guid.NewGuid().ToString("N")},{"sessionHandle",handle},{"boardId",board.Board!.Id},{"columnId",ready.Id},{"title","MCP transport proof"}};
        var created=await Call("card_create",create);var repeated=await Call("card_create",create);
        Check(created.GetProperty("outcome").GetString()=="success" && repeated.GetProperty("replayed").GetBoolean(),"real HTTP worker mutation replays once through opaque token binding");
        var card=created.GetProperty("data").GetProperty("card");
        var searched=await Call("cards_search",new(){{"boardId",board.Board!.Id},{"text","MCP transport"}});
        Check(searched.GetProperty("cards").GetArrayLength()==1,"MCP search uses shared whole-board filtering");
        var httpSearch=await owner.Get("/api/v2/boards/"+board.Board.Id+"/search?q=MCP%20transport");
        var httpSearchBody=await httpSearch.Content.ReadFromJsonAsync<JsonElement>();
        Check(httpSearch.StatusCode==HttpStatusCode.OK && httpSearchBody.GetProperty("cards").GetArrayLength()==1 &&
            httpSearchBody.GetProperty("cards")[0].GetProperty("id").GetString()==searched.GetProperty("cards")[0].GetProperty("id").GetString() &&
            httpSearchBody.GetProperty("cards")[0].GetProperty("title").GetString()==searched.GetProperty("cards")[0].GetProperty("title").GetString(),
            "human HTTP and MCP search return the same card identity and content");
        Check((await stranger.Get("/api/v2/boards/"+board.Board.Id+"/search?q=transport")).StatusCode==HttpStatusCode.NotFound,"HTTP search conceals private boards");
        Check(card.GetProperty("contentState").ValueKind==JsonValueKind.String && RevisionCodec.Decode(card.GetProperty("contentState").GetString()!) is not null,"MCP exposes usable opaque revision tokens");
        var claimed=await Call("claim_next",new(){{"operationContext",workerContext},{"operationNonce",Guid.NewGuid().ToString("N")},{"sessionHandle",handle},{"columnId",ready.Id}});
        var activity=await (await owner.Get("/api/v2/cards/"+card.GetProperty("id").GetString()+"/activity")).Content.ReadFromJsonAsync<JsonElement>();
        Check(activity.GetProperty("workerName").GetString()=="Quality-1" && activity.GetProperty("principalId").GetString()==principal,"human activity query shows the actual live worker and principal rather than routing tags");
        Check((await stranger.Get("/api/v2/cards/"+card.GetProperty("id").GetString()+"/activity")).StatusCode==HttpStatusCode.NotFound,"card activity query conceals private claim ownership");
        Check(claimed.GetProperty("outcome").GetString()=="success","real HTTP MCP claims its permitted work");
        var claim=claimed.GetProperty("data").GetProperty("worker").GetProperty("claim").GetProperty("claim");
        var renewed=await Call("claim_renew",new(){{"operationContext",workerContext},{"operationNonce",Guid.NewGuid().ToString("N")},{"sessionHandle",handle},{"claimId",claim.GetProperty("id").GetString()},{"expectedLeaseRevision",claim.GetProperty("lease").GetString()}});
        Check(renewed.GetProperty("outcome").GetString()=="success","real HTTP MCP renews the original lease");
        var done=board.Columns!.Single(c=>c.Kind=="Done");
        var finished=await Call("claim_finish",new(){{"operationContext",workerContext},{"operationNonce",Guid.NewGuid().ToString("N")},{"sessionHandle",handle},{"claimId",claim.GetProperty("id").GetString()},{"cardId",card.GetProperty("id").GetString()},{"destinationColumnId",done.Id},{"expectedContentRevision",card.GetProperty("contentState").GetString()},{"summary","transport complete"},{"links",new[]{"https://example.org/report"}}});
        Check(finished.GetProperty("outcome").GetString()=="success","real HTTP MCP finishes atomically without lease/meta/order predicates");
        var historyId=card.GetProperty("id").GetString()!;
        var historyPath="/api/v2/cards/"+historyId+"/history";
        var history=await Call("card_history",new(){{"cardId",historyId}});
        var browserHistory=await (await owner.Get(historyPath)).Content.ReadFromJsonAsync<JsonElement>();
        Check(JsonElement.DeepEquals(history.GetProperty("entries"),browserHistory.GetProperty("entries")) &&
            history.GetProperty("entries").EnumerateArray().Any(h=>h.GetProperty("eventType").GetString()=="card.finished" &&
                h.GetProperty("workerName").GetString()=="Quality-1"),"MCP and HTTP return attributed card history");
        foreach(var historyResponse in new[]{history,browserHistory}) {
            var completion=historyResponse.GetProperty("entries").EnumerateArray().Single(h=>h.GetProperty("eventType").GetString()=="card.finished").GetProperty("completion");
            Check(completion.GetProperty("summary").GetString()=="transport complete" &&
                completion.GetProperty("links")[0].GetString()=="https://example.org/report","history exposes the finished worker result through MCP and HTTP");
        }
        Check((await stranger.Get(historyPath)).StatusCode==HttpStatusCode.NotFound,"history conceals private cards");
        var memberId=GoogleIdentity.PrincipalId(GoogleIdentity.Issuer,"non-admin");
        var memberGrant=Data(await owner.Mutate("/api/v2/grants",(e,n)=>new GrantBoardMutation(e,n,memberId,board.Board.Id,BoardRole.Reader,null))).Grant!;
        var otherMemberGrant=Data(await owner.Mutate("/api/v2/grants",(e,n)=>new GrantBoardMutation(e,n,memberId,otherBoard.Id,BoardRole.Reader,null))).Grant!;
        ProvisionClientMutation PrivateRequest(string e,string n,string id,BoardRole role=BoardRole.Reader)=>new(e,n,id,"private agent",
            board.Board.Id,role,false,[new("http://127.0.0.1:33418/",true),new("https://vscode.dev/redirect")],[new(otherBoard.Id,BoardRole.Reader)],true);
        Check((await stranger.Mutate("/api/v2/admin/oauth-clients/provision",(e,n)=>PrivateRequest(e,n,"private-escalation",BoardRole.Contributor))).Outcome==Outcome.PermissionDenied,
            "a member cannot preauthorize an agent above their own role");
        Check((await stranger.Mutate("/api/v2/admin/oauth-clients/provision",(e,n)=>PrivateRequest(e,n,"private-missing") with {
            AdditionalBoards=[new("missing-board",BoardRole.Reader)]})).Outcome==Outcome.PermissionDenied,
            "inaccessible and nonexistent boards are indistinguishable during private provisioning");
        Check((await stranger.Mutate("/api/v2/admin/oauth-clients/provision",(e,n)=>PrivateRequest(e,n,"private-duplicate") with {
            AdditionalBoards=[new(otherBoard.Id,BoardRole.Reader),new(otherBoard.Id,BoardRole.Reader)]})).Outcome==Outcome.InvalidInput,
            "duplicate board selections are rejected");
        Check((await stranger.Mutate("/api/v2/admin/oauth-clients/provision",(e,n)=>PrivateRequest(e,n,"private-null") with {
            Redirects=[null!]})).Outcome==Outcome.InvalidInput,"null redirects are rejected");
        var privateResult=Data(await stranger.Mutate("/api/v2/admin/oauth-clients/provision",(e,n)=>PrivateRequest(e,n,"copilot-cli-private")));
        var privateClient=privateResult.Security!.Client!;
        var singleBoardClient=Data(await stranger.Mutate("/api/v2/admin/oauth-clients/provision",(e,n)=>new ProvisionClientMutation(e,n,"private-one-board","private one board",
            otherBoard.Id,BoardRole.Reader,false,[new("http://127.0.0.1:7777/",true)],null,true))).Security!.Client!;
        Check(privateClient.Preauthorized && privateClient.OwnerId==memberId && privateResult.Grants is {Length:2} &&
            privateResult.Grants.All(g=>g.Role==BoardRole.Reader && g.ClaimSources is null && g.MoveDestinations is null),
            "a member atomically configures board roles for a private agent over HTTP");
        var privateDirectory=await (await stranger.Get("/api/v2/agents")).Content.ReadFromJsonAsync<JsonElement>();
        var adminDirectory=await (await owner.Get("/api/v2/agents")).Content.ReadFromJsonAsync<JsonElement>();
        Check(privateDirectory.GetProperty("entries").GetArrayLength()==2 && adminDirectory.GetProperty("entries").GetArrayLength()==1,
            "private agent directory is scoped to its owner");
        var savedBoard=privateDirectory.GetProperty("entries").EnumerateArray().Single(entry=>entry.GetProperty("client").GetProperty("id").GetString()==privateClient.Id)
            .GetProperty("boards").EnumerateArray().Single(item=>item.GetProperty("boardId").GetString()==board.Board.Id);
        Check(savedBoard.GetProperty("claimSources").GetProperty("all").GetBoolean() &&
            savedBoard.GetProperty("moveDestinations").GetProperty("all").GetBoolean(),
            "private directory reports board-wide access over HTTP");
        Check((await owner.Mutate("/api/v2/admin/oauth-clients/status",(e,n)=>new SetClientStatusMutation(e,n,privateClient.Id,false,privateClient.Administration))).Outcome==Outcome.PermissionDenied,
            "another human cannot disable a private client");
        Check((await owner.Get("/api/v2/admin/oauth-clients/"+privateClient.Id)).StatusCode==HttpStatusCode.NotFound,
            "the legacy client endpoint conceals another user's private registration");
        var legacyAgents=await (await owner.Get("/api/v2/admin/agents")).Content.ReadFromJsonAsync<JsonElement>();
        Check(!legacyAgents.GetProperty("entries").EnumerateArray().Any(a=>a.GetProperty("id").GetString()==privateClient.PrincipalId),
            "the legacy agent directory excludes private identities");
        Check((await owner.Mutate("/api/v2/grants",(e,n)=>new GrantBoardMutation(e,n,privateClient.PrincipalId,otherBoard.Id,BoardRole.Contributor,null))).Outcome==Outcome.PermissionDenied,
            "legacy grants cannot expand a private agent");
        Check((await owner.Mutate("/api/v2/admin/oauth-clients",(e,n)=>new RegisterClientMutation(e,n,"private-bypass","bypass",privateClient.PrincipalId,false,[new("http://127.0.0.1:7777/",true)]))).Outcome==Outcome.InvalidInput,
            "legacy registrations cannot attach to a private agent");
        var privateVerifier=OAuthRules.Encode(RandomNumberGenerator.GetBytes(32));
        string PrivateAuthorize(string redirect)=>QueryHelpers.AddQueryString("/oauth/authorize",new Dictionary<string,string?>{
            {"client_id",privateClient.Id},{"redirect_uri",redirect},{"response_type","code"},
            {"resource",OAuthRules.Resource},{"scope","kanban.read"},{"code_challenge",OAuthRules.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(privateVerifier)))},
            {"code_challenge_method","S256"},{"state","private-state"}});
        var privateAuthorize=PrivateAuthorize("http://127.0.0.1:57510/");
        var wrongOwnerStart=await owner.Get(privateAuthorize);
        Check((await owner.Get(wrongOwnerStart.Headers.Location!.OriginalString)).StatusCode==HttpStatusCode.BadRequest,
            "a different signed-in human cannot authorize a private agent");
        var privateStart=await stranger.Get(privateAuthorize);
        var automatic=await stranger.Get(privateStart.Headers.Location!.OriginalString);
        var privateCallback=QueryHelpers.ParseQuery(automatic.Headers.Location!.Query);
        Check(automatic.StatusCode==HttpStatusCode.Redirect && privateCallback.ContainsKey("code") && privateCallback["state"]=="private-state",
            "the owner's preauthorized agent proceeds without a second consent screen");
        var privateExchange=await host.Client.PostAsync("/oauth/token",new FormUrlEncodedContent(new Dictionary<string,string>{
            {"grant_type","authorization_code"},{"client_id",privateClient.Id},{"code",privateCallback["code"].ToString()},
            {"redirect_uri","http://127.0.0.1:57510/"},{"resource",OAuthRules.Resource},{"code_verifier",privateVerifier}}));
        var privateToken=(await privateExchange.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("access_token").GetString()!;
        var hostedStart=await stranger.Get(PrivateAuthorize("https://vscode.dev/redirect"));
        var hostedResult=await stranger.Get(hostedStart.Headers.Location!.OriginalString);
        var hostedCode=QueryHelpers.ParseQuery(hostedResult.Headers.Location!.Query)["code"].ToString();
        Check(hostedResult.StatusCode==HttpStatusCode.Redirect && hostedResult.Headers.Location!.GetLeftPart(UriPartial.Path)=="https://vscode.dev/redirect" &&
            hostedCode.Length>0,"private agent accepts the exact hosted callback as well as dynamic loopback");
        var hostedExchange=await host.Client.PostAsync("/oauth/token",new FormUrlEncodedContent(new Dictionary<string,string>{
            {"grant_type","authorization_code"},{"client_id",privateClient.Id},{"code",hostedCode},
            {"redirect_uri","https://vscode.dev/redirect"},{"resource",OAuthRules.Resource},{"code_verifier",privateVerifier}}));
        Check(hostedExchange.StatusCode==HttpStatusCode.OK,"hosted callback code exchanges with its exact redirect");
        var wrongHosted=await stranger.Get(PrivateAuthorize("https://vscode.dev/redirect/"));
        Check(wrongHosted.StatusCode==HttpStatusCode.BadRequest && wrongHosted.Headers.Location is null,
            "hosted callback rejects a different path without redirecting");
        const string privateAccessPath="/api/v2/agents/access";
        ProvisionBoard[] bothPrivateBoards=[new(board.Board.Id,BoardRole.Reader),new(otherBoard.Id,BoardRole.Reader)];
        Check((await owner.Mutate(privateAccessPath,(e,n)=>new SetPrivateAgentAccessMutation(e,n,privateClient.Id,bothPrivateBoards,privateClient.Administration))).Outcome==Outcome.PermissionDenied,
            "another human cannot edit a private agent");
        Check((await stranger.Mutate(privateAccessPath,(e,n)=>new SetPrivateAgentAccessMutation(e,n,privateClient.Id,[new(board.Board.Id,BoardRole.Contributor)],privateClient.Administration))).Outcome==Outcome.PermissionDenied,
            "private agent access cannot exceed its owner's current role");
        Check((await stranger.Mutate(privateAccessPath,(e,n)=>new SetPrivateAgentAccessMutation(e,n,privateClient.Id,[bothPrivateBoards[0],bothPrivateBoards[0]],privateClient.Administration))).Outcome==Outcome.InvalidInput,
            "private agent edits reject duplicate boards");
        Check((await stranger.Mutate(privateAccessPath,(e,n)=>new SetPrivateAgentAccessMutation(e,n,privateClient.Id,[null!],privateClient.Administration))).Outcome==Outcome.InvalidInput,
            "private agent edits reject null board entries");
        var noChange=Data(await stranger.Mutate(privateAccessPath,(e,n)=>new SetPrivateAgentAccessMutation(e,n,privateClient.Id,bothPrivateBoards,privateClient.Administration)));
        Check(noChange.Security!.Client!.Administration==privateClient.Administration,"unchanged private access retains its revision and connections");
        var inFlight=await stranger.Get(privateAuthorize);
        await using(var privateTransport=new HttpClientTransport(new HttpClientTransportOptions {Endpoint=new Uri(OAuthRules.Resource),TransportMode=HttpTransportMode.StreamableHttp,
            AdditionalHeaders=new Dictionary<string,string>{{"Authorization","Bearer "+privateToken}}},host.Client,loggerFactory:null,ownsHttpClient:false))
        await using(var privateMcp=await McpClient.CreateAsync(privateTransport,cancellationToken:deadline.Token)) {
            var privateBoards=(await privateMcp.CallToolAsync("boards_list",new Dictionary<string,object?>(),cancellationToken:deadline.Token)).StructuredContent!.Value;
            Check(privateBoards.GetProperty("boards").GetArrayLength()==2,"automatic authorization grants only the selected permitted boards");
            Check((await owner.Mutate("/api/v2/admin/members/remove",(e,n)=>new RemoveMemberMutation(e,n,memberId,otherBoard.Id,otherMemberGrant.Administration))).Outcome==Outcome.Success,
                "owner board membership can be removed");
            var reducedBoards=(await privateMcp.CallToolAsync("boards_list",new Dictionary<string,object?>(),cancellationToken:deadline.Token)).StructuredContent!.Value;
            Check(reducedBoards.GetProperty("boards").GetArrayLength()==1,"owner access reductions immediately limit existing private tokens");
            var emptyStart=await stranger.Get(privateAuthorize.Replace(privateClient.Id,singleBoardClient.Id,StringComparison.Ordinal));
            var deniedContinuation=emptyStart.Headers.Location!.OriginalString;
            var emptyDenial=await stranger.Get(deniedContinuation);
            Check(QueryHelpers.ParseQuery(emptyDenial.Headers.Location!.Query)["error"]=="access_denied" &&
                (await stranger.Get(deniedContinuation)).StatusCode==HttpStatusCode.BadRequest,
                "authorization without eligible boards denies and consumes the pending transaction");
        }
        var accessContext=await (await stranger.Post("/api/v2/operation-contexts",new{})).Content.ReadFromJsonAsync<JsonElement>();
        var accessCommand=new SetPrivateAgentAccessMutation(accessContext.GetProperty("operationContext").GetString()!,Guid.NewGuid().ToString("N"),
            privateClient.Id,[new(board.Board.Id,BoardRole.Reader)],privateClient.Administration);
        var savedAccess=await (await stranger.Post(privateAccessPath,accessCommand)).Content.ReadFromJsonAsync<JsonElement>();
        var retriedAccess=await (await stranger.Post(privateAccessPath,accessCommand)).Content.ReadFromJsonAsync<JsonElement>();
        Check(retriedAccess.GetProperty("replayed").GetBoolean() &&
            savedAccess.GetProperty("data").GetRawText()==retriedAccess.GetProperty("data").GetRawText(),"private access updates replay the original result");
        var updatedAccess=savedAccess.GetProperty("data").Deserialize<MutationData>(JsonSerializerOptions.Web)!;
        var updatedClient=updatedAccess.Security!.Client!;
        Check(updatedAccess.Grants is {Length:1} && updatedAccess.Grants[0] is {ClaimSources:null,MoveDestinations:null} && updatedClient.Administration!=privateClient.Administration &&
            (await stranger.Get(inFlight.Headers.Location!.OriginalString)).StatusCode==HttpStatusCode.BadRequest,
            "editing private access updates its revision and invalidates pending authorizations");
        Check((await stranger.Mutate(privateAccessPath,(e,n)=>new SetPrivateAgentAccessMutation(e,n,privateClient.Id,[],privateClient.Administration))).Outcome==Outcome.StalePrecondition,
            "private agent edits reject stale revisions");
        using var accessChangedToken=new HttpRequestMessage(HttpMethod.Post,"/mcp/v3"){Content=JsonContent.Create(new {jsonrpc="2.0",id=5,method="tools/list"})};
        accessChangedToken.Headers.Authorization=new("Bearer",privateToken);
        Check((await host.Client.SendAsync(accessChangedToken)).StatusCode==HttpStatusCode.Unauthorized,
            "editing private access immediately revokes existing connections");
        async Task<string> NewPrivateToken() {
            var start=await stranger.Get(privateAuthorize);
            var response=await stranger.Get(start.Headers.Location!.OriginalString);
            var callback=QueryHelpers.ParseQuery(response.Headers.Location!.Query);
            var exchange=await host.Client.PostAsync("/oauth/token",new FormUrlEncodedContent(new Dictionary<string,string>{
                {"grant_type","authorization_code"},{"client_id",privateClient.Id},{"code",callback["code"].ToString()},
                {"redirect_uri","http://127.0.0.1:57510/"},{"resource",OAuthRules.Resource},{"code_verifier",privateVerifier}}));
            return (await exchange.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("access_token").GetString()!;
        }
        var narrowedToken=await NewPrivateToken();
        await owner.Mutate("/api/v2/grants",(e,n)=>new GrantBoardMutation(e,n,memberId,otherBoard.Id,BoardRole.Reader,null));
        var expanded=Data(await stranger.Mutate(privateAccessPath,(e,n)=>new SetPrivateAgentAccessMutation(e,n,privateClient.Id,bothPrivateBoards,updatedClient.Administration))).Security!.Client!;
        using var priorExpansion=new HttpRequestMessage(HttpMethod.Post,"/mcp/v3"){Content=JsonContent.Create(new {jsonrpc="2.0",id=6,method="tools/list"})};
        priorExpansion.Headers.Authorization=new("Bearer",narrowedToken);
        Check((await host.Client.SendAsync(priorExpansion)).StatusCode==HttpStatusCode.Unauthorized,
            "expanding private access requires a fresh authorization");
        var expandedToken=await NewPrivateToken();
        await using(var expandedTransport=new HttpClientTransport(new HttpClientTransportOptions {Endpoint=new Uri(OAuthRules.Resource),TransportMode=HttpTransportMode.StreamableHttp,
            AdditionalHeaders=new Dictionary<string,string>{{"Authorization","Bearer "+expandedToken}}},host.Client,loggerFactory:null,ownsHttpClient:false))
        await using(var expandedMcp=await McpClient.CreateAsync(expandedTransport,cancellationToken:deadline.Token)) {
            var expandedBoards=(await expandedMcp.CallToolAsync("boards_list",new Dictionary<string,object?>(),cancellationToken:deadline.Token)).StructuredContent!.Value;
            Check(expandedBoards.GetProperty("boards").GetArrayLength()==2,"fresh authorization receives explicitly expanded access");
        }
        var privateDisabled=Data(await stranger.Mutate("/api/v2/admin/oauth-clients/status",(e,n)=>new SetClientStatusMutation(e,n,privateClient.Id,false,expanded.Administration))).Security!.Client!;
        var privateEnabled=Data(await stranger.Mutate("/api/v2/admin/oauth-clients/status",(e,n)=>new SetClientStatusMutation(e,n,privateClient.Id,true,privateDisabled.Administration))).Security!.Client!;
        using var privateOldToken=new HttpRequestMessage(HttpMethod.Post,"/mcp/v3"){Content=JsonContent.Create(new {jsonrpc="2.0",id=4,method="tools/list"})};
        privateOldToken.Headers.Authorization=new("Bearer",expandedToken);
        Check(privateEnabled.Enabled && (await host.Client.SendAsync(privateOldToken)).StatusCode==HttpStatusCode.Unauthorized,
            "re-enabling a private client does not restore revoked tokens");
        var emptyAccess=Data(await stranger.Mutate(privateAccessPath,(e,n)=>new SetPrivateAgentAccessMutation(e,n,privateClient.Id,[],privateEnabled.Administration)));
        var emptyPrivateStart=await stranger.Get(privateAuthorize);
        var emptyPrivateResult=await stranger.Get(emptyPrivateStart.Headers.Location!.OriginalString);
        Check(emptyAccess.Grants is {Length:0} && QueryHelpers.ParseQuery(emptyPrivateResult.Headers.Location!.Query)["error"]=="access_denied",
            "removing every selected board prevents private authorization");
        using(var database=new SqliteConnection("Data Source="+Path.Combine(host.Directory,"state","db","kanban.db"))) {
            database.Open();
            using var audit=database.CreateCommand();
            audit.CommandText="SELECT (SELECT COUNT(*) FROM Audit WHERE ActorId=$actor AND EventType='oauth.client.access.changed'),"+
                "(SELECT COUNT(*) FROM History WHERE ActorId=$actor AND EventType IN ('oauth.client.access.changed','oauth.client.registered','identity.registered','grant.changed'))";
            audit.Parameters.AddWithValue("$actor",memberId);
            using var reader=audit.ExecuteReader();reader.Read();
            Check(reader.GetInt64(0)>0 && reader.GetInt64(1)==0,"private agent changes are audited without disclosing configuration in board history");
        }
        const string deleteClientPath="/api/v2/admin/oauth-clients/delete";
        var deleteContext=await (await stranger.Post("/api/v2/operation-contexts",new{})).Content.ReadFromJsonAsync<JsonElement>();
        var deleteClient=new DeleteClientMutation(deleteContext.GetProperty("operationContext").GetString()!,Guid.NewGuid().ToString("N"),
            singleBoardClient.Id,singleBoardClient.Administration);
        Check((await stranger.Post(deleteClientPath,deleteClient,csrf:false)).StatusCode==HttpStatusCode.BadRequest &&
            (await owner.Mutate(deleteClientPath,(e,n)=>new DeleteClientMutation(e,n,singleBoardClient.Id,singleBoardClient.Administration))).Outcome==Outcome.PermissionDenied,
            "private client deletion requires CSRF and denies another human, including Admin");
        var deletedResponse=await stranger.Post(deleteClientPath,deleteClient);
        var deletedBody=await deletedResponse.Content.ReadFromJsonAsync<JsonElement>();
        var deletedReplay=await (await stranger.Post(deleteClientPath,deleteClient)).Content.ReadFromJsonAsync<JsonElement>();
        Check(deletedResponse.IsSuccessStatusCode && deletedBody.GetProperty("data").GetProperty("security").GetProperty("deletedClientId").GetString()==singleBoardClient.Id &&
            deletedReplay.GetProperty("replayed").GetBoolean() &&
            !(await (await stranger.Get("/api/v2/agents")).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("entries").EnumerateArray()
                .Any(item=>item.GetProperty("client").GetProperty("id").GetString()==singleBoardClient.Id),
            "private client HTTP deletion removes the registration and replays its receipt");
        var membersPath="/api/v2/admin/boards/"+board.Board.Id+"/members";
        async Task<JsonElement> Members(string query="") =>
            await (await owner.Get(membersPath+query)).Content.ReadFromJsonAsync<JsonElement>();
        var members=(await Members()).GetProperty("entries");
        Check(members.GetArrayLength()==1 && members[0].GetProperty("enabled").GetBoolean() &&
            members[0].GetProperty("grant").GetProperty("principalId").GetString()==memberId &&
            members[0].GetProperty("grant").GetProperty("administrationIfMatch").GetString()==RevisionCodec.StrongTag(memberGrant.Administration),
            "Admin sees explicit human grants and validators without implicit Admin or agents");
        Check((await stranger.Get(membersPath)).StatusCode==HttpStatusCode.NotFound,"Reader cannot list members");
        var secondMember=new PhaseThreeProof.Browser(host);
        await secondMember.Login("another-member");
        var secondId=GoogleIdentity.PrincipalId(GoogleIdentity.Issuer,"another-member");
        Check((await secondMember.Get("/api/v2/session")).IsSuccessStatusCode &&
            (await owner.Mutate("/api/v2/grants",(e,n)=>new GrantBoardMutation(e,n,secondId,board.Board.Id,BoardRole.Reader,null))).Outcome==Outcome.Success,
            "second authenticated member receives an explicit empty selection");
        var firstMembers=await Members("?limit=1");
        var memberQuery="?limit=1&cursor="+Uri.EscapeDataString(firstMembers.GetProperty("nextCursor").GetString()!);
        var nextMembers=await Members(memberQuery);
        Check(firstMembers.GetProperty("entries")[0].GetProperty("grant").GetProperty("principalId").GetString()!=
            nextMembers.GetProperty("entries")[0].GetProperty("grant").GetProperty("principalId").GetString() &&
            nextMembers.GetProperty("nextCursor").ValueKind==JsonValueKind.Null,"membership cursor advances without duplicates");
        Check((await owner.Get(membersPath+"?limit=51")).StatusCode==HttpStatusCode.BadRequest &&
            (await owner.Get(membersPath+"?cursor=invalid")).StatusCode==HttpStatusCode.BadRequest,"invalid member page rejected");
        const string grantsPath="/api/v2/grants";
        GrantBoardMutation Promote(string e,string n)=>new(e,n,memberId,board.Board.Id,BoardRole.Contributor,null,memberGrant.Administration);
        Check((await stranger.Mutate(grantsPath,Promote)).Outcome==Outcome.PermissionDenied,"Reader cannot promote their own grant");
        Check((await owner.Mutate(grantsPath,(e,n)=>Promote(e,n) with {ExpectedAdministration=null})).Outcome==Outcome.MissingPrecondition,
            "duplicate grant cannot silently elevate membership");
        Check((await owner.Mutate(grantsPath,(e,n)=>Promote(e,n) with {Role=BoardRole.Admin})).Outcome==Outcome.InvalidInput,
            "board grant cannot assign installation Admin");
        var grantContext=await (await owner.Post("/api/v2/operation-contexts",new{})).Content.ReadFromJsonAsync<JsonElement>();
        var update=Promote(grantContext.GetProperty("operationContext").GetString()!,Guid.NewGuid().ToString("N"));
        var grantTag=RevisionCodec.StrongTag(memberGrant.Administration);
        Check((await owner.Post(grantsPath,update,csrf:false)).StatusCode==HttpStatusCode.BadRequest,"grant requires CSRF");
        Check((await owner.Post(grantsPath,update with {ExpectedAdministration=null},ifMatch:grantTag)).StatusCode==HttpStatusCode.PreconditionRequired,
            "grant validator alone cannot create or update a grant");
        Check((await owner.Post(grantsPath,update,ifMatch:RevisionCodec.StrongTag(board.Board.Administration))).StatusCode==HttpStatusCode.PreconditionFailed,
            "board validator cannot replace grant validator");
        var readerSettings=await (await stranger.Get("/api/v2/boards/"+board.Board.Id+"/states?includeClients=true")).Content.ReadFromJsonAsync<JsonElement>();
        Check(!readerSettings.GetProperty("canManageDeletedCards").GetBoolean(),"Reader has no deleted-card controls");
        Check(!readerSettings.TryGetProperty("codexClients",out _) && !readerSettings.TryGetProperty("copilotClients",out _),"Reader cannot enumerate client registrations through board settings");
        Check((await stranger.Mutate("/api/v2/admin/oauth-clients/provision",(e,n)=>new ProvisionClientMutation(e,n,"codex-denied","denied",board.Board.Id,BoardRole.Reader,false,[new(OAuthRules.CodexCallback)]))).Outcome==Outcome.InvalidInput,"legacy public client provisioning is rejected");
        Check((await stranger.Get(historyPath)).StatusCode==HttpStatusCode.OK,"Reader can see live card history");
        var protectedCard=Data(await owner.Mutate("/api/v2/cards",(e,n)=>
            new CreateCardMutation(e,n,board.Board.Id,ready.Id,"Override proof"))).Card!;
        var activityPath=$"/api/v2/cards/{protectedCard.Id}/activity";
        async Task<JsonElement> ActivityFor(PhaseThreeProof.Browser browser) =>
            await (await browser.Get(activityPath)).Content.ReadFromJsonAsync<JsonElement>();
        Check(!(await ActivityFor(owner)).TryGetProperty("adminLease",out _),"unclaimed activity omits the Admin lease");
        var nextClaim=await Call("claim_next",new(){{"operationContext",workerContext},{"operationNonce",Guid.NewGuid().ToString("N")},{"sessionHandle",handle},{"columnId",ready.Id}});
        Check(nextClaim.GetProperty("outcome").GetString()=="success","MCP worker acquires the override fixture");
        var live=await ActivityFor(owner);
        var lease=live.GetProperty("adminLease").Deserialize<Revision>(JsonSerializerOptions.Web)!;
        Check(lease.Domain==RevisionDomain.Lease && !(await ActivityFor(stranger)).TryGetProperty("adminLease",out _),
            "only the human Admin receives the active lease, not a Reader");
        const string deletePath="/api/v2/admin/cards/delete",restorePath="/api/v2/admin/cards/restore";
        var finishedCard=(await (await owner.Get("/api/v2/cards/"+historyId)).Content.ReadFromJsonAsync<Card>())!;
        async Task<Revision> OrderOf(string id)=>(await (await owner.Get("/api/v2/columns/"+id)).Content.ReadFromJsonAsync<ColumnInfo>())!.Order;
        var doneOrder=await OrderOf(done.Id);
        var readyOrder=await OrderOf(ready.Id);
        DeleteCardMutation Delete(string e,string n)=>new(e,n,historyId,finishedCard.ContentState,finishedCard.Metadata,doneOrder);
        var deleteProbe=Delete("unused",Guid.NewGuid().ToString("N"));
        var deleteActivity=await (await owner.Get("/api/v2/cards/"+historyId+"/activity")).Content.ReadFromJsonAsync<JsonElement>();
        Check(deleteActivity.GetProperty("contentIfMatch").GetString()==RevisionCodec.StrongTag(finishedCard.ContentState) &&
            (int)(await owner.Post(deletePath,deleteProbe)).StatusCode==428 &&
            (await owner.Post(deletePath,deleteProbe,ifMatch:"*")).StatusCode==HttpStatusCode.BadRequest &&
            (await owner.Post(deletePath,deleteProbe,ifMatch:RevisionCodec.StrongTag(protectedCard.ContentState))).StatusCode==HttpStatusCode.PreconditionFailed,
            "delete requires the matching strong content validator");
        Check((await stranger.Mutate(deletePath,Delete)).Outcome==Outcome.PermissionDenied,"Reader cannot delete cards");
        Check((await owner.Mutate(deletePath,(e,n)=>new DeleteCardMutation(e,n,protectedCard.Id,protectedCard.ContentState,protectedCard.Metadata,readyOrder))).Outcome==Outcome.OwnershipLost,
            "Admin must recover active claim before deleting");
        Check((await owner.Mutate(deletePath,(e,n)=>Delete(e,n) with {ExpectedMetadata=null})).Outcome==Outcome.MissingPrecondition &&
            (await owner.Mutate(deletePath,(e,n)=>Delete(e,n) with {ExpectedOrder=readyOrder})).Outcome==Outcome.StalePrecondition,
            "delete requires current metadata and column order");
        var removed=Data(await owner.Mutate(deletePath,Delete));
        var deletedPath=$"/api/v2/admin/boards/{board.Board.Id}/deleted-cards";
        var deletedPage=await (await owner.Get(deletedPath)).Content.ReadFromJsonAsync<JsonElement>();
        var entry=deletedPage.GetProperty("entries").EnumerateArray().Single();
        Check(entry.GetProperty("card").GetProperty("id").GetString()==historyId && !entry.GetProperty("formerStateRemoved").GetBoolean()
            && (await stranger.Get(deletedPath)).StatusCode==HttpStatusCode.NotFound,"only Admin can browse deleted cards");
        var tombstone=removed.Card!;
        Check(entry.GetProperty("contentIfMatch").GetString()==RevisionCodec.StrongTag(tombstone.ContentState),
            "restore receives a fresh validator from the deleted page");
        Check(tombstone.Deleted && (await owner.Get("/api/v2/cards/"+historyId)).StatusCode==HttpStatusCode.NotFound,
            "delete hides the card even from ordinary Admin reads");
        Check((await stranger.Get(historyPath)).StatusCode==HttpStatusCode.NotFound,"HTTP hides deleted history from Reader");
        var promotion=await owner.Post(grantsPath,update,ifMatch:grantTag);
        Check((await owner.Get(membersPath+memberQuery)).StatusCode==HttpStatusCode.Conflict,"membership change invalidates traversal");
        Check((await stranger.Get(membersPath)).StatusCode==HttpStatusCode.NotFound,"Contributor cannot list members");
        var grantJson=(await promotion.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("grant");
        var fresh=grantJson.Deserialize<GrantInfo>(JsonSerializerOptions.Web)!;
        Check(fresh.Role==BoardRole.Contributor && fresh.Administration!=memberGrant.Administration &&
            grantJson.GetProperty("administrationIfMatch").GetString()==RevisionCodec.StrongTag(fresh.Administration),
            "conditional grant change returns the new grant validator");
        Check((await owner.Mutate(grantsPath,Promote)).Outcome==Outcome.StalePrecondition,"stale grant revision rejected even for matching role");
        Check((await stranger.Mutate(grantsPath,(e,n)=>Promote(e,n) with {ExpectedAdministration=fresh.Administration})).Outcome==Outcome.PermissionDenied,
            "Contributor cannot administer board grants");
        Check(promotion.IsSuccessStatusCode && (await stranger.Get(historyPath)).StatusCode==HttpStatusCode.NotFound,"HTTP hides deleted history from Contributor");
        Task<CommandResult> Override(PhaseThreeProof.Browser browser,Revision expected,string reason) =>
            browser.Mutate("/api/v2/cards/edit",(e,n)=>new EditCardMutation(e,n,protectedCard.Id,
                "Corrected",null,protectedCard.ContentState,reason,expected));
        Check(!(await ActivityFor(stranger)).TryGetProperty("adminLease",out _) &&
            (await Override(stranger,lease,"attempt")).Outcome==Outcome.PermissionDenied,
            "Contributor cannot read the Admin lease or override even with the revision");
        Check((await Override(owner,lease,"  ")).Outcome==Outcome.InvalidInput &&
            (await Override(owner,lease with {Counter=lease.Counter+1},"correction")).Outcome==Outcome.StalePrecondition &&
            (await ActivityFor(owner)).GetProperty("adminLease").Deserialize<Revision>(JsonSerializerOptions.Web)==lease,
            "empty reason and stale override leave the live claim intact");
        Check((await Override(owner,lease,"correction")).Outcome==Outcome.Success &&
            !(await ActivityFor(owner)).TryGetProperty("adminLease",out _),
            "HTTP Admin override consumes the activity lease and clears ownership");
        var reclaimed=await Call("claim_next",new(){{"operationContext",workerContext},{"operationNonce",Guid.NewGuid().ToString("N")},{"sessionHandle",handle},{"columnId",ready.Id}});
        Check(reclaimed.GetProperty("outcome").GetString()=="success","worker reclaims the corrected card normally");
        var beforeRecovery=await ActivityFor(owner);
        var recovery=beforeRecovery.GetProperty("adminRecovery");
        var path=$"/api/v2/admin/claims/{recovery.GetProperty("claimId").GetGuid()}/recover";
        var match=recovery.GetProperty("ifMatch").GetString()!;
        var prior=live.GetProperty("adminRecovery").GetProperty("ifMatch").GetString()!;
        var contextJson=await (await owner.Post("/api/v2/operation-contexts",new{})).Content.ReadFromJsonAsync<JsonElement>();
        var recoveryRequest=new {operationContext=contextJson.GetProperty("operationContext").GetString(),operationNonce=Guid.NewGuid().ToString("N"),reason="Stopped worker"};
        var memberContext=await (await stranger.Post("/api/v2/operation-contexts",new{})).Content.ReadFromJsonAsync<JsonElement>();
        Check(!(await ActivityFor(stranger)).TryGetProperty("adminRecovery",out _) &&
            (await stranger.Post(path,recoveryRequest with {operationContext=memberContext.GetProperty("operationContext").GetString()},ifMatch:match)).StatusCode==HttpStatusCode.Forbidden,
            "Contributor cannot read recovery metadata or recover a claim");
        Check((await owner.Post(path,recoveryRequest,csrf:false,ifMatch:match)).StatusCode==HttpStatusCode.BadRequest &&
            (int)(await owner.Post(path,recoveryRequest)).StatusCode==428 &&
            (await owner.Post(path,recoveryRequest,ifMatch:"*")).StatusCode==HttpStatusCode.BadRequest &&
            (await owner.Post(path,recoveryRequest with {reason=" "},ifMatch:match)).StatusCode==HttpStatusCode.BadRequest,
            "recovery requires CSRF, a specific lease and nonblank reason");
        Check((await owner.Post(path,recoveryRequest with {operationNonce=Guid.NewGuid().ToString("N")},ifMatch:prior)).StatusCode==HttpStatusCode.PreconditionFailed,
            "a prior claim revision cannot recover a replacement");
        var recovered=await (await owner.Post(path,recoveryRequest,ifMatch:match)).Content.ReadFromJsonAsync<JsonElement>();
        var replayed=await (await owner.Post(path,recoveryRequest,ifMatch:match)).Content.ReadFromJsonAsync<JsonElement>();
        var afterRecovery=await ActivityFor(owner);
        Check(recovered.GetProperty("outcome").GetString()=="success" && replayed.GetProperty("replayed").GetBoolean() &&
            replayed.GetProperty("data").GetProperty("worker").ValueKind==JsonValueKind.Null &&
            !afterRecovery.TryGetProperty("adminRecovery",out _) &&
            beforeRecovery.GetProperty("card").GetRawText()==afterRecovery.GetProperty("card").GetRawText(),
            "recovery preserves the card and replay omits worker data");
        var recoveryHistory=await (await owner.Get($"/api/v2/cards/{protectedCard.Id}/history")).Content.ReadFromJsonAsync<JsonElement>();
        Check(recoveryHistory.GetProperty("entries").EnumerateArray().Count(h=>h.GetProperty("eventType").GetString()=="claim.recovered" &&
            h.GetProperty("reason").GetString()=="Stopped worker")==1,"recovery records the reason exactly once");
        var deniedHistory=await Call("card_history",new(){{"cardId",historyId}});
        Check(deniedHistory.GetProperty("outcome").GetString()=="permission_denied" && deniedHistory.GetProperty("entries").GetArrayLength()==0 &&
            (await owner.Get(historyPath)).StatusCode==HttpStatusCode.OK,"deleted history is denied to MCP Contributor and retained for human Admin");
        RestoreCardMutation Restore(string e,string n)=>new(e,n,historyId,done.Id,tombstone.ContentState,tombstone.Metadata,removed.Columns!.Single().Order);
        Check((await stranger.Mutate(restorePath,Restore)).Outcome==Outcome.PermissionDenied &&
            (await stranger.Mutate(deletePath,Delete)).Outcome==Outcome.PermissionDenied,"Contributor cannot restore or delete");
        Check((await owner.Mutate(restorePath,(e,n)=>Restore(e,n) with {DestinationColumnId=ready.Id})).Outcome==Outcome.InvalidInput &&
            (await owner.Mutate(restorePath,(e,n)=>Restore(e,n) with {ExpectedOrder=doneOrder})).Outcome==Outcome.StalePrecondition,
            "restore requires former state and fresh destination order");
        var restored=Data(await owner.Mutate(restorePath,Restore)).Card!;
        Check(!restored.Deleted && restored.Id==historyId && restored.ColumnId==done.Id && restored.Title==finishedCard.Title &&
            restored.Description==finishedCard.Description && restored.Tags.SequenceEqual(finishedCard.Tags) &&
            (await owner.Mutate(deletePath,Delete)).Outcome==Outcome.StalePrecondition,"restore preserves content and rejects pre-delete revisions");
        Check((await (await owner.Get(deletedPath)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("entries").GetArrayLength()==0,
            "restored card leaves deleted view");
        var restoredHistory=await (await stranger.Get(historyPath)).Content.ReadFromJsonAsync<JsonElement>();
        Check(restoredHistory.GetProperty("entries").EnumerateArray().Take(2).Select(h=>h.GetProperty("eventType").GetString())
            .SequenceEqual(["card.restored","card.deleted"]),"restored card exposes both attributed lifecycle events");
        const string confidential="/api/v2/admin/confidential-clients",credentials="/api/v2/admin/credentials?clientId=transport-client";
        Check((await stranger.Get(confidential)).StatusCode==HttpStatusCode.NotFound &&
            (await stranger.Get(credentials)).StatusCode==HttpStatusCode.NotFound,"Reader cannot enumerate confidential clients or credentials");
        var clientList=await owner.Get(confidential);
        var clientRow=(await clientList.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("entries").EnumerateArray().Single();
        Check(clientList.Headers.CacheControl?.NoStore==true && clientRow.GetProperty("id").GetString()=="transport-client" &&
            clientRow.GetProperty("principalId").GetString()==principal && clientRow.GetProperty("agentEnabled").GetBoolean() &&
            clientRow.EnumerateObject().Count()==6,"confidential directory excludes public clients and credentials");
        const string rotatePath="/api/v2/admin/credentials/rotate";
        var issueContext=await (await owner.Post("/api/v2/operation-contexts",new{})).Content.ReadFromJsonAsync<JsonElement>();
        var rotateRequest=new RotateCredentialMutation(issueContext.GetProperty("operationContext").GetString()!,
            Guid.NewGuid().ToString("N"),"transport-client",clientRow.GetProperty("administration").Deserialize<Revision>(JsonSerializerOptions.Web));
        Check((await owner.Post(rotatePath,rotateRequest,csrf:false)).StatusCode==HttpStatusCode.BadRequest,
            "rotation requires CSRF protection");
        using var rotation=await owner.Post(rotatePath,rotateRequest);
        var issuedBody=await rotation.Content.ReadFromJsonAsync<JsonElement>();
        var issuance=issuedBody.GetProperty("data").GetProperty("security").GetProperty("issuedCredential");
        Check(rotation.IsSuccessStatusCode && rotation.Headers.CacheControl?.NoStore==true &&
            issuance.GetProperty("credential").GetProperty("clientId").GetString()=="transport-client" &&
            issuance.GetProperty("secret").GetString() is {Length:43},"rotation returns a non-cacheable issuance for the selected client");
        using var retryRotation=await owner.Post(rotatePath,rotateRequest);
        var recoveredRotation=await retryRotation.Content.ReadFromJsonAsync<JsonElement>();
        Check(retryRotation.Headers.CacheControl?.NoStore==true && recoveredRotation.GetProperty("replayed").GetBoolean() &&
            recoveredRotation.GetProperty("data").GetProperty("security").GetProperty("issuedCredential").GetRawText()==issuance.GetRawText() &&
            (await owner.Post(rotatePath,rotateRequest with {OperationNonce=Guid.NewGuid().ToString("N")})).StatusCode==HttpStatusCode.PreconditionFailed,
            "lost-response rotation retry returns the same credential and stale new issuance fails");
        var firstCredentials=await owner.Get(credentials+"&limit=1");
        var firstPage=await firstCredentials.Content.ReadFromJsonAsync<JsonElement>();
        var continuation=credentials+"&cursor="+Uri.EscapeDataString(firstPage.GetProperty("nextCursor").GetString()!);
        var secondPage=await (await owner.Get(continuation)).Content.ReadFromJsonAsync<JsonElement>();
        var details=firstPage.GetProperty("entries").EnumerateArray().Concat(secondPage.GetProperty("entries").EnumerateArray()).ToArray();
        Check(firstCredentials.Headers.CacheControl?.NoStore==true && details.Length==2 &&
            details.All(item=>item.EnumerateObject().Select(prop=>prop.Name).ToHashSet().SetEquals(["id","clientId","revoked","administration"]) &&
            item.GetProperty("clientId").GetString()=="transport-client" && !item.GetProperty("revoked").GetBoolean()) &&
            details.Select(item=>item.GetProperty("id").GetString()).Distinct().Count()==2,"paged credential metadata excludes hashes and secrets");
        var revoke=await owner.Mutate("/api/v2/admin/credentials/revoke",(e,n)=>new RevokeCredentialMutation(e,n,registered.IssuedCredential!.Credential.Id,registered.IssuedCredential.Credential.Administration));
        Check(revoke.Outcome==Outcome.Success,"human Admin revokes workload lineage through the shared HTTP service");
        var afterRevoke=(await (await owner.Get(credentials)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("entries");
        Check((await owner.Get(continuation)).StatusCode==HttpStatusCode.Conflict &&
            afterRevoke.EnumerateArray().Single(item=>item.GetProperty("revoked").GetBoolean()).GetProperty("id").GetString()==registered.IssuedCredential!.Credential.Id,
            "revocation invalidates credential cursor and leaves replacement active");
        var publicClient=bundleData.Security!.Client!;
        const string statusPath="/api/v2/admin/oauth-clients/status";
        var off=await owner.Mutate(statusPath,(e,n)=>new SetClientStatusMutation(e,n,publicClient.Id,false,publicClient.Administration));
        var paused=Data(off).Security!.Client!;
        Check(!paused.Enabled,"private client can be disabled");
        Check((await stranger.Mutate(statusPath,(e,n)=>new SetClientStatusMutation(e,n,paused.Id,true,paused.Administration))).Outcome==Outcome.PermissionDenied &&
            (await owner.Mutate(statusPath,(e,n)=>new SetClientStatusMutation(e,n,paused.Id,true,publicClient.Administration))).Outcome==Outcome.StalePrecondition,
            "Reader and stale client reactivation denied");
        var on=await owner.Mutate(statusPath,(e,n)=>new SetClientStatusMutation(e,n,paused.Id,true,paused.Administration));
        using var oldConnection=new HttpRequestMessage(HttpMethod.Post,"/mcp/v3"){Content=JsonContent.Create(new {jsonrpc="2.0",id=100,method="tools/list"})};
        oldConnection.Headers.Authorization=new("Bearer",delegatedAccess.GetProperty("access_token").GetString());
        Check(Data(on).Security!.Client!.Enabled && (await host.Client.SendAsync(oldConnection)).StatusCode==HttpStatusCode.Unauthorized,
            "client reactivation does not restore revoked bearer access");
        var bundleAgent=Data(await owner.Mutate("/api/v2/admin/agents",(e,n)=>new RegisterAgentMutation(e,n,"second workload"))).Security!.Agent!;
        const string agents="/api/v2/admin/agents";
        var agentPage=await (await owner.Get(agents+"?limit=1")).Content.ReadFromJsonAsync<JsonElement>();
        var agentCursor=Uri.EscapeDataString(agentPage.GetProperty("nextCursor").GetString()!);
        var directory=await (await owner.Get(agents)).Content.ReadFromJsonAsync<JsonElement>();
        var identities=directory.GetProperty("entries").EnumerateArray().ToArray();
        Check(identities.Length>=2 && identities.All(i=>i.GetProperty("id").GetString()!.StartsWith("agent:",StringComparison.Ordinal)
            && i.EnumerateObject().Count()==4) && identities.Any(i=>i.GetProperty("id").GetString()==principal),
            "agent directory lists workload identities without credentials or humans");
        Check((await stranger.Get(agents)).StatusCode==HttpStatusCode.NotFound &&
            (await stranger.Mutate(agents+"/status",(e,n)=>new SetAgentStatusMutation(e,n,bundleAgent.Id,false,bundleAgent.Administration))).Outcome==Outcome.PermissionDenied,
            "Reader cannot enumerate or disable agents");
        Check((await owner.Get(agents+"?limit=51")).StatusCode==HttpStatusCode.BadRequest &&
            (await owner.Get(agents+"?limit=1&cursor="+agentCursor)).IsSuccessStatusCode,"agent directory bounds and continuation");
        var disabled=await owner.Mutate("/api/v2/admin/agents/status",(e,n)=>new SetAgentStatusMutation(e,n,bundleAgent.Id,false,bundleAgent.Administration));
        Check(disabled.Outcome==Outcome.Success && !Data(disabled).Security!.Agent!.Enabled,"human Admin disables only a registered agent through revision-checked API");
        Check((await owner.Get(agents+"?cursor="+agentCursor)).StatusCode==HttpStatusCode.Conflict &&
            (await owner.Mutate(agents+"/status",(e,n)=>new SetAgentStatusMutation(e,n,bundleAgent.Id,true,bundleAgent.Administration))).Outcome==Outcome.StalePrecondition,
            "agent status invalidates cursor and stale changes");
        var inactive=Data(disabled).Security!.Agent!;
        var restoredAgent=await owner.Mutate(agents+"/status",(e,n)=>new SetAgentStatusMutation(e,n,inactive.Id,true,inactive.Administration));
        Check(Data(restoredAgent).Security!.Agent!.Enabled,"agent reactivation uses current identity revision");
        var ownerId=GoogleIdentity.PrincipalId(GoogleIdentity.Issuer,"owner");
        Check((await owner.Mutate("/api/v2/admin/agents/status",(e,n)=>new SetAgentStatusMutation(e,n,ownerId,false,bundleAgent.Administration))).Outcome==Outcome.NotFound,"agent status API cannot disable the configured human owner");
        using var denied=new HttpRequestMessage(HttpMethod.Post,"/mcp/v3"){Content=JsonContent.Create(new {jsonrpc="2.0",id=99,method="tools/list"})};denied.Headers.Authorization=new("Bearer",access);
        Check((await host.Client.SendAsync(denied)).StatusCode==HttpStatusCode.Unauthorized,"next MCP request rejects a revoked credential's existing token");
    }
    sealed record BearerActor(string PrincipalId,TokenBinding Authorization,bool IsDirectHuman=false):IAuthenticatedActor {
        public string? HumanSessionId=>null;
        public WorkerBinding? Worker=>null;
    }
}
