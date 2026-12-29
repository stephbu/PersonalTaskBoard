using System.Text;
using System.Text.Json;
namespace Kanban.Application;

public enum ColumnCapability { General, ClaimSource, MoveDestination }
public enum BoardRole { Reader = 1, Contributor = 2, Admin = 3 }
public sealed record BoardInfo(string Id, string Name, Revision Administration);
public sealed record AgentBoard(string Id,string Name,BoardRole Role);
public sealed record ColumnInfo(string Id, string BoardId, string Name, string Kind, Revision Administration, Revision Order);
public sealed record CardActivity(Card Card,string? WorkerName,string? PrincipalId,DateTimeOffset? ClaimExpiresAt,string? PrincipalName,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    Revision? AdminLease = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    ClaimRecovery? AdminRecovery = null) {
    public string ContentIfMatch => RevisionCodec.StrongTag(Card.ContentState);
}
public sealed record ClaimRecovery(Guid ClaimId,string IfMatch);
public sealed record DeletedCard(Card Card,bool FormerStateRemoved) {
    public string ContentIfMatch => RevisionCodec.StrongTag(Card.ContentState);
}
public sealed record DeletedCardPage(Outcome Outcome,DeletedCard[] Entries,string? NextCursor);
public sealed record CardInfo(Card Card, long Rank);
public sealed record ColumnSelection(bool All, string[] Columns);
public sealed record HumanAccount(string PrincipalId,bool Enabled,bool Administrator,Revision Administration);
public sealed record ConfidentialClient(string Id,string Name,string PrincipalId,bool Enabled,bool AgentEnabled,Revision Administration);
public sealed record IdentityPage<T>(Outcome Outcome,T[] Entries,string? NextCursor);
public sealed record SetHumanStatusMutation(string OperationContext,string OperationNonce,string PrincipalId,
    [property:System.Text.Json.Serialization.JsonRequired] bool Enabled,Revision? ExpectedAdministration):BoardMutation(OperationContext,OperationNonce);
public sealed record BoardMember(GrantInfo Grant,bool Enabled);
public sealed record MemberPage(Outcome Outcome,BoardMember[] Entries,string? NextCursor);
public sealed record GrantInfo(string PrincipalId, string BoardId, BoardRole Role, string[]? Columns, Revision Administration, string[]? ClaimSources = null, string[]? MoveDestinations = null);
public sealed record ResourceAccess(string BoardId, string? ColumnId = null, string? CardId = null);
public sealed record StoredBehavior(string Mode,double? Hours,Revision Revision);
public sealed record BehaviorSettings(StoredBehavior Setting,double? EffectiveHours,string Source,bool CanEdit);
public sealed record MutationData(BoardInfo? Board = null, ColumnInfo[]? Columns = null, Card? Card = null, GrantInfo? Grant = null, WorkerData? Worker = null, SecurityData? Security = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    InvitationLink? Invitation = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    GrantInfo[]? Grants = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    StoredBehavior? Behavior = null);
public sealed record MutationEffect(Outcome Outcome, MutationData? Data = null, bool Changed = false,
    string[]? Events = null, ResourceAccess[]? Access = null, string? Reason = null, WorkerBinding? Worker = null, bool AuditOnly = false);
public sealed record StoredResult(string InputHash, CommandResult Result, ResourceAccess[] Access);
public sealed record BoardPage(Outcome Outcome, BoardInfo[] Boards, string? NextCursor, bool CanCreateBoard=false);
public sealed record CardPage(Outcome Outcome, Card[] Cards, string? NextCursor, Revision? OrderRevision,long HiddenCount=0);
public sealed record CompletionResult(string? Summary, string[] Links);
public sealed record HistoryEntry(long Ordinal, Guid Generation, long Change, int EventIndex, string ResourceId, string ActorId, string EventType, string? Reason, string? WorkerName, Guid? SessionInstanceId, DateTimeOffset At, CompletionResult? Completion = null);
public sealed record CardHistoryPage(Outcome Outcome, HistoryEntry[] Entries, string? NextCursor);
public sealed record BoardMovementPage(Outcome Outcome,long Moves,string? Cursor);
public sealed class StorageContentionException : Exception;
public sealed class ServerClockException : Exception;

