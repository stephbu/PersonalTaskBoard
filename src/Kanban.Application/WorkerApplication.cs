using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace Kanban.Application;

public sealed class WorkerApplication {
    readonly IBoardStore store;
    readonly MutationPipeline pipeline;
    readonly WorkerPolicy policy;
    public WorkerApplication(IBoardStore store,MutationPipeline pipeline,WorkerPolicy? policy=null) {
        this.store=store;this.pipeline=pipeline;this.policy=policy??new();this.policy.Validate();
    }
    // OAuth authenticates principal; bootstrap grants no active session or name takeover.
    public async Task<string> IssueStartContextAsync(IAuthenticatedActor authenticated,string workerName,TimeSpan retention,CancellationToken ct=default) {
        var name=InputRules.WorkerName(workerName);
        var context=await store.TransactAsync<string?>(tx=> {
            if(authenticated.IsDirectHuman || !tx.IsActorActive(authenticated)) return null;
            return pipeline.IssueInTransaction(tx,new WorkerActor(authenticated.PrincipalId,new(authenticated.PrincipalId,name,Guid.Empty),authenticated.Authorization),retention);
        },ct);
        return context??throw new UnauthorizedAccessException();
    }
    public async Task<string> IssueContextAsync(IAuthenticatedActor authenticated,string handle,TimeSpan retention,CancellationToken ct=default) {
        var hash=HashHandle(handle);
        var context=await store.TransactAsync<string?>(tx=> {
            if(authenticated.IsDirectHuman || !tx.IsActorActive(authenticated)) return null;
            var session=tx.FindSessionByHandle(authenticated.PrincipalId,hash);
            // Return denial inside the transaction, so an observed idle expiry cannot
            // be forgotten by rolling the persisted clock floor back with an exception.
            if(session?.Status!="Active" || IsIdle(tx,session)) return null;
            if(tx.TouchSession(session.Binding)) tx.AppendEvents(authenticated.PrincipalId,[],["session.activity"],null,session.Binding);
            return pipeline.IssueInTransaction(tx,new WorkerActor(authenticated.PrincipalId,session.Binding,authenticated.Authorization),retention);
        },ct);
        return context??throw new UnauthorizedAccessException();
    }
    public Task<CommandResult> ExecuteAsync(IAuthenticatedActor authenticated,WorkerMutation request,CancellationToken ct=default) {
        try {
            var normalized=Normalize(request);
            var operation=normalized switch {
                StartSessionMutation=>"session.start.v1", ResumeSessionMutation=>"session.resume.v1", EndSessionMutation=>"session.end.v1",
                ClaimNextMutation=>"claim.next.v1", RenewClaimMutation=>"claim.renew.v1", ReleaseClaimMutation=>"claim.release.v1",
                FinishClaimMutation=>"claim.finish.v1", RecoverClaimMutation=>"claim.recover.v1", _=>throw new ArgumentException("Unknown operation")
            };
            var canonicalInput=normalized with { OperationContext="",OperationNonce="" };
            if(canonicalInput is SessionMutation sessionInput) canonicalInput=sessionInput with { SessionHandle="" };
            var canonical=JsonSerializer.Serialize(canonicalInput,canonicalInput.GetType());
            return pipeline.ExecuteResolvedAsync(authenticated,request.OperationContext,request.OperationNonce,operation,canonical,
                (tx,actor)=>Resolve(tx,actor,normalized),(tx,actor)=>Authorize(tx,actor,normalized),
                (tx,actor)=>Apply(tx,actor,normalized),ProjectReplay,normalized is StartSessionMutation,ct);
        } catch(ArgumentException) { return Task.FromResult(MutationPipeline.Failure(Outcome.InvalidInput)); }
    }
    public Task<CommandResult> ExecuteBoardAsync(IAuthenticatedActor authenticated,string handle,BoardMutation request,CancellationToken ct=default) =>
        new BoardApplication(store,pipeline).ExecuteResolvedAsync(authenticated,request,(tx,actor)=>ResolveHandle(tx,actor,handle),
            (tx,actor)=> {
                var session=tx.ReadSession(actor.Worker!.SessionInstance);
                return session?.Status=="Active" && !IsIdle(tx,session)?Outcome.Success:Outcome.SessionEnded;
            },ct);
    static ActorResolution ResolveHandle(IBoardTransaction tx,IAuthenticatedActor authenticated,string handle) {
        if(authenticated.IsDirectHuman) return new(Outcome.PermissionDenied,null);
        var session=tx.FindSessionByHandle(authenticated.PrincipalId,HashHandle(handle));
        return session is null?new(Outcome.OwnershipLost,null):new(Outcome.Success,new WorkerActor(authenticated.PrincipalId,session.Binding,authenticated.Authorization));
    }
    static byte[] HashHandle(string handle) {
        if(string.IsNullOrEmpty(handle) || handle.Length>512 || handle.Any(c=>!char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_')) throw new ArgumentException("Invalid session handle");
        return SHA256.HashData(Encoding.ASCII.GetBytes(handle));
    }
    static string? Note(string? value) {
        var normalized=value?.Normalize(NormalizationForm.FormC);
        if(normalized?.Length>10000) throw new ArgumentException("Note too long");
        return normalized;
    }
    static WorkerMutation Normalize(WorkerMutation request) => request switch {
        StartSessionMutation m => m with { WorkerName=DisplayName(m.WorkerName),DefaultTags=RoutingTags.Normalize(m.DefaultTags??[]) },
        ClaimNextMutation m => m with { PreferredTags=m.PreferredTags is null?null:RoutingTags.Normalize(m.PreferredTags) },
        EndSessionMutation m=>m with { Note=Note(m.Note) },
        ReleaseClaimMutation m=>m with { Note=Note(m.Note) },
        FinishClaimMutation m=>m with { Summary=Note(m.Summary),Links=ValidateLinks(m.Links??[]) },
        RecoverClaimMutation m when !string.IsNullOrWhiteSpace(m.Reason)=>m with { Reason=Note(m.Reason)! },
        ResumeSessionMutation or RenewClaimMutation=>request,
        _=>throw new ArgumentException("Invalid worker request")
    };
    static string DisplayName(string name) { _=InputRules.WorkerName(name);return name.Trim().Normalize(NormalizationForm.FormC); }
    static string[] ValidateLinks(string[] links) {
        if(links.Length>20) throw new ArgumentException("Too many links");
        foreach(var link in links) if(link is null || link.Length>2048 || !Uri.TryCreate(link,UriKind.Absolute,out var uri) ||
            uri.Scheme is not ("http" or "https") || uri.UserInfo.Length>0) throw new ArgumentException("Invalid reference link");
        return links.ToArray();
    }
    ActorResolution Resolve(IBoardTransaction tx,IAuthenticatedActor authenticated,WorkerMutation mutation) {
        if(mutation is RecoverClaimMutation) return authenticated.IsDirectHuman?new(Outcome.Success,authenticated):new(Outcome.PermissionDenied,null);
        if(authenticated.IsDirectHuman) return new(Outcome.PermissionDenied,null);
        if(mutation is StartSessionMutation start) return new(Outcome.Success,new WorkerActor(authenticated.PrincipalId,new(authenticated.PrincipalId,InputRules.WorkerName(start.WorkerName),Guid.Empty),authenticated.Authorization));
        return ResolveHandle(tx,authenticated,((SessionMutation)mutation).SessionHandle);
    }
    static Outcome Authorize(IBoardTransaction tx,IAuthenticatedActor actor,WorkerMutation mutation) {
        if(mutation is RecoverClaimMutation) return tx.IsHumanAdministrator(actor)?Outcome.Success:Outcome.PermissionDenied;
        if(mutation is StartSessionMutation) return Outcome.Success;
        if(mutation is ResumeSessionMutation) {
            var resumeClaim=tx.ReadWorkerClaim(actor.Worker!);
            return resumeClaim is null || CanClaimAccess(tx,actor,resumeClaim,BoardRole.Reader)?Outcome.Success:Outcome.PermissionDenied;
        }
        if(mutation is EndSessionMutation) {
            var owned=tx.ReadWorkerClaim(actor.Worker!);
            return owned is null || CanClaimAccess(tx,actor,owned) ? Outcome.Success:Outcome.PermissionDenied;
        }
        if(mutation is ClaimNextMutation next) {
            var column=tx.ReadColumn(next.ColumnId);
            return column is not null && tx.CanAccess(actor,new(column.BoardId,column.Id),BoardRole.Contributor,ColumnCapability.ClaimSource)?Outcome.Success:Outcome.PermissionDenied;
        }
        var id=mutation switch { RenewClaimMutation m=>m.ClaimId,ReleaseClaimMutation m=>m.ClaimId,FinishClaimMutation m=>m.ClaimId,_=>Guid.Empty };
        var claim=tx.ReadClaim(id);
        if(claim is null) return Outcome.OwnershipLost;
        return CanClaimAccess(tx,actor,claim)?Outcome.Success:Outcome.PermissionDenied;
    }
    static bool CanClaimAccess(IBoardTransaction tx,IAuthenticatedActor actor,ClaimInfo claim,BoardRole minimum=BoardRole.Contributor) {
        var card=tx.ReadCard(claim.Claim.CardId)?.Card;
        return card is not null && tx.CanAccess(actor,new(card.BoardId,card.ColumnId,card.Id),minimum);
    }
    bool IsIdle(IBoardTransaction tx,SessionInfo session) => session.LastActivity<=tx.Now-TimeSpan.FromMilliseconds(session.IdleTimeoutMilliseconds) && tx.ReadWorkerClaim(session.Binding) is null;
    MutationEffect Apply(IBoardTransaction tx,IAuthenticatedActor actor,WorkerMutation mutation) {
        if(mutation is StartSessionMutation start) {
            var old=tx.FindSessionByName(actor.PrincipalId,InputRules.WorkerName(start.WorkerName));
            if(old is not null && !IsIdle(tx,old)) return new(Outcome.AlreadyProcessing);
            if(old is not null) {
                tx.SetSessionStatus(old,"Expired");
                tx.AppendEvents("system",[],["session.expired"],null,old.Binding);
            }
            var handle=Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+','-').Replace('/','_');
            var session=tx.CreateSession(actor.PrincipalId,InputRules.WorkerName(start.WorkerName),start.WorkerName,start.DefaultTags!,HashHandle(handle),policy.IdleTimeout);
            return new(Outcome.Success,new(Worker:new(session,handle)),true,["session.started"],Worker:session.Binding);
        }
        if(mutation is RecoverClaimMutation recover) return Recover(tx,actor,recover);
        var binding=actor.Worker!; var current=tx.ReadSession(binding.SessionInstance)!;
        if(current.Status!="Active" || IsIdle(tx,current)) return new(Outcome.SessionEnded);
        if(mutation is ResumeSessionMutation) {
            var ownedClaim=tx.ReadWorkerClaim(binding);ResourceAccess[] access=[];
            if(ownedClaim is not null) { var card=tx.ReadCard(ownedClaim.Claim.CardId)!.Card;access=[new(card.BoardId,card.ColumnId,card.Id)]; }
            return new(Outcome.Success,new(Worker:new(current,Claim:ownedClaim)),Access:access);
        }
        if(mutation is EndSessionMutation end) {
            var claim=tx.ReadWorkerClaim(binding);ResourceAccess[] access=[];
            if(claim is not null) {
                var card=tx.ReadCard(claim.Claim.CardId)!.Card;
                access=[new(card.BoardId,card.ColumnId,card.Id)];tx.EndClaim(claim,"Released");
            }
            tx.SetSessionStatus(current,"Ended");
            return new(Outcome.Success,new(Worker:new(tx.ReadSession(current.InstanceId),Claim:claim is null?null:tx.ReadClaim(claim.Claim.Id))),true,
                claim is null?["session.ended"]:["claim.released","session.ended"],access,end.Note);
        }
        if(mutation is ClaimNextMutation next) {
            var column=tx.ReadColumn(next.ColumnId)!;
            if(column.Kind=="Done") return new(Outcome.InvalidInput);
            if(tx.ReadWorkerClaim(binding) is not null) return new(Outcome.AlreadyProcessing);
            var preferences=next.PreferredTags??current.DefaultTags;
            var card=tx.FindCandidate(column.Id,preferences);
            if(card is null) return new(Outcome.NoWork,new(Worker:new(current,EffectivePreferences:preferences,RetryAfterSeconds:(int)policy.NoWorkRetry.TotalSeconds)),Access:[new(column.BoardId,column.Id)]);
            foreach(var expired in tx.RetireExpiredClaims(binding,card.Id,200)) RecordExpiry(tx,expired);
            var assigned=tx.AssignClaim(binding,card,tx.Now+policy.LeaseDuration);
            return new(Outcome.Success,new(Card:card,Worker:new(current,Claim:assigned,EffectivePreferences:preferences,RenewAfterSeconds:(int)policy.RenewAfter.TotalSeconds)),true,["claim.acquired"],[new(card.BoardId,card.ColumnId,card.Id)]);
        }
        var claimId=mutation switch { RenewClaimMutation m=>m.ClaimId,ReleaseClaimMutation m=>m.ClaimId,FinishClaimMutation m=>m.ClaimId,_=>Guid.Empty };
        var owned=tx.ReadClaim(claimId);
        if(owned is null || owned.Status!="Live" || owned.Claim.Owner!=binding || owned.Claim.ExpiresAt<=tx.Now) return new(Outcome.OwnershipLost);
        var ownedCard=tx.ReadCard(owned.Claim.CardId)?.Card;
        if(ownedCard is null || ownedCard.Deleted) return new(Outcome.NotFound);
        ResourceAccess[] target=[new(ownedCard.BoardId,ownedCard.ColumnId,ownedCard.Id)];
        if(mutation is RenewClaimMutation renew) {
            if(renew.ExpectedLease is null) return new(Outcome.MissingPrecondition);
            if(renew.ExpectedLease!=owned.Claim.Lease) return new(Outcome.StalePrecondition);
            var updated=tx.RenewClaim(owned,tx.Now+policy.LeaseDuration);
            return new(Outcome.Success,new(Worker:new(current,Claim:updated,RenewAfterSeconds:(int)policy.RenewAfter.TotalSeconds)),true,["claim.renewed"],target);
        }
        if(mutation is ReleaseClaimMutation release) {
            if(release.ExpectedLease is null) return new(Outcome.MissingPrecondition);
            if(release.ExpectedLease!=owned.Claim.Lease) return new(Outcome.StalePrecondition);
            return new(Outcome.Success,new(Card:ownedCard,Worker:new(current,Claim:tx.EndClaim(owned,"Released"))),true,["claim.released"],target,release.Note);
        }
        if(mutation is FinishClaimMutation finish) {
            if(finish.CardId!=ownedCard.Id) return new(Outcome.OwnershipLost);
            if(finish.ExpectedContent is null) return new(Outcome.MissingPrecondition);
            if(finish.ExpectedContent!=ownedCard.ContentState) return new(Outcome.StalePrecondition);
            var destination=tx.ReadColumn(finish.DestinationColumnId);
            if(destination is null || destination.BoardId!=ownedCard.BoardId || destination.Id==ownedCard.ColumnId) return new(Outcome.InvalidInput);
            if(!tx.CanAccess(actor,new(ownedCard.BoardId,destination.Id),BoardRole.Contributor,ColumnCapability.MoveDestination)) return new(Outcome.PermissionDenied);
            var moved=tx.FinishClaim(owned,ownedCard,destination.Id,finish.Summary,finish.Links!);
            var completed=new CompletionInfo(moved.Id,finish.Summary,finish.Links!,binding,tx.Now);
            return new(Outcome.Success,new(Card:moved,Columns:[tx.ReadColumn(ownedCard.ColumnId)!,tx.ReadColumn(destination.Id)!],Worker:new(current,Claim:tx.ReadClaim(claimId),Completion:completed)),true,["card.finished","claim.finished"],[..target,new(ownedCard.BoardId,ownedCard.ColumnId),new(ownedCard.BoardId,destination.Id)]);
        }
        return new(Outcome.InvalidInput);
    }
    static MutationEffect Recover(IBoardTransaction tx,IAuthenticatedActor actor,RecoverClaimMutation recover) {
        if(!tx.IsHumanAdministrator(actor)) return new(Outcome.PermissionDenied);
        var claim=tx.ReadClaim(recover.ClaimId);
        if(claim is null || claim.Status!="Live" || claim.Claim.ExpiresAt<=tx.Now) return new(Outcome.OwnershipLost);
        if(recover.ExpectedLease is null) return new(Outcome.MissingPrecondition);
        if(recover.ExpectedLease!=claim.Claim.Lease) return new(Outcome.StalePrecondition);
        var card=tx.ReadCard(claim.Claim.CardId)!.Card;
        var ended=tx.EndClaim(claim,"Recovered");
        return new(Outcome.Success,new(Card:card,Worker:new(Claim:ended)),true,["claim.recovered"],[new(card.BoardId,card.ColumnId,card.Id)],recover.Reason,claim.Claim.Owner);
    }
    CommandResult ProjectReplay(IBoardTransaction tx,CommandResult result) {
        var data=JsonSerializer.Deserialize<MutationData>(result.Payload!);
        if(data?.Worker?.Session is not { } session) return result;
        var current=tx.ReadSession(session.InstanceId);
        if(current?.Status=="Active" && IsIdle(tx,current)) current=current with { Status="Expired" };
        return result with { Payload=JsonSerializer.Serialize(data with { Worker=data.Worker with { Session=current??session } }) };
    }
    static void RecordExpiry(IBoardTransaction tx,ClaimInfo expired) {
        var card=tx.ReadCard(expired.Claim.CardId)!.Card;
        tx.AppendEvents("system",[new(card.BoardId,card.ColumnId,card.Id)],["claim.expired"],null,expired.Claim.Owner);
    }
    public Task<ClaimInfo?> ReadClaimAsync(IAuthenticatedActor actor,string cardId,CancellationToken ct=default) => store.TransactAsync(tx=> {
        var card=tx.ReadCard(cardId)?.Card;
        if(card is null || card.Deleted || !tx.CanAccess(actor,new(card.BoardId,card.ColumnId,card.Id),BoardRole.Reader)) return null;
        var live=tx.ReadLiveClaim(cardId);
        return live is null?null:tx.ReadClaim(live.Id);
    },ct);
    // Trusted maintenance entry point, not a user/API capability. Each batch is bounded.
    public Task<CleanupReport> CleanupAsync(CancellationToken ct=default) => store.TransactAsync(tx=> {
        var expired=tx.RetireExpiredClaims(null,null,200);
        foreach(var claim in expired) RecordExpiry(tx,claim);
        var sessions=tx.ExpireIdleSessions(200);
        foreach(var session in sessions) tx.AppendEvents("system",[],["session.expired"],null,session.Binding);
        return new CleanupReport(expired.Length,sessions.Length);
    },ct);
}
