using System.Net;
using System.Text;
using Kanban.Application;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace Kanban.Server;

internal static class OAuthEndpoints {
    public static void MapOAuthFoundation(this WebApplication app) {
        MapAdmin<SetAgentStatusMutation>(app,"/api/v2/admin/agents/status");
        MapAdmin<SetClientStatusMutation>(app,"/api/v2/admin/oauth-clients/status");
        MapAdmin<DeleteClientMutation>(app,"/api/v2/admin/oauth-clients/delete");
        MapAdmin<SetPrivateAgentAccessMutation>(app,"/api/v2/agents/access");
        MapAdmin<ProvisionClientMutation>(app,"/api/v2/admin/oauth-clients/provision");
        MapAdmin<RegisterAgentMutation>(app,"/api/v2/admin/agents");
        MapAdmin<RegisterClientMutation>(app,"/api/v2/admin/oauth-clients");
        MapAdmin<RotateCredentialMutation>(app,"/api/v2/admin/credentials/rotate");
        MapAdmin<RevokeCredentialMutation>(app,"/api/v2/admin/credentials/revoke");
        app.MapGet("/api/v2/admin/oauth-clients/{id}",async(string id,HttpContext c,IBoardStore store)=> {
            var actor=GoogleIdentity.Actor(c.User)!;
            return await store.TransactAsync(tx=>tx.IsHumanAdministrator(actor) && tx.ReadOAuthClient(id) is {} client &&
                (client.Confidential || client is {Preauthorized:true,OwnerId:not null}) &&
                (client.OwnerId is null || client.OwnerId==actor.PrincipalId)?client:null,c.RequestAborted) is {} client?Results.Json(client):Results.NotFound();
        }).RequireAuthorization();
        MapAdmin<RevokeDelegationMutation>(app,"/api/v2/admin/delegations/revoke");
        app.MapPost("/oauth/token",Token);
        app.MapPost("/oauth/revoke",Revoke);
        var refreshEnabled=app.Services.GetRequiredService<IRefreshIssuanceGate>().Enabled;
        // Advertise only the active issuance profile; no offline scope or dynamic registration.
        app.MapGet("/.well-known/oauth-authorization-server",()=>Results.Json(new {
            issuer="https://localhost:7443",authorization_endpoint="https://localhost:7443/oauth/authorize",token_endpoint="https://localhost:7443/oauth/token",revocation_endpoint="https://localhost:7443/oauth/revoke",
            grant_types_supported=refreshEnabled?new[]{"authorization_code","client_credentials","refresh_token"}:new[]{"authorization_code","client_credentials"},response_types_supported=new[]{"code"},code_challenge_methods_supported=new[]{"S256"},
            authorization_response_iss_parameter_supported=true,token_endpoint_auth_methods_supported=new[]{"none","client_secret_basic"},
            scopes_supported=new[]{OAuthRules.ReadScope,OAuthRules.WriteScope}
        }));
        app.MapGet("/.well-known/oauth-protected-resource/mcp/v3",()=>Results.Json(new {
            resource="https://localhost:7443/mcp/v3",authorization_servers=new[]{"https://localhost:7443"},bearer_methods_supported=new[]{"header"},
            scopes_supported=new[]{OAuthRules.ReadScope,OAuthRules.WriteScope}
        }));
    }
    static void MapAdmin<T>(WebApplication app,string path)where T:BoardMutation=>app.MapPost(path,async(T request,HttpContext c,OAuthApplication security)=>
        ApplicationResponses.Reply(await security.AdministerAsync(GoogleIdentity.Actor(c.User)!,request,c.RequestAborted))).RequireAuthorization();
    static async Task<IResult> Token(HttpContext context,OAuthApplication security,OAuthDelegation delegation,OAuthRefresh refresh,IRefreshIssuanceGate gate) {
        context.Response.Headers.CacheControl="no-store";context.Response.Headers.Pragma="no-cache";
        var form=await Form(context);
        if(form is null)return Error("invalid_request");
        if(form["grant_type"]=="refresh_token" && gate.Enabled) {
            var auth=Basic(context);
            if(form.ContainsKey("client_secret") || (context.Request.Headers.ContainsKey("Authorization") && auth is null) || (auth is not null && form.TryGetValue("client_id",out var suppliedClient) && suppliedClient!=auth.Value.Id))return InvalidClient(context);
            var id=auth?.Id??form["client_id"].ToString();if(id.Length==0)return InvalidClient(context);
            var rotated=await refresh.RotateAsync(id,auth?.Secret,form["refresh_token"].ToString(),form["resource"].ToString(),form.ContainsKey("scope")?form["scope"].ToString():null,context.RequestAborted);
            if(rotated.Error is not null)return rotated.Error=="invalid_client"?InvalidClient(context):Error(rotated.Error);
            return TokenResponse(rotated.Issued!);
        }
        if(form["grant_type"]=="authorization_code") {
            var basic=Basic(context);
            if(form.ContainsKey("client_secret") || (context.Request.Headers.ContainsKey("Authorization") && basic is null) ||
                (basic is not null && form.TryGetValue("client_id",out var supplied) && supplied!=basic.Value.Id))return InvalidClient(context);
            var clientId=basic?.Id??form["client_id"].ToString();
            if(clientId.Length==0)return InvalidClient(context);
            var exchanged=await delegation.ExchangeAsync(clientId,basic?.Secret,form["code"].ToString(),form["redirect_uri"].ToString(),form["resource"].ToString(),form["code_verifier"].ToString(),context.RequestAborted);
            if(exchanged.Error is not null)return exchanged.Error=="invalid_client"?InvalidClient(context):Error(exchanged.Error);
            return TokenResponse(exchanged.Issued!);
        }
        if(form["grant_type"]!="client_credentials")return Error("unsupported_grant_type");
        var credential=Basic(context);
        if(credential is null || form.ContainsKey("client_secret") || form.ContainsKey("client_id"))return InvalidClient(context);
        if(form["resource"]!="https://localhost:7443/mcp/v3")return Error("invalid_target");
        if(OAuthRules.NormalizeScopes(form["scope"]) is null)return Error("invalid_scope");
        var issued=await security.ClientCredentialsAsync(credential.Value.Id,credential.Value.Secret,form["resource"].ToString(),form["scope"].ToString(),context.RequestAborted);
        return issued is null?InvalidClient(context):TokenResponse(issued);
    }
    static async Task<IResult> Revoke(HttpContext context,OAuthApplication security) {
        context.Response.Headers.CacheControl="no-store";context.Response.Headers.Pragma="no-cache";
        var form=await Form(context);if(form is null || !form.TryGetValue("token",out var token) || token.ToString().Length is <1 or >512)return Error("invalid_request");
        var credential=Basic(context);
        if(form.ContainsKey("client_secret") || (context.Request.Headers.ContainsKey("Authorization") && credential is null) ||
            (credential is not null && form.TryGetValue("client_id",out var supplied) && supplied!=credential.Value.Id))return InvalidClient(context);
        var clientId=credential?.Id??form["client_id"].ToString();
        return clientId.Length>0 && await security.RevokeAsync(clientId,credential?.Secret,token.ToString(),context.RequestAborted)?Results.Ok():InvalidClient(context);
    }
    static async Task<IFormCollection?> Form(HttpContext c) {
        if(!c.Request.HasFormContentType || c.Request.ContentLength is >8192)return null;
        var form=await c.Request.ReadFormAsync(c.RequestAborted);
        return form.Count<=12 && form.All(p=>p.Value.Count==1 && p.Value.ToString().Length<=2048)?form:null;
    }
    static (string Id,string Secret)? Basic(HttpContext c) {
        if(c.Request.Headers.Authorization.Count!=1)return null;
        var header=c.Request.Headers.Authorization.ToString();
        if(!header.StartsWith("Basic ",StringComparison.OrdinalIgnoreCase) || header.Length>2048)return null;
        try {
            var text=new UTF8Encoding(false,true).GetString(Convert.FromBase64String(header[6..]));
            var separator=text.IndexOf(':');if(separator<1)return null;
            return (WebUtility.UrlDecode(text[..separator]),WebUtility.UrlDecode(text[(separator+1)..]));
        }catch(Exception ex)when(ex is FormatException or DecoderFallbackException){return null;}
    }
    static IResult TokenResponse(IssuedAccessToken issued) {
        var response=new Dictionary<string,object>{{"access_token",issued.AccessToken},{"token_type","Bearer"},{"expires_in",issued.ExpiresIn},{"scope",issued.Scope}};
        if(issued.RefreshToken is not null)response["refresh_token"]=issued.RefreshToken;
        return Results.Json(response);
    }
    static IResult InvalidClient(HttpContext c) {c.Response.Headers.WWWAuthenticate="Basic realm=\"Kanban\"";return Error("invalid_client",401);}
    static IResult Error(string error,int status=400)=>Results.Json(new{error},statusCode:status);
}
