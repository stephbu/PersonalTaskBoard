using Kanban.Application;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Kanban.Storage.Sqlite;

internal sealed partial class SqliteBoardTransaction {
    const string ConfidentialClients=" FROM OAuthClients c JOIN Identities i ON i.Id=c.PrincipalId WHERE c.Confidential=1 AND i.Kind='Agent'";
    public long ConfidentialClientVersion()=>Convert.ToInt64(Scalar(
        "SELECT COALESCE(SUM(c.Revision+i.Revision),0)"+ConfidentialClients));
    public ConfidentialClient[] ListConfidentialClients(string after,int take)=>Rows(
        "SELECT c.Id,c.Name,c.PrincipalId,c.Enabled,i.Enabled,c.Revision"+ConfidentialClients+" AND c.Id>$after ORDER BY c.Id LIMIT $take",
        ("after",after),("take",take)).Select(row=>new ConfidentialClient((string)row[0],(string)row[1],(string)row[2],
            (long)row[3]==1,(long)row[4]==1,Version("oauth-client:"+(string)row[0],RevisionDomain.Administration,(long)row[5]))).ToArray();
    public CredentialInfo[] ListCredentials(string clientId,string after,int take)=>Rows("""
        SELECT k.Id,k.Revoked,k.Revision FROM OAuthCredentials k JOIN OAuthClients c ON c.Id=k.ClientId
        WHERE c.Confidential=1 AND c.Id=$client AND k.Id>$after ORDER BY k.Id LIMIT $take
        """,("client",clientId),("after",after),("take",take)).Select(row=>new CredentialInfo((string)row[0],clientId,
            (long)row[1]==1,Version("oauth-credential:"+(string)row[0],RevisionDomain.Administration,(long)row[2]))).ToArray();
    public long AgentVersion()=>Convert.ToInt64(Scalar("SELECT COALESCE(SUM(Revision),0) FROM Identities WHERE Kind='Agent'"));
    public AgentInfo[] ListAgents(string after,int take)=>Rows(
        "SELECT Id,DisplayName,Enabled,Revision FROM Identities WHERE Kind='Agent' AND Id>$after ORDER BY Id LIMIT $take",
        ("after",after),("take",take)).Select(row=>new AgentInfo((string)row[0],(string)row[1],(long)row[2]==1,
            Version("identity:"+(string)row[0],RevisionDomain.Administration,(long)row[3]))).ToArray();
    public AgentInfo? ReadAgent(string id) {
        var row=Rows("SELECT DisplayName,Enabled,Revision FROM Identities WHERE Id=$id AND Kind='Agent'",("id",id)).SingleOrDefault();
        return row is null?null:new(id,(string)row[0],(long)row[1]==1,Version("identity:"+id,RevisionDomain.Administration,(long)row[2]));
    }
    public AgentInfo SetAgentStatus(string id,bool enabled) {
        Execute("UPDATE Identities SET Enabled=$enabled,Revision=Revision+1 WHERE Id=$id AND Kind='Agent'",("enabled",enabled?1:0),("id",id));
        if(!enabled) {
            Execute("UPDATE AccessTokens SET Revoked=1 WHERE PrincipalId=$id",("id",id));
            Execute("UPDATE RefreshFamilies SET Revoked=1 WHERE ClientId IN(SELECT Id FROM OAuthClients WHERE PrincipalId=$id)",("id",id));
            Execute("UPDATE DelegatedGrants SET Revoked=1,Revision=Revision+1 WHERE PrincipalId=$id AND Revoked=0",("id",id));
        }
        return ReadAgent(id)!;
    }
    public OAuthClient SetClientStatus(string id,bool enabled) {
        Execute("UPDATE OAuthClients SET Enabled=$enabled,Revision=Revision+1 WHERE Id=$id",("enabled",enabled?1:0),("id",id));
        if(!enabled) {
            Execute("UPDATE AccessTokens SET Revoked=1 WHERE ClientId=$id",("id",id));
            Execute("UPDATE RefreshFamilies SET Revoked=1 WHERE ClientId=$id",("id",id));
            Execute("UPDATE DelegatedGrants SET Revoked=1,Revision=Revision+1 WHERE ClientId=$id AND Revoked=0",("id",id));
        }
        return ReadOAuthClient(id)!;
    }
    public bool IsAgent(string principalId)=>Convert.ToInt64(Scalar("SELECT COUNT(*) FROM Identities WHERE Id=$id AND Kind='Agent' AND Enabled=1",("id",principalId)))==1;
    public string RegisterAgent(string name) {
        var id="agent:"+NewId();
        Execute("INSERT INTO Identities(Id,Kind,DisplayName,Enabled) VALUES($id,'Agent',$name,1)",("id",id),("name",name));
        return id;
    }
    public CodexRegistration[] ListCodexClients(string boardId)=>Rows("""
        SELECT c.Id,c.Name,g.Role,c.Revision,c.Redirects,c.Enabled,c.PrincipalId FROM OAuthClients c
        JOIN BoardGrants g ON g.PrincipalId=c.PrincipalId
        JOIN Identities i ON i.Id=c.PrincipalId
        WHERE g.BoardId=$board AND i.Kind='Agent' AND i.Enabled=1 AND c.Confidential=0
          AND g.Role IN (1,2) AND c.Resource=$resource AND c.Id GLOB 'codex-*'
        ORDER BY c.Name,c.Id
        """,("board",boardId),("resource",OAuthRules.Resource))
        .Where(row=>JsonSerializer.Deserialize<RegisteredRedirect[]>((string)row[4]) is
            [{Uri:OAuthRules.CodexCallback,DynamicLoopbackPort:false}])
        .Select(row=>new CodexRegistration((string)row[0],(string)row[1],(BoardRole)(long)row[2],
            Version("oauth-client:"+(string)row[0],RevisionDomain.Administration,(long)row[3]),(string)row[6],(long)row[5]==1)).ToArray();

