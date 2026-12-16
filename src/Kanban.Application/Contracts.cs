namespace Kanban.Application;
public enum RevisionDomain { ContentState, Metadata, Lease, ColumnOrder, Administration }
public sealed record Revision(Guid Generation, string ResourceId, RevisionDomain Domain, long Counter);
public enum Outcome { Success, NoWork, AlreadyProcessing, MissingPrecondition, StalePrecondition,
    PermissionDenied, Contention, OperationConflict, OperationExpired, InvalidEnvelope,
    InvalidInput, SessionEnded, OwnershipLost, NotFound }
public sealed record CommandResult(Outcome Outcome, string? Payload, bool Replayed,
    DateTimeOffset? CommittedAt, DateTimeOffset? RetainUntil);
public sealed record WorkerBinding(string PrincipalId, string NormalizedName, Guid SessionInstance);
public sealed record Claim(Guid Id, string CardId, WorkerBinding Owner, DateTimeOffset ExpiresAt, Revision Lease);
public sealed record Card(string Id, string BoardId, string ColumnId, string Title, string? Description,
    IReadOnlyList<string> Tags, bool Deleted, Revision ContentState, Revision Metadata);
public sealed record JournalPosition(Guid Generation, long Change, int EventIndex);
public sealed record OperationKey(string Scope, string Nonce);
public sealed record RecordedOperation(OperationKey Key, string CanonicalInputHash,
    CommandResult Result, DateTimeOffset RetainUntil);
// Actors are created only by trusted server authentication, never deserialized from requests.
// No production authentication path is provided by this contract assembly.
public interface IAuthenticatedActor { string PrincipalId { get; } bool IsDirectHuman { get; } }
public sealed record MutationRequest(string Operation, string CanonicalInput, string Envelope,
    IReadOnlyList<Revision> ExpectedRevisions, string? WorkerHandle);
public interface IApplicationCommands {
    Task<CommandResult> ExecuteAsync(IAuthenticatedActor actor, MutationRequest request, CancellationToken cancellationToken);
}
// The provider owns one consistent transaction for this entire callback. A contention failure
// rolls everything back. Never invoke external side effects in the callback.
public interface ITransactionRunner {
    Task<T> RunAsync<T>(Func<IMutationTransaction, CancellationToken, Task<T>> command, CancellationToken cancellationToken);
}
public interface IMutationTransaction {
    Guid Generation { get; }
    DateTimeOffset Now { get; }
    Task<bool> HasCurrentPermissionAsync(IAuthenticatedActor actor, string operation, string resourceId, CancellationToken ct);
    Task<RecordedOperation?> FindOperationAsync(OperationKey key, CancellationToken ct);
    Task<Card?> ReadCardAsync(string id, CancellationToken ct);
    Task<Claim?> ReadClaimAsync(string cardId, CancellationToken ct);
    // Returns stale-precondition distinctly from contention. No unconditional writes.
    Task<Outcome> CompareAndWriteCardAsync(Card card, IReadOnlyList<Revision> expected, CancellationToken ct);
    // One sequence for the transaction, event indexes for entries; allocated only on change.
    Task<JournalPosition> AppendHistoryAsync(string resourceId, string eventType, CancellationToken ct);
    Task RecordOperationAsync(RecordedOperation operation, CancellationToken ct);
}
public static class InputRules {
    public static string WorkerName(string value) {
        var name = value.Trim().Normalize(System.Text.NormalizationForm.FormC);
        if (name.Length is < 1 or > 80 || name.Any(char.IsControl)) throw new ArgumentException("Invalid worker name");
        return name.ToUpperInvariant();
    }
}
