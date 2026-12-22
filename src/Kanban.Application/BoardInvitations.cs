using System.Net.Mail;
using System.Text.Json;

namespace Kanban.Application;

public sealed record InviteMember(string OperationContext,string OperationNonce,string BoardId,string Email,
    BoardRole Role=BoardRole.Reader,Revision? ExpectedAdministration=null);
public sealed record InvitationPreview(string BoardName,BoardRole Role,DateTimeOffset ExpiresAt);
public sealed record AcceptInvitation(string OperationContext,string OperationNonce,string Token);
public sealed record CancelInvitation(string OperationContext,string OperationNonce,string BoardId,Revision? ExpectedAdministration);
public sealed record InvitationLink(string Url,DateTimeOffset ExpiresAt);
public sealed record InvitationTicket(Guid Id,Guid Generation,string BoardId,string Email,BoardRole Role,DateTimeOffset ExpiresAt) {
    public Revision Administration=>new(Generation,"invitation:"+Id.ToString("N"),RevisionDomain.Administration,1);
}
public sealed record PendingInvitation(string Email,BoardRole Role,DateTimeOffset ExpiresAt,Revision Administration);

public interface IInvitationProtector {
    string Protect(InvitationTicket ticket);
    InvitationTicket? Read(string token);
    string SealReceipt(InvitationTicket ticket);
    InvitationTicket ReadReceipt(string receipt);
}

public sealed class BoardInvitations(IBoardStore store,MutationPipeline pipeline,IInvitationProtector protector) {
    IEnumerable<InvitationTicket> Pending(IBoardTransaction tx,string boardId) =>
        tx.PendingInvitations(boardId).Select(protector.ReadReceipt)
          .Where(i=>i.Generation==tx.Generation&&i.BoardId==boardId&&i.ExpiresAt>tx.Now);

    public Task<PendingInvitation[]?> List(IAuthenticatedActor actor,string boardId,CancellationToken ct=default) =>
        store.TransactAsync<PendingInvitation[]?>(tx=>!tx.IsHumanAdministrator(actor)||tx.ReadBoard(boardId) is null?null:
            Pending(tx,boardId).Select(i=>new PendingInvitation(i.Email,i.Role,i.ExpiresAt,i.Administration)).ToArray(),ct);

    public Task<CommandResult> Issue(IAuthenticatedActor actor,InviteMember request,string origin,
        TimeSpan lifetime,CancellationToken ct=default) {
        var email=request.Email?.Trim();
        if(string.IsNullOrWhiteSpace(email)||email.Length>320||email.Any(char.IsControl)||
           !MailAddress.TryCreate(email,out var address)||address.Address!=email||
           request.Role is not (BoardRole.Reader or BoardRole.Contributor)||string.IsNullOrWhiteSpace(request.BoardId))
            return Task.FromResult(MutationPipeline.Failure(Outcome.InvalidInput));
        var input=JsonSerializer.Serialize(new{request.BoardId,email,request.Role,request.ExpectedAdministration});
        return pipeline.ExecuteAsync(actor,request.OperationContext,request.OperationNonce,"invitation.issue.v1",input,
            tx=>tx.IsHumanAdministrator(actor)?Outcome.Success:Outcome.PermissionDenied,tx=>{
                if(tx.ReadBoard(request.BoardId) is null)return new(Outcome.NotFound);
                var existing=Pending(tx,request.BoardId).FirstOrDefault(i=>i.Email.Equals(email,StringComparison.OrdinalIgnoreCase));
                if(request.ExpectedAdministration!=null&&request.ExpectedAdministration!=existing?.Administration)
                    return new(Outcome.StalePrecondition);
                if(existing!=null&&existing.Role!=request.Role)return new(Outcome.OperationConflict);
                var ticket=existing??new InvitationTicket(Guid.NewGuid(),tx.Generation,request.BoardId,email,request.Role,tx.Now+lifetime);
                var link=new InvitationLink(origin+"/?invitation#invite="+protector.Protect(ticket),ticket.ExpiresAt);
                if(existing!=null)return new(Outcome.Success,new(Invitation:link));
                var receipt=JsonSerializer.Serialize(new{id=ticket.Id.ToString("N"),boardId=ticket.BoardId,
                    expires=ticket.ExpiresAt.ToUnixTimeMilliseconds(),sealedTicket=protector.SealReceipt(ticket)});
                // Keep the encrypted recipient out of board history.
                return new(Outcome.Success,new(Invitation:link),true,["invitation.issued"],Reason:receipt);
            },ct);
    }