    public OAuthClient? ReadOAuthClient(string id) {
        var row=Rows("SELECT Name,PrincipalId,Confidential,Redirects,Enabled,Revision,Resource FROM OAuthClients WHERE Id=$id",("id",id)).SingleOrDefault();
        return row is null?null:new(id,(string)row[0],(string)row[1],(long)row[2]==1,JsonSerializer.Deserialize<RegisteredRedirect[]>((string)row[3])!,
            (long)row[4]==1,Version("oauth-client:"+id,RevisionDomain.Administration,(long)row[5]),(string)row[6]);
    }
    public OAuthClient RegisterOAuthClient(string id,string name,string principalId,bool confidential,RegisteredRedirect[] redirects) {
        Execute("INSERT INTO OAuthClients(Id,Name,Resource,PrincipalId,Confidential,Redirects) VALUES($id,$name,$resource,$principal,$confidential,$redirects)",
            ("id",id),("name",name),("resource",OAuthRules.Resource),("principal",principalId),("confidential",confidential?1:0),("redirects",JsonSerializer.Serialize(redirects)));
        return ReadOAuthClient(id)!;
    }
    public IssuedCredential IssueCredential(OAuthClient client) {
        var id=NewId();var secret=OAuthRules.RandomSecret();
        Execute("INSERT INTO OAuthCredentials(Id,ClientId,SecretHash,CreatedAt) VALUES($id,$client,$hash,$now)",
            ("id",id),("client",client.Id),("hash",OAuthRules.Hash(secret)),("now",Now.ToUnixTimeMilliseconds()));
        Execute("UPDATE OAuthClients SET Revision=Revision+1 WHERE Id=$id",("id",client.Id));
        return new(ReadCredential(id)!,secret);
    }
    public CredentialInfo? ReadCredential(string id) {
        var row=Rows("SELECT ClientId,Revoked,Revision FROM OAuthCredentials WHERE Id=$id",("id",id)).SingleOrDefault();
        return row is null?null:new(id,(string)row[0],(long)row[1]==1,Version("oauth-credential:"+id,RevisionDomain.Administration,(long)row[2]));
    }
    public CredentialInfo RevokeCredential(CredentialInfo credential) {
        Execute("UPDATE OAuthCredentials SET Revoked=1,Revision=Revision+1 WHERE Id=$id AND Revoked=0",("id",credential.Id));
        Execute("UPDATE OAuthClients SET Revision=Revision+1 WHERE Id=$id",("id",credential.ClientId));
        return ReadCredential(credential.Id)!;
    }
    public CredentialInfo? AuthenticateClient(string clientId,string secret) {
        if(secret.Length is <1 or >512) return null;
        var hash=OAuthRules.Hash(secret);
        var row=Rows("SELECT Id,SecretHash FROM OAuthCredentials WHERE ClientId=$client AND SecretHash=$hash AND Revoked=0",("client",clientId),("hash",hash)).SingleOrDefault();
        return row is not null && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(hash),Encoding.ASCII.GetBytes((string)row[1]))?ReadCredential((string)row[0]):null;
    }
    public OAuthToken? ReadAccessToken(string hash) {
        var row=Rows("SELECT Generation,Issuer,Resource,PrincipalId,ClientId,CredentialId,GrantId,Scopes,ExpiresAt,Revoked,CodeHash,FamilyId FROM AccessTokens WHERE Hash=$hash",("hash",hash)).SingleOrDefault();
        return row is null?null:new(hash,Guid.Parse((string)row[0]),(string)row[1],(string)row[2],(string)row[3],(string)row[4],row[5] as string,row[6] as string,(string)row[7],DateTimeOffset.FromUnixTimeMilliseconds((long)row[8]),(long)row[9]==1,row[10] as string,row[11] as string);
    }
    public void SaveAccessToken(OAuthToken token)=>Execute("""
INSERT INTO AccessTokens(Hash,Generation,Issuer,Resource,PrincipalId,ClientId,CredentialId,GrantId,Scopes,ExpiresAt,Revoked,CodeHash,FamilyId)
VALUES($hash,$generation,$issuer,$resource,$principal,$client,$credential,$grant,$scopes,$expires,0,$code,$family)
""",("hash",token.Hash),("generation",token.Generation.ToString()),("issuer",token.Issuer),("resource",token.Resource),("principal",token.PrincipalId),
        ("client",token.ClientId),("credential",token.CredentialId),("grant",token.GrantId),("scopes",token.Scopes),("expires",token.ExpiresAt.ToUnixTimeMilliseconds()),("code",token.CodeHash),("family",token.FamilyId));
    public bool RevokeAccessToken(string hash,string clientId)=>Execute("UPDATE AccessTokens SET Revoked=1 WHERE Hash=$hash AND ClientId=$client AND Revoked=0",("hash",hash),("client",clientId))==1;
    public bool IsActorActive(IAuthenticatedActor actor) {
        if(actor.HumanRevision is long revision)
            return actor.IsDirectHuman && actor.Authorization is null &&
                ReadHuman(actor.PrincipalId) is { Enabled:true } human && human.Administration.Counter==revision;
        if(!IsEnabled(actor.PrincipalId)) return false;
        if(actor.Authorization is null) return true;
        if(actor.IsDirectHuman) return false;
        var token=ReadAccessToken(actor.Authorization.TokenHash);
        if(token is null || token.PrincipalId!=actor.PrincipalId || token.Revoked || token.Generation!=Generation || token.ExpiresAt<=Now ||
            token.Issuer!="https://localhost:7443" || token.Resource!="https://localhost:7443/mcp/v2" || OAuthRules.NormalizeScopes(token.Scopes)!=token.Scopes) return false;
        if(token.FamilyId is not null) {
            var family=ReadRefreshFamily(token.FamilyId);
            if(family is null || family.Revoked || family.Generation!=Generation || family.ClientId!=token.ClientId || family.GrantId!=token.GrantId || family.IdleExpiresAt<=Now)return false;
        }
        var client=ReadOAuthClient(token.ClientId);
        if(client is not {Enabled:true} || client.PrincipalId!=actor.PrincipalId || client.Resource!=token.Resource || !IsAgent(actor.PrincipalId)) return false;
        var credential=token.CredentialId is null?null:ReadCredential(token.CredentialId);
        if(client.Confidential && (credential is not {Revoked:false} || credential.ClientId!=client.Id))return false;
        if(!client.Confidential && token.CredentialId is not null)return false;
        if(token.GrantId is null)return client.Confidential;
        var grant=ReadDelegation(token.GrantId);
        return grant is {Revoked:false} && grant.Generation==Generation && grant.ClientId==client.Id && grant.PrincipalId==actor.PrincipalId && IsEnabled(grant.HumanId) && token.Scopes.Split(' ').All(s=>grant.Scopes.Split(' ').Contains(s,StringComparer.Ordinal));
    }
    bool TokenAllows(IAuthenticatedActor actor,ResourceAccess resource,BoardRole minimum) {
        if(actor.Authorization is null) return true;
        var token=ReadAccessToken(actor.Authorization.TokenHash);
        if(token is null || (minimum>=BoardRole.Contributor && !token.Scopes.Split(' ').Contains(OAuthRules.WriteScope,StringComparer.Ordinal)))return false;
        return token.GrantId is null || ReadDelegation(token.GrantId) is {} grant && DelegationAllows(grant,resource,minimum);
    }
}
