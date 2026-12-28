using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace Kanban.Application;

public sealed class MutationPipeline(IBoardStore store, OperationEnvelope envelopes) {
    public static string Scope(IAuthenticatedActor actor) {
        if (actor.IsDirectHuman && !string.IsNullOrEmpty(actor.HumanSessionId))
            return JsonSerializer.Serialize(new[] { "human", actor.PrincipalId, actor.HumanSessionId });
        if (!actor.IsDirectHuman && actor.Worker is { } worker && worker.PrincipalId == actor.PrincipalId)
            return JsonSerializer.Serialize(new[] { "worker", actor.PrincipalId, InputRules.WorkerName(worker.NormalizedName) });
        throw new ArgumentException("Trusted session binding required");
    }
    public Task<CommandResult> ExecuteAsync(IAuthenticatedActor actor, string context, string nonce, string operation, string canonical,
        Func<IBoardTransaction, Outcome> authorize, Func<IBoardTransaction, MutationEffect> apply, CancellationToken ct = default) =>
        ExecuteResolvedAsync(actor,context,nonce,operation,canonical,(_,a)=>new(Outcome.Success,a),
            (tx,_)=>authorize(tx),(tx,_)=>apply(tx),null,false,ct);

    internal async Task<CommandResult> ExecuteResolvedAsync(IAuthenticatedActor authenticated, string context, string nonce, string operation, string canonical,
        Func<IBoardTransaction,IAuthenticatedActor,ActorResolution> resolve,
        Func<IBoardTransaction,IAuthenticatedActor,Outcome> authorize,
        Func<IBoardTransaction,IAuthenticatedActor,MutationEffect> apply,
        Func<IBoardTransaction,CommandResult,CommandResult>? projectReplay, bool bootstrap, CancellationToken ct) {
        try {
            return await store.TransactAsync(tx => {
                if(!tx.IsActorActive(authenticated)) return Failure(Outcome.PermissionDenied);
                var resolution=resolve(tx,authenticated);
                if(resolution.Outcome!=Outcome.Success) return Failure(resolution.Outcome);
                var actor=resolution.Actor!;
                var verified=envelopes.ValidateAt(context,nonce,tx.Generation,Scope(actor),tx.Now);
                if(verified.Outcome!=Outcome.Success) return Failure(verified.Outcome);
                var authorization=authorize(tx,actor);
                if(authorization!=Outcome.Success) return Failure(authorization);
                var boundInput=JsonSerializer.Serialize(new { Version=1,Operation=operation,SessionInstance=actor.Worker?.SessionInstance,Input=canonical });
                var hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(boundInput)));
                var accepted=verified.Accepted!; var binding=accepted.Key.Scope+"\n"+accepted.Key.Nonce+"\n"+hash; var saved=tx.FindResult(accepted.Key);
                if(saved is not null) {
                    if(saved.Access.Any(r=>!tx.CanReadHistoricalResult(actor,r))) return Failure(Outcome.PermissionDenied);
                    if(saved.InputHash!=hash) return Failure(Outcome.OperationConflict);
                    var historical=saved.Result with { Replayed=true,Payload=envelopes.OpenPayload(saved.Result.Payload,binding) };
                    return projectReplay is null ? historical : projectReplay(tx,historical);
                }
                if(!bootstrap && !actor.IsDirectHuman && (actor.Worker is null || !tx.IsOriginalSessionActive(actor.Worker))) return Failure(Outcome.SessionEnded);
                // A rejected policy result must roll back any preliminary maintenance too,
                // while preserving the authoritative clock-floor observation outside the savepoint.
                var effect=tx.ApplyAtomically(()=>apply(tx,actor));
                if(effect.Outcome is not (Outcome.Success or Outcome.NoWork)) return Failure(effect.Outcome);
                var access=effect.Access??[]; var worker=effect.Worker??actor.Worker;
                var activityChanged=!actor.IsDirectHuman && actor.Worker is { SessionInstance: var instance } active && instance!=Guid.Empty && tx.TouchSession(active);
                if(effect.Changed || activityChanged) tx.AppendEvents(actor.PrincipalId,effect.Changed && !effect.AuditOnly?access:[],
                    effect.Changed?effect.Events??["mutation"]:["session.activity"],effect.Reason,worker);
                var data=effect.Data;
                if(data?.Worker?.Session is { } session) data=data with { Worker=data.Worker with { Session=tx.ReadSession(session.InstanceId) } };
                var result=new CommandResult(effect.Outcome,JsonSerializer.Serialize(data),false,tx.Now,accepted.Deadline);
                tx.StoreResult(accepted.Key,hash,result with { Payload=envelopes.SealPayload(result.Payload,binding) },access);
                return result;
            },ct);
        } catch(StorageContentionException) { return Failure(Outcome.Contention); }
          catch(ServerClockException) { return Failure(Outcome.Contention); }
          catch(ArgumentException) { return Failure(Outcome.InvalidInput); }
    }
    public async Task<string> IssueAsync(IAuthenticatedActor actor,TimeSpan retention,CancellationToken ct=default) {
        var context=await store.TransactAsync<string?>(tx=> {
            if(!tx.IsActorActive(actor) || (!actor.IsDirectHuman && (actor.Worker is null || !tx.IsOriginalSessionActive(actor.Worker)))) return null;
            return IssueInTransaction(tx,actor,retention);
        },ct);
        return context??throw new UnauthorizedAccessException();
    }
    internal string IssueInTransaction(IBoardTransaction tx,IAuthenticatedActor actor,TimeSpan retention) {
        var context=envelopes.IssueAt(tx.Generation,Scope(actor),retention,tx.Now);
        tx.ObserveIssuedWindow(envelopes.ActiveKeyId,DateTimeOffset.FromUnixTimeSeconds(tx.Now.ToUnixTimeSeconds()+(long)retention.TotalSeconds));
        return context;
    }
    public static CommandResult Failure(Outcome outcome)=>new(outcome,null,false,null,null);
}
