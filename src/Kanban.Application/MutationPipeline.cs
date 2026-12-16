using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace Kanban.Application;

// Trusted application modules supply policy callbacks; transports never supply actor flags,
// canonical hashes, authorization decisions or SQL. Workers will reuse this pipeline in Phase 2.
public sealed class MutationPipeline(IBoardStore store, OperationEnvelope envelopes) {
    public static string Scope(IAuthenticatedActor actor) {
        if (actor.IsDirectHuman && !string.IsNullOrEmpty(actor.HumanSessionId))
            return JsonSerializer.Serialize(new[] { "human", actor.PrincipalId, actor.HumanSessionId });
        if (!actor.IsDirectHuman && actor.Worker is { } worker && worker.PrincipalId == actor.PrincipalId)
            return JsonSerializer.Serialize(new[] { "worker", actor.PrincipalId, InputRules.WorkerName(worker.NormalizedName) });
        throw new ArgumentException("Trusted session binding required");
    }
    public async Task<CommandResult> ExecuteAsync(IAuthenticatedActor actor, string context, string nonce, string operation, string canonical,
        Func<IBoardTransaction, Outcome> authorize, Func<IBoardTransaction, MutationEffect> apply, CancellationToken ct = default) {
        try {
            var scope = Scope(actor);
            return await store.TransactAsync(tx => {
                if (!tx.IsEnabled(actor.PrincipalId)) return Failure(Outcome.PermissionDenied);
                var verified = envelopes.ValidateAt(context, nonce, tx.Generation, scope, tx.Now);
                if (verified.Outcome != Outcome.Success) return Failure(verified.Outcome);
                var authorization = authorize(tx);
                if (authorization != Outcome.Success) return Failure(authorization);
                var boundInput = JsonSerializer.Serialize(new { Version = 1, Operation = operation, SessionInstance = actor.Worker?.SessionInstance, Input = canonical });
                var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(boundInput)));
                var accepted = verified.Accepted!;
                var saved = tx.FindResult(accepted.Key);
                if (saved is not null) {
                    // Revalidate original result visibility, not only the request's target.
                    if (saved.Access.Any(r => !tx.CanReadHistoricalResult(actor, r))) return Failure(Outcome.PermissionDenied);
                    if (saved.InputHash != hash) return Failure(Outcome.OperationConflict);
                    return saved.Result with { Replayed = true };
                }
                if (!actor.IsDirectHuman && (actor.Worker is null || !tx.IsOriginalSessionActive(actor.Worker)))
                    return Failure(Outcome.SessionEnded);
                var effect = apply(tx);
                if (effect.Outcome is not (Outcome.Success or Outcome.NoWork)) return Failure(effect.Outcome);
                var access = effect.Access ?? [];
                if (effect.Changed) tx.AppendEvents(actor.PrincipalId, access, effect.Events ?? ["mutation"], effect.Reason);
                var result = new CommandResult(effect.Outcome, JsonSerializer.Serialize(effect.Data), false, tx.Now, accepted.Deadline);
                tx.StoreResult(accepted.Key, hash, result, access);
                return result;
            }, ct);
        } catch (StorageContentionException) { return Failure(Outcome.Contention); }
          catch (ServerClockException) { return Failure(Outcome.Contention); }
          catch (ArgumentException) { return Failure(Outcome.InvalidInput); }
    }
    public async Task<string> IssueAsync(IAuthenticatedActor actor, TimeSpan retention, CancellationToken ct = default) =>
        await store.TransactAsync(tx => {
            if (!tx.IsEnabled(actor.PrincipalId)) throw new UnauthorizedAccessException();
            if (!actor.IsDirectHuman && (actor.Worker is null || !tx.IsOriginalSessionActive(actor.Worker)))
                throw new UnauthorizedAccessException();
            var context = envelopes.IssueAt(tx.Generation, Scope(actor), retention, tx.Now);
            // Store the issuance promise for future key rollover/retention validation.
            tx.ObserveIssuedWindow(envelopes.ActiveKeyId, DateTimeOffset.FromUnixTimeSeconds(tx.Now.ToUnixTimeSeconds() + (long)retention.TotalSeconds));
            return context;
        }, ct);
    public static CommandResult Failure(Outcome outcome) => new(outcome, null, false, null, null);
}
