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
                ProvisionClientMutation m when ValidProvision(m)=>m with {Name=Label(m.Name),Redirects=m.Redirects.Distinct().OrderBy(r=>r.Uri,StringComparer.Ordinal).ToArray(),
                    ClaimSources=PrivateAgentPermissions.Normalize(m.ClaimSources),MoveDestinations=PrivateAgentPermissions.Normalize(m.MoveDestinations),
                    AdditionalBoards=m.AdditionalBoards?.Select(PrivateAgentPermissions.Normalize).OrderBy(b=>b.BoardId,StringComparer.Ordinal).ToArray()},
                RegisterClientMutation m when m.Confidential && ValidClient(m)=>m with {Name=Label(m.Name),Redirects=m.Redirects.Distinct().OrderBy(r=>r.Uri,StringComparer.Ordinal).ToArray()},
                RotateCredentialMutation m=>m,
                RevokeCredentialMutation m=>m,
                RevokeDelegationMutation m=>m,
                SetAgentStatusMutation m=>m,
                SetClientStatusMutation m=>m,
                DeleteClientMutation m when m.ClientId is {Length:>0 and <=200} && m.ClientId.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_' or '.')=>m,
                SetPrivateAgentAccessMutation m when ValidBoards(m.Boards)=>m with {Boards=m.Boards.Select(PrivateAgentPermissions.Normalize).OrderBy(b=>b.BoardId,StringComparer.Ordinal).ToArray()},
                _=>throw new ArgumentException("Invalid security operation")
            };
            var name=normalized switch {RegisterAgentMutation=>"identity.register.v1",ProvisionClientMutation=>"oauth.client.provision.v1",RegisterClientMutation=>"oauth.client.register.v1",RotateCredentialMutation=>"oauth.credential.rotate.v1",RevokeDelegationMutation=>"oauth.grant.revoke.v1",SetAgentStatusMutation=>"identity.status.v1",SetClientStatusMutation=>"oauth.client.status.v1",DeleteClientMutation=>"oauth.client.delete.v1",SetPrivateAgentAccessMutation=>"oauth.client.access.v1",_=>"oauth.credential.revoke.v1"};
            var canonical=JsonSerializer.Serialize(normalized with {OperationContext="",OperationNonce=""},normalized.GetType());
            return pipeline.ExecuteAsync(actor,request.OperationContext,request.OperationNonce,name,canonical,
                tx=>CanAdminister(tx,actor,normalized)?Outcome.Success:Outcome.PermissionDenied,tx=>Apply(tx,normalized,actor),ct);
        } catch(ArgumentException) {return Task.FromResult(MutationPipeline.Failure(Outcome.InvalidInput));}
    }
    static bool CanAdminister(IBoardTransaction tx,IAuthenticatedActor actor,BoardMutation request) {
        if(request is SetPrivateAgentAccessMutation access)
            return tx.IsActorActive(actor) && tx.ReadOAuthClient(access.ClientId) is {Preauthorized:true,OwnerId:not null} owned && owned.OwnerId==actor.PrincipalId;
        if(request is SetClientStatusMutation status && tx.ReadOAuthClient(status.ClientId) is {OwnerId:not null} client)
            return tx.IsActorActive(actor) && client.OwnerId==actor.PrincipalId;
        if(request is DeleteClientMutation deletion) {
            var existing=tx.ReadOAuthClient(deletion.ClientId);
            var owner=existing is null?tx.DeletedClientOwner(deletion.ClientId):existing.OwnerId;
            return owner is not null?tx.IsActorActive(actor) && owner==actor.PrincipalId:tx.IsHumanAdministrator(actor);
        }
        return tx.IsHumanAdministrator(actor) || request is ProvisionClientMutation {Preauthorized:true,Confidential:false} && tx.IsActorActive(actor);
    }
    static string Label(string value) {
        ArgumentNullException.ThrowIfNull(value);value=value.Normalize(System.Text.NormalizationForm.FormC);
        if(string.IsNullOrWhiteSpace(value) || value.Length>200 || value.Any(char.IsControl))throw new ArgumentException("Invalid label");
        return value;
    }
    static bool ValidClient(RegisterClientMutation m)=>m.ClientId is {Length:>0 and <=200} && m.ClientId.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_' or '.') &&
        m.Redirects is {Length:<=10} && (m.Confidential || m.Redirects.Length>0) && m.Redirects.All(r=>r is not null && OAuthRules.ValidRegistration(r));
    static bool ValidBoards(ProvisionBoard[]? boards)=>boards is {Length:<=200} &&
        boards.All(b=>b is not null && b.BoardId is {Length:>0 and <=200} && b.Role is BoardRole.Reader or BoardRole.Contributor) &&
        boards.Select(b=>b.BoardId).Distinct(StringComparer.Ordinal).Count()==boards.Length;
    static bool ValidProvision(ProvisionClientMutation m) =>
        m.Role is BoardRole.Reader or BoardRole.Contributor && !string.IsNullOrEmpty(m.BoardId) &&
        m.Preauthorized!=m.Confidential &&
        (!m.Confidential || m.ClaimSources is null && m.MoveDestinations is null && (m.AdditionalBoards is null || m.AdditionalBoards.All(b=>b is not null && b.ClaimSources is null && b.MoveDestinations is null))) &&
        ValidClient(new(m.OperationContext,m.OperationNonce,m.ClientId,m.Name,"pending",m.Confidential,m.Redirects)) &&
        (m.AdditionalBoards is null || m.AdditionalBoards.Length<=199 &&
            m.AdditionalBoards.All(b=>b is not null && !string.IsNullOrEmpty(b.BoardId) && b.BoardId!=m.BoardId && b.Role is BoardRole.Reader or BoardRole.Contributor) &&
            m.AdditionalBoards.Select(b=>b.BoardId).Distinct(StringComparer.Ordinal).Count()==m.AdditionalBoards.Length);
    static MutationEffect Apply(IBoardTransaction tx,BoardMutation request,IAuthenticatedActor actor) {
        if(request is SetPrivateAgentAccessMutation access) {
            var privateClient=tx.ReadOAuthClient(access.ClientId)!;
            if(access.ExpectedAdministration is null)return new(Outcome.MissingPrecondition);
            if(privateClient.Administration!=access.ExpectedAdministration)return new(Outcome.StalePrecondition);
            if(access.Boards.Any(board=>!CanSelect(tx,actor,board)))return new(Outcome.PermissionDenied);
            var current=tx.ReadPrivateAgentGrants(privateClient.PrincipalId);
            var changed=current.Length!=access.Boards.Length || access.Boards.Any(board=>!current.Any(g=>g.BoardId==board.BoardId && PrivateAgentPermissions.Matches(g,board)));
            if(changed)privateClient=tx.UpdatePrivateAgentAccess(privateClient,access.Boards);
            var grants=tx.ReadPrivateAgentGrants(privateClient.PrincipalId);
            return new(Outcome.Success,new(Security:new(Client:privateClient),Grants:grants),changed,["oauth.client.access.changed"],
                access.Boards.Select(board=>new ResourceAccess(board.BoardId)).ToArray(),Reason:JsonSerializer.Serialize(new{
                    clientId=privateClient.Id,previous=current.Select(g=>new{g.BoardId,g.Role}),boards=access.Boards}),AuditOnly:true);
        }
        if(request is ProvisionClientMutation provision) {
            if(tx.ReadOAuthClient(provision.ClientId) is not null || tx.WasClientDeleted(provision.ClientId))return new(Outcome.OperationConflict);
            var boards=new[]{new ProvisionBoard(provision.BoardId,provision.Role,provision.ClaimSources,provision.MoveDestinations)}.Concat(provision.AdditionalBoards??[]).ToArray();
            if(provision.Preauthorized && boards.Any(board=>!CanSelect(tx,actor,board)))return new(Outcome.PermissionDenied);
            if(boards.Any(board=>tx.ReadBoard(board.BoardId) is null))return new(Outcome.NotFound);
            var principal=tx.RegisterAgent(provision.Name);
            var registered=tx.RegisterOAuthClient(provision.ClientId,provision.Name,principal,provision.Confidential,provision.Redirects,provision.Preauthorized,provision.Preauthorized?actor.PrincipalId:null);
            var credential=provision.Confidential?tx.IssueCredential(registered):null;
            var grants=boards.Select(board=>tx.WriteGrant(principal,board.BoardId,board.Role,null,
                PrivateAgentPermissions.Resolve(board.ClaimSources,null),PrivateAgentPermissions.Resolve(board.MoveDestinations,null),null)).ToArray();
            return new(Outcome.Success,new(Grant:grants[0],Security:new(PrincipalId:principal,Client:tx.ReadOAuthClient(registered.Id),IssuedCredential:credential,Agent:tx.ReadAgent(principal)),
                Grants:provision.Preauthorized||provision.AdditionalBoards is {Length:>0}?grants:null),true,
                ["identity.registered","oauth.client.registered","grant.changed"],boards.Select(board=>new ResourceAccess(board.BoardId)).ToArray(),JsonSerializer.Serialize(new{principalId=principal,clientId=registered.Id}),AuditOnly:provision.Preauthorized);
        }
        if(request is RegisterAgentMutation agent) {
            var id=tx.RegisterAgent(agent.Name);
            return new(Outcome.Success,new(Security:new(PrincipalId:id,Agent:tx.ReadAgent(id))),true,["identity.registered"],Reason:JsonSerializer.Serialize(new{principalId=id}));
        }
        if(request is RegisterClientMutation client) {
            if(!client.Confidential || !tx.IsAgent(client.PrincipalId) || tx.IsPrivateAgent(client.PrincipalId))return new(Outcome.InvalidInput);
            if(tx.ReadOAuthClient(client.ClientId) is not null || tx.WasClientDeleted(client.ClientId))return new(Outcome.OperationConflict);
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
            if(tx.IsPrivateAgent(agentStatus.PrincipalId))return new(Outcome.PermissionDenied);
            var currentAgent=tx.ReadAgent(agentStatus.PrincipalId);
            if(currentAgent is null)return new(Outcome.NotFound);
            if(agentStatus.ExpectedAdministration is null)return new(Outcome.MissingPrecondition);
            if(agentStatus.ExpectedAdministration!=currentAgent.Administration)return new(Outcome.StalePrecondition);
            var saved=currentAgent.Enabled==agentStatus.Enabled?currentAgent:tx.SetAgentStatus(currentAgent.Id,agentStatus.Enabled);
            return new(Outcome.Success,new(Security:new(Agent:saved)),currentAgent.Enabled!=saved.Enabled,["identity.status.changed"],Reason:JsonSerializer.Serialize(new{principalId=saved.Id,enabled=saved.Enabled}));
        }
        if(request is SetClientStatusMutation clientStatus) {
            var currentClient=tx.ReadOAuthClient(clientStatus.ClientId);
            if(currentClient is null || !currentClient.Confidential && !currentClient.Preauthorized)return new(Outcome.NotFound);
            if(clientStatus.ExpectedAdministration is null)return new(Outcome.MissingPrecondition);
            if(clientStatus.ExpectedAdministration!=currentClient.Administration)return new(Outcome.StalePrecondition);
            var saved=currentClient.Enabled==clientStatus.Enabled?currentClient:tx.SetClientStatus(currentClient.Id,clientStatus.Enabled);
            return new(Outcome.Success,new(Security:new(Client:saved)),currentClient.Enabled!=saved.Enabled,["oauth.client.status.changed"],Reason:JsonSerializer.Serialize(new{clientId=saved.Id,enabled=saved.Enabled}));
        }
        if(request is DeleteClientMutation deletion) {
            var target=tx.ReadOAuthClient(deletion.ClientId);
            if(target is null || !target.Confidential && !target.Preauthorized)return new(Outcome.NotFound);
            if(deletion.ExpectedAdministration is null)return new(Outcome.MissingPrecondition);
            if(deletion.ExpectedAdministration!=target.Administration)return new(Outcome.StalePrecondition);
            var weight=tx.DeleteOAuthClient(target);
            return new(Outcome.Success,new(Security:new(DeletedClientId:target.Id)),true,["oauth.client.deleted"],
                Reason:JsonSerializer.Serialize(new{clientId=target.Id,ownerId=target.OwnerId,privatePrincipalId=target.OwnerId is null?null:target.PrincipalId,weight}),AuditOnly:true);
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
    static bool CanSelect(IBoardTransaction tx,IAuthenticatedActor actor,ProvisionBoard board) {
        if(!tx.CanAccess(actor,new(board.BoardId),board.Role))return false;
        var columns=(board.ClaimSources?.Columns??[]).Concat(board.MoveDestinations?.Columns??[]);
        return columns.All(id=>tx.CanAccess(actor,new(board.BoardId,id),board.Role));
    }
    public Task<IssuedAccessToken?> ClientCredentialsAsync(string clientId,string secret,string resource,string scopes,CancellationToken ct=default) {
        var normalized=OAuthRules.NormalizeScopes(scopes);
        if(normalized is null || resource!="https://localhost:7443/mcp/v3")return Task.FromResult<IssuedAccessToken?>(null);
        return store.TransactAsync<IssuedAccessToken?>(tx=> {
            var client=tx.ReadOAuthClient(clientId);
            if(client is not {Enabled:true,Confidential:true} || client.Resource!=resource || !tx.IsAgent(client.PrincipalId))return null;
            var credential=tx.AuthenticateClient(clientId,secret);
            if(credential is null)return null;
            var token=OAuthRules.RandomSecret();
            tx.SaveAccessToken(new(OAuthRules.AccessTokenHash(token),tx.Generation,"https://localhost:7443",resource,client.PrincipalId,client.Id,credential.Id,null,normalized,tx.Now+policy.AccessLifetime,false));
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
        if(tx.RevokeAccessToken(OAuthRules.AccessTokenHash(token),clientId))tx.AppendEvents(client.PrincipalId,[],["oauth.access.revoked"],null);
        return true;
    },ct);
}
