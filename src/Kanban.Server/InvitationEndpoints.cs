using System.Security.Cryptography;
using System.Text.Json;
using Kanban.Application;
using Microsoft.AspNetCore.DataProtection;

namespace Kanban.Server;

internal sealed class InvitationProtector(IDataProtectionProvider provider):IInvitationProtector {
    readonly IDataProtector protector=provider.CreateProtector("PersonalTaskBoard.BoardInvitation.v1");
    readonly IDataProtector receipts=provider.CreateProtector("PersonalTaskBoard.InvitationReceipt.v1");
    public string SealReceipt(InvitationTicket ticket)=>receipts.Protect(JsonSerializer.Serialize(ticket));
    public InvitationTicket ReadReceipt(string receipt)=>JsonSerializer.Deserialize<InvitationTicket>(receipts.Unprotect(receipt))
        ??throw new InvalidOperationException("Invalid invitation receipt");
    public string Protect(InvitationTicket ticket)=>protector.Protect(JsonSerializer.Serialize(ticket));
    public InvitationTicket? Read(string token) {
        try {return JsonSerializer.Deserialize<InvitationTicket>(protector.Unprotect(token));}
        catch(Exception ex) when(ex is CryptographicException or FormatException or JsonException){return null;}
    }
}

internal static class InvitationEndpoints {
    internal sealed record PreviewRequest(string Token);
    public static void MapInvitations(this WebApplication app,string origin) {
        var days=app.Configuration.GetValue("Invitations:LifetimeDays",7);
        if(days is <1 or >365)throw new InvalidOperationException("Invitation lifetime must be between 1 and 365 days.");
        app.MapGet("/api/v1/admin/boards/{id}/invitations",async(string id,HttpContext c,BoardInvitations invitations)=>{
            c.Response.Headers.CacheControl="no-store";
            var entries=await invitations.List(GoogleIdentity.Actor(c.User)!,id,c.RequestAborted);
            return entries is null?Results.NotFound():Results.Json(new{entries});
        }).RequireAuthorization();
        app.MapPost("/api/v1/admin/invitations/cancel",async(CancelInvitation request,HttpContext c,BoardInvitations invitations)=>
            ApplicationResponses.Reply(await invitations.Cancel(GoogleIdentity.Actor(c.User)!,request,c.RequestAborted))).RequireAuthorization();
        app.MapPost("/api/v1/admin/invitations",async(InviteMember request,HttpContext c,BoardInvitations invitations)=>{
            c.Response.Headers.CacheControl="no-store";
            return ApplicationResponses.Reply(await invitations.Issue(GoogleIdentity.Actor(c.User)!,request,origin,
                TimeSpan.FromDays(days),c.RequestAborted));
        }).RequireAuthorization();
        app.MapPost("/api/v1/invitations/preview",async(PreviewRequest request,HttpContext c,BoardInvitations invitations)=>{
            c.Response.Headers.CacheControl="no-store";
            var preview=await invitations.Preview(GoogleIdentity.Actor(c.User)!,c.User.Identity?.Name,request.Token,c.RequestAborted);
            return preview is null?Results.NotFound():Results.Json(preview);
        }).RequireAuthorization();
        app.MapPost("/api/v1/invitations/accept",async(AcceptInvitation request,HttpContext c,BoardInvitations invitations)=>{
            c.Response.Headers.CacheControl="no-store";
            return ApplicationResponses.Reply(await invitations.Accept(GoogleIdentity.Actor(c.User)!,c.User.Identity?.Name,
                request,c.RequestAborted));
        }).RequireAuthorization();
    }
}
