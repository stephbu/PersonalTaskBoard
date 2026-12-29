namespace Kanban.Application;

// This binding is minted by the bearer handler from a current stored token, never a tool argument.
public sealed record TokenBinding(string TokenHash);
public sealed record OAuthClient(string Id,string Name,string PrincipalId,bool Confidential,RegisteredRedirect[] Redirects,bool Enabled,Revision Administration,string Resource,bool Preauthorized=false,string? OwnerId=null);
public sealed record RegisteredRedirect(string Uri,bool DynamicLoopbackPort=false);
public sealed record CredentialInfo(string Id,string ClientId,bool Revoked,Revision Administration);
public sealed record OwnedClient(OAuthClient Client,ProvisionBoard[] Boards);
public sealed record IssuedCredential(CredentialInfo Credential,string Secret);
public sealed record OAuthToken(string Hash,Guid Generation,string Issuer,string Resource,string PrincipalId,string ClientId,
    string? CredentialId,string? GrantId,string Scopes,DateTimeOffset ExpiresAt,bool Revoked,string? CodeHash=null,string? FamilyId=null);
public sealed record IssuedAccessToken(string AccessToken,int ExpiresIn,string Scope,string? RefreshToken=null);
public sealed record SecurityData(string? PrincipalId=null,OAuthClient? Client=null,IssuedCredential? IssuedCredential=null,CredentialInfo? Credential=null,DelegatedGrant? Grant=null,AgentInfo? Agent=null,string? DeletedClientId=null);
public sealed record RegisterAgentMutation(string OperationContext,string OperationNonce,string Name):BoardMutation(OperationContext,OperationNonce);
public sealed record RegisterClientMutation(string OperationContext,string OperationNonce,string ClientId,string Name,string PrincipalId,
    bool Confidential,RegisteredRedirect[] Redirects):BoardMutation(OperationContext,OperationNonce);
public sealed record RotateCredentialMutation(string OperationContext,string OperationNonce,string ClientId,Revision? ExpectedAdministration):BoardMutation(OperationContext,OperationNonce);
public sealed record RevokeCredentialMutation(string OperationContext,string OperationNonce,string CredentialId,Revision? ExpectedAdministration):BoardMutation(OperationContext,OperationNonce);

public interface IOAuthTransaction {
    bool IsActorActive(IAuthenticatedActor actor);
    bool IsAgent(string principalId);
    bool IsPrivateAgent(string principalId);
    bool WasClientDeleted(string clientId);
    string? DeletedClientOwner(string clientId);
    long DeleteOAuthClient(OAuthClient client);
    AgentInfo? ReadAgent(string id);
    AgentInfo SetAgentStatus(string id,bool enabled);
    OAuthClient SetClientStatus(string id,bool enabled);
    string RegisterAgent(string name);
    OwnedClient[] ListOwnedClients(string ownerId,string after,int take);
    GrantInfo[] ReadPrivateAgentGrants(string principalId);
    OAuthClient UpdatePrivateAgentAccess(OAuthClient client,ProvisionBoard[] boards);
    OAuthClient? ReadOAuthClient(string id);
    OAuthClient RegisterOAuthClient(string id,string name,string principalId,bool confidential,RegisteredRedirect[] redirects,bool preauthorized=false,string? ownerId=null);
    IssuedCredential IssueCredential(OAuthClient client);
    CredentialInfo? ReadCredential(string id);
    CredentialInfo RevokeCredential(CredentialInfo credential);
    CredentialInfo? AuthenticateClient(string clientId,string secret);
    OAuthToken? ReadAccessToken(string hash);
    void SaveAccessToken(OAuthToken token);
    bool RevokeAccessToken(string hash,string clientId);
}

public sealed record AuthorizationRequest(string ClientId,string RedirectUri,string Resource,string Scope,string ResponseType,string CodeChallenge,string CodeChallengeMethod,string State);
public sealed record AuthorizationStart(string? Error,string? Continuation=null,string? SafeRedirect=null,string? State=null);
public sealed record PendingAuthorization(string Hash,string ClientId,string RedirectUri,string Resource,string Scopes,string Challenge,string State,DateTimeOffset ExpiresAt,string? HumanId=null,string? HumanSession=null,bool Completed=false,Guid Generation=default,ConsentBoard[]? ReviewedBoards=null,string? ReviewHash=null,bool RefreshAllowed=false);
public sealed record ConsentBoard(BoardInfo Board,BoardRole MaximumRole,string[] Columns);
public sealed record ConsentSelection(string BoardId,BoardRole Role);
public sealed record GrantBoardCap(string BoardId,BoardRole Role,string[] Columns);
public sealed record DelegatedGrant(string Id,string ClientId,string PrincipalId,string HumanId,string Scopes,GrantBoardCap[] Boards,bool Revoked,Revision Administration,Guid Generation=default,bool AllowRefresh=false);
public sealed record ConsentView(string? Error,PendingAuthorization? Pending=null,OAuthClient? Client=null,ConsentBoard[]? Boards=null,string? Review=null);
public sealed record AuthorizationApproval(string? Error,string? RedirectUri=null,string? State=null,string? Code=null);
public sealed record AuthorizationCode(string Hash,string ClientId,string RedirectUri,string Resource,string Challenge,string GrantId,DateTimeOffset ExpiresAt,bool Consumed=false,Guid Generation=default);
public sealed record CodeExchange(string? Error,IssuedAccessToken? Issued=null);
public sealed record RevokeDelegationMutation(string OperationContext,string OperationNonce,string GrantId,Revision? ExpectedAdministration):BoardMutation(OperationContext,OperationNonce);
public interface IOAuthDelegationTransaction {
    bool SavePending(PendingAuthorization pending);
    PendingAuthorization? ReadPending(string hash);
    void BindPending(string hash,string humanId,string humanSession);
    void CompletePending(string hash);
    void SaveConsentReview(string hash,string reviewHash,ConsentBoard[] boards,bool refreshAllowed);
    ConsentBoard[] ConsentBoards(string humanId,string principalId,string scopes);
    DelegatedGrant SaveDelegation(string clientId,string principalId,string humanId,string scopes,GrantBoardCap[] boards,bool allowRefresh);
    DelegatedGrant? ReadDelegation(string id);
    bool DelegationAllows(DelegatedGrant grant,ResourceAccess resource,BoardRole minimum);
    void RevokeDelegation(string id);
    void SaveCode(AuthorizationCode code);
    AuthorizationCode? ReadCode(string hash);
    bool ConsumeCode(string hash);
    void RevokeCodeTokens(string hash);
}

