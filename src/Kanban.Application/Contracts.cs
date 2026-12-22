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
public interface IAuthenticatedActor { long? HumanRevision=>null; TokenBinding? Authorization => null; string PrincipalId { get; } bool IsDirectHuman { get; } string? HumanSessionId { get; } WorkerBinding? Worker { get; } }
public static class InputRules {
    public static string WorkerName(string value) {
        ArgumentNullException.ThrowIfNull(value);
        var name = value.Trim().Normalize(System.Text.NormalizationForm.FormC);
        if (name.Length is < 1 or > 80 || name.Any(char.IsControl)) throw new ArgumentException("Invalid worker name");
        return name.ToUpperInvariant();
    }
}
