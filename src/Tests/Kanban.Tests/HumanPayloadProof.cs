using System.Net.Http.Json;
using System.Text.Json;
using Kanban.Server;
using Browser=PhaseThreeProof.Browser;

internal static class HumanPayloadProof {
    public static async Task RunAsync(PhaseThreeProof.Harness host,OpenApiResponseAssertions contract) {
        contract.NegativeChecks();
        var owner=new Browser(host);await owner.Login("owner");
        async Task<JsonElement> Get(string path,string route)=>await contract.Check(await owner.Get("/api/v2/"+path),"GET","/api/v2/"+route);
        async Task<JsonElement> Write(string route,object fields,string? tag=null,int status=200,Browser? actor=null) {
            actor??=owner;
            var context=await contract.Check(await actor.Post("/api/v2/operation-contexts",new{}),"POST","/api/v2/operation-contexts");
            var input=JsonSerializer.SerializeToElement(fields).EnumerateObject().ToDictionary(p=>p.Name,p=>p.Value);
            input["operationContext"]=context.GetProperty("operationContext");
            input["operationNonce"]=JsonSerializer.SerializeToElement(Guid.NewGuid().ToString("N"));
            return await contract.Check(await actor.Post("/api/v2/"+route,input,ifMatch:tag),"POST","/api/v2/"+route,status);
        }
        await Get("session","session");
        var created=await Write("boards",new{name="Payload acceptance"});
        var board=created.GetProperty("data").GetProperty("board");
        var id=board.GetProperty("id").GetString()!;
        await Get("boards","boards");
        await Get($"boards/{id}/states","boards/{id}/states");
        await Get($"boards/{id}/movements","boards/{id}/movements");
        var columns=(await Get($"boards/{id}/columns","boards/{id}/columns")).GetProperty("columns").EnumerateArray().ToArray();
        var ready=columns.Single(c=>c.GetProperty("kind").GetString()=="Ready");
        var doing=columns.Single(c=>c.GetProperty("kind").GetString()=="Intermediate");
        var readyId=ready.GetProperty("id").GetString()!;
        var doingId=doing.GetProperty("id").GetString()!;
        var card=(await Write("cards",new{boardId=id,columnId=readyId,title="<img src=x onerror=alert(1)>",description="Plain text"})).GetProperty("data").GetProperty("card");
        var cardId=card.GetProperty("id").GetString()!;
        var anchor=(await Write("cards",new{boardId=id,columnId=readyId,title="Priority anchor"})).GetProperty("data").GetProperty("card");
        var original=card;
        card=(await Write("cards/edit",new{cardId,title="Edited acceptance card",description="Saved text",expectedContent=card.GetProperty("contentState")},card.GetProperty("contentIfMatch").GetString())).GetProperty("data").GetProperty("card");
        await Write("cards/edit",new{cardId,title="Stale text",expectedContent=original.GetProperty("contentState")},original.GetProperty("contentIfMatch").GetString(),412);
        card=(await Write("cards/tags",new{cardId,tags=new[]{"field"},expectedMetadata=card.GetProperty("metadata")},card.GetProperty("metadataIfMatch").GetString())).GetProperty("data").GetProperty("card");
        var page=await Get($"columns/{readyId}/cards?limit=1","columns/{id}/cards");
        var cursor=page.GetProperty("nextCursor").GetString()!;
        card=(await Write("cards/rank",new{cardId,anchorId=anchor.GetProperty("id"),before=false,expectedMetadata=card.GetProperty("metadata"),expectedOrder=page.GetProperty("orderRevision")},card.GetProperty("metadataIfMatch").GetString())).GetProperty("data").GetProperty("card");
        await contract.Check(await owner.Get($"/api/v2/columns/{readyId}/cards?limit=1&cursor={Uri.EscapeDataString(cursor)}"),"GET","/api/v2/columns/{id}/cards",409);
        ready=await Get($"columns/{readyId}","columns/{id}");
        doing=await Get($"columns/{doingId}","columns/{id}");
        card=(await Write("cards/move",new{cardId,destinationColumnId=doingId,expectedContent=card.GetProperty("contentState"),expectedSourceOrder=ready.GetProperty("order"),expectedDestinationOrder=doing.GetProperty("order")},card.GetProperty("contentIfMatch").GetString())).GetProperty("data").GetProperty("card");
        await Get($"cards/{cardId}","cards/{id}");
        await Get($"cards/{cardId}/activity","cards/{id}/activity");
        await Get($"cards/{cardId}/history","cards/{id}/history");
        await Get($"boards/{id}/search?q=tag:FIELD","boards/{id}/search");
        foreach(var route in new[]{"agents","agent-boards","admin/accounts","admin/agents","admin/confidential-clients","admin/credentials?clientId=proof-two","admin/behavior"})
            await Get(route,route.Split('?')[0]);
        await Get($"boards/{id}/behavior","boards/{id}/behavior");
        await Get($"admin/boards/{id}/invitations","admin/boards/{id}/invitations");
        // Grant real handler-authenticated fixture users both roles, then prove direct HTTP denial.
        var users=new List<Browser>();
        foreach(var role in new[]{1,2}) {
            var subject="payload-role-"+role;
            var user=new Browser(host);await user.Login(subject);users.Add(user);
            await contract.Check(await user.Get("/api/v2/session"),"GET","/api/v2/session");
            await Write("grants",new{boardId=id,principalId=GoogleIdentity.PrincipalId(GoogleIdentity.Issuer,subject),role,columns=(string[]?)null});
            await contract.Check(await user.Get($"/api/v2/boards/{id}/states"),"GET","/api/v2/boards/{id}/states");
            await contract.Check(await user.Get("/api/v2/admin/accounts"),"GET","/api/v2/admin/accounts",404);
            await Write("admin/cards/delete",new{cardId,expectedContent=card.GetProperty("contentState"),expectedMetadata=card.GetProperty("metadata"),expectedOrder=doing.GetProperty("order")},card.GetProperty("contentIfMatch").GetString(),403,user);
            if(role==1)await Write("cards",new{boardId=id,columnId=readyId,title="Reader denied"},status:403,actor:user);
        }
        await Get($"admin/boards/{id}/members","admin/boards/{id}/members");
        doing=await Get($"columns/{doingId}","columns/{id}");
        card=(await Write("admin/cards/delete",new{cardId,expectedContent=card.GetProperty("contentState"),expectedMetadata=card.GetProperty("metadata"),expectedOrder=doing.GetProperty("order")},card.GetProperty("contentIfMatch").GetString())).GetProperty("data").GetProperty("card");
        await Get($"admin/boards/{id}/deleted-cards","admin/boards/{id}/deleted-cards");
        await Get($"cards/{cardId}/history","cards/{id}/history");
        foreach(var user in users) {
            await contract.Check(await user.Get($"/api/v2/cards/{cardId}/history"),"GET","/api/v2/cards/{id}/history",404);
            await contract.Check(await user.Get($"/api/v2/admin/boards/{id}/deleted-cards"),"GET","/api/v2/admin/boards/{id}/deleted-cards",404);
        }
        doing=await Get($"columns/{doingId}","columns/{id}");
        await Write("admin/cards/restore",new{cardId,destinationColumnId=doingId,expectedContent=card.GetProperty("contentState"),expectedMetadata=card.GetProperty("metadata"),expectedOrder=doing.GetProperty("order")},card.GetProperty("contentIfMatch").GetString());
        Console.WriteLine("PASS actual HTTP payload schemas, conditional card workflow, stale pagination and Reader/Contributor deleted-history denial");
    }
}