public sealed record AgentInfo(string Id,string Name,bool Enabled,Revision Administration);
public sealed record SetAgentStatusMutation(string OperationContext,string OperationNonce,string PrincipalId,bool Enabled,Revision? ExpectedAdministration):BoardMutation(OperationContext,OperationNonce);
public sealed record SetClientStatusMutation(string OperationContext,string OperationNonce,string ClientId,bool Enabled,Revision? ExpectedAdministration):BoardMutation(OperationContext,OperationNonce);
public sealed record DeleteClientMutation(string OperationContext,string OperationNonce,string ClientId,Revision? ExpectedAdministration):BoardMutation(OperationContext,OperationNonce);
public sealed record SetPrivateAgentAccessMutation(string OperationContext,string OperationNonce,string ClientId,ProvisionBoard[] Boards,Revision? ExpectedAdministration):BoardMutation(OperationContext,OperationNonce);
public sealed record ProvisionBoard(string BoardId,BoardRole Role,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    ColumnSelection? ClaimSources=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    ColumnSelection? MoveDestinations=null);
public sealed record ProvisionClientMutation(string OperationContext,string OperationNonce,string ClientId,string Name,string BoardId,BoardRole Role,bool Confidential,RegisteredRedirect[] Redirects,
    ProvisionBoard[]? AdditionalBoards=null,bool Preauthorized=false,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    ColumnSelection? ClaimSources=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    ColumnSelection? MoveDestinations=null):BoardMutation(OperationContext,OperationNonce);

public static class PrivateAgentPermissions {
    public static ColumnSelection? Normalize(ColumnSelection? selection) {
        if(selection is null)return null;
        if(selection.Columns is null || selection.Columns.Length>200 || selection.Columns.Any(id=>id is not {Length:>0 and <=128}) ||
           selection.All && selection.Columns.Length!=0)throw new ArgumentException("Invalid column selection");
        return selection with {Columns=selection.Columns.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray()};
    }
    public static ProvisionBoard Normalize(ProvisionBoard board)=>board with {
        ClaimSources=Normalize(board.ClaimSources),MoveDestinations=Normalize(board.MoveDestinations)
    };
    public static string[]? Resolve(ColumnSelection? requested,string[]? previous)=>
        requested is null?previous:requested.All?null:requested.Columns;
    public static bool Same(string[]? left,string[]? right)=>
        left is null?right is null:right is not null && left.SequenceEqual(right,StringComparer.Ordinal);
    public static bool Matches(GrantInfo grant,ProvisionBoard board)=>
        grant.Role==board.Role && Same(grant.ClaimSources,Resolve(board.ClaimSources,grant.ClaimSources)) &&
        Same(grant.MoveDestinations,Resolve(board.MoveDestinations,grant.MoveDestinations));
    public static ProvisionBoard Describe(GrantInfo grant)=>new(grant.BoardId,grant.Role,
        new(grant.ClaimSources is null,grant.ClaimSources??[]),new(grant.MoveDestinations is null,grant.MoveDestinations??[]));
}

public sealed record OAuthTimingPolicy {
    public TimeSpan AccessLifetime {get;init;}=TimeSpan.FromHours(1);
    public TimeSpan RefreshIdle {get;init;}=TimeSpan.FromDays(30);
    public void Validate() {
        if(AccessLifetime<TimeSpan.FromMinutes(1)||AccessLifetime>TimeSpan.FromDays(1)||RefreshIdle<TimeSpan.FromDays(1)||RefreshIdle>TimeSpan.FromDays(365))throw new ArgumentException("Invalid OAuth timing policy");
    }
}
public interface IRefreshIssuanceGate {bool Enabled {get;}}
// G4 verified: strict one-time rotation, affected-family revocation and explicit reauthorization.
public sealed class VerifiedRefreshGate:IRefreshIssuanceGate {public bool Enabled=>true;}
public sealed class ClosedRefreshGate:IRefreshIssuanceGate {public bool Enabled=>false;}
public sealed record RefreshFamily(string Id,Guid Generation,string ClientId,string GrantId,DateTimeOffset IdleExpiresAt,bool Revoked);
public sealed record RefreshCredential(string Hash,string FamilyId,bool Consumed,string Scopes);
public interface IOAuthRefreshTransaction {
    RefreshFamily CreateRefreshFamily(string clientId,string grantId,TimeSpan idle);
    RefreshFamily? ReadRefreshFamily(string id);
    void SaveRefresh(RefreshCredential token);
    RefreshCredential? ReadRefresh(string hash);
    bool ConsumeRefresh(string hash);
    void TouchRefreshFamily(string id,TimeSpan idle);
    void RevokeRefreshFamily(string id);
}
