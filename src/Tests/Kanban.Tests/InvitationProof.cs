using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kanban.Application;
using Kanban.Server;
using Microsoft.Extensions.DependencyInjection;
using Browser=PhaseThreeProof.Browser;

internal static class InvitationProof {
    static void Check(bool condition,string name) {
        if(!condition)throw new Exception("Invitation: "+name);
        Console.WriteLine("PASS Invitation "+name);
    }
    static async Task<string> Context(Browser user) {
        using var response=await user.Post("/api/v1/operation-contexts",new{});
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("operationContext").GetString()!;
    }
    static string Nonce()=>Guid.NewGuid().ToString("N");
    static string Token(string url)=>new Uri(url).Fragment["#invite=".Length..];
    static async Task<JsonElement> Success(HttpResponseMessage response) {
        using(response) {
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<JsonElement>();
        }
    }
    public static async Task RunAsync() {
        await using var host=await PhaseThreeProof.Harness.Start("owner",checkTls:false);
        var admin=new Browser(host);
        await admin.Login("owner");
        var board=await admin.Mutate("/api/v1/setup",(e,n)=>new SetupBoardMutation(e,n,"Trails"));
        var boardId=JsonSerializer.Deserialize<MutationData>(board.Payload!)!.Board!.Id;
        const string email="recipient@example.test";
        const string create="/api/v1/admin/invitations",accept="/api/v1/invitations/accept",preview="/api/v1/invitations/preview";
        var list=$"/api/v1/admin/boards/{boardId}/invitations";
        async Task<Browser> Login(string subject,string address,bool verified=true) {
            host.Backchannel.Email=address;host.Backchannel.EmailVerified=verified;
            var user=new Browser(host);await user.Login(subject);return user;
        }
        var other=await Login("other","wrong@example.test");
        var unverified=await Login("unverified",email,false);
        var recipient=await Login("recipient",email);
        var request=new {operationContext=await Context(admin),operationNonce=Nonce(),boardId,email};
        Check((await admin.Post(create,request,csrf:false)).StatusCode==HttpStatusCode.BadRequest,"issue requires CSRF");
        Check((await other.Post(create,request with {operationContext=await Context(other)})).StatusCode==HttpStatusCode.Forbidden &&
              (await other.Get(list)).StatusCode==HttpStatusCode.NotFound,"non-Admin cannot issue or list");
        var issued=await Success(await admin.Post(create,request));
        var link=issued.GetProperty("data").GetProperty("invitation");
        var token=Token(link.GetProperty("url").GetString()!);
        Check(link.GetProperty("expiresAt").GetDateTimeOffset()-issued.GetProperty("committedAt").GetDateTimeOffset()==TimeSpan.FromDays(7),
            "default seven-day lifetime");
        var retry=await Success(await admin.Post(create,request));
        Check(retry.GetProperty("replayed").GetBoolean()&&retry.GetProperty("data").GetProperty("invitation").GetProperty("url").GetString()==link.GetProperty("url").GetString(),"same issuance replay");
        await Success(await admin.Post(create,request with {operationNonce=Nonce()}));
        var pending=(await Success(await admin.Get(list))).GetProperty("entries").EnumerateArray().Single();
        Check(pending.GetProperty("role").GetInt32()==1 && !pending.TryGetProperty("url",out _),"one pending Reader, no link in list");
        foreach(var denied in new[]{other,unverified}) {
            Check((await denied.Post(preview,new{token})).StatusCode==HttpStatusCode.NotFound &&
                (await denied.Post(accept,new{token,email,operationContext=await Context(denied),operationNonce=Nonce()})).StatusCode==HttpStatusCode.Forbidden,
                "wrong or unverified Google email denied despite supplied email");
        }
        Check((await recipient.Post(preview,new{token="x"+token})).StatusCode==HttpStatusCode.NotFound,"tampering denied");
        Check((await Success(await recipient.Post(preview,new{token}))).GetProperty("boardName").GetString()=="Trails","verified recipient previews without joining");
        var redeem=new{token,operationContext=await Context(recipient),operationNonce=Nonce()};
        var joined=await Success(await recipient.Post(accept,redeem));
        Check(joined.GetProperty("data").GetProperty("grant").GetProperty("principalId").GetString()==GoogleIdentity.PrincipalId(GoogleIdentity.Issuer,"recipient") &&
             (await Success(await admin.Get(list))).GetProperty("entries").GetArrayLength()==0,"binds stable identity and removes pending entry");
        Check((await Success(await recipient.Post(accept,redeem))).GetProperty("replayed").GetBoolean() &&
              (await recipient.Post(accept,redeem with {operationNonce=Nonce()})).StatusCode==HttpStatusCode.Conflict,"replay but no second redemption");
        var another=await Success(await admin.Post(create,new InviteMember(await Context(admin),Nonce(),boardId,email,BoardRole.Contributor)));
        var second=Token(another.GetProperty("data").GetProperty("invitation").GetProperty("url").GetString()!);
        Check((await recipient.Post(accept,redeem with {token=second,operationNonce=Nonce()})).StatusCode==HttpStatusCode.Conflict,"existing Reader cannot silently upgrade");
        var current=(await Success(await admin.Get(list))).GetProperty("entries")[0];
        var revision=current.GetProperty("administration").Deserialize<Revision>(JsonSerializerOptions.Web);
        await Success(await admin.Post(create+"/cancel",new CancelInvitation(await Context(admin),Nonce(),boardId,revision)));
        Check((await admin.Post(create,new InviteMember(await Context(admin),Nonce(),boardId,email,BoardRole.Contributor,revision))).StatusCode==HttpStatusCode.PreconditionFailed,
            "stale Show link cannot recreate a canceled invitation");
        await Storage(host.App.Services.GetRequiredService<IInvitationProtector>());
    }
    static async Task Storage(IInvitationProtector protector) {
        using var f=new PhaseOneProof.Fixture();
        var (board,_)=await f.Board();
        var service=new BoardInvitations(f.Store.Transactions,f.Pipeline,protector);
        const string address="member@example.test";
        async Task<string> Issue(){
            var result=await service.Issue(f.Owner,new(await f.Context(),Nonce(),board.Id,address),"https://localhost:7443",TimeSpan.FromDays(7));
            return Token(JsonSerializer.Deserialize<MutationData>(result.Payload!)!.Invitation!.Url);
        }
        var a=new PhaseOneProof.Actor("first",true,"a");
        var b=new PhaseOneProof.Actor("second",true,"b");
        f.Identity(a.PrincipalId);f.Identity(b.PrincipalId);
        var token=await Issue();
        f.Clock.Utc=f.Clock.Utc.AddDays(7);
        Check((await service.Accept(a,address,new(await f.Context(a),Nonce(),token))).Outcome==Outcome.OperationExpired,"expiry boundary");
        token=await Issue();
        var ca=await f.Context(a);var cb=await f.Context(b);
        using var gate=new Barrier(2);
        Task<CommandResult> Join(PhaseOneProof.Actor actor,string context)=>Task.Run(async()=>{
            gate.SignalAndWait(TimeSpan.FromSeconds(5));
            return await service.Accept(actor,address,new(context,Nonce(),token));
        });
        var results=await Task.WhenAll(Join(a,ca),Join(b,cb));
        Check(results.Count(r=>r.Outcome==Outcome.Success)==1 && results.Count(r=>r.Outcome==Outcome.OperationConflict)==1 &&
              f.Number("SELECT COUNT(*) FROM BoardGrants WHERE PrincipalId IN ('first','second')")==1,
              "two competing subjects, one SQLite grant");
    }
}
