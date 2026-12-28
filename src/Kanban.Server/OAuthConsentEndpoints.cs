using Kanban.Application;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.WebUtilities;
namespace Kanban.Server;

internal static class OAuthConsentEndpoints {
    public static void MapOAuthConsent(this WebApplication app) {
        app.MapGet("/oauth/authorize",async(HttpContext c,OAuthDelegation delegation)=> {
            var q=c.Request.Query;
            if(q.Count>16 || q.Any(p=>p.Value.Count!=1 || p.Value.ToString().Length>2048))return Results.BadRequest(new{error="invalid_request"});
            var result=await delegation.BeginAsync(new(q["client_id"].ToString(),q["redirect_uri"].ToString(),q["resource"].ToString(),q["scope"].ToString(),
                q["response_type"].ToString(),q["code_challenge"].ToString(),q["code_challenge_method"].ToString(),q["state"].ToString()),c.RequestAborted);
            if(result.Error is not null)return result.SafeRedirect is null?Results.BadRequest(new{error=result.Error}):Redirect(result.SafeRedirect,result.State,result.Error,null);
            var continuation="/oauth/consent?id="+Uri.EscapeDataString(result.Continuation!);
            return GoogleIdentity.Actor(c.User) is null?Results.Challenge(new AuthenticationProperties{RedirectUri=continuation},["Google"]):Results.Redirect(continuation);
        });
        app.MapGet("/oauth/consent",async(string id,HttpContext c,OAuthDelegation delegation)=> {
            var view=await delegation.InspectAsync(GoogleIdentity.Actor(c.User)!,id,c.RequestAborted);
            if(view.Error is not null)return Results.BadRequest(new{error=view.Error});
            if(view.Boards is not {Length:>0}) {
                var denied=await delegation.ApproveAsync(GoogleIdentity.Actor(c.User)!,id,[],false,view.Review!,c.RequestAborted);
                return denied.RedirectUri is null?Results.BadRequest(new{error=denied.Error??"invalid_request"}):Redirect(denied.RedirectUri,denied.State,denied.Error,null);
            }
            var selection=view.Boards.Select(board=>new ConsentSelection(board.Board.Id,board.MaximumRole)).ToArray();
            var approved=await delegation.ApproveAsync(GoogleIdentity.Actor(c.User)!,id,selection,true,view.Review!,c.RequestAborted);
            return approved.RedirectUri is null?Results.BadRequest(new{error=approved.Error??"invalid_request"}):Redirect(approved.RedirectUri,approved.State,approved.Error,approved.Code);
        }).RequireAuthorization();
    }
    static IResult Redirect(string uri,string? state,string? error,string? code)=>Results.Redirect(QueryHelpers.AddQueryString(uri,new Dictionary<string,string?> {
        ["iss"]="https://localhost:7443",["state"]=state,[error is null?"code":"error"]=error??code
    }));
}
