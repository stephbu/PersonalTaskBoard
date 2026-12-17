using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Kanban.Application;
using Microsoft.AspNetCore.Antiforgery;
namespace Kanban.Server;

internal static class AgentSetupEndpoints {
    static string Html(string value)=>HtmlEncoder.Default.Encode(value);
    public static void MapAgentSetup(this WebApplication app) {
        app.MapGet("/setup/agent",async(HttpContext c,IBoardStore store,MutationPipeline pipeline,IAntiforgery csrf)=> {
            var actor=GoogleIdentity.Actor(c.User)!;
            var boards=await store.TransactAsync(tx=>tx.IsHumanAdministrator(actor)?tx.ListBoards(actor,"",200).ToArray():null,c.RequestAborted);
            if(boards is null)return Results.StatusCode(403);
            if(boards.Length==0)return Results.Content("<!doctype html><html><title>Agent setup</title><p>Create your initial board first.</p><a href='/setup'>Board setup</a></html>","text/html; charset=utf-8");
            var tokens=csrf.GetAndStoreTokens(c);var envelope=await pipeline.IssueAsync(actor,TimeSpan.FromHours(24),c.RequestAborted);
            var text=new StringBuilder("<!doctype html><html><title>Register agent client</title><h1>Register agent client</h1><p>This creates a separate agent identity with access to one selected board. It does not inherit your installation Admin rights.</p><p>Resource: <code>https://localhost:7443/mcp/v2</code></p>");
            text.Append("<form method='post' action='/setup/agent'><input type='hidden' name='").Append(tokens.FormFieldName).Append("' value='").Append(Html(tokens.RequestToken!)).Append("'>")
                .Append("<input type='hidden' name='OperationContext' value='").Append(Html(envelope)).Append("'><input type='hidden' name='OperationNonce' value='").Append(Guid.NewGuid().ToString("N")).Append("'>")
                .Append("<p><label>Agent name <input name='Name' value='Codex CLI' maxlength='200' required></label></p><p><label>Client ID <input name='ClientId' value='codex-local' maxlength='200' required></label></p><p><label>Board <select name='BoardId'>");
            foreach(var board in boards)text.Append("<option value='").Append(Html(board.Id)).Append("'>").Append(Html(board.Name)).Append("</option>");
            text.Append("</select></label></p><p><label>Permission <select name='Role'><option value='Reader'>Read</option><option value='Contributor'>Contribute</option></select></label></p>")
                .Append("<p><label>Exact callback <input name='Callback' value='http://127.0.0.1:7444/callback' size='48' required></label></p>")
                .Append("<p><label><input type='checkbox' name='Confidential' value='true'> Workload credential (generates a secret; leave unchecked for Codex browser authorization)</label></p>")
                .Append("<button>Register client and grant board access</button></form></html>");
            return Results.Content(text.ToString(),"text/html; charset=utf-8");
        }).RequireAuthorization();
        app.MapPost("/setup/agent",async(HttpContext c,OAuthApplication security)=> {
            var form=await c.Request.ReadFormAsync(c.RequestAborted);
            if(!Enum.TryParse<BoardRole>(form["Role"].ToString(),out var role) || form.Any(f=>f.Value.Count!=1))return Results.BadRequest();
            var result=await security.AdministerAsync(GoogleIdentity.Actor(c.User)!,new ProvisionClientMutation(form["OperationContext"].ToString(),form["OperationNonce"].ToString(),form["ClientId"].ToString(),form["Name"].ToString(),
                form["BoardId"].ToString(),role,form["Confidential"]=="true",[new(form["Callback"].ToString())]),c.RequestAborted);
            if(result.Outcome!=Outcome.Success)return ApplicationResponses.Reply(result);
            var data=JsonSerializer.Deserialize<MutationData>(result.Payload!)!.Security!;
            var text="<!doctype html><html><title>Agent registered</title><h1>Agent registered</h1><p>Client ID: <code>"+Html(data.Client!.Id)+"</code></p><p>Agent identity: <code>"+Html(data.PrincipalId!)+"</code></p>";
            if(data.IssuedCredential is {} credential)text+="<p>Save this new secret securely. It is shown only for this issuance:</p><code>"+Html(credential.Secret)+"</code>";
            return Results.Content(text+"<p>Board access is limited to the permission you selected. Browser authorization still requires explicit consent.</p></html>","text/html; charset=utf-8");
        }).RequireAuthorization();
    }
}
