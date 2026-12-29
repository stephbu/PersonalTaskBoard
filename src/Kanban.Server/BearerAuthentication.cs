using System.Security.Claims;
using System.Text.Encodings.Web;
using Kanban.Application;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Kanban.Server;

internal sealed record BearerActor(string PrincipalId,TokenBinding Authorization):IAuthenticatedActor {
    public bool IsDirectHuman=>false;
    public string? HumanSessionId=>null;
    public WorkerBinding? Worker=>null;
    public static BearerActor From(HttpContext context) {
        if(context.User.Identity?.AuthenticationType!=BearerAuthentication.SchemeName || context.User.FindFirst("kanban:token-hash")?.Value is not {} hash ||
            context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value is not {} principal)throw new UnauthorizedAccessException();
        return new(principal,new(hash));
    }
}
internal sealed class BearerAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options,ILoggerFactory logger,UrlEncoder encoder,IBoardStore store)
    :AuthenticationHandler<AuthenticationSchemeOptions>(options,logger,encoder) {
    public const string SchemeName="KanbanBearer";
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync() {
        if(!Request.Headers.TryGetValue("Authorization",out var headers))return AuthenticateResult.NoResult();
        if(headers.Count!=1 || !headers.ToString().StartsWith("Bearer ",StringComparison.OrdinalIgnoreCase))return AuthenticateResult.Fail("Invalid bearer credential");
        var token=headers.ToString()[7..];
        if(token.Length!=43 || token.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c is not '-' and not '_'))return AuthenticateResult.Fail("Invalid bearer credential");
        var hash=OAuthRules.AccessTokenHash(token);
        var actor=await store.TransactAsync<BearerActor?>(tx=> {
            var stored=tx.ReadAccessToken(hash);
            if(stored is null)return null;
            var candidate=new BearerActor(stored.PrincipalId,new(hash));
            return tx.IsActorActive(candidate)?candidate:null;
        },Context.RequestAborted);
        if(actor is null)return AuthenticateResult.Fail("Invalid bearer credential");
        var principal=new ClaimsPrincipal(new ClaimsIdentity([new(ClaimTypes.NameIdentifier,actor.PrincipalId),new("kanban:token-hash",hash)],SchemeName));
        return AuthenticateResult.Success(new AuthenticationTicket(principal,SchemeName));
    }
    protected override Task HandleChallengeAsync(AuthenticationProperties properties) {
        Response.StatusCode=401;
        Response.Headers.WWWAuthenticate="Bearer resource_metadata=\"https://localhost:7443/.well-known/oauth-protected-resource/mcp/v3\", scope=\"kanban.read kanban.write\"";
        return Task.CompletedTask;
    }
}
