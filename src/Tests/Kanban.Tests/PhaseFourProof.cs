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
        var publicClient=Data(await Admin((e,n)=>new RegisterClientMutation(e,n,"proof-public","public",principal,false,[new("https://client.example/callback")]))).Security!;
        Check(publicClient.Client is {Confidential:false,Redirects:[{Uri:"https://client.example/callback",DynamicLoopbackPort:false}]} && publicClient.IssuedCredential is null &&
            f.Number("SELECT COUNT(*) FROM BoardGrants")==0,"standalone public client has an exact callback and creates no board grant");
        Check(await security.ClientCredentialsAsync("proof-client","wrong","https://localhost:7443/mcp/v2","kanban.read") is null,"wrong client secret denies token issuance");
        Check(await security.ClientCredentialsAsync("proof-client",original.Secret,"https://evil.test/mcp","kanban.read") is null,"wrong resource denies token issuance");
        var token=(await security.ClientCredentialsAsync("proof-client",original.Secret,"https://localhost:7443/mcp/v2","kanban.read kanban.write"))!;
        var actor=new BearerActor(principal,new(OAuthRules.Hash(token.AccessToken)));
        Check(token.ExpiresIn==3600 && await f.Store.Transactions.TransactAsync(tx=>tx.IsActorActive(actor)),"opaque token defaults to 60 minutes and resolves current lineage");
        var card=await f.Card(board.Id,column.Id);
        Check(await f.App.ReadCardAsync(actor,card.Id) is null,"valid bearer has no implicit private-board access");
        await f.Command((e,n)=>new GrantBoardMutation(e,n,principal,board.Id,BoardRole.Contributor,null));
        Check((await f.App.ReadCardAsync(actor,card.Id))?.Id==card.Id,"explicit current board grant permits bearer read");
        var readonlyToken=(await security.ClientCredentialsAsync("proof-client",original.Secret,"https://localhost:7443/mcp/v2","kanban.read"))!;
        var reader=new BearerActor(principal,new(OAuthRules.Hash(readonlyToken.AccessToken)));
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
        var replacementToken=(await security.ClientCredentialsAsync("proof-client",replacement.Secret,"https://localhost:7443/mcp/v2","kanban.read kanban.write"))!;
        var replacementActor=new BearerActor(principal,new(OAuthRules.Hash(replacementToken.AccessToken)));
        Check(await f.Store.Transactions.TransactAsync(tx=>tx.IsActorActive(actor)&&tx.IsActorActive(replacementActor)),"old and replacement credentials coexist during controlled overlap");
        var revoke=await Admin((e,n)=>new RevokeCredentialMutation(e,n,original.Credential.Id,original.Credential.Administration));
        Check(revoke.Outcome==Outcome.Success && !await f.Store.Transactions.TransactAsync(tx=>tx.IsActorActive(actor)) && await f.Store.Transactions.TransactAsync(tx=>tx.IsActorActive(replacementActor)),"revoking old secret invalidates only its issued-token lineage");
        Check(await security.ClientCredentialsAsync("proof-client",original.Secret,"https://localhost:7443/mcp/v2","kanban.read") is null,"revoked credential cannot issue another token");
        var blocked=false;try{await workers.IssueContextAsync(reader,session.SessionHandle!,TimeSpan.FromHours(24));}catch(UnauthorizedAccessException){blocked=true;}
        Check(blocked,"revoked token cannot issue context through an existing session handle");
        Check((await security.AdministerAsync(replacementActor,new RegisterAgentMutation(workerContext,PhaseOneProof.Fixture.Nonce(),"bad"))).Outcome==Outcome.PermissionDenied,"agent token cannot invoke human administration");
        var fakeHuman=new BearerActor(f.Owner.PrincipalId,new(OAuthRules.Hash(replacementToken.AccessToken)),true);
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
        var token=(await app.ClientCredentialsAsync("expiry",secret,"https://localhost:7443/mcp/v2","kanban.read"))!;
        var actor=new BearerActor(principal,new(OAuthRules.Hash(token.AccessToken)));
        f.Clock.Utc=f.Clock.Utc.AddHours(1);
        Check(!await f.Store.Transactions.TransactAsync(tx=>tx.IsActorActive(actor)),"token expires at the exact authoritative boundary");
        var second=(await app.ClientCredentialsAsync("expiry",secret,"https://localhost:7443/mcp/v2","kanban.read"))!;
        var fresh=new BearerActor(principal,new(OAuthRules.Hash(second.AccessToken)));
        f.Sql("UPDATE Identities SET Enabled=0 WHERE Kind='Agent'");
        Check(!await f.Store.Transactions.TransactAsync(tx=>tx.IsActorActive(fresh)) && await app.ClientCredentialsAsync("expiry",secret,"https://localhost:7443/mcp/v2","kanban.read") is null,"disabled agent loses all credentials and issued access");
        f.Sql("UPDATE Identities SET Enabled=1 WHERE Kind='Agent'");
        f.Sql("UPDATE Installation SET Generation='"+Guid.NewGuid()+"'");
        Check(!await f.Store.Transactions.TransactAsync(tx=>tx.IsActorActive(fresh)),"restore generation invalidates all pre-generation access tokens");
    }
    static async Task DelegationAndCode() {
        using var f=new PhaseOneProof.Fixture();var security=new OAuthApplication(f.Store.Transactions,f.Pipeline);var delegation=new OAuthDelegation(f.Store.Transactions);
        async Task<CommandResult> Admin(Func<string,string,BoardMutation> make)=>await security.AdministerAsync(f.Owner,make(await f.Context(),PhaseOneProof.Fixture.Nonce()));
        var principal=Data(await Admin((e,n)=>new RegisterAgentMutation(e,n,"delegated agent"))).Security!.PrincipalId!;
        var callback="http://127.0.0.1:51234/callback/proof";
        await Admin((e,n)=>new RegisterClientMutation(e,n,"public-client","public client",principal,false,[new("http://127.0.0.1/callback/proof",true)]));
        var (first,ready)=await f.Board();var (second,_)=await f.Board();var (privateBoard,_)=await f.Board();
        await f.Command((e,n)=>new GrantBoardMutation(e,n,principal,first.Id,BoardRole.Contributor,null));
        await f.Command((e,n)=>new GrantBoardMutation(e,n,principal,second.Id,BoardRole.Contributor,null));
        var verifier=OAuthRules.Encode(RandomNumberGenerator.GetBytes(32));var challenge=OAuthRules.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var request=new AuthorizationRequest("public-client",callback,"https://localhost:7443/mcp/v2","kanban.read kanban.write","code",challenge,"S256","client-state");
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
        var actor=new BearerActor(principal,new(OAuthRules.Hash(exchanged.Issued!.AccessToken)));
        Check(exchanged.Error is null && await f.Store.Transactions.TransactAsync(tx=>tx.IsActorActive(actor)),"single-use code exchanges for an agent token without human impersonation");
        Check(await f.Store.Transactions.TransactAsync(tx=>tx.CanAccess(actor,new(first.Id,ready.Id),BoardRole.Reader) && !tx.CanAccess(actor,new(first.Id,ready.Id),BoardRole.Contributor) && !tx.CanAccess(actor,new(second.Id),BoardRole.Reader)),"delegated token is capped to the selected board and Reader role");
        Check(!await f.Store.Transactions.TransactAsync(tx=>tx.CanAccess(actor,new(first.Id,beforeApproval),BoardRole.Reader)),"GET-to-POST column expansion never enters the reviewed consent ceiling");
        var added=Guid.NewGuid().ToString("N");f.Sql("INSERT INTO Columns(Id,BoardId,Name,Kind) VALUES('"+added+"','"+first.Id+"','new','Intermediate')");
        Check(!await f.Store.Transactions.TransactAsync(tx=>tx.CanAccess(actor,new(first.Id,added),BoardRole.Reader)),"new columns never expand an existing consent snapshot");
        var grant=await f.Store.Transactions.TransactAsync(tx=>tx.ReadGrant(principal,first.Id)!);
        await f.Command((e,n)=>new GrantBoardMutation(e,n,principal,first.Id,BoardRole.Reader,[],grant.Administration));
        Check(!await f.Store.Transactions.TransactAsync(tx=>tx.CanAccess(actor,new(first.Id,ready.Id),BoardRole.Reader)),"current column narrowing immediately constrains an issued delegated token");
        Check((await delegation.ExchangeAsync("public-client",null,approved.Code!,callback,request.Resource,verifier)).Error=="invalid_grant" && !await f.Store.Transactions.TransactAsync(tx=>tx.IsActorActive(actor)),"code replay rejects and revokes the code's previously issued tokens");
        grant=await f.Store.Transactions.TransactAsync(tx=>tx.ReadGrant(principal,first.Id)!);
        await f.Command((e,n)=>new GrantBoardMutation(e,n,principal,first.Id,BoardRole.Contributor,null,grant.Administration));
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
        var active=new BearerActor(principal,new(OAuthRules.Hash(issued.AccessToken)));
        var delegated=await f.Store.Transactions.TransactAsync(tx=>tx.ReadDelegation(tx.ReadAccessToken(OAuthRules.Hash(issued.AccessToken))!.GrantId!)!);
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
        var principal=Data(await Admin((e,n)=>new RegisterAgentMutation(e,n,"refresh probe"))).Security!.PrincipalId!;
        await Admin((e,n)=>new RegisterClientMutation(e,n,"refresh-probe","refresh probe",principal,false,[new("http://127.0.0.1:7444/callback")]));
        var (board,_)=await f.Board();await f.Command((e,n)=>new GrantBoardMutation(e,n,principal,board.Id,BoardRole.Contributor,null));
        var verifier=OAuthRules.Encode(RandomNumberGenerator.GetBytes(32));var pkce=OAuthRules.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var request=new AuthorizationRequest("refresh-probe","http://127.0.0.1:7444/callback","https://localhost:7443/mcp/v2","kanban.read kanban.write","code",pkce,"S256","refresh-state");
        var closedDelegation=new OAuthDelegation(f.Store.Transactions,new ClosedRefreshGate());
        var prior=await closedDelegation.BeginAsync(request);var priorView=await closedDelegation.InspectAsync(f.Owner,prior.Continuation!);
        Check(priorView.Pending is {RefreshAllowed:false},"short-lived consent records that renewable access was not shown");
        var priorApproval=await delegation.ApproveAsync(f.Owner,prior.Continuation!,[new(board.Id,BoardRole.Contributor)],true,priorView.Review!);
        var priorExchange=await delegation.ExchangeAsync("refresh-probe",null,priorApproval.Code!,request.RedirectUri,request.Resource,verifier);
        Check(priorExchange.Issued is {RefreshToken:null},"enabling refresh after review cannot upgrade an earlier short-lived consent");
        async Task<IssuedAccessToken> Connection(IAuthenticatedActor? person=null) {
            person??=f.Owner;
            var start=await delegation.BeginAsync(request);var view=await delegation.InspectAsync(person,start.Continuation!);
            var approved=await delegation.ApproveAsync(person,start.Continuation!,[new(board.Id,BoardRole.Contributor)],true,view.Review!);
            return (await delegation.ExchangeAsync("refresh-probe",null,approved.Code!,request.RedirectUri,request.Resource,verifier)).Issued!;
        }
        Task<CodeExchange> Rotate(string token,string? scope=null)=>refresh.RotateAsync("refresh-probe",null,token,request.Resource,scope);
        Task<RefreshFamily> Family(string token)=>f.Store.Transactions.TransactAsync(tx=>tx.ReadRefreshFamily(tx.ReadRefresh(OAuthRules.Hash(token))!.FamilyId)!);
        f.Identity("person");
        await f.Command((e,n)=>new GrantBoardMutation(e,n,"person",board.Id,BoardRole.Contributor,null));
        var humanToken=await Connection(new PhaseOneProof.Actor("person",true,"separate-session"));
        var ownerToken=await Connection();
        foreach(var enabled in new[]{false,true}) {
            var human=await f.Store.Transactions.TransactAsync(tx=>tx.ReadHuman("person")!);
            Check((await f.Command((e,n)=>new SetHumanStatusMutation(e,n,"person",enabled,human.Administration))).Outcome==Outcome.Success,
                "human status update succeeds");
        }
        var revokedFamily=await Family(humanToken.RefreshToken!);
        Check(revokedFamily.Revoked && (await Rotate(humanToken.RefreshToken!)).Error=="invalid_grant" &&
            await f.Store.Transactions.TransactAsync(tx=>tx.ReadAccessToken(OAuthRules.Hash(humanToken.AccessToken))!.Revoked &&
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
        Check((await Rotate(a.RefreshToken!)).Error=="invalid_grant" && (await Family(a2.RefreshToken!)).Revoked && !await f.Store.Transactions.TransactAsync(tx=>tx.IsActorActive(new BearerActor(principal,new(OAuthRules.Hash(a2.AccessToken))))),"lost-response retry revokes only the reused candidate family and its access");
        var b2=await Rotate(b.RefreshToken!);
        Check(b2.Error is null && !(await Family(b2.Issued!.RefreshToken!)).Revoked,"another connection continues after unrelated family reuse");
        var race=await Task.WhenAll(Rotate(b2.Issued!.RefreshToken!),Rotate(b2.Issued.RefreshToken!));
        Check(race.Count(r=>r.Error is null)==1 && race.Count(r=>r.Error=="invalid_grant")==1 && (await Family(b2.Issued.RefreshToken!)).Revoked,"simultaneous refresh has one consumption and fail-closed family replay recovery");
        var c=await Connection();var narrow=(await Rotate(c.RefreshToken!,"kanban.read")).Issued!;
        Check(narrow.Scope=="kanban.read" && await f.Store.Transactions.TransactAsync(tx=>tx.IsActorActive(new BearerActor(principal,new(OAuthRules.Hash(narrow.AccessToken))))),"narrowed refresh token remains usable within original consent");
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
    static async Task HttpAndMcp(bool refreshEnabled) {
        await using var host=await PhaseThreeProof.Harness.Start("owner",checkTls:false,enableRefresh:refreshEnabled);
        var owner=new PhaseThreeProof.Browser(host);await owner.Login("owner");
        var metadata=await (await host.Client.GetAsync("/.well-known/oauth-authorization-server")).Content.ReadFromJsonAsync<JsonElement>();
        Check(metadata.GetProperty("grant_types_supported").EnumerateArray().Select(v=>v.GetString()).SequenceEqual(refreshEnabled?new[]{"authorization_code","client_credentials","refresh_token"}:new[]{"authorization_code","client_credentials"}),"metadata reflects the production or explicitly closed refresh profile");
        var challenge=await host.Client.PostAsJsonAsync("/mcp/v2",new {jsonrpc="2.0",id=1,method="tools/list"});
        Check(challenge.StatusCode==HttpStatusCode.Unauthorized && challenge.Headers.WwwAuthenticate.ToString().Contains("oauth-protected-resource/mcp",StringComparison.Ordinal),"MCP gives a resource Bearer challenge without HTML redirect");
        Check((await owner.Post("/mcp/v2",new {jsonrpc="2.0",id=2,method="tools/list"})).StatusCode==HttpStatusCode.Unauthorized,"human Google cookie cannot authenticate the bot-only MCP endpoint");
        var principal=Data(await owner.Mutate("/api/v1/admin/agents",(e,n)=>new RegisterAgentMutation(e,n,"transport agent"))).Security!.PrincipalId!;
        var clientContext=await (await owner.Post("/api/v1/operation-contexts",new{})).Content.ReadFromJsonAsync<JsonElement>();
        var registerRequest=new RegisterClientMutation(clientContext.GetProperty("operationContext").GetString()!,
            Guid.NewGuid().ToString("N"),"transport-client","transport client",principal,true,[]);
        Check((await owner.Post("/api/v1/admin/oauth-clients",registerRequest,csrf:false)).StatusCode==HttpStatusCode.BadRequest,
            "client registration requires CSRF protection");
        using var registerResponse=await owner.Post("/api/v1/admin/oauth-clients",registerRequest);
        var registeredBody=await registerResponse.Content.ReadFromJsonAsync<JsonElement>();
        var issuedRegistration=registeredBody.GetProperty("data").GetProperty("security").GetProperty("issuedCredential");
        using var registerReplay=await owner.Post("/api/v1/admin/oauth-clients",registerRequest);
        var registerReplayBody=await registerReplay.Content.ReadFromJsonAsync<JsonElement>();
        Check(registerResponse.IsSuccessStatusCode && registerResponse.Headers.CacheControl?.NoStore==true &&
            registerReplay.Headers.CacheControl?.NoStore==true && registerReplayBody.GetProperty("replayed").GetBoolean() &&
            registerReplayBody.GetProperty("data").GetProperty("security").GetProperty("issuedCredential").GetRawText()==issuedRegistration.GetRawText(),
            "confidential client registration returns a non-cacheable credential and replays its exact issuance");
        var registered=registeredBody.GetProperty("data").GetProperty("security").Deserialize<SecurityData>(JsonSerializerOptions.Web)!;
        var board=Data(await owner.Mutate("/api/v1/setup",(e,n)=>new SetupBoardMutation(e,n,"transport board")));
        var bundle=await owner.Mutate("/api/v1/admin/oauth-clients/provision",(e,n)=>new ProvisionClientMutation(e,n,"codex-bundle","public proof",board.Board!.Id,BoardRole.Reader,false,[new("http://127.0.0.1:7444/callback")]));
        var bundleData=Data(bundle);
        var setup=await (await owner.Get("/api/v1/boards/"+board.Board!.Id+"/states?includeClients=true")).Content.ReadFromJsonAsync<JsonElement>();
        Check(setup.GetProperty("canManageDeletedCards").GetBoolean(),"Admin receives deleted-card controls");
        var connection=setup.GetProperty("codexClients").EnumerateArray().Single();
        Check(connection.GetProperty("id").GetString()=="codex-bundle" && connection.GetProperty("role").GetInt32()==1 &&
            !connection.TryGetProperty("secret",out _),"setup lists the public Codex registration with Reader access");
        Check(bundle.Outcome==Outcome.Success && bundleData.Security!.Client is {Confidential:false} && bundleData.Grant!.Role==BoardRole.Reader,"human Admin atomically provisions a public client, separate identity and bounded board grant");
        var verifier=OAuthRules.Encode(RandomNumberGenerator.GetBytes(32));
        var pkce=OAuthRules.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var authorize=QueryHelpers.AddQueryString("/oauth/authorize",new Dictionary<string,string?>{{"client_id","codex-bundle"},{"redirect_uri","http://127.0.0.1:7444/callback"},{"response_type","code"},
            {"resource","https://localhost:7443/mcp/v2"},{"scope","kanban.read"},{"code_challenge",pkce},{"code_challenge_method","S256"},{"state","http-state"}});
        var pending=await owner.Get(authorize);
        Check(pending.StatusCode==HttpStatusCode.Redirect && pending.Headers.Location!.OriginalString.StartsWith("/oauth/consent?id=",StringComparison.Ordinal),"HTTP authorization keeps downstream state in a separate pending transaction");
        var consent=await owner.Get(pending.Headers.Location!.OriginalString);
        var consentHtml=await consent.Content.ReadAsStringAsync();
        Check(consent.StatusCode==HttpStatusCode.OK && consentHtml.Contains("Allow selected boards",StringComparison.Ordinal),"human sees explicit board consent before code issuance");
        Check(consent.Headers.GetValues("Content-Security-Policy").Single().Contains("form-action 'self' http://127.0.0.1:7444",StringComparison.Ordinal),"consent CSP narrowly permits the validated callback origin for form redirects");
        var review=Regex.Match(consentHtml,"name='review' value='([^']+)'").Groups[1].Value;
        var id=QueryHelpers.ParseQuery(new Uri(new Uri("https://localhost:7443"),pending.Headers.Location).Query)["id"].ToString();
        var selection=new Dictionary<string,string>{{"id",id},{"review",review},{"decision","approve"},{"board",board.Board!.Id},{"role_"+board.Board.Id,"Reader"}};
        Check((await owner.PostForm("/oauth/consent",selection,csrf:false)).StatusCode==HttpStatusCode.BadRequest,"consent POST requires the protected human CSRF token");
        var approval=await owner.PostForm("/oauth/consent",selection);
        var callbackQuery=QueryHelpers.ParseQuery(approval.Headers.Location!.Query);
        Check(approval.StatusCode==HttpStatusCode.Redirect && callbackQuery["state"]=="http-state" && callbackQuery["iss"]=="https://localhost:7443","authorization response preserves client state and identifies the issuer");
        var exchange=await host.Client.PostAsync("/oauth/token",new FormUrlEncodedContent(new Dictionary<string,string>{{"grant_type","authorization_code"},{"client_id","codex-bundle"},{"code",callbackQuery["code"].ToString()},
            {"redirect_uri","http://127.0.0.1:7444/callback"},{"resource","https://localhost:7443/mcp/v2"},{"code_verifier",verifier}}));
        var delegatedAccess=await exchange.Content.ReadFromJsonAsync<JsonElement>();
        Check(exchange.StatusCode==HttpStatusCode.OK && delegatedAccess.GetProperty("token_type").GetString()=="Bearer" && delegatedAccess.TryGetProperty("refresh_token",out _)==refreshEnabled,"public code exchange respects renewable consent and the active issuance profile");
        if(refreshEnabled) {
            Check(consentHtml.Contains("inactive for 30 days",StringComparison.Ordinal),"production consent discloses the renewable idle window");
            var originalRefresh=delegatedAccess.GetProperty("refresh_token").GetString()!;
            async Task<HttpResponseMessage> Rotate(string value)=>await host.Client.PostAsync("/oauth/token",new FormUrlEncodedContent(new Dictionary<string,string>{{"grant_type","refresh_token"},{"client_id","codex-bundle"},{"refresh_token",value},{"resource",OAuthRules.Resource}}));
            var rotated=await Rotate(originalRefresh);var replacement=await rotated.Content.ReadFromJsonAsync<JsonElement>();
            Check(rotated.StatusCode==HttpStatusCode.OK && replacement.GetProperty("refresh_token").GetString()!=originalRefresh && replacement.GetProperty("expires_in").GetInt32()==3600,"production HTTP refresh rotates and preserves the default one-hour access lifetime");
            Check((await Rotate(originalRefresh)).StatusCode==HttpStatusCode.BadRequest,"production HTTP spent refresh is rejected");
            Check((await Rotate(replacement.GetProperty("refresh_token").GetString()!)).StatusCode==HttpStatusCode.BadRequest,"production HTTP replay revokes the affected replacement family");
        }
        var stranger=new PhaseThreeProof.Browser(host);await stranger.Login("non-admin");
        Check((await stranger.Mutate("/api/v1/admin/agents",(e,n)=>new RegisterAgentMutation(e,n,"forbidden"))).Outcome==Outcome.PermissionDenied,"non-Admin Google human cannot provision an agent");
        Check((await stranger.Mutate("/api/v1/admin/oauth-clients",(e,n)=>new RegisterClientMutation(e,n,"forbidden-client","forbidden",principal,true,[]))).Outcome==Outcome.PermissionDenied,
            "non-Admin Google human cannot register a client");
        Check((await stranger.Get("/setup/agent")).StatusCode==HttpStatusCode.Forbidden,"operator enrollment form requires current human Admin authority");
        await owner.Mutate("/api/v1/grants",(e,n)=>new GrantBoardMutation(e,n,principal,board.Board!.Id,BoardRole.Contributor,null));
        async Task<HttpResponseMessage> Token(string grant) {
            var request=new HttpRequestMessage(HttpMethod.Post,"/oauth/token") {Content=new FormUrlEncodedContent(new Dictionary<string,string>{{"grant_type",grant},{"resource","https://localhost:7443/mcp/v2"},{"scope","kanban.read kanban.write"}})};
            request.Headers.Authorization=new("Basic",Convert.ToBase64String(Encoding.UTF8.GetBytes("transport-client:"+registered.IssuedCredential!.Secret)));
            return await host.Client.SendAsync(request);
        }
        var response=await Token("client_credentials");
        var body=await response.Content.ReadFromJsonAsync<JsonElement>();var access=body.GetProperty("access_token").GetString()!;
        Check(response.StatusCode==HttpStatusCode.OK && response.Headers.CacheControl?.NoStore==true && body.GetProperty("expires_in").GetInt32()==3600,"form/basic token endpoint issues no-store opaque bearer response");
        var refresh=await Token("refresh_token");
        Check(refresh.StatusCode==HttpStatusCode.BadRequest && (await refresh.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString()==(refreshEnabled?"invalid_grant":"unsupported_grant_type"),"refresh endpoint respects profile and rejects missing refresh credentials");
        using var adminRequest=new HttpRequestMessage(HttpMethod.Get,"/api/v1/admin/oauth-clients/transport-client");adminRequest.Headers.Authorization=new("Bearer",access);
        Check((await host.Client.SendAsync(adminRequest)).StatusCode==HttpStatusCode.Unauthorized,"valid agent token cannot enter human Admin API");
        using var originRequest=new HttpRequestMessage(HttpMethod.Post,"/mcp/v2"){Content=JsonContent.Create(new {jsonrpc="2.0",id=3,method="tools/list"})};originRequest.Headers.Authorization=new("Bearer",access);originRequest.Headers.Add("Origin","https://evil.test");
        Check((await host.Client.SendAsync(originRequest)).StatusCode==HttpStatusCode.BadRequest,"MCP rejects untrusted browser Origin");
        await using var transport=new HttpClientTransport(new HttpClientTransportOptions {Endpoint=new Uri("https://localhost:7443/mcp/v2"),TransportMode=HttpTransportMode.StreamableHttp,
            AdditionalHeaders=new Dictionary<string,string>{{"Authorization","Bearer "+access}}},host.Client,loggerFactory:null,ownsHttpClient:false);
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var client=await McpClient.CreateAsync(transport,cancellationToken:deadline.Token);
        var tools=await client.ListToolsAsync(cancellationToken:deadline.Token);
        var contract=await client.CallToolAsync("contract_info",new Dictionary<string,object?>(),cancellationToken:deadline.Token);
        Check(client.ServerInfo?.Version=="2.0.0" && contract.Meta?["com.personaltaskboard/application-contract"]?.GetValue<string>()=="2", "SDK server version and namespaced result metadata identify application contract 2");
        Check(contract.StructuredContent!.Value.GetProperty("operationNonceFormat").GetString()!.StartsWith("32 ASCII hexadecimal",StringComparison.Ordinal),"contract discovery explains the required operation nonce format");
        Check(contract.StructuredContent!.Value.GetProperty("schemaSha256").GetString() is {Length:64},"contract discovery returns the embedded schema digest");
        if(Environment.GetEnvironmentVariable("PTB_TOOL_SCHEMA_EXPORT") is {} exportPath) {
            var publicContract=new {applicationContract="2",status="implemented-pre-release",endpoint="/mcp/v2",sdkVersion="2.4.1",protocolVersion=client.NegotiatedProtocolVersion,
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
        var httpSearch=await owner.Get("/api/v1/boards/"+board.Board.Id+"/search?q=MCP%20transport");
        Check(httpSearch.StatusCode==HttpStatusCode.OK && (await httpSearch.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("cards").GetArrayLength()==1,"human HTTP search uses the same query service");
        Check((await stranger.Get("/api/v1/boards/"+board.Board.Id+"/search?q=transport")).StatusCode==HttpStatusCode.NotFound,"HTTP search conceals private boards");
        Check(card.GetProperty("contentState").ValueKind==JsonValueKind.String && RevisionCodec.Decode(card.GetProperty("contentState").GetString()!) is not null,"MCP exposes usable opaque revision tokens");
        var claimed=await Call("claim_next",new(){{"operationContext",workerContext},{"operationNonce",Guid.NewGuid().ToString("N")},{"sessionHandle",handle},{"columnId",ready.Id}});
        var activity=await (await owner.Get("/api/v1/cards/"+card.GetProperty("id").GetString()+"/activity")).Content.ReadFromJsonAsync<JsonElement>();
        Check(activity.GetProperty("workerName").GetString()=="Quality-1" && activity.GetProperty("principalId").GetString()==principal,"human activity query shows the actual live worker and principal rather than routing tags");
        Check((await stranger.Get("/api/v1/cards/"+card.GetProperty("id").GetString()+"/activity")).StatusCode==HttpStatusCode.NotFound,"card activity query conceals private claim ownership");
        Check(claimed.GetProperty("outcome").GetString()=="success","real HTTP MCP claims its permitted work");
        var claim=claimed.GetProperty("data").GetProperty("worker").GetProperty("claim").GetProperty("claim");
        var renewed=await Call("claim_renew",new(){{"operationContext",workerContext},{"operationNonce",Guid.NewGuid().ToString("N")},{"sessionHandle",handle},{"claimId",claim.GetProperty("id").GetString()},{"expectedLeaseRevision",claim.GetProperty("lease").GetString()}});
        Check(renewed.GetProperty("outcome").GetString()=="success","real HTTP MCP renews the original lease");
        var done=board.Columns!.Single(c=>c.Kind=="Done");
        var finished=await Call("claim_finish",new(){{"operationContext",workerContext},{"operationNonce",Guid.NewGuid().ToString("N")},{"sessionHandle",handle},{"claimId",claim.GetProperty("id").GetString()},{"cardId",card.GetProperty("id").GetString()},{"destinationColumnId",done.Id},{"expectedContentRevision",card.GetProperty("contentState").GetString()},{"summary","transport complete"},{"links",new[]{"https://example.org/report"}}});
        Check(finished.GetProperty("outcome").GetString()=="success","real HTTP MCP finishes atomically without lease/meta/order predicates");
        var historyId=card.GetProperty("id").GetString()!;
        var historyPath="/api/v1/cards/"+historyId+"/history";
        var history=await Call("card_history",new(){{"cardId",historyId}});
        var browserHistory=await (await owner.Get(historyPath)).Content.ReadFromJsonAsync<JsonElement>();
        Check(history.GetProperty("entries").GetArrayLength()==browserHistory.GetProperty("entries").GetArrayLength() &&
            history.GetProperty("entries").EnumerateArray().Any(h=>h.GetProperty("eventType").GetString()=="card.finished" &&
                h.GetProperty("workerName").GetString()=="Quality-1"),"MCP and HTTP return attributed card history");
        foreach(var historyResponse in new[]{history,browserHistory}) {
            var completion=historyResponse.GetProperty("entries").EnumerateArray().Single(h=>h.GetProperty("eventType").GetString()=="card.finished").GetProperty("completion");
            Check(completion.GetProperty("summary").GetString()=="transport complete" &&
                completion.GetProperty("links")[0].GetString()=="https://example.org/report","history exposes the finished worker result through MCP and HTTP");
        }
        Check((await stranger.Get(historyPath)).StatusCode==HttpStatusCode.NotFound,"history conceals private cards");
        var memberId=GoogleIdentity.PrincipalId(GoogleIdentity.Issuer,"non-admin");
        var memberGrant=Data(await owner.Mutate("/api/v1/grants",(e,n)=>new GrantBoardMutation(e,n,memberId,board.Board.Id,BoardRole.Reader,null))).Grant!;
        var membersPath="/api/v1/admin/boards/"+board.Board.Id+"/members";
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
        Check((await secondMember.Get("/api/v1/session")).IsSuccessStatusCode &&
            (await owner.Mutate("/api/v1/grants",(e,n)=>new GrantBoardMutation(e,n,secondId,board.Board.Id,BoardRole.Reader,[]))).Outcome==Outcome.Success,
            "second authenticated member receives an explicit empty selection");
        var firstMembers=await Members("?limit=1");
        var memberQuery="?limit=1&cursor="+Uri.EscapeDataString(firstMembers.GetProperty("nextCursor").GetString()!);
        var nextMembers=await Members(memberQuery);
        Check(firstMembers.GetProperty("entries")[0].GetProperty("grant").GetProperty("principalId").GetString()!=
            nextMembers.GetProperty("entries")[0].GetProperty("grant").GetProperty("principalId").GetString() &&
            nextMembers.GetProperty("nextCursor").ValueKind==JsonValueKind.Null,"membership cursor advances without duplicates");
        Check((await owner.Get(membersPath+"?limit=51")).StatusCode==HttpStatusCode.BadRequest &&
            (await owner.Get(membersPath+"?cursor=invalid")).StatusCode==HttpStatusCode.BadRequest,"invalid member page rejected");
        const string grantsPath="/api/v1/grants";
        GrantBoardMutation Promote(string e,string n)=>new(e,n,memberId,board.Board.Id,BoardRole.Contributor,null,memberGrant.Administration);
        Check((await stranger.Mutate(grantsPath,Promote)).Outcome==Outcome.PermissionDenied,"Reader cannot promote their own grant");
        Check((await owner.Mutate(grantsPath,(e,n)=>Promote(e,n) with {ExpectedAdministration=null})).Outcome==Outcome.MissingPrecondition,
            "duplicate grant cannot silently elevate membership");
        Check((await owner.Mutate(grantsPath,(e,n)=>Promote(e,n) with {Role=BoardRole.Admin})).Outcome==Outcome.InvalidInput,
            "board grant cannot assign installation Admin");
        var grantContext=await (await owner.Post("/api/v1/operation-contexts",new{})).Content.ReadFromJsonAsync<JsonElement>();
        var update=Promote(grantContext.GetProperty("operationContext").GetString()!,Guid.NewGuid().ToString("N"));
        var grantTag=RevisionCodec.StrongTag(memberGrant.Administration);
        Check((await owner.Post(grantsPath,update,csrf:false)).StatusCode==HttpStatusCode.BadRequest,"grant requires CSRF");
        Check((await owner.Post(grantsPath,update with {ExpectedAdministration=null},ifMatch:grantTag)).StatusCode==HttpStatusCode.PreconditionRequired,
            "grant validator alone cannot create or update a grant");
        Check((await owner.Post(grantsPath,update,ifMatch:RevisionCodec.StrongTag(board.Board.Administration))).StatusCode==HttpStatusCode.PreconditionFailed,
            "board validator cannot replace grant validator");
        var readerSettings=await (await stranger.Get("/api/v1/boards/"+board.Board.Id+"/states?includeClients=true")).Content.ReadFromJsonAsync<JsonElement>();
        Check(!readerSettings.GetProperty("canManageDeletedCards").GetBoolean(),"Reader has no deleted-card controls");
        Check(readerSettings.GetProperty("codexClients").ValueKind==JsonValueKind.Null && readerSettings.GetProperty("disabledCodexClients").ValueKind==JsonValueKind.Null,"Reader cannot enumerate client registrations");
        Check((await stranger.Mutate("/api/v1/admin/oauth-clients/provision",(e,n)=>new ProvisionClientMutation(e,n,"codex-denied","denied",board.Board.Id,BoardRole.Reader,false,[new(OAuthRules.CodexCallback)]))).Outcome==Outcome.PermissionDenied,"Reader cannot provision a public client");
        Check((await stranger.Get(historyPath)).StatusCode==HttpStatusCode.OK,"Reader can see live card history");
        var protectedCard=Data(await owner.Mutate("/api/v1/cards",(e,n)=>
            new CreateCardMutation(e,n,board.Board.Id,ready.Id,"Override proof"))).Card!;
        var activityPath=$"/api/v1/cards/{protectedCard.Id}/activity";
        async Task<JsonElement> ActivityFor(PhaseThreeProof.Browser browser) =>
            await (await browser.Get(activityPath)).Content.ReadFromJsonAsync<JsonElement>();
        Check(!(await ActivityFor(owner)).TryGetProperty("adminLease",out _),"unclaimed activity omits the Admin lease");
        var nextClaim=await Call("claim_next",new(){{"operationContext",workerContext},{"operationNonce",Guid.NewGuid().ToString("N")},{"sessionHandle",handle},{"columnId",ready.Id}});
        Check(nextClaim.GetProperty("outcome").GetString()=="success","MCP worker acquires the override fixture");
        var live=await ActivityFor(owner);
        var lease=live.GetProperty("adminLease").Deserialize<Revision>(JsonSerializerOptions.Web)!;
        Check(lease.Domain==RevisionDomain.Lease && !(await ActivityFor(stranger)).TryGetProperty("adminLease",out _),
            "only the human Admin receives the active lease, not a Reader");
        const string deletePath="/api/v1/admin/cards/delete",restorePath="/api/v1/admin/cards/restore";
        var finishedCard=(await (await owner.Get("/api/v1/cards/"+historyId)).Content.ReadFromJsonAsync<Card>())!;
        async Task<Revision> OrderOf(string id)=>(await (await owner.Get("/api/v1/columns/"+id)).Content.ReadFromJsonAsync<ColumnInfo>())!.Order;
        var doneOrder=await OrderOf(done.Id);
        var readyOrder=await OrderOf(ready.Id);
        DeleteCardMutation Delete(string e,string n)=>new(e,n,historyId,finishedCard.ContentState,finishedCard.Metadata,doneOrder);
        var deleteProbe=Delete("unused",Guid.NewGuid().ToString("N"));
        var deleteActivity=await (await owner.Get("/api/v1/cards/"+historyId+"/activity")).Content.ReadFromJsonAsync<JsonElement>();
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
        var deletedPath=$"/api/v1/admin/boards/{board.Board.Id}/deleted-cards";
        var deletedPage=await (await owner.Get(deletedPath)).Content.ReadFromJsonAsync<JsonElement>();
        var entry=deletedPage.GetProperty("entries").EnumerateArray().Single();
        Check(entry.GetProperty("card").GetProperty("id").GetString()==historyId && !entry.GetProperty("formerStateRemoved").GetBoolean()
            && (await stranger.Get(deletedPath)).StatusCode==HttpStatusCode.NotFound,"only Admin can browse deleted cards");
        var tombstone=removed.Card!;
        Check(entry.GetProperty("contentIfMatch").GetString()==RevisionCodec.StrongTag(tombstone.ContentState),
            "restore receives a fresh validator from the deleted page");
        Check(tombstone.Deleted && (await owner.Get("/api/v1/cards/"+historyId)).StatusCode==HttpStatusCode.NotFound,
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
            browser.Mutate("/api/v1/cards/edit",(e,n)=>new EditCardMutation(e,n,protectedCard.Id,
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
        var path=$"/api/v1/admin/claims/{recovery.GetProperty("claimId").GetGuid()}/recover";
        var match=recovery.GetProperty("ifMatch").GetString()!;
        var prior=live.GetProperty("adminRecovery").GetProperty("ifMatch").GetString()!;
        var contextJson=await (await owner.Post("/api/v1/operation-contexts",new{})).Content.ReadFromJsonAsync<JsonElement>();
        var recoveryRequest=new {operationContext=contextJson.GetProperty("operationContext").GetString(),operationNonce=Guid.NewGuid().ToString("N"),reason="Stopped worker"};
        var memberContext=await (await stranger.Post("/api/v1/operation-contexts",new{})).Content.ReadFromJsonAsync<JsonElement>();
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
        var recoveryHistory=await (await owner.Get($"/api/v1/cards/{protectedCard.Id}/history")).Content.ReadFromJsonAsync<JsonElement>();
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
        const string confidential="/api/v1/admin/confidential-clients",credentials="/api/v1/admin/credentials?clientId=transport-client";
        Check((await stranger.Get(confidential)).StatusCode==HttpStatusCode.NotFound &&
            (await stranger.Get(credentials)).StatusCode==HttpStatusCode.NotFound,"Reader cannot enumerate confidential clients or credentials");
        var clientList=await owner.Get(confidential);
        var clientRow=(await clientList.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("entries").EnumerateArray().Single();
        Check(clientList.Headers.CacheControl?.NoStore==true && clientRow.GetProperty("id").GetString()=="transport-client" &&
            clientRow.GetProperty("principalId").GetString()==principal && clientRow.GetProperty("agentEnabled").GetBoolean() &&
            clientRow.EnumerateObject().Count()==6,"confidential directory excludes public clients and credentials");
        const string rotatePath="/api/v1/admin/credentials/rotate";
        var issueContext=await (await owner.Post("/api/v1/operation-contexts",new{})).Content.ReadFromJsonAsync<JsonElement>();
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
        var revoke=await owner.Mutate("/api/v1/admin/credentials/revoke",(e,n)=>new RevokeCredentialMutation(e,n,registered.IssuedCredential!.Credential.Id,registered.IssuedCredential.Credential.Administration));
        Check(revoke.Outcome==Outcome.Success,"human Admin revokes workload lineage through the shared HTTP service");
        var afterRevoke=(await (await owner.Get(credentials)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("entries");
        Check((await owner.Get(continuation)).StatusCode==HttpStatusCode.Conflict &&
            afterRevoke.EnumerateArray().Single(item=>item.GetProperty("revoked").GetBoolean()).GetProperty("id").GetString()==registered.IssuedCredential!.Credential.Id,
            "revocation invalidates credential cursor and leaves replacement active");
        var publicClient=bundleData.Security!.Client!;
        const string statusPath="/api/v1/admin/oauth-clients/status";
        var off=await owner.Mutate(statusPath,(e,n)=>new SetClientStatusMutation(e,n,publicClient.Id,false,publicClient.Administration));
        var paused=Data(off).Security!.Client!;
        var pausedSetup=await (await owner.Get("/api/v1/boards/"+board.Board.Id+"/states?includeClients=true")).Content.ReadFromJsonAsync<JsonElement>();
        Check(!paused.Enabled && pausedSetup.GetProperty("codexClients").GetArrayLength()==0 &&
            pausedSetup.GetProperty("disabledCodexClients").EnumerateArray().Single().GetProperty("id").GetString()==paused.Id,
            "disabled client remains separate from active registrations");
        Check((await stranger.Mutate(statusPath,(e,n)=>new SetClientStatusMutation(e,n,paused.Id,true,paused.Administration))).Outcome==Outcome.PermissionDenied &&
            (await owner.Mutate(statusPath,(e,n)=>new SetClientStatusMutation(e,n,paused.Id,true,publicClient.Administration))).Outcome==Outcome.StalePrecondition,
            "Reader and stale client reactivation denied");
        var on=await owner.Mutate(statusPath,(e,n)=>new SetClientStatusMutation(e,n,paused.Id,true,paused.Administration));
        using var oldConnection=new HttpRequestMessage(HttpMethod.Post,"/mcp/v2"){Content=JsonContent.Create(new {jsonrpc="2.0",id=100,method="tools/list"})};
        oldConnection.Headers.Authorization=new("Bearer",delegatedAccess.GetProperty("access_token").GetString());
        Check(Data(on).Security!.Client!.Enabled && (await host.Client.SendAsync(oldConnection)).StatusCode==HttpStatusCode.Unauthorized,
            "client reactivation does not restore revoked bearer access");
        var bundleAgent=bundleData.Security!.Agent!;
        const string agents="/api/v1/admin/agents";
        var agentPage=await (await owner.Get(agents+"?limit=1")).Content.ReadFromJsonAsync<JsonElement>();
        var agentCursor=Uri.EscapeDataString(agentPage.GetProperty("nextCursor").GetString()!);
        var directory=await (await owner.Get(agents)).Content.ReadFromJsonAsync<JsonElement>();
        var identities=directory.GetProperty("entries").EnumerateArray().ToArray();
        Check(identities.Length>=2 && identities.All(i=>i.GetProperty("id").GetString()!.StartsWith("agent:",StringComparison.Ordinal)
            && i.EnumerateObject().Count()==4) && identities.Any(i=>i.GetProperty("id").GetString()==connection.GetProperty("principalId").GetString()),
            "agent directory matches public client identities without credentials or humans");
        Check((await stranger.Get(agents)).StatusCode==HttpStatusCode.NotFound &&
            (await stranger.Mutate(agents+"/status",(e,n)=>new SetAgentStatusMutation(e,n,bundleAgent.Id,false,bundleAgent.Administration))).Outcome==Outcome.PermissionDenied,
            "Reader cannot enumerate or disable agents");
        Check((await owner.Get(agents+"?limit=51")).StatusCode==HttpStatusCode.BadRequest &&
            (await owner.Get(agents+"?limit=1&cursor="+agentCursor)).IsSuccessStatusCode,"agent directory bounds and continuation");
        var disabled=await owner.Mutate("/api/v1/admin/agents/status",(e,n)=>new SetAgentStatusMutation(e,n,bundleAgent.Id,false,bundleAgent.Administration));
        Check(disabled.Outcome==Outcome.Success && !Data(disabled).Security!.Agent!.Enabled,"human Admin disables only a registered agent through revision-checked API");
        Check((await owner.Get(agents+"?cursor="+agentCursor)).StatusCode==HttpStatusCode.Conflict &&
            (await owner.Mutate(agents+"/status",(e,n)=>new SetAgentStatusMutation(e,n,bundleAgent.Id,true,bundleAgent.Administration))).Outcome==Outcome.StalePrecondition,
            "agent status invalidates cursor and stale changes");
        var inactive=Data(disabled).Security!.Agent!;
        var restoredAgent=await owner.Mutate(agents+"/status",(e,n)=>new SetAgentStatusMutation(e,n,inactive.Id,true,inactive.Administration));
        Check(Data(restoredAgent).Security!.Agent!.Enabled,"agent reactivation uses current identity revision");
        var ownerId=GoogleIdentity.PrincipalId(GoogleIdentity.Issuer,"owner");
        Check((await owner.Mutate("/api/v1/admin/agents/status",(e,n)=>new SetAgentStatusMutation(e,n,ownerId,false,bundleAgent.Administration))).Outcome==Outcome.NotFound,"agent status API cannot disable the configured human owner");
        using var denied=new HttpRequestMessage(HttpMethod.Post,"/mcp/v2"){Content=JsonContent.Create(new {jsonrpc="2.0",id=99,method="tools/list"})};denied.Headers.Authorization=new("Bearer",access);
        Check((await host.Client.SendAsync(denied)).StatusCode==HttpStatusCode.Unauthorized,"next MCP request rejects a revoked credential's existing token");
    }
    sealed record BearerActor(string PrincipalId,TokenBinding Authorization,bool IsDirectHuman=false):IAuthenticatedActor {
        public string? HumanSessionId=>null;
        public WorkerBinding? Worker=>null;
    }
}
