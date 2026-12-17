using System.Text.Json;

namespace Kanban.Application;

// Protocol credentials never pass through domain operation IDs. Administration does.
public sealed class OAuthApplication(IBoardStore store,MutationPipeline pipeline,OAuthTimingPolicy? timing=null) {
    readonly OAuthTimingPolicy policy=Checked(timing??new());
    static OAuthTimingPolicy Checked(OAuthTimingPolicy value){value.Validate();return value;}
    public Task<CommandResult> AdministerAsync(IAuthenticatedActor actor,BoardMutation request,CancellationToken ct=default) {
        if(!actor.IsDirectHuman || actor.Authorization is not null)return Task.FromResult(MutationPipeline.Failure(Outcome.PermissionDenied));
        try {
            BoardMutation normalized=request switch {
                RegisterAgentMutation m=>m with {Name=Label(m.Name)},
                ProvisionClientMutation m when m.Role is BoardRole.Reader or BoardRole.Contributor && ValidClient(new(m.OperationContext,m.OperationNonce,m.ClientId,m.Name,"pending",m.Confidential,m.Redirects))=>m with {Name=Label(m.Name),Redirects=m.Redirects.Distinct().OrderBy(r=>r.Uri,StringComparer.Ordinal).ToArray()},
                RegisterClientMutation m when ValidClient(m)=>m with {Name=Label(m.Name),Redirects=m.Redirects.Distinct().OrderBy(r=>r.Uri,StringComparer.Ordinal).ToArray()},
                RotateCredentialMutation m=>m,
                RevokeCredentialMutation m=>m,
                RevokeDelegationMutation m=>m,
                SetAgentStatusMutation m=>m,
                SetClientStatusMutation m=>m,
                _=>throw new ArgumentException("Invalid security operation")
            };
            var name=normalized switch {RegisterAgentMutation=>"identity.register.v1",ProvisionClientMutation=>"oauth.client.provision.v1",RegisterClientMutation=>"oauth.client.register.v1",RotateCredentialMutation=>"oauth.credential.rotate.v1",RevokeDelegationMutation=>"oauth.grant.revoke.v1",SetAgentStatusMutation=>"identity.status.v1",SetClientStatusMutation=>"oauth.client.status.v1",_=>"oauth.credential.revoke.v1"};
            var canonical=JsonSerializer.Serialize(normalized with {OperationContext="",OperationNonce=""},normalized.GetType());
            return pipeline.ExecuteAsync(actor,request.OperationContext,request.OperationNonce,name,canonical,
                tx=>tx.IsHumanAdministrator(actor)?Outcome.Success:Outcome.PermissionDenied,tx=>Apply(tx,normalized),ct);
        } catch(ArgumentException) {return Task.FromResult(MutationPipeline.Failure(Outcome.InvalidInput));}
    }
    static string Label(string value) {
        ArgumentNullException.ThrowIfNull(value);value=value.Normalize(System.Text.NormalizationForm.FormC);
        if(string.IsNullOrWhiteSpace(value) || value.Length>200 || value.Any(char.IsControl))throw new ArgumentException("Invalid label");
        return value;
    }
    static bool ValidClient(RegisterClientMutation m)=>m.ClientId is {Length:>0 and <=200} && m.ClientId.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_' or '.') &&
        m.Redirects is {Length:<=10} && (m.Confidential || m.Redirects.Length>0) && m.Redirects.All(OAuthRules.ValidRegistration);
    static MutationEffect Apply(IBoardTransaction tx,BoardMutation request) {
        if(request is ProvisionClientMutation provision) {
            if(tx.ReadOAuthClient(provision.ClientId) is not null)return new(Outcome.OperationConflict);
            if(tx.ReadBoard(provision.BoardId) is null)return new(Outcome.NotFound);
            var principal=tx.RegisterAgent(provision.Name);
            var registered=tx.RegisterOAuthClient(provision.ClientId,provision.Name,principal,provision.Confidential,provision.Redirects);
            var credential=provision.Confidential?tx.IssueCredential(registered):null;
            var boardGrant=tx.WriteGrant(principal,provision.BoardId,provision.Role,null,null,null,null);
            return new(Outcome.Success,new(Grant:boardGrant,Security:new(PrincipalId:principal,Client:tx.ReadOAuthClient(registered.Id),IssuedCredential:credential,Agent:tx.ReadAgent(principal))),true,
                ["identity.registered","oauth.client.registered","grant.changed"],[new(provision.BoardId)],JsonSerializer.Serialize(new{principalId=principal,clientId=registered.Id}));
        }
        if(request is RegisterAgentMutation agent) {
            var id=tx.RegisterAgent(agent.Name);
            return new(Outcome.Success,new(Security:new(PrincipalId:id,Agent:tx.ReadAgent(id))),true,["identity.registered"],Reason:JsonSerializer.Serialize(new{principalId=id}));
        }
        if(request is RegisterClientMutation client) {
            if(!tx.IsAgent(client.PrincipalId))return new(Outcome.InvalidInput);
            if(tx.ReadOAuthClient(client.ClientId) is not null)return new(Outcome.OperationConflict);
            var saved=tx.RegisterOAuthClient(client.ClientId,client.Name,client.PrincipalId,client.Confidential,client.Redirects);
            var credential=client.Confidential?tx.IssueCredential(saved):null;
            return new(Outcome.Success,new(Security:new(Client:tx.ReadOAuthClient(saved.Id),IssuedCredential:credential)),true,["oauth.client.registered"],Reason:JsonSerializer.Serialize(new{clientId=saved.Id}));
        }
        if(request is RotateCredentialMutation rotate) {
            var rotatingClient=tx.ReadOAuthClient(rotate.ClientId);
            if(rotatingClient is not {Confidential:true,Enabled:true} || !tx.IsAgent(rotatingClient.PrincipalId))return new(Outcome.NotFound);
            if(rotate.ExpectedAdministration is null)return new(Outcome.MissingPrecondition);
            if(rotate.ExpectedAdministration!=rotatingClient.Administration)return new(Outcome.StalePrecondition);
            var credential=tx.IssueCredential(rotatingClient);
            return new(Outcome.Success,new(Security:new(Client:tx.ReadOAuthClient(rotatingClient.Id),IssuedCredential:credential)),true,["oauth.credential.rotated"],Reason:JsonSerializer.Serialize(new{clientId=rotatingClient.Id,credentialId=credential.Credential.Id}));
        }
        if(request is RevokeCredentialMutation revoke) {
            var credential=tx.ReadCredential(revoke.CredentialId);
            if(credential is null)return new(Outcome.NotFound);
            if(revoke.ExpectedAdministration is null)return new(Outcome.MissingPrecondition);
            if(revoke.ExpectedAdministration!=credential.Administration)return new(Outcome.StalePrecondition);
            var saved=credential.Revoked?credential:tx.RevokeCredential(credential);
            return new(Outcome.Success,new(Security:new(Credential:saved)),!credential.Revoked,["oauth.credential.revoked"],Reason:JsonSerializer.Serialize(new{clientId=credential.ClientId,credentialId=credential.Id}));
        }
        if(request is SetAgentStatusMutation agentStatus) {
            var currentAgent=tx.ReadAgent(agentStatus.PrincipalId);
            if(currentAgent is null)return new(Outcome.NotFound);
            if(agentStatus.ExpectedAdministration is null)return new(Outcome.MissingPrecondition);
            if(agentStatus.ExpectedAdministration!=currentAgent.Administration)return new(Outcome.StalePrecondition);
            var saved=currentAgent.Enabled==agentStatus.Enabled?currentAgent:tx.SetAgentStatus(currentAgent.Id,agentStatus.Enabled);
            return new(Outcome.Success,new(Security:new(Agent:saved)),currentAgent.Enabled!=saved.Enabled,["identity.status.changed"],Reason:JsonSerializer.Serialize(new{principalId=saved.Id,enabled=saved.Enabled}));
        }
        if(request is SetClientStatusMutation clientStatus) {
            var currentClient=tx.ReadOAuthClient(clientStatus.ClientId);
            if(currentClient is null)return new(Outcome.NotFound);
            if(clientStatus.ExpectedAdministration is null)return new(Outcome.MissingPrecondition);
            if(clientStatus.ExpectedAdministration!=currentClient.Administration)return new(Outcome.StalePrecondition);
            var saved=currentClient.Enabled==clientStatus.Enabled?currentClient:tx.SetClientStatus(currentClient.Id,clientStatus.Enabled);
            return new(Outcome.Success,new(Security:new(Client:saved)),currentClient.Enabled!=saved.Enabled,["oauth.client.status.changed"],Reason:JsonSerializer.Serialize(new{clientId=saved.Id,enabled=saved.Enabled}));
        }
        if(request is RevokeDelegationMutation revokeGrant) {
            var grant=tx.ReadDelegation(revokeGrant.GrantId);
            if(grant is null)return new(Outcome.NotFound);
            if(revokeGrant.ExpectedAdministration is null)return new(Outcome.MissingPrecondition);
            if(revokeGrant.ExpectedAdministration!=grant.Administration)return new(Outcome.StalePrecondition);
            if(!grant.Revoked)tx.RevokeDelegation(grant.Id);
            return new(Outcome.Success,new(Security:new(Grant:tx.ReadDelegation(grant.Id))),!grant.Revoked,["oauth.grant.revoked"],Reason:JsonSerializer.Serialize(new{grantId=grant.Id}));
        }
        return new(Outcome.InvalidInput);
    }
    public Task<IssuedAccessToken?> ClientCredentialsAsync(string clientId,string secret,string resource,string scopes,CancellationToken ct=default) {
        var normalized=OAuthRules.NormalizeScopes(scopes);
        if(normalized is null || resource!="https://localhost:7443/mcp/v2")return Task.FromResult<IssuedAccessToken?>(null);
        return store.TransactAsync<IssuedAccessToken?>(tx=> {
            var client=tx.ReadOAuthClient(clientId);
            if(client is not {Enabled:true,Confidential:true} || client.Resource!=resource || !tx.IsAgent(client.PrincipalId))return null;
            var credential=tx.AuthenticateClient(clientId,secret);
            if(credential is null)return null;
            var token=OAuthRules.RandomSecret();
            tx.SaveAccessToken(new(OAuthRules.Hash(token),tx.Generation,"https://localhost:7443",resource,client.PrincipalId,client.Id,credential.Id,null,normalized,tx.Now+policy.AccessLifetime,false));
            tx.AppendEvents(client.PrincipalId,[],["oauth.access.issued"],null);
            return new(token,(int)policy.AccessLifetime.TotalSeconds,normalized);
        },ct);
    }
    public Task<bool> RevokeAsync(string clientId,string? secret,string token,CancellationToken ct=default)=>store.TransactAsync(tx=> {
        var client=tx.ReadOAuthClient(clientId);
        if(client is not {Enabled:true} || !tx.IsAgent(client.PrincipalId) || (client.Confidential?(secret is null || tx.AuthenticateClient(clientId,secret) is null):secret is not null))return false;
        var hash=OAuthRules.Hash(token);var refresh=tx.ReadRefresh(hash);
        if(refresh is not null && tx.ReadRefreshFamily(refresh.FamilyId) is {} family && family.ClientId==clientId) {
            tx.RevokeRefreshFamily(family.Id);tx.AppendEvents(client.PrincipalId,[],["oauth.family.revoked"],family.Id);return true;
        }
        if(tx.RevokeAccessToken(hash,clientId))tx.AppendEvents(client.PrincipalId,[],["oauth.access.revoked"],null);
        return true;
    },ct);
}