// Policy reads and conditional writes share this transaction, including grants and replay.
// The provider never exposes an unconditional card overwrite or process-lock substitute.
public interface IBoardStore {
    Task<T> TransactAsync<T>(Func<IBoardTransaction, T> action, CancellationToken cancellationToken = default);
}
public interface IBoardTransaction : IWorkerTransaction, IOAuthTransaction, IOAuthDelegationTransaction, IOAuthRefreshTransaction {
    bool RegisterHuman(string principalId, string issuer, string subject);
    BoardInfo? ReadInitialBoard();
    void SetInitialBoard(string boardId);
    long DeletedCardsVersion(string boardId);
    DeletedCard[] ListDeletedCards(string boardId,string afterId,int take);
    bool FormerStateRemoved(string cardId);
    bool SetDeleted(Card current, bool deleted, ColumnInfo column);
    bool MoveCard(Card current, string destination, Revision content, Revision sourceOrder, Revision destinationOrder);
    Guid Generation { get; }
    DateTimeOffset Now { get; }
    bool IsEnabled(string principalId);
    string[] PendingInvitations(string boardId);
    bool IsHumanAdministrator(IAuthenticatedActor actor);
    StoredBehavior ReadBehavior(string? boardId);
    StoredBehavior WriteBehavior(string? boardId,string mode,double? hours);
    bool CanAccess(IAuthenticatedActor actor, ResourceAccess resource, BoardRole minimum, ColumnCapability capability = ColumnCapability.General);
    bool CanReadHistoricalResult(IAuthenticatedActor actor, ResourceAccess resource);
    BoardInfo? ReadBoard(string id);
    ColumnInfo? ReadColumn(string id);
    IReadOnlyList<ColumnInfo> ListColumns(string boardId);
    CardInfo? ReadCard(string id);
    HumanAccount? ReadHuman(string principalId);
    long HumanVersion();
    long AgentVersion();
    long ConfidentialClientVersion();
    ConfidentialClient[] ListConfidentialClients(string after,int take);
    CredentialInfo[] ListCredentials(string clientId,string after,int take);
    AgentInfo[] ListAgents(string after,int take);
    HumanAccount[] ListHumans(string after,int take);
    void SetHumanStatus(HumanAccount account,bool enabled);
    long? RemoveHumanGrant(GrantInfo grant);
    long HumanGrantVersion(string boardId);
    BoardMember[] ListHumanGrants(string boardId,string afterId,int take);
    GrantInfo? ReadGrant(string principalId, string boardId);
    IReadOnlyList<BoardInfo> ListBoards(IAuthenticatedActor actor, string afterId, int take);
    IReadOnlyList<CardInfo> ListCards(string columnId, long afterRank, string afterId, int take,long? visibleAfter=null);
    long CountInactiveCards(string columnId,long visibleAfter);
    long? SearchVisibilityDeadline(string boardId,string[] columns,long? hideAfter);
    long? SearchDeadline(string boardId,string[] columns);
    long SearchStamp(string boardId);
    IReadOnlyList<SearchCardInfo> SearchCards(string boardId,string text,string[] tags,string[] assignedTo,string[] columns,long? visibleAfter,int afterColumn,long afterRank,string afterId,int take);
    Claim? ReadLiveClaim(string cardId);
    bool IsOriginalSessionActive(WorkerBinding worker);
    BoardInfo CreateBoard(string name);
    BoardInfo RenameBoard(string id,string name);
    bool RemoveState(ColumnInfo source, ColumnInfo destination, string actor);
    void OrderStates(string boardId,string[] intermediateIds);
    ColumnInfo CreateState(string boardId,string name);
    ColumnInfo RenameState(string columnId,string name);
    ColumnInfo[] CreateInitialColumns(string boardId);
    Card CreateCard(string boardId, string columnId, string title, string? description);
    bool WriteContent(Card current, string title, string? description, Revision expected);
    bool WriteTags(Card current, string[] tags, Revision expected);
    bool Rerank(Card current, string anchorId, bool before, Revision metadata, Revision order);
    void ClearClaim(Claim claim);
    GrantInfo WriteGrant(string principalId, string boardId, BoardRole role, string[]? columns, string[]? claimSources, string[]? destinations, GrantInfo? previous);
    MutationEffect ApplyAtomically(Func<MutationEffect> action);
    StoredResult? FindResult(OperationKey key);
    void StoreResult(OperationKey key, string inputHash, CommandResult result, ResourceAccess[] access);
    void AppendEvents(string actorId, ResourceAccess[] resources, string[] events, string? reason, WorkerBinding? worker = null);
    void ObserveIssuedWindow(string keyId, DateTimeOffset deadline);
    int PurgeExpiredResults();
    IReadOnlyList<HistoryEntry> ReadHistory(IAuthenticatedActor actor, string boardId, long beforeOrdinal, int take, string? cardId = null);
    (long Change,long Moves) ReadBoardMovements(IAuthenticatedActor actor,string boardId,long? afterChange);
}

public abstract record BoardMutation(string OperationContext, string OperationNonce);
public sealed record SetBehaviorMutation(string OperationContext,string OperationNonce,string? BoardId,string Mode,double? Hours,Revision? ExpectedAdministration):BoardMutation(OperationContext,OperationNonce);
public sealed record RenameBoardMutation(string OperationContext,string OperationNonce,string BoardId,string Name,Revision? ExpectedAdministration):BoardMutation(OperationContext,OperationNonce);
public sealed record CreateBoardMutation(string OperationContext, string OperationNonce, string Name) : BoardMutation(OperationContext, OperationNonce);
public sealed record CreateCardMutation(string OperationContext, string OperationNonce, string BoardId, string ColumnId,
    string Title, string? Description = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string[]? Tags = null) : BoardMutation(OperationContext, OperationNonce);
