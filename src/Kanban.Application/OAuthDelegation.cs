namespace Kanban.Application;

// Google browser authentication and these downstream protocol transactions have distinct state.
public sealed class OAuthDelegation(IBoardStore store,IRefreshIssuanceGate? gate=null,OAuthTimingPolicy? timing=null) {
    readonly OAuthTimingPolicy policy=Checked(timing??new());
    static OAuthTimingPolicy Checked(OAuthTimingPolicy value){value.Validate();return value;}
    static bool DirectHuman(IAuthenticatedActor actor)=>actor.IsDirectHuman && actor.Authorization is null && !string.IsNullOrEmpty(actor.HumanSessionId);
    public Task<AuthorizationStart> BeginAsync(AuthorizationRequest request,CancellationToken ct=default)=>store.TransactAsync(tx=> {
        var client=tx.ReadOAuthClient(request.ClientId);
        if(client is not {Enabled:true,Confidential:false,Preauthorized:true,OwnerId:not null} || !tx.IsAgent(client.PrincipalId))return new AuthorizationStart("unauthorized_client");
        if(request.RedirectUri is null || !client.Redirects.Any(r=>OAuthRules.RedirectMatches(r,request.RedirectUri)))return new("invalid_request");
        var safe=request.RedirectUri;
        var state=request.State is {Length:>0 and <=2048} && !request.State.Any(char.IsControl)?request.State:null;
        AuthorizationStart Fail(string error)=>new(error,SafeRedirect:safe,State:state);
        if(state is null)return Fail("invalid_request");
        if(request.ResponseType!="code")return Fail("unsupported_response_type");
        if(request.Resource!=OAuthRules.Resource || client.Resource!=request.Resource)return Fail("invalid_target");
        var scope=OAuthRules.NormalizeScopes(request.Scope);
        if(scope is null)return Fail("invalid_scope");
        if(request.CodeChallengeMethod!="S256" || !OAuthRules.ValidPkceChallenge(request.CodeChallenge))return Fail("invalid_request");
        var continuation=OAuthRules.RandomSecret();
        var saved=tx.SavePending(new(OAuthRules.Hash(continuation),client.Id,safe,request.Resource,scope,request.CodeChallenge,state,tx.Now.AddMinutes(10),Generation:tx.Generation));
        return saved?new(null,continuation):Fail("temporarily_unavailable");
    },ct);
    public Task<ConsentView> InspectAsync(IAuthenticatedActor human,string continuation,CancellationToken ct=default)=>store.TransactAsync(tx=> {
        if(!DirectHuman(human) || !tx.IsActorActive(human) || continuation.Length!=43)return new ConsentView("access_denied");
        var pending=tx.ReadPending(OAuthRules.Hash(continuation));
        if(pending is null || pending.Generation!=tx.Generation || pending.Completed || pending.ExpiresAt<=tx.Now)return new("invalid_request");
        if(pending.HumanId is null) {
            tx.BindPending(pending.Hash,human.PrincipalId,human.HumanSessionId!);
            pending=tx.ReadPending(pending.Hash)!;
        }
        if(pending.HumanId!=human.PrincipalId || pending.HumanSession!=human.HumanSessionId)return new("access_denied");
        var client=tx.ReadOAuthClient(pending.ClientId);
        if(client is not {Enabled:true,Confidential:false,Preauthorized:true,OwnerId:not null} || !tx.IsAgent(client.PrincipalId))return new("unauthorized_client");
        if(client.OwnerId!=human.PrincipalId)return new("access_denied");
        var boards=tx.ConsentBoards(human.PrincipalId,client.PrincipalId,pending.Scopes);
        var review=OAuthRules.RandomSecret();
        tx.SaveConsentReview(pending.Hash,OAuthRules.Hash(review),boards,gate?.Enabled==true);
        return new(null,pending with{RefreshAllowed=gate?.Enabled==true},client,boards,review);
    },ct);
    public Task<AuthorizationApproval> ApproveAsync(IAuthenticatedActor human,string continuation,ConsentSelection[] selection,bool approve,string review,CancellationToken ct=default)=>store.TransactAsync(tx=> {
        if(!DirectHuman(human) || !tx.IsActorActive(human) || continuation.Length!=43)return new AuthorizationApproval("access_denied");
        var pending=tx.ReadPending(OAuthRules.Hash(continuation));
        if(pending is null || pending.Generation!=tx.Generation || pending.Completed || pending.ExpiresAt<=tx.Now || pending.HumanId!=human.PrincipalId || pending.HumanSession!=human.HumanSessionId || pending.ReviewedBoards is null || review.Length!=43 || pending.ReviewHash!=OAuthRules.Hash(review))return new("invalid_request");
        var client=tx.ReadOAuthClient(pending.ClientId);
        if(client is not {Enabled:true,Confidential:false,Preauthorized:true,OwnerId:not null} || !tx.IsAgent(client.PrincipalId))return new("unauthorized_client");
        if(client.OwnerId!=human.PrincipalId)return new("access_denied");
        if(!approve) {tx.CompletePending(pending.Hash);return new("access_denied",pending.RedirectUri,pending.State);}
        if(selection is not {Length:>0 and <=200} || selection.Select(s=>s.BoardId).Distinct(StringComparer.Ordinal).Count()!=selection.Length)return new("invalid_request");
        var candidates=tx.ConsentBoards(human.PrincipalId,client.PrincipalId,pending.Scopes).ToDictionary(b=>b.Board.Id,StringComparer.Ordinal);
        var reviewed=pending.ReviewedBoards.ToDictionary(b=>b.Board.Id,StringComparer.Ordinal);
        var boards=new List<GrantBoardCap>();
        foreach(var item in selection) {
            if(item.Role is not (BoardRole.Reader or BoardRole.Contributor) || !reviewed.TryGetValue(item.BoardId,out var shown) || !candidates.TryGetValue(item.BoardId,out var candidate) || candidate.MaximumRole<item.Role || shown.MaximumRole<item.Role)return new("access_denied");
            // A GET rendered in another tab cannot replace this reviewed ceiling.
            // Current reductions apply now; new capabilities never enter this grant.
            var columns=shown.Columns.Intersect(candidate.Columns,StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            if(columns.Length==0)return new("access_denied");
            boards.Add(new(item.BoardId,item.Role,columns));
        }
        var scopes=boards.Any(b=>b.Role==BoardRole.Contributor)?pending.Scopes:OAuthRules.ReadScope;
        var grant=tx.SaveDelegation(client.Id,client.PrincipalId,human.PrincipalId,scopes,boards.OrderBy(b=>b.BoardId,StringComparer.Ordinal).ToArray(),pending.RefreshAllowed);
        var code=OAuthRules.RandomSecret();
        tx.SaveCode(new(OAuthRules.Hash(code),client.Id,pending.RedirectUri,pending.Resource,pending.Challenge,grant.Id,tx.Now.AddSeconds(60),Generation:tx.Generation));
        tx.CompletePending(pending.Hash);
        tx.AppendEvents(human.PrincipalId,boards.Select(b=>new ResourceAccess(b.BoardId)).ToArray(),["oauth.delegation.approved"],null);
        return new(null,pending.RedirectUri,pending.State,code);
    },ct);
    public Task<CodeExchange> ExchangeAsync(string clientId,string? secret,string code,string redirect,string resource,string verifier,CancellationToken ct=default)=>store.TransactAsync(tx=> {
        var client=tx.ReadOAuthClient(clientId);
        if(client is not {Enabled:true,Confidential:false,Preauthorized:true,OwnerId:not null} || !tx.IsAgent(client.PrincipalId))return new CodeExchange("invalid_client");
        var credential=secret is null?null:tx.AuthenticateClient(client.Id,secret);
        if(client.Confidential?(credential is null):(secret is not null))return new("invalid_client");
        if(code.Length!=43)return new("invalid_grant");
        var stored=tx.ReadCode(OAuthRules.Hash(code));
        if(stored is null || stored.Generation!=tx.Generation || stored.ClientId!=client.Id || stored.RedirectUri!=redirect || stored.Resource!=resource || resource!=OAuthRules.Resource || client.Resource!=resource || !OAuthRules.VerifyPkce(stored.Challenge,verifier))return new("invalid_grant");
        var grant=tx.ReadDelegation(stored.GrantId);
        if(grant is not {Revoked:false} || grant.Generation!=tx.Generation || grant.PrincipalId!=client.PrincipalId || grant.ClientId!=client.Id || grant.HumanId!=client.OwnerId || !tx.IsEnabled(grant.HumanId))return new("invalid_grant");
        if(stored.Consumed) {
            // RFC 6749 4.1.2: deny replay and revoke tokens issued from this code.
            tx.RevokeCodeTokens(stored.Hash);tx.AppendEvents(client.PrincipalId,[],["oauth.code.replayed"],null);
            return new("invalid_grant");
        }
        if(stored.ExpiresAt<=tx.Now || !tx.ConsumeCode(stored.Hash))return new("invalid_grant");
        var access=OAuthRules.RandomSecret();
        var family=gate?.Enabled==true && grant.AllowRefresh?tx.CreateRefreshFamily(client.Id,grant.Id,policy.RefreshIdle):null;
        var refresh=family is null?null:OAuthRules.RandomSecret();
        if(refresh is not null)tx.SaveRefresh(new(OAuthRules.Hash(refresh),family!.Id,false,grant.Scopes));
        tx.SaveAccessToken(new(OAuthRules.Hash(access),tx.Generation,"https://localhost:7443",resource,client.PrincipalId,client.Id,credential?.Id,grant.Id,grant.Scopes,tx.Now+policy.AccessLifetime,false,stored.Hash,family?.Id));
        tx.AppendEvents(client.PrincipalId,[],["oauth.code.exchanged"],null);
        return new(null,new(access,(int)policy.AccessLifetime.TotalSeconds,grant.Scopes,refresh));
    },ct);
}
