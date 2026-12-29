using Kanban.Application;
namespace Kanban.Server;

internal static class BoardQueryEndpoints {
    public static void MapBoardQueries(this WebApplication app,string origin) {
        app.MapGet("/api/v2/boards/{id}/movements",async(string id,string? cursor,HttpContext c,BoardApplication boards)=> {
            c.Response.Headers.CacheControl="no-store";
            var page=await boards.BoardMovementsAsync(GoogleIdentity.Actor(c.User)!,id,cursor,c.RequestAborted);
            return page.Outcome==Outcome.PermissionDenied?Results.NotFound():Results.Json(
                new{outcome=Wire(page.Outcome),page.Moves,page.Cursor},statusCode:Status(page.Outcome));
        }).RequireAuthorization();
        app.MapGet("/api/v2/admin/behavior",async(HttpContext c,BoardApplication boards)=>
            await boards.ReadBehaviorAsync(GoogleIdentity.Actor(c.User)!,null,c.RequestAborted) is {} settings?Results.Json(settings):Results.NotFound()).RequireAuthorization();
        app.MapGet("/api/v2/boards/{id}/behavior",async(string id,HttpContext c,BoardApplication boards)=>
            await boards.ReadBehaviorAsync(GoogleIdentity.Actor(c.User)!,id,c.RequestAborted) is {} settings?Results.Json(settings):Results.NotFound()).RequireAuthorization();
        app.MapGet("/api/v2/boards/{id}/states",async(string id,HttpContext c,BoardApplication boards)=> {
            var settings=await boards.ReadStateSettingsAsync(GoogleIdentity.Actor(c.User)!,id,c.RequestAborted);
            return settings is null?Results.NotFound():Results.Json(new {
                boardUrl=origin+"/boards/"+settings.Board.Id,settings.Board,settings.Columns,settings.CanOrganize,settings.CanChangeList,settings.CanRenameBoard,settings.CanManageDeletedCards,canViewMembers=settings.CanViewMembers,
                mcpServerUrl=OAuthRules.Resource,codexCallback=OAuthRules.CodexCallback
            });
        }).RequireAuthorization();
        app.MapGet("/api/v2/boards/{id}/search",async(string id,string? q,string[]? tag,string[]? column,bool? includeDone,int? limit,string? cursor,HttpContext c,BoardSearch search)=> {
            var page=await search.ReadAsync(GoogleIdentity.Actor(c.User)!,id,new(q??"",tag,column,includeDone??false),limit??50,cursor,c.RequestAborted);
            return page.Outcome==Outcome.PermissionDenied?Results.NotFound():Results.Json(new{outcome=Wire(page.Outcome),page.Cards,page.NextCursor},statusCode:Status(page.Outcome));
        }).RequireAuthorization();
        app.MapGet("/api/v2/boards",async(int? limit,string? cursor,HttpContext c,BoardApplication boards)=> {
            var page=await boards.ListBoardsAsync(GoogleIdentity.Actor(c.User)!,limit??50,cursor,c.RequestAborted);
            return Results.Json(new {outcome=Wire(page.Outcome),page.Boards,page.NextCursor,page.CanCreateBoard},statusCode:Status(page.Outcome));
        }).RequireAuthorization();
        app.MapGet("/api/v2/boards/{id}/columns",async(string id,HttpContext c,BoardApplication boards)=> {
            var columns=await boards.ListColumnsAsync(GoogleIdentity.Actor(c.User)!,id,c.RequestAborted);
            return columns.Length==0?Results.NotFound():Results.Json(new{columns});
        }).RequireAuthorization();
        app.MapGet("/api/v2/agents",async(int? limit,string? cursor,HttpContext c,BoardApplication boards)=> {
            c.Response.Headers.CacheControl="no-store";
            var page=await boards.ListOwnedClientsAsync(GoogleIdentity.Actor(c.User)!,limit??50,cursor,c.RequestAborted);
            return Results.Json(new{outcome=Wire(page.Outcome),page.Entries,page.NextCursor},statusCode:Status(page.Outcome));
        }).RequireAuthorization();
        app.MapGet("/api/v2/agent-boards",async(int? limit,string? cursor,HttpContext c,BoardApplication boards)=> {
            c.Response.Headers.CacheControl="no-store";
            var page=await boards.ListAgentBoardsAsync(GoogleIdentity.Actor(c.User)!,limit??50,cursor,c.RequestAborted);
            return Results.Json(new{outcome=Wire(page.Outcome),page.Entries,page.NextCursor},statusCode:Status(page.Outcome));
        }).RequireAuthorization();
        app.MapGet("/api/v2/admin/confidential-clients",(int? limit,string? cursor,HttpContext c,BoardApplication boards)=>
            DirectoryResponse(c,boards.ListConfidentialClientsAsync(GoogleIdentity.Actor(c.User)!,limit??50,cursor,c.RequestAborted))).RequireAuthorization();
        app.MapGet("/api/v2/admin/credentials",(string clientId,int? limit,string? cursor,HttpContext c,BoardApplication boards)=>
            DirectoryResponse(c,boards.ListCredentialsAsync(GoogleIdentity.Actor(c.User)!,clientId,limit??50,cursor,c.RequestAborted))).RequireAuthorization();
        app.MapGet("/api/v2/admin/agents",(int? limit,string? cursor,HttpContext c,BoardApplication boards)=>
            DirectoryResponse(c,boards.ListAgentsAsync(GoogleIdentity.Actor(c.User)!,limit??50,cursor,c.RequestAborted))).RequireAuthorization();
        app.MapGet("/api/v2/admin/accounts",(int? limit,string? cursor,HttpContext c,BoardApplication boards)=>
            DirectoryResponse(c,boards.ListAccountsAsync(GoogleIdentity.Actor(c.User)!,limit??50,cursor,c.RequestAborted))).RequireAuthorization();
        app.MapGet("/api/v2/admin/boards/{id}/members",async(string id,int? limit,string? cursor,HttpContext c,BoardApplication boards)=> {
            c.Response.Headers.CacheControl="no-store";
            var page=await boards.ListMembersAsync(GoogleIdentity.Actor(c.User)!,id,limit??50,cursor,c.RequestAborted);
            return page.Outcome==Outcome.PermissionDenied?Results.NotFound():Results.Json(
                new{outcome=Wire(page.Outcome),page.Entries,page.NextCursor},statusCode:Status(page.Outcome));
        }).RequireAuthorization();
        app.MapGet("/api/v2/admin/boards/{id}/deleted-cards",async(string id,string? cursor,HttpContext c,BoardApplication boards)=> {
            var page=await boards.ListDeletedCardsAsync(GoogleIdentity.Actor(c.User)!,id,cursor,c.RequestAborted);
            return page.Outcome==Outcome.PermissionDenied?Results.NotFound():Results.Json(
                new{outcome=Wire(page.Outcome),page.Entries,page.NextCursor},statusCode:Status(page.Outcome));
        }).RequireAuthorization();
        app.MapGet("/api/v2/cards/{id}/history",async(string id,string? cursor,HttpContext c,BoardApplication boards)=> {
            var page=await boards.CardHistoryAsync(GoogleIdentity.Actor(c.User)!,id,cursor,c.RequestAborted);
            return page.Outcome==Outcome.PermissionDenied?Results.NotFound():Results.Json(
                new{outcome=Wire(page.Outcome),page.Entries,page.NextCursor},statusCode:Status(page.Outcome));
        }).RequireAuthorization();
        app.MapGet("/api/v2/cards/{id}/activity",async(string id,HttpContext c,BoardApplication boards)=>
            await boards.ReadCardActivityAsync(GoogleIdentity.Actor(c.User)!,id,c.RequestAborted) is {} activity?Results.Json(activity):Results.NotFound()).RequireAuthorization();
        app.MapGet("/api/v2/cards/{id}",async(string id,HttpContext c,BoardApplication boards)=>
            await boards.ReadCardAsync(GoogleIdentity.Actor(c.User)!,id,ct:c.RequestAborted) is {} card?Results.Json(card):Results.NotFound()).RequireAuthorization();
        app.MapGet("/api/v2/columns/{id}",async(string id,HttpContext c,BoardApplication boards)=>
            await boards.ReadColumnAsync(GoogleIdentity.Actor(c.User)!,id,c.RequestAborted) is {} column?Results.Json(column):Results.NotFound()).RequireAuthorization();
        app.MapGet("/api/v2/columns/{id}/cards",async(string id,int? limit,string? cursor,bool? includeHidden,HttpContext c,BoardApplication boards)=> {
            var page=await boards.ListCardsAsync(GoogleIdentity.Actor(c.User)!,id,limit??50,cursor,c.RequestAborted,includeHidden??false);
            return page.Outcome==Outcome.PermissionDenied?Results.NotFound():Results.Json(new{outcome=Wire(page.Outcome),page.Cards,page.NextCursor,page.OrderRevision,page.HiddenCount},statusCode:Status(page.Outcome));
        }).RequireAuthorization();
    }
    static string Wire(Outcome value)=>System.Text.Json.JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString());
    static async Task<IResult> DirectoryResponse<T>(HttpContext c,Task<IdentityPage<T>> query) {
        c.Response.Headers.CacheControl="no-store";
        var page=await query;
        return page.Outcome==Outcome.PermissionDenied?Results.NotFound():Results.Json(
            new{outcome=Wire(page.Outcome),page.Entries,page.NextCursor},statusCode:Status(page.Outcome));
    }
    static int Status(Outcome value)=>value switch{Outcome.Success=>200,Outcome.InvalidInput=>400,Outcome.StalePrecondition=>409,_=>503};
}
