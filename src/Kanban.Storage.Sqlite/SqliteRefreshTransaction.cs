using Kanban.Application;
namespace Kanban.Storage.Sqlite;

internal sealed partial class SqliteBoardTransaction {
    public RefreshFamily CreateRefreshFamily(string clientId,string grantId,TimeSpan idle) {
        var id=NewId();Execute("INSERT INTO RefreshFamilies(Id,Generation,ClientId,GrantId,IdleExpiresAt) VALUES($id,$generation,$client,$grant,$expires)",
            ("id",id),("generation",Generation.ToString()),("client",clientId),("grant",grantId),("expires",(Now+idle).ToUnixTimeMilliseconds()));
        return ReadRefreshFamily(id)!;
    }
    public RefreshFamily? ReadRefreshFamily(string id) {
        var row=Rows("SELECT Generation,ClientId,GrantId,IdleExpiresAt,Revoked FROM RefreshFamilies WHERE Id=$id",("id",id)).SingleOrDefault();
        return row is null?null:new(id,Guid.Parse((string)row[0]),(string)row[1],(string)row[2],DateTimeOffset.FromUnixTimeMilliseconds((long)row[3]),(long)row[4]==1);
    }
    public void SaveRefresh(RefreshCredential token)=>Execute("INSERT INTO RefreshTokens(Hash,FamilyId,Scopes) VALUES($hash,$family,$scopes)",("hash",token.Hash),("family",token.FamilyId),("scopes",token.Scopes));
    public RefreshCredential? ReadRefresh(string hash) {
        var row=Rows("SELECT FamilyId,Consumed,Scopes FROM RefreshTokens WHERE Hash=$hash",("hash",hash)).SingleOrDefault();
        return row is null?null:new(hash,(string)row[0],(long)row[1]==1,(string)row[2]);
    }
    public bool ConsumeRefresh(string hash)=>Execute("UPDATE RefreshTokens SET Consumed=1 WHERE Hash=$hash AND Consumed=0",("hash",hash))==1;
    public void TouchRefreshFamily(string id,TimeSpan idle)=>Execute("UPDATE RefreshFamilies SET IdleExpiresAt=$expires WHERE Id=$id AND Revoked=0",("expires",(Now+idle).ToUnixTimeMilliseconds()),("id",id));
    public void RevokeRefreshFamily(string id) {
        Execute("UPDATE RefreshFamilies SET Revoked=1 WHERE Id=$id",("id",id));
        Execute("UPDATE AccessTokens SET Revoked=1 WHERE FamilyId=$id",("id",id));
    }
}
