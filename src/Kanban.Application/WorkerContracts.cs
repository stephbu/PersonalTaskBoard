namespace Kanban.Application;

public sealed record SessionInfo(Guid InstanceId, string PrincipalId, string NormalizedName, string DisplayName,
    string[] DefaultTags, DateTimeOffset LastActivity, string Status, long IdleTimeoutMilliseconds) {
    public WorkerBinding Binding => new(PrincipalId, NormalizedName, InstanceId);
}
public sealed record ClaimInfo(Claim Claim, string Status, string? WorkerDisplayName = null);
public sealed record CompletionInfo(string CardId, string? Summary, string[] Links, WorkerBinding Worker, DateTimeOffset At);
public sealed record WorkerData(SessionInfo? Session = null, string? SessionHandle = null, ClaimInfo? Claim = null,
    string[]? EffectivePreferences = null, int? RetryAfterSeconds = null, int? RenewAfterSeconds = null,
    CompletionInfo? Completion = null);
public sealed record CleanupReport(int ExpiredClaims, int ExpiredSessions);
public sealed record WorkerPolicy {
    public TimeSpan LeaseDuration { get; init; } = TimeSpan.FromMinutes(30);
    public TimeSpan RenewAfter { get; init; } = TimeSpan.FromMinutes(5);
    public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromHours(24);
    public TimeSpan NoWorkRetry { get; init; } = TimeSpan.FromSeconds(30);
    public void Validate() {
        if (LeaseDuration < TimeSpan.FromMinutes(1) || LeaseDuration > TimeSpan.FromDays(1) || RenewAfter < TimeSpan.FromSeconds(1) || RenewAfter >= LeaseDuration ||
            IdleTimeout < TimeSpan.FromMinutes(1) || IdleTimeout > TimeSpan.FromDays(7) || NoWorkRetry < TimeSpan.FromSeconds(1) || NoWorkRetry > TimeSpan.FromMinutes(5))
            throw new ArgumentException("Invalid worker timing policy");
    }
}
public interface IWorkerTransaction {
    SessionInfo? FindSessionByName(string principal, string normalizedName);
    SessionInfo? FindSessionByHandle(string principal, byte[] handleHash);
    SessionInfo? ReadSession(Guid instanceId);
    SessionInfo CreateSession(string principal, string normalizedName, string displayName, string[] defaults, byte[] handleHash, TimeSpan idleTimeout);
    void SetSessionStatus(SessionInfo session, string status);
    bool TouchSession(WorkerBinding worker);
    ClaimInfo? ReadClaim(Guid claimId);
    ClaimInfo? ReadWorkerClaim(WorkerBinding worker);
    Card? FindCandidate(string columnId, string[] preferences);
    ClaimInfo[] RetireExpiredClaims(WorkerBinding? worker, string? cardId, int limit);
    ClaimInfo AssignClaim(WorkerBinding worker, Card card, DateTimeOffset expiresAt);
    ClaimInfo RenewClaim(ClaimInfo claim, DateTimeOffset expiresAt);
    ClaimInfo EndClaim(ClaimInfo claim, string status);
    Card FinishClaim(ClaimInfo claim, Card card, string destinationColumnId, string? summary, string[] links);
    SessionInfo[] ExpireIdleSessions(int limit);
}
public abstract record WorkerMutation(string OperationContext, string OperationNonce);
public sealed record StartSessionMutation(string OperationContext, string OperationNonce, string WorkerName, string[]? DefaultTags = null) : WorkerMutation(OperationContext, OperationNonce);
public abstract record SessionMutation(string OperationContext, string OperationNonce, string SessionHandle) : WorkerMutation(OperationContext, OperationNonce);
public sealed record ResumeSessionMutation(string OperationContext, string OperationNonce, string SessionHandle) : SessionMutation(OperationContext, OperationNonce, SessionHandle);
public sealed record EndSessionMutation(string OperationContext, string OperationNonce, string SessionHandle, string? Note = null) : SessionMutation(OperationContext, OperationNonce, SessionHandle);
public sealed record ClaimNextMutation(string OperationContext, string OperationNonce, string SessionHandle, string ColumnId, string[]? PreferredTags = null) : SessionMutation(OperationContext, OperationNonce, SessionHandle);
public sealed record RenewClaimMutation(string OperationContext, string OperationNonce, string SessionHandle, Guid ClaimId, Revision? ExpectedLease) : SessionMutation(OperationContext, OperationNonce, SessionHandle);
public sealed record ReleaseClaimMutation(string OperationContext, string OperationNonce, string SessionHandle, Guid ClaimId, Revision? ExpectedLease, string? Note = null) : SessionMutation(OperationContext, OperationNonce, SessionHandle);
public sealed record FinishClaimMutation(string OperationContext, string OperationNonce, string SessionHandle, Guid ClaimId, string CardId,
    string DestinationColumnId, Revision? ExpectedContent, string? Summary = null, string[]? Links = null) : SessionMutation(OperationContext, OperationNonce, SessionHandle);
public sealed record RecoverClaimMutation(string OperationContext, string OperationNonce, Guid ClaimId, Revision? ExpectedLease, string Reason) : WorkerMutation(OperationContext, OperationNonce);
internal sealed record WorkerActor(string PrincipalId, WorkerBinding Worker, TokenBinding? Authorization = null) : IAuthenticatedActor {
    public bool IsDirectHuman => false;
    public string? HumanSessionId => null;
    WorkerBinding? IAuthenticatedActor.Worker => Worker;
}
internal sealed record ActorResolution(Outcome Outcome, IAuthenticatedActor? Actor);
public static class RoutingTags {
    public static string[] Normalize(string[] tags) {
        if (tags.Length > 50) throw new ArgumentException("Too many tags");
        return tags.Select(value => {
            ArgumentNullException.ThrowIfNull(value);
            var tag=value.Trim().Normalize(System.Text.NormalizationForm.FormC).ToUpperInvariant();
            if(tag.Length is <1 or >80 || tag.Any(char.IsControl)) throw new ArgumentException("Invalid tag");
            return tag;
        }).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
    }
}
