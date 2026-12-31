using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Kanban.Application;
using Kanban.Server;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

internal static class PhaseThreeProof {
    static MutationData Data(CommandResult result)=>JsonSerializer.Deserialize<MutationData>(result.Payload!)!;
    static int checks;
    static void Check(bool condition,string name) {if(!condition) throw new Exception("Phase 3: "+name);checks++;Console.WriteLine("PASS Human auth "+name);}
    public static async Task RunAsync() {
        await SetupAndHumanMovement();
        foreach(var bad in new[]{"//evil.test","https://evil.test/","/\\evil","/%2f%2fevil","/%255cevil","/\r\nevil"})
            Check(!GoogleIdentity.SafeReturnUrl(bad),"unsafe return URL rejected");
        Check(GoogleIdentity.SafeReturnUrl("/"),"home return URL accepted");
        Check(GoogleIdentity.SafeReturnUrl("/setup"),"setup return URL accepted");
        Check(GoogleIdentity.SafeReturnUrl("/?invitation"),"invitation return URL accepted");
        Check(GoogleIdentity.SafeReturnUrl("/boards/"+new string('a',32)),"canonical board return URL accepted");
        Check(!GoogleIdentity.SafeReturnUrl("/setup?step=identity"),"non-entry setup return URL rejected");
        await Discovery();
        await AuthenticationAndAccess();
        Console.WriteLine($"Phase 3 deterministic checks: {checks}");
    }
    static async Task SetupAndHumanMovement() {
        using var f=new PhaseOneProof.Fixture();
        var first=await f.Command((e,n)=>new SetupBoardMutation(e,n,"first"));
        var second=await f.Command((e,n)=>new SetupBoardMutation(e,n,"different name"));
        var board=Data(first).Board!;
        Check(Data(second).Board!.Id==board.Id && f.Number("SELECT COUNT(*) FROM Boards")==1,"setup creates exactly one initial board across different operations");
        var reopened=f.NewApplication();
        var afterRestart=await reopened.ExecuteAsync(f.Owner,new SetupBoardMutation(await f.Context(),PhaseOneProof.Fixture.Nonce(),"restart"));
        Check(Data(afterRestart).Board!.Id==board.Id,"setup marker survives store recreation");
        var columns=Data(first).Columns!;var ready=columns.Single(c=>c.Kind=="Ready");var doing=columns.Single(c=>c.Kind=="Intermediate");
        var card=await f.Card(board.Id,ready.Id);
        var human=new PhaseOneProof.Actor("contributor",true,"browser");f.Identity(human.PrincipalId);
        await f.Command((e,n)=>new GrantBoardMutation(e,n,human.PrincipalId,board.Id,BoardRole.Contributor,null));
        var edited=await f.App.ExecuteAsync(human,new EditCardMutation(await f.Context(human),PhaseOneProof.Fixture.Nonce(),card.Id,"human edit",null,card.ContentState));
        Check(edited.Outcome==Outcome.Success,"human Contributor edits unclaimed card");
        card=Data(edited).Card!;
        ready=(await f.App.ReadColumnAsync(human,ready.Id))!;
        var move=new MoveCardMutation(await f.Context(human),PhaseOneProof.Fixture.Nonce(),card.Id,doing.Id,card.ContentState,ready.Order,doing.Order);
        var moved=await f.App.ExecuteAsync(human,move);
        Check(moved.Outcome==Outcome.Success && Data(moved).Card!.ColumnId==doing.Id,"human Contributor moves unclaimed card");
        Check((await f.App.ExecuteAsync(human,move)).Replayed,"human move replays without duplicate order changes");
        var worker=new WorkerBinding("agent","BUILD-1",Guid.NewGuid());f.Identity(worker.PrincipalId);f.Session(worker);
        var bot=new PhaseOneProof.Actor(worker.PrincipalId,false,null,worker);
        await f.Command((e,n)=>new GrantBoardMutation(e,n,bot.PrincipalId,board.Id,BoardRole.Contributor,null));
        var agentContext=await f.Context(bot);
        Check((await f.App.ExecuteAsync(bot,new SetupBoardMutation(agentContext,PhaseOneProof.Fixture.Nonce(),"bad"))).Outcome==Outcome.PermissionDenied,"agent cannot invoke human owner setup");
        card=Data(moved).Card!;
        var nowDoing=(await f.App.ReadColumnAsync(human,doing.Id))!;ready=(await f.App.ReadColumnAsync(human,ready.Id))!;
        Check((await f.App.ExecuteAsync(bot,new MoveCardMutation(agentContext,PhaseOneProof.Fixture.Nonce(),card.Id,ready.Id,card.ContentState,nowDoing.Order,ready.Order))).Outcome==Outcome.PermissionDenied,"agent cannot use human unclaimed move permission");
        f.Claim(worker,card.Id);
        Check((await f.App.ExecuteAsync(human,new MoveCardMutation(await f.Context(human),PhaseOneProof.Fixture.Nonce(),card.Id,ready.Id,card.ContentState,nowDoing.Order,ready.Order))).Outcome==Outcome.OwnershipLost,"human move respects a live claim");
    }
    static async Task Discovery() {
        await using var host=await Harness.Start(null);
        var user=new Browser(host);
        var setupPage=await (await user.Get("/setup")).Content.ReadAsStringAsync();
        Check(setupPage.Contains("/auth/login?returnUrl=%2Fsetup",StringComparison.Ordinal),"setup sign-in explicitly returns to setup");
        Check(await new Browser(host).Login("setup-visitor",destination:"/setup")==HttpStatusCode.Redirect,"setup survives OIDC sign-in");
        Check(await new Browser(host).Login("invitation-visitor",destination:"/?invitation")==HttpStatusCode.Redirect,"invitation survives OIDC sign-in");
        Check((await user.Get("/api/v2/boards")).StatusCode==HttpStatusCode.ServiceUnavailable,"missing owner binding fails closed");
        Check(await user.Login("discovery")==HttpStatusCode.Redirect,"real OIDC handler authenticates discovery identity");
        var identity=await (await user.Get("/setup/identity")).Content.ReadFromJsonAsync<JsonElement>();
        Check(identity.GetProperty("subject").GetString()=="discovery" && !Directory.Exists(Path.Combine(host.Directory,"state","db")),"discovery returns verified subject without initializing board storage");
        Check((await user.Get("/api/v2/boards")).StatusCode==HttpStatusCode.ServiceUnavailable,"discovery sign-in grants no board access");
        Check((await user.Get("/auth/login?returnUrl=%2f%2fevil.test")).StatusCode==HttpStatusCode.BadRequest,"login rejects external return URL");
        using var wrongHost=new HttpRequestMessage(HttpMethod.Get,"https://evil.test/auth/login");
        Check((await host.Client.SendAsync(wrongHost)).StatusCode==HttpStatusCode.BadRequest,"host header cannot change canonical authentication origin");
        using var http=new HttpRequestMessage(HttpMethod.Get,"http://localhost:7443/auth/login");
        Check((await host.Client.SendAsync(http)).StatusCode==HttpStatusCode.BadRequest,"authentication refuses plaintext HTTP");
    }
    static async Task BatchStateChanges(Browser owner,Browser stranger,BoardInfo board) {
        AddStatesMutation Add(string e,string n)=>new(e,n,board.Id,["Verify","Ship"],board.Administration);
        const string add="/api/v2/states/add",remove="/api/v2/states/remove";
        Check((await stranger.Mutate(add,Add)).Outcome==Outcome.PermissionDenied,"private board denies batch state changes");
        var added=Data(await owner.Mutate(add,Add));
        var source=added.Columns![0];var destination=added.Columns[1];
        Check(source.Name=="Verify" && destination.Name=="Ship" && added.Board!.Id==board.Id,
            "HTTP batch returns the board and new states in input order");
        Check((await owner.Mutate(add,Add)).Outcome==Outcome.StalePrecondition,"HTTP batch rejects stale board administration");
        const string reorder="/api/v2/states/reorder";
        ReorderStateMutation MoveBefore(string e,string n)=>new(e,n,board.Id,destination.Id,source.Id,true,added.Board!.Administration);
        Check((await stranger.Mutate(reorder,MoveBefore)).Outcome==Outcome.PermissionDenied,"private board denies state reorder");
        var orderContext=await (await owner.Post("/api/v2/operation-contexts",new{})).Content.ReadFromJsonAsync<JsonElement>();
        var missingDirection=new {operationContext=orderContext.GetProperty("operationContext"),operationNonce=Guid.NewGuid().ToString("N"),
            boardId=board.Id,columnId=source.Id,anchorId=destination.Id,expectedAdministration=added.Board!.Administration};
        Check((await owner.Post(reorder,missingDirection,ifMatch:RevisionCodec.StrongTag(added.Board.Administration))).StatusCode==HttpStatusCode.BadRequest,
            "HTTP state reorder requires an explicit direction");
        var ordered=Data(await owner.Mutate(reorder,MoveBefore));
        Check(ordered.Columns![^3].Id==destination.Id && ordered.Columns[^2].Id==source.Id &&
            (await owner.Mutate(reorder,MoveBefore)).Outcome==Outcome.StalePrecondition,"HTTP state reorder respects anchor and rejects stale edits");
        RemoveStateMutation Remove(string e,string n)=>new(e,n,board.Id,source.Id,destination.Id,
            ordered.Board!.Administration,source.Order,destination.Order);
        Check((await stranger.Mutate(remove,Remove)).Outcome==Outcome.PermissionDenied,"private board denies state removal");
        Check((await owner.Mutate(remove,(e,n)=>Remove(e,n) with {ExpectedDestinationOrder=null})).Outcome==Outcome.MissingPrecondition &&
            (await owner.Mutate(remove,(e,n)=>Remove(e,n) with {ExpectedSourceOrder=destination.Order})).Outcome==Outcome.StalePrecondition,
            "HTTP removal requires both current order revisions");
        var removed=Data(await owner.Mutate(remove,Remove));
        Check(removed.Board!.Id==board.Id && removed.Columns!.Single().Id==destination.Id &&
            (await owner.Get("/api/v2/columns/"+source.Id)).StatusCode==HttpStatusCode.NotFound,
            "HTTP removal returns the destination and retires the source");
    }
    static async Task ConditionalCardChanges(Browser owner,JsonElement firstPage,JsonElement secondPage) {
        var context=await (await owner.Post("/api/v2/operation-contexts",new{})).Content.ReadFromJsonAsync<JsonElement>();
        var envelope=context.GetProperty("operationContext").GetString()!;
        var entry=secondPage.GetProperty("cards")[0];
        var card=entry.Deserialize<Card>(JsonSerializerOptions.Web)!;
        var content=entry.GetProperty("contentIfMatch").GetString()!;
        var metadata=entry.GetProperty("metadataIfMatch").GetString()!;
        async Task<JsonElement> Write(string action,BoardMutation input,string wrong,string correct) {
            var path="/api/v2/cards/"+action;
            Check((await owner.Post(path,input,ifMatch:wrong)).StatusCode==HttpStatusCode.PreconditionFailed,
                action+" rejects a different revision domain");
            var response=await owner.Post(path,input,ifMatch:correct);
            Check(response.StatusCode==HttpStatusCode.OK,action+" accepts the matching validator");
            return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("card");
        }
        var edit=new EditCardMutation(envelope,Guid.NewGuid().ToString("N"),card.Id,"Revised",null,card.ContentState);
        var edited=await Write("edit",edit,metadata,content);
        var fresh=edited.GetProperty("contentIfMatch").GetString()!;
        Check(fresh!=content && edited.GetProperty("metadataIfMatch").GetString()==metadata,
            "content edit preserves the metadata validator");
        var tags=new TagCardMutation(envelope,Guid.NewGuid().ToString("N"),card.Id,["review"],card.Metadata);
        var tagged=await Write("tags",tags,fresh,metadata);
        var latest=tagged.GetProperty("metadataIfMatch").GetString()!;
        Check(latest!=metadata && tagged.GetProperty("contentIfMatch").GetString()==fresh,
            "tag edit preserves the content validator");
        var rank=new RankCardMutation(envelope,Guid.NewGuid().ToString("N"),card.Id,
            firstPage.GetProperty("cards")[0].GetProperty("id").GetString()!,true,
            tagged.GetProperty("metadata").Deserialize<Revision>(JsonSerializerOptions.Web),
            firstPage.GetProperty("orderRevision").Deserialize<Revision>(JsonSerializerOptions.Web));
        var ranked=await Write("rank",rank,fresh,latest);
        Check(ranked.GetProperty("metadataIfMatch").GetString()!=latest && ranked.GetProperty("contentIfMatch").GetString()==fresh,
            "reranking changes metadata independently of content");
    }
    static async Task AuthenticationAndAccess() {
        await using var host=await Harness.Start("owner");
        var owner=new Browser(host);var stranger=new Browser(host);
        Check((await owner.Get("/api/v2/boards")).StatusCode==HttpStatusCode.Unauthorized,"anonymous API returns 401 rather than login redirect");
        Check(await owner.Login("owner")==HttpStatusCode.Redirect,"Google code flow produces protected local session");
        void StorageFault(bool enabled) {
            using var db=new Microsoft.Data.Sqlite.SqliteConnection("Data Source="+Path.Combine(host.Directory,"state","db","kanban.db"));
            db.Open();using var command=db.CreateCommand();
            command.CommandText=enabled?"CREATE TRIGGER ProofClockFailure BEFORE UPDATE OF ClockFloor ON Installation BEGIN SELECT RAISE(ABORT,'proof storage failure'); END;":"DROP TRIGGER ProofClockFailure";
            command.ExecuteNonQuery();
        }
        StorageFault(true);
        try {
            Check((await owner.Get("/health/live")).StatusCode==HttpStatusCode.OK,"cookie-bearing liveness remains available during SQLite failure");
            Check((await owner.Get("/health/ready")).StatusCode==HttpStatusCode.ServiceUnavailable,"readiness detects SQLite failure");
        } finally {StorageFault(false);}
        Check(owner.CookieHeaders.Any(v=>v.StartsWith("__Host-Kanban=",StringComparison.Ordinal) && v.Contains("secure",StringComparison.OrdinalIgnoreCase) && v.Contains("httponly",StringComparison.OrdinalIgnoreCase) && v.Contains("samesite=lax",StringComparison.OrdinalIgnoreCase)),"auth cookie has Secure HttpOnly SameSite=Lax host prefix");
        Check((await owner.Post("/api/v2/setup",new SetupBoardMutation("bad",Guid.NewGuid().ToString("N"),"private"),csrf:false)).StatusCode==HttpStatusCode.BadRequest,"missing CSRF rejected before application mutation");
        var setup=await owner.Mutate("/api/v2/setup",(e,n)=>new SetupBoardMutation(e,n,"private"));
        var data=Data(setup);
        Check(setup.Outcome==Outcome.Success,"configured Google owner initializes private board");
        var again=await owner.Mutate("/api/v2/setup",(e,n)=>new SetupBoardMutation(e,n,"other"));
        Check(Data(again).Board!.Id==data.Board!.Id,"HTTP setup is idempotent");
        Check(await stranger.Login("other-subject")==HttpStatusCode.Redirect,"second validated Google subject signs in");
        var list=await (await stranger.Get("/api/v2/boards")).Content.ReadFromJsonAsync<JsonElement>();
        Check(list.GetProperty("boards").GetArrayLength()==0,"second identity cannot list private boards");
        Check((await stranger.Get("/api/v2/columns/"+data.Columns![0].Id)).StatusCode==HttpStatusCode.NotFound,"second identity cannot read private columns");
        Check((await stranger.Get("/api/v2/boards/"+data.Board!.Id+"/columns")).StatusCode==HttpStatusCode.NotFound,"board column discovery conceals private boards");
        Check((await stranger.Get("/api/v2/columns/"+data.Columns![0].Id+"/cards")).StatusCode==HttpStatusCode.NotFound,"card pages conceal private columns");
        Check((await owner.Get("/api/v2/boards?limit=0")).StatusCode==HttpStatusCode.BadRequest,"board pagination rejects invalid limits");
        Check((await owner.Get("/api/v2/columns/"+data.Columns![0].Id+"/cards?cursor=invalid")).StatusCode==HttpStatusCode.BadRequest,"HTTP card pagination passes cursors to application validation");
        var visibleColumns=await (await owner.Get("/api/v2/boards/"+data.Board!.Id+"/columns")).Content.ReadFromJsonAsync<JsonElement>();
        Check(visibleColumns.GetProperty("columns").GetArrayLength()==3,"owner discovers board columns through HTTP");
        var stateSettings=await (await owner.Get("/api/v2/boards/"+data.Board!.Id+"/states")).Content.ReadFromJsonAsync<JsonElement>();
        var boardPath="/boards/"+data.Board.Id;
        Check(stateSettings.GetProperty("boardUrl").GetString()=="https://localhost:7443"+boardPath,"board link uses the configured canonical origin");
        await new Browser(host).Login("owner",destination:boardPath);
        Check(stateSettings.GetProperty("mcpServerUrl").GetString()==OAuthRules.Resource,"board setup advertises the MCP OAuth resource");
        Check(stateSettings.GetProperty("canOrganize").GetBoolean(),"owner receives state setup controls");
        Check((await stranger.Get("/api/v2/boards/"+data.Board.Id+"/states")).StatusCode==HttpStatusCode.NotFound,"state setup conceals private boards");
        var extra=Data(await owner.Mutate("/api/v2/boards",(e,n)=>new CreateBoardMutation(e,n,"Second")));
        var original=extra.Board!;
        var beforeRename=await (await owner.Get("/api/v2/boards/"+original.Id+"/states")).Content.ReadFromJsonAsync<JsonElement>();
        Check(original.Id!=data.Board.Id && extra.Columns!.Select(c=>c.Name).SequenceEqual(["Ready","Doing","Done"]),"picker creates a separate board with initial states");
        Check(!list.GetProperty("canCreateBoard").GetBoolean() && stateSettings.GetProperty("canRenameBoard").GetBoolean(),"board controls reflect administrator access");
        Check((await stranger.Mutate("/api/v2/boards",(e,n)=>new CreateBoardMutation(e,n,"Forbidden"))).Outcome==Outcome.PermissionDenied,"non-admin cannot create board");
        RenameBoardMutation Rename(string e,string n)=>new(e,n,original.Id,"Renamed",original.Administration);
        Check((await stranger.Mutate("/api/v2/boards/rename",Rename)).Outcome==Outcome.PermissionDenied,"non-admin cannot rename board");
        Check((await owner.Post("/api/v2/boards/rename",Rename("bad",Guid.NewGuid().ToString("N")),csrf:false)).StatusCode==HttpStatusCode.BadRequest,"board rename requires CSRF");
        var boardTag=beforeRename.GetProperty("board").GetProperty("administrationIfMatch").GetString()!;
        var stateTag=beforeRename.GetProperty("columns")[0].GetProperty("administrationIfMatch").GetString()!;
        var probe=Rename("unused",Guid.NewGuid().ToString("N"));
        foreach(var badTag in new[]{"*","W/"+boardTag,boardTag+", "+stateTag})
            Check((await owner.Post("/api/v2/boards/rename",probe,ifMatch:badTag)).StatusCode==HttpStatusCode.BadRequest,
                "board rename rejects wildcard, weak and multiple validators");
        Check((await owner.Post("/api/v2/boards/rename",probe,ifMatch:stateTag)).StatusCode==HttpStatusCode.PreconditionFailed,
            "state validator cannot authorize a board rename");
        var renameContext=await (await owner.Post("/api/v2/operation-contexts",new{})).Content.ReadFromJsonAsync<JsonElement>();
        var conditional=Rename(renameContext.GetProperty("operationContext").GetString()!,Guid.NewGuid().ToString("N"));
        async Task<JsonElement> ConditionalRename()=>await (await owner.Post("/api/v2/boards/rename",conditional,ifMatch:boardTag))
            .Content.ReadFromJsonAsync<JsonElement>();
        var savedBoard=(await ConditionalRename()).GetProperty("data").GetProperty("board");
        var renamedBoard=savedBoard.Deserialize<BoardInfo>(JsonSerializerOptions.Web)!;
        Check(savedBoard.GetProperty("administrationIfMatch").GetString()==RevisionCodec.StrongTag(renamedBoard.Administration) &&
            savedBoard.GetProperty("administrationIfMatch").GetString()!=boardTag &&
            (await ConditionalRename()).GetProperty("replayed").GetBoolean(),"conditional rename returns a fresh validator and retries exactly once");
        Check(renamedBoard.Id==original.Id && renamedBoard.Name=="Renamed" && renamedBoard.Administration.Counter==original.Administration.Counter+1,"rename preserves ID and advances board revision");
        var afterRename=await (await owner.Get("/api/v2/boards/"+renamedBoard.Id+"/states")).Content.ReadFromJsonAsync<JsonElement>();
        Check(afterRename.GetProperty("boardUrl").GetString()==beforeRename.GetProperty("boardUrl").GetString(),"rename preserves board URL");
        Check((await owner.Mutate("/api/v2/boards/rename",Rename)).Outcome==Outcome.StalePrecondition,"stale board rename cannot overwrite newer name");
        var refreshed=await (await owner.Get("/api/v2/boards")).Content.ReadFromJsonAsync<JsonElement>();
        Check(refreshed.GetProperty("canCreateBoard").GetBoolean() && refreshed.GetProperty("boards").EnumerateArray().Any(b=>b.GetProperty("id").GetString()==original.Id && b.GetProperty("name").GetString()=="Renamed"),"picker reads back saved board name");
        await BatchStateChanges(owner,stranger,renamedBoard);
        var editable=data.Columns!.Single(c=>c.Kind=="Intermediate");
        Check((await owner.Post("/api/v2/states/rename",new RenameStateMutation("bad",Guid.NewGuid().ToString("N"),editable.Id,"Renamed",editable.Administration),csrf:false)).StatusCode==HttpStatusCode.BadRequest,"state rename requires CSRF");
        var stateRename=await owner.Mutate("/api/v2/states/rename",(e,n)=>new RenameStateMutation(e,n,editable.Id,"Waiting for review",editable.Administration));
        Check(stateRename.Outcome==Outcome.Success && Data(stateRename).Columns![0].Name=="Waiting for review","HTTP setup renames actual state");
        var stateAdd=await owner.Mutate("/api/v2/states",(e,n)=>new CreateStateMutation(e,n,data.Board.Id,"Blocked",Data(stateRename).Board!.Administration));
        Check(stateAdd.Outcome==Outcome.Success && Data(stateAdd).Columns![0].Kind=="Intermediate","HTTP setup adds free-form state");
        Check((await stranger.Mutate("/api/v2/setup",(e,n)=>new SetupBoardMutation(e,n,"hijack"))).Outcome==Outcome.PermissionDenied,"wrong configured subject cannot bootstrap owner access");
        var created=await owner.Mutate("/api/v2/cards",(e,n)=>new CreateCardMutation(e,n,data.Board!.Id,data.Columns![0].Id,"private card","First description",["ui,ux"," Build ","build"]));
        var savedCard=await (await owner.Get("/api/v2/cards/"+Data(created).Card!.Id)).Content.ReadFromJsonAsync<Card>();
        Check(savedCard?.Description=="First description" && savedCard.Tags.SequenceEqual(["BUILD","UI,UX"]),"creation persists description and normalized tags together");
        var invalid=await owner.Mutate("/api/v2/cards",(e,n)=>new CreateCardMutation(e,n,data.Board.Id,data.Columns[0].Id,"invalid","draft",[new string('x',81)]));
        Check(invalid.Outcome==Outcome.InvalidInput,"invalid initial tags reject creation before writing");
        await owner.Mutate("/api/v2/cards",(e,n)=>new CreateCardMutation(e,n,data.Board!.Id,data.Columns![0].Id,"second private card"));
        var firstPage=await (await owner.Get("/api/v2/columns/"+data.Columns![0].Id+"/cards?limit=1")).Content.ReadFromJsonAsync<JsonElement>();
        Check(firstPage.GetProperty("cards").GetArrayLength()==1 && firstPage.GetProperty("nextCursor").ValueKind==JsonValueKind.String,"HTTP card limit yields a bounded page and continuation");
        var secondPage=await (await owner.Get("/api/v2/columns/"+data.Columns![0].Id+"/cards?limit=1&cursor="+Uri.EscapeDataString(firstPage.GetProperty("nextCursor").GetString()!))).Content.ReadFromJsonAsync<JsonElement>();
        Check(secondPage.GetProperty("cards").GetArrayLength()==1 && secondPage.GetProperty("cards")[0].GetProperty("id").GetString()!=firstPage.GetProperty("cards")[0].GetProperty("id").GetString() && secondPage.GetProperty("nextCursor").ValueKind==JsonValueKind.Null,"HTTP cursor advances without duplicate or missing cards");
        Check((await stranger.Get("/api/v2/cards/"+Data(created).Card!.Id)).StatusCode==HttpStatusCode.NotFound,"second identity cannot read private card");
        await ConditionalCardChanges(owner,firstPage,secondPage);
        var moveCard=firstPage.GetProperty("cards")[0];
        var moveTag=moveCard.GetProperty("contentIfMatch").GetString()!;
        var moveRevision=moveCard.GetProperty("contentState").Deserialize<Revision>(JsonSerializerOptions.Web)!;
        var sourceOrder=(await (await owner.Get("/api/v2/columns/"+data.Columns[0].Id)).Content.ReadFromJsonAsync<ColumnInfo>())!.Order;
        var destination=Data(stateAdd).Columns![0];
        var moveContext=await (await owner.Post("/api/v2/operation-contexts",new{})).Content.ReadFromJsonAsync<JsonElement>();
        var move=new MoveCardMutation(moveContext.GetProperty("operationContext").GetString()!,Guid.NewGuid().ToString("N"),
            moveCard.GetProperty("id").GetString()!,destination.Id,moveRevision,sourceOrder,destination.Order);
        Check((await owner.Post("/api/v2/cards/move",move,ifMatch:boardTag)).StatusCode==HttpStatusCode.PreconditionFailed &&
            (await owner.Post("/api/v2/cards/move",move,ifMatch:"*")).StatusCode==HttpStatusCode.BadRequest,
            "move rejects a board validator and wildcard");
        var moved=await (await owner.Post("/api/v2/cards/move",move,ifMatch:moveTag)).Content.ReadFromJsonAsync<JsonElement>();
        var movedCard=moved.GetProperty("data").GetProperty("card");
        Check(movedCard.GetProperty("columnId").GetString()==destination.Id && movedCard.GetProperty("contentIfMatch").GetString()!=moveTag,
            "conditional HTTP move returns the destination and fresh content validator");
        Check(await new Browser(host).Login("owner",issuer:"https://evil.test")==HttpStatusCode.Unauthorized,"OIDC rejects wrong issuer");
        Check(await new Browser(host).Login("owner",audience:"other-client")==HttpStatusCode.Unauthorized,"OIDC rejects wrong audience");
        Check(await new Browser(host).Login("owner",nonceOverride:"wrong")==HttpStatusCode.Unauthorized,"OIDC rejects wrong nonce");
        Check(await new Browser(host).Login("owner",tamperState:true)==HttpStatusCode.Unauthorized,"OIDC rejects tampered state");
        Check(await new Browser(host).Login("owner",expiredToken:true)==HttpStatusCode.Unauthorized,"OIDC rejects expired signed token");
        Check(await new Browser(host).Login("owner",badSignature:true)==HttpStatusCode.Unauthorized,"OIDC rejects untrusted signature");
        Check(await new Browser(host).Login("owner",dropCorrelation:true)==HttpStatusCode.Unauthorized,"OIDC rejects callback without correlation cookie");
        var forged=new Browser(host);await forged.Login("owner");forged.CorruptSession();
        Check((await forged.Get("/api/v2/boards")).StatusCode==HttpStatusCode.Unauthorized,"forged session cookie grants no authority");
        var disabled=new Browser(host);await disabled.Login("other-subject");
        using(var db=new Microsoft.Data.Sqlite.SqliteConnection("Data Source="+Path.Combine(host.Directory,"state","db","kanban.db"))) {
            db.Open();using var command=db.CreateCommand();command.CommandText="UPDATE Identities SET Enabled=0 WHERE Subject='other-subject'";command.ExecuteNonQuery();
        }
        Check((await disabled.Get("/api/v2/boards")).StatusCode==HttpStatusCode.Unauthorized,"disabled identity loses existing cookie access immediately");
        Check(await new Browser(host).Login("other-subject")==HttpStatusCode.Redirect && (await stranger.Get("/api/v2/boards")).StatusCode==HttpStatusCode.Unauthorized,"fresh Google login never re-enables a disabled identity");
        Check((await owner.Post("/auth/logout",new{},csrf:false)).StatusCode==HttpStatusCode.BadRequest,"logout requires CSRF");
        Check((await owner.Post("/auth/logout",new{})).StatusCode==HttpStatusCode.NoContent && (await owner.Get("/api/v2/boards")).StatusCode==HttpStatusCode.Unauthorized,"CSRF-protected logout removes session cookie");
        Check(host.Backchannel.SawPkce,"OIDC code redemption sends PKCE verifier");
        var expiring=new Browser(host);await expiring.Login("owner");host.CookieClock.Utc=host.CookieClock.Utc.AddHours(9);
        Check((await expiring.Get("/api/v2/boards")).StatusCode==HttpStatusCode.Unauthorized,"expired cookie cannot authorize a request");
    }
    internal sealed class Harness: IAsyncDisposable {
        public string Directory {get;}=Path.Combine(Path.GetTempPath(),"ptb-human-"+Guid.NewGuid().ToString("N"));
        public WebApplication App {get;private set;}=null!;
        public HttpClient Client {get;private set;}=null!;
        public GoogleBackchannel Backchannel {get;}=new();
        public CookieClock CookieClock {get;}=new();
        public static async Task<Harness> Start(string? owner,bool checkTls=true,bool enableRefresh=true,string? administratorPrincipal=null,string? pinnedSubject=null) {
            var h=new Harness();System.IO.Directory.CreateDirectory(h.Directory);
            var clientFile=Path.Combine(h.Directory,"client.json");
            File.WriteAllText(clientFile,JsonSerializer.Serialize(new {web=new {client_id="proof-client",client_secret="test-only-secret",redirect_uris=new[]{"https://localhost:7443/signin-google"}}}));
            if(!OperatingSystem.IsWindows()) File.SetUnixFileMode(clientFile,UnixFileMode.UserRead|UnixFileMode.UserWrite);
            var certificatePath=Path.Combine(h.Directory,"localhost.pem");var keyPath=Path.Combine(h.Directory,"localhost.key");
            using(var rsa=RSA.Create(2048)) {
                var request=new CertificateRequest("CN=localhost",rsa,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
                var names=new SubjectAlternativeNameBuilder();names.AddDnsName("localhost");request.CertificateExtensions.Add(names.Build());
                using var certificate=request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1),DateTimeOffset.UtcNow.AddDays(1));
                File.WriteAllText(certificatePath,certificate.ExportCertificatePem());File.WriteAllText(keyPath,rsa.ExportPkcs8PrivateKeyPem());
            }
            if(!OperatingSystem.IsWindows()) {File.SetUnixFileMode(certificatePath,UnixFileMode.UserRead|UnixFileMode.UserWrite);File.SetUnixFileMode(keyPath,UnixFileMode.UserRead|UnixFileMode.UserWrite);}
            if(pinnedSubject is not null){var keys=Path.Combine(h.Directory,"state","keys");System.IO.Directory.CreateDirectory(keys);if(!OperatingSystem.IsWindows()){File.SetUnixFileMode(Path.Combine(h.Directory,"state"),UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);File.SetUnixFileMode(keys,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);}var pin=Path.Combine(keys,"administrator-binding.json");File.WriteAllText(pin,JsonSerializer.Serialize(new{UserPrincipal=administratorPrincipal,Issuer=GoogleIdentity.Issuer,Subject=pinnedSubject}));if(!OperatingSystem.IsWindows())File.SetUnixFileMode(pin,UnixFileMode.UserRead|UnixFileMode.UserWrite);}
            h.App=ServerHost.Build([],b=> {
                b.WebHost.UseTestServer();b.Logging.ClearProviders();
                if(!enableRefresh)b.Services.AddSingleton<IRefreshIssuanceGate,ClosedRefreshGate>();
                var config=new Dictionary<string,string?>{["Security:Google:ClientFile"]=clientFile,["Storage:StateDirectory"]=Path.Combine(h.Directory,"state")};
                if(administratorPrincipal is not null)config["Security:Administrator:UserPrincipal"]=administratorPrincipal;
                if(owner is not null) {config["Security:Administrator:PrincipalName"]="Proof owner";config["Security:Administrator:Issuer"]=GoogleIdentity.Issuer;config["Security:Administrator:Subject"]=owner;}
                if(owner is not null && checkTls) {
                    var rejected=false;
                    try {HostSettings.Read(new ConfigurationBuilder().AddInMemoryCollection(config).Build());} catch(InvalidOperationException){rejected=true;}
                    Check(rejected,"configured owner cannot start without canonical HTTPS listener and certificate");
                }
                config["Kestrel:Endpoints:LocalHttps:Url"]="https://localhost:7443";
                config["Kestrel:Endpoints:LocalHttps:Certificate:Path"]=certificatePath;
                config["Kestrel:Endpoints:LocalHttps:Certificate:KeyPath"]=keyPath;
                b.Configuration.AddInMemoryCollection(config);
                b.Services.PostConfigure<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme,o=>o.TimeProvider=h.CookieClock);
                b.Services.PostConfigure<OpenIdConnectOptions>("Google",o=> {
                    o.Configuration=new OpenIdConnectConfiguration{Issuer=GoogleIdentity.Issuer,AuthorizationEndpoint="https://accounts.google.com/o/oauth2/v2/auth",TokenEndpoint="https://oauth2.googleapis.com/token"};
                    o.Configuration.SigningKeys.Add(h.Backchannel.Key);
                    o.ConfigurationManager=new Microsoft.IdentityModel.Protocols.StaticConfigurationManager<OpenIdConnectConfiguration>(o.Configuration);
                    o.Backchannel=new HttpClient(h.Backchannel);
                });
            });
            await h.App.StartAsync();h.Client=h.App.GetTestClient();h.Client.BaseAddress=new Uri("https://localhost:7443");return h;
        }
        public async ValueTask DisposeAsync() {Client.Dispose();await App.DisposeAsync();Backchannel.Dispose();System.IO.Directory.Delete(Directory,true);}
    }
    internal sealed class Browser(Harness host) {
        readonly Dictionary<string,string> cookies=new();
        public List<string> CookieHeaders {get;}=[];
        string? csrfToken;
        async Task<HttpResponseMessage> Send(HttpRequestMessage request) {
            if(cookies.Count>0) request.Headers.Add("Cookie",string.Join("; ",cookies.Select(k=>k.Key+"="+k.Value)));
            var response=await host.Client.SendAsync(request);
            if(response.Headers.TryGetValues("Set-Cookie",out var headers)) foreach(var header in headers) {
                CookieHeaders.Add(header);var pair=header.Split(';')[0].Split('=',2);if(pair[1].Length==0)cookies.Remove(pair[0]);else cookies[pair[0]]=pair[1];
            }
            return response;
        }
        public Task<HttpResponseMessage> Get(string path)=>Send(new(HttpMethod.Get,path));
        public void CorruptSession() {const string name="__Host-Kanban";var value=cookies[name];cookies[name]=(value[0]=='A'?"B":"A")+value[1..];}
        public async Task<HttpStatusCode> Login(string subject,string? issuer=null,string? audience=null,string? nonceOverride=null,bool tamperState=false,bool expiredToken=false,bool badSignature=false,bool dropCorrelation=false,string? destination=null) {
            var challenge=await Get(destination is null?"/auth/login":"/auth/login?returnUrl="+Uri.EscapeDataString(destination));
            var query=QueryHelpers.ParseQuery(challenge.Headers.Location!.Query);
            Check((!query.TryGetValue("response_mode",out var responseMode) || responseMode=="query") && CookieHeaders.Where(v=>v.StartsWith(".AspNetCore.Correlation.") || v.StartsWith(".AspNetCore.OpenIdConnect.Nonce.")).All(v=>v.Contains("samesite=lax",StringComparison.OrdinalIgnoreCase) && v.Contains("secure",StringComparison.OrdinalIgnoreCase)),"GET callback uses Secure Lax correlation and nonce cookies");
            host.Backchannel.Subject=subject;host.Backchannel.Issuer=issuer??GoogleIdentity.Issuer;host.Backchannel.Audience=audience??"proof-client";
            host.Backchannel.Nonce=nonceOverride??query["nonce"].ToString();
            host.Backchannel.ExpiredToken=expiredToken;host.Backchannel.BadSignature=badSignature;
            if(dropCorrelation) foreach(var name in cookies.Keys.Where(k=>k.StartsWith(".AspNetCore.Correlation.",StringComparison.Ordinal)).ToArray())cookies.Remove(name);
            var state=query["state"].ToString();if(tamperState)state+="x";
            var callback=await Get("/signin-google?code=proof-code&state="+Uri.EscapeDataString(state));
            if(destination is not null)Check(callback.Headers.Location?.OriginalString==destination,"OIDC preserves the requested board path");
            return callback.StatusCode;
        }
        public async Task<HttpResponseMessage> Post(string path,object body,bool csrf=true,string? ifMatch=null) {
            if(csrf && csrfToken is null) {
                var session=await (await Get("/auth/session")).Content.ReadFromJsonAsync<JsonElement>();
                csrfToken=session.GetProperty("csrfToken").GetString();
            }
            var request=new HttpRequestMessage(HttpMethod.Post,path){Content=JsonContent.Create(body,body.GetType())};
            if(ifMatch is not null)request.Headers.Add("If-Match",ifMatch);
            if(csrf)request.Headers.Add("X-CSRF-TOKEN",csrfToken);
            return await Send(request);
        }
        public async Task<HttpResponseMessage> PostForm(string path,Dictionary<string,string> fields,bool csrf=true) {
            if(csrf && csrfToken is null) {
                var session=await (await Get("/auth/session")).Content.ReadFromJsonAsync<JsonElement>();
                csrfToken=session.GetProperty("csrfToken").GetString();
            }
            var request=new HttpRequestMessage(HttpMethod.Post,path){Content=new FormUrlEncodedContent(fields)};
            if(csrf)request.Headers.Add("X-CSRF-TOKEN",csrfToken);
            return await Send(request);
        }
        public async Task<CommandResult> Mutate(string path,Func<string,string,BoardMutation> make) {
            var context=await (await Post("/api/v2/operation-contexts",new{})).Content.ReadFromJsonAsync<JsonElement>();
            var mutation=make(context.GetProperty("operationContext").GetString()!,Guid.NewGuid().ToString("N"));
            var content=mutation switch {
                DeleteCardMutation m=>m.ExpectedContent, RestoreCardMutation m=>m.ExpectedContent,
                AddStatesMutation m=>m.ExpectedAdministration, RemoveStateMutation m=>m.ExpectedAdministration,
                RenameStateMutation m=>m.ExpectedAdministration, ReorderStateMutation m=>m.ExpectedAdministration, _=>null
            };
            var response=await Post(path,mutation,ifMatch:content is null?null:RevisionCodec.StrongTag(content));
            var wire=await response.Content.ReadFromJsonAsync<JsonElement>();
            var outcome=Enum.Parse<Outcome>(wire.GetProperty("outcome").GetString()!.Replace("_","",StringComparison.Ordinal),ignoreCase:true);
            var data=wire.GetProperty("data");
            var payload=data.ValueKind==JsonValueKind.Null?null:JsonSerializer.Serialize(JsonSerializer.Deserialize<MutationData>(data.GetRawText(),JsonSerializerOptions.Web));
            return new(outcome,payload,wire.GetProperty("replayed").GetBoolean(),
                wire.GetProperty("committedAt").ValueKind==JsonValueKind.Null?null:wire.GetProperty("committedAt").GetDateTimeOffset(),
                wire.GetProperty("retainUntil").ValueKind==JsonValueKind.Null?null:wire.GetProperty("retainUntil").GetDateTimeOffset());
        }
    }
    internal sealed class CookieClock:TimeProvider {public DateTimeOffset Utc=DateTimeOffset.UtcNow;public override DateTimeOffset GetUtcNow()=>Utc;}
    internal sealed class GoogleBackchannel:HttpMessageHandler {
        readonly RSA rsa=RSA.Create(2048);
        public RsaSecurityKey Key {get;}
        public string Subject="owner",Issuer=GoogleIdentity.Issuer,Audience="proof-client",Nonce="";
        public bool SawPkce,ExpiredToken,BadSignature;
        public string Email="test@example.test";public bool EmailVerified=true;public string? HostedDomain="example.test";
        public GoogleBackchannel()=>Key=new(rsa){KeyId="test-only"};
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct) {
            if(request.RequestUri!.AbsoluteUri!="https://oauth2.googleapis.com/token")throw new InvalidOperationException("Unexpected backchannel request");
            var form=QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(ct));
            SawPkce=form["code_verifier"].ToString().Length>=43;
            var now=DateTime.UtcNow.AddMinutes(ExpiredToken?-20:0);
            using var untrusted=BadSignature?RSA.Create(2048):null;
            var token=new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor {
                Issuer=Issuer,Audience=Audience,IssuedAt=now,NotBefore=now.AddSeconds(-1),Expires=now.AddMinutes(5),
                Claims=TokenClaims(),
                SigningCredentials=new SigningCredentials(untrusted is null?Key:new RsaSecurityKey(untrusted){KeyId="untrusted"},SecurityAlgorithms.RsaSha256)
            });
            return new(HttpStatusCode.OK){Content=JsonContent.Create(new {access_token="test-access-token",token_type="Bearer",expires_in=300,id_token=token})};
        }
        Dictionary<string,object> TokenClaims(){var claims=new Dictionary<string,object>{{"sub",Subject},{"nonce",Nonce},{"email",Email},{"email_verified",EmailVerified}};if(HostedDomain is not null)claims["hd"]=HostedDomain;return claims;}
        protected override void Dispose(bool disposing) {if(disposing)rsa.Dispose();base.Dispose(disposing);}
    }
}
