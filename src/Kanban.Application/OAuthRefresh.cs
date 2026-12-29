namespace Kanban.Application;

// Verified RFC 9700 rotation profile: one-time consumption and affected-family replay revocation.
public sealed class OAuthRefresh(IBoardStore store,IRefreshIssuanceGate? gate=null,OAuthTimingPolicy? timing=null) {
    readonly OAuthTimingPolicy policy=Checked(timing??new());
    static OAuthTimingPolicy Checked(OAuthTimingPolicy value){value.Validate();return value;}
    public Task<CodeExchange> RotateAsync(string clientId,string? secret,string refresh,string resource,string? scopes=null,CancellationToken ct=default) {
        if(gate?.Enabled!=true)return Task.FromResult(new CodeExchange("unsupported_grant_type"));
        if(refresh.Length!=43)return Task.FromResult(new CodeExchange("invalid_grant"));
        return store.TransactAsync(tx=> {
            var client=tx.ReadOAuthClient(clientId);
            if(client is not {Enabled:true,Confidential:false,Preauthorized:true,OwnerId:not null}||!tx.IsAgent(client.PrincipalId))return new CodeExchange("invalid_client");
            var credential=secret is null?null:tx.AuthenticateClient(clientId,secret);
            if(client.Confidential?(credential is null):(secret is not null))return new("invalid_client");
            var stored=tx.ReadRefresh(OAuthRules.Hash(refresh));var family=stored is null?null:tx.ReadRefreshFamily(stored.FamilyId);
            if(family is null || family.ClientId!=client.Id || family.Generation!=tx.Generation || family.Revoked || family.IdleExpiresAt<=tx.Now || resource!=OAuthRules.Resource || client.Resource!=resource)return new("invalid_grant");
            var grant=tx.ReadDelegation(family.GrantId);
            if(grant is not {Revoked:false,AllowRefresh:true} || grant.Boards.Any(board=>!board.AllStates) || grant.Generation!=tx.Generation || grant.ClientId!=client.Id || grant.PrincipalId!=client.PrincipalId || grant.HumanId!=client.OwnerId || !tx.IsEnabled(grant.HumanId))return new("invalid_grant");
            if(stored!.Consumed) {
                tx.RevokeRefreshFamily(family.Id);
                tx.AppendEvents(client.PrincipalId,[],["oauth.refresh.reused"],family.Id);
                return new("invalid_grant");
            }
            var requested=scopes is null?stored.Scopes:OAuthRules.NormalizeScopes(scopes);
            if(requested is null || requested.Split(' ').Any(s=>(!stored.Scopes.Split(' ').Contains(s,StringComparer.Ordinal)||!grant.Scopes.Split(' ').Contains(s,StringComparer.Ordinal))))return new("invalid_scope");
            if(!tx.ConsumeRefresh(stored.Hash))return new("invalid_grant");
            var replacement=OAuthRules.RandomSecret();var access=OAuthRules.RandomSecret();
            tx.SaveRefresh(new(OAuthRules.Hash(replacement),family.Id,false,requested));tx.TouchRefreshFamily(family.Id,policy.RefreshIdle);
            tx.SaveAccessToken(new(OAuthRules.AccessTokenHash(access),tx.Generation,"https://localhost:7443",resource,client.PrincipalId,client.Id,credential?.Id,grant.Id,requested,tx.Now+policy.AccessLifetime,false,FamilyId:family.Id));
            tx.AppendEvents(client.PrincipalId,[],["oauth.refresh.rotated"],family.Id);
            return new(null,new(access,(int)policy.AccessLifetime.TotalSeconds,requested,replacement));
        },ct);
    }
}
