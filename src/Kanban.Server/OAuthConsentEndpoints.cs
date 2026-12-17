using System.Text;
using System.Text.Encodings.Web;
using Kanban.Application;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.WebUtilities;
namespace Kanban.Server;

internal static class OAuthConsentEndpoints {
    static string Html(string value)=>HtmlEncoder.Default.Encode(value);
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
        app.MapGet("/oauth/consent",async(string id,HttpContext c,OAuthDelegation delegation,IAntiforgery csrf)=> {
            var view=await delegation.InspectAsync(GoogleIdentity.Actor(c.User)!,id,c.RequestAborted);
            if(view.Error is not null)return Results.BadRequest(new{error=view.Error});
            var callback=new Uri(view.Pending!.RedirectUri);
            var callbackOrigin=new UriBuilder(callback.Scheme,callback.IdnHost,callback.IsDefaultPort?-1:callback.Port).Uri.GetLeftPart(UriPartial.Authority);
            c.Response.Headers.ContentSecurityPolicy="default-src 'none'; form-action 'self' "+callbackOrigin+"; frame-ancestors 'none'; base-uri 'none'";
            var tokens=csrf.GetAndStoreTokens(c);
            var text=new StringBuilder("<!doctype html><html><title>Allow agent access</title><h1>Allow agent access</h1>");
            text.Append("<p>").Append(Html(view.Client!.Name)).Append(" requests access as a separate agent identity.</p><p>Choose boards and permissions. Only their currently permitted columns are included. Future expansion requires new consent.</p>");
            if(view.Pending.RefreshAllowed)text.Append("<p>This connection may renew access until it is revoked or inactive for ").Append((int)c.RequestServices.GetRequiredService<OAuthTimingPolicy>().RefreshIdle.TotalDays).Append(" days.</p>");
            else text.Append("<p>This approval currently issues short-lived access only.</p>");
            text.Append("<form method='post' action='/oauth/consent'><input type='hidden' name='id' value='").Append(Html(id)).Append("'><input type='hidden' name='review' value='").Append(Html(view.Review!)).Append("'><input type='hidden' name='")
                .Append(tokens.FormFieldName).Append("' value='").Append(Html(tokens.RequestToken!)).Append("'>");
            foreach(var board in view.Boards!) {
                text.Append("<p><label><input type='checkbox' name='board' value='").Append(Html(board.Board.Id)).Append("'> ").Append(Html(board.Board.Name)).Append("</label> <select aria-label='Permission for ")
                    .Append(Html(board.Board.Name)).Append("' name='role_").Append(Html(board.Board.Id)).Append("'><option value='Reader'>Read</option>");
                if(board.MaximumRole==BoardRole.Contributor)text.Append("<option value='Contributor'>Contribute</option>");
                text.Append("</select></p>");
            }
            text.Append("<button name='decision' value='approve'>Allow selected boards</button><button name='decision' value='deny'>Deny</button></form></html>");
            return Results.Content(text.ToString(),"text/html; charset=utf-8");
        }).RequireAuthorization();
        app.MapPost("/oauth/consent",async(HttpContext c,OAuthDelegation delegation,IAntiforgery csrf)=> {
            try {await csrf.ValidateRequestAsync(c);}catch(AntiforgeryValidationException){return Results.BadRequest(new{error="invalid_request"});}
            var form=await c.Request.ReadFormAsync(c.RequestAborted);
            if(form["id"].Count!=1 || form["review"].Count!=1 || form["decision"].Count!=1 || form["board"].Count>200)return Results.BadRequest(new{error="invalid_request"});
            var selection=new List<ConsentSelection>();
            foreach(var board in form["board"]) {
                if(board is null || form["role_"+board].Count!=1 || !Enum.TryParse<BoardRole>(form["role_"+board].ToString(),out var role))return Results.BadRequest(new{error="invalid_request"});
                selection.Add(new(board,role));
            }
            if(form["decision"].ToString() is not ("approve" or "deny"))return Results.BadRequest(new{error="invalid_request"});
            var result=await delegation.ApproveAsync(GoogleIdentity.Actor(c.User)!,form["id"].ToString(),selection.ToArray(),form["decision"]=="approve",form["review"].ToString(),c.RequestAborted);
            return result.RedirectUri is null?Results.BadRequest(new{error=result.Error??"invalid_request"}):Redirect(result.RedirectUri,result.State,result.Error,result.Code);
        }).RequireAuthorization();
    }
    static IResult Redirect(string uri,string? state,string? error,string? code)=>Results.Redirect(QueryHelpers.AddQueryString(uri,new Dictionary<string,string?> {
        ["iss"]="https://localhost:7443",["state"]=state,[error is null?"code":"error"]=error??code
    }));
}