public sealed record EditCardMutation(string OperationContext, string OperationNonce, string CardId, string Title,
    string? Description, Revision? ExpectedContent, string? OverrideReason = null, Revision? ExpectedLease = null) : BoardMutation(OperationContext, OperationNonce);
public sealed record TagCardMutation(string OperationContext, string OperationNonce, string CardId, string[] Tags,
    Revision? ExpectedMetadata) : BoardMutation(OperationContext, OperationNonce);
public sealed record RankCardMutation(string OperationContext, string OperationNonce, string CardId, string AnchorId,
    bool Before, Revision? ExpectedMetadata, Revision? ExpectedOrder) : BoardMutation(OperationContext, OperationNonce);
public sealed record RemoveMemberMutation(string OperationContext,string OperationNonce,string PrincipalId,string BoardId,
    Revision? ExpectedAdministration) : BoardMutation(OperationContext,OperationNonce);
public sealed record GrantBoardMutation(string OperationContext, string OperationNonce, string PrincipalId, string BoardId,
    BoardRole Role, string[]? Columns, Revision? ExpectedAdministration = null, ColumnSelection? ClaimSources = null, ColumnSelection? MoveDestinations = null) : BoardMutation(OperationContext, OperationNonce);

public static class RevisionCodec {
    public static string StrongTag(Revision revision) => '"' + Encode(revision) + '"';
    public static string Encode(Revision revision) => Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(new WireRevision(1, revision)))
        .TrimEnd('=').Replace('+', '-').Replace('/', '_');
    public static Revision? Decode(string token) {
        if (token.Length is < 1 or > 1024 || token.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))) return null;
        try {
            var bytes = Convert.FromBase64String(token.Replace('-', '+').Replace('_', '/') + new string('=', (4-token.Length%4)%4));
            var wire = JsonSerializer.Deserialize<WireRevision>(bytes);
            return wire is { Version: 1, Revision.Counter: > 0 } && Enum.IsDefined(wire.Revision.Domain) ? wire.Revision : null;
        } catch (Exception e) when (e is FormatException or JsonException) { return null; }
    }
    sealed record WireRevision(int Version, Revision Revision);
}

public sealed record SetupBoardMutation(string OperationContext, string OperationNonce, string Name) : BoardMutation(OperationContext, OperationNonce);
public sealed record DeleteCardMutation(string OperationContext,string OperationNonce,string CardId,
    Revision? ExpectedContent,Revision? ExpectedMetadata,Revision? ExpectedOrder):BoardMutation(OperationContext,OperationNonce);
public sealed record RestoreCardMutation(string OperationContext,string OperationNonce,string CardId,string DestinationColumnId,
    Revision? ExpectedContent,Revision? ExpectedMetadata,Revision? ExpectedOrder):BoardMutation(OperationContext,OperationNonce);
public sealed record MoveCardMutation(string OperationContext, string OperationNonce, string CardId, string DestinationColumnId,
    Revision? ExpectedContent, Revision? ExpectedSourceOrder, Revision? ExpectedDestinationOrder) : BoardMutation(OperationContext, OperationNonce);

public sealed record CreateStateMutation(string OperationContext,string OperationNonce,string BoardId,string Name,Revision? ExpectedAdministration):BoardMutation(OperationContext,OperationNonce);
public sealed record RenameStateMutation(string OperationContext,string OperationNonce,string ColumnId,string Name,Revision? ExpectedAdministration):BoardMutation(OperationContext,OperationNonce);

public sealed record BoardStateSettings(BoardInfo Board,ColumnInfo[] Columns,bool CanOrganize,bool CanChangeList,bool CanRenameBoard,bool CanManageDeletedCards,bool CanViewMembers);

public sealed record ReorderStateMutation(string OperationContext,string OperationNonce,string BoardId,string ColumnId,string AnchorId,
    [property: System.Text.Json.Serialization.JsonRequired] bool Before, Revision? ExpectedAdministration):BoardMutation(OperationContext,OperationNonce);
public sealed record AddStatesMutation(string OperationContext,string OperationNonce,string BoardId,string[] Names,Revision? ExpectedAdministration):BoardMutation(OperationContext,OperationNonce);
public sealed record RemoveStateMutation(string OperationContext,string OperationNonce,string BoardId,string ColumnId,string DestinationId,
    Revision? ExpectedAdministration,Revision? ExpectedSourceOrder,Revision? ExpectedDestinationOrder):BoardMutation(OperationContext,OperationNonce);