    public Task<CommandResult> Cancel(IAuthenticatedActor actor,CancelInvitation request,CancellationToken ct=default) =>
        pipeline.ExecuteAsync(actor,request.OperationContext,request.OperationNonce,"invitation.cancel.v1",
            JsonSerializer.Serialize(new{request.BoardId,request.ExpectedAdministration}),
            tx=>tx.IsHumanAdministrator(actor)?Outcome.Success:Outcome.PermissionDenied,tx=>{
                if(request.ExpectedAdministration is null)return new(Outcome.MissingPrecondition);
                var ticket=Pending(tx,request.BoardId).SingleOrDefault(i=>i.Administration==request.ExpectedAdministration);
                if(ticket is null)return new(Outcome.StalePrecondition);
                return new(Outcome.Success,new(),true,["invitation.canceled"],Reason:ticket.Id.ToString("N"));
            },ct);

    InvitationTicket? Match(IAuthenticatedActor actor,string? verifiedEmail,string token) {
        if(!actor.IsDirectHuman||actor.Authorization is not null||string.IsNullOrEmpty(verifiedEmail)||
           token is not {Length:>0 and <=8192}||protector.Read(token) is not {} ticket||
           !string.Equals(ticket.Email,verifiedEmail,StringComparison.OrdinalIgnoreCase))return null;
        return ticket;
    }

    public async Task<InvitationPreview?> Preview(IAuthenticatedActor actor,string? verifiedEmail,string token,CancellationToken ct) {
        if(Match(actor,verifiedEmail,token) is not {} ticket)return null;
        return await store.TransactAsync<InvitationPreview?>(tx=>
            tx.IsActorActive(actor)&&!tx.IsHumanAdministrator(actor)&&tx.Generation==ticket.Generation&&
            tx.ReadGrant(actor.PrincipalId,ticket.BoardId) is null&&Pending(tx,ticket.BoardId).Contains(ticket)&&
            tx.ReadBoard(ticket.BoardId) is {} board?new(board.Name,ticket.Role,ticket.ExpiresAt):null,ct);
    }

    // The verified email comes from the authenticated Google session, never from the request.
    public Task<CommandResult> Accept(IAuthenticatedActor actor,string? verifiedEmail,AcceptInvitation request,CancellationToken ct=default) {
        if(Match(actor,verifiedEmail,request.Token) is not {} ticket)
            return Task.FromResult(MutationPipeline.Failure(Outcome.PermissionDenied));
        var id=ticket.Id.ToString("N");
        return pipeline.ExecuteAsync(actor,request.OperationContext,request.OperationNonce,"invitation.accept.v1",id,
            tx=>tx.Generation==ticket.Generation&&!tx.IsHumanAdministrator(actor)?Outcome.Success:Outcome.PermissionDenied,tx=>{
                if(tx.Now>=ticket.ExpiresAt)return new(Outcome.OperationExpired);
                if(!Pending(tx,ticket.BoardId).Contains(ticket)||tx.ReadGrant(actor.PrincipalId,ticket.BoardId) is not null)
                    return new(Outcome.OperationConflict);
                var grant=tx.WriteGrant(actor.PrincipalId,ticket.BoardId,ticket.Role,null,null,null,null);
                return new(Outcome.Success,new(Grant:grant),true,["invitation.accepted","grant.changed"],
                    [new(ticket.BoardId)],Reason:id);
            },ct);
    }
}
