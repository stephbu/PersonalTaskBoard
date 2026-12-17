using Kanban.Application;
using System.Text.Json;
namespace Kanban.Storage.Sqlite;

internal sealed partial class SqliteBoardTransaction {
    public bool SavePending(PendingAuthorization pending) {
        Execute("DELETE FROM OAuthPending WHERE Hash IN(SELECT Hash FROM OAuthPending WHERE ExpiresAt<=$now LIMIT 100)",("now",Now.ToUnixTimeMilliseconds()));
        if(Convert.ToInt64(Scalar("SELECT COUNT(*) FROM OAuthPending WHERE ExpiresAt>$now AND Completed=0",("now",Now.ToUnixTimeMilliseconds())))>=1000)return false;
        Execute("INSERT INTO OAuthPending(Hash,Generation,ClientId,RedirectUri,Resource,Scopes,Challenge,State,ExpiresAt) VALUES($hash,$generation,$client,$redirect,$resource,$scopes,$challenge,$state,$expires)",
            ("hash",pending.Hash),("generation",pending.Generation.ToString()),("client",pending.ClientId),("redirect",pending.RedirectUri),("resource",pending.Resource),("scopes",pending.Scopes),("challenge",pending.Challenge),("state",pending.State),("expires",pending.ExpiresAt.ToUnixTimeMilliseconds()));
        return true;
    }
    public PendingAuthorization? ReadPending(string hash) {
        var row=Rows("SELECT ClientId,RedirectUri,Resource,Scopes,Challenge,State,ExpiresAt,HumanId,HumanSession,Completed,Generation,ReviewedBoards,ReviewHash,RefreshAllowed FROM OAuthPending WHERE Hash=$hash",("hash",hash)).SingleOrDefault();
        return row is null?null:new(hash,(string)row[0],(string)row[1],(string)row[2],(string)row[3],(string)row[4],(string)row[5],DateTimeOffset.FromUnixTimeMilliseconds((long)row[6]),row[7] as string,row[8] as string,(long)row[9]==1,Guid.Parse((string)row[10]),row[11] is string review?JsonSerializer.Deserialize<ConsentBoard[]>(review):null,row[12] as string,(long)row[13]==1);
    }
    public void BindPending(string hash,string humanId,string humanSession)=>Execute("UPDATE OAuthPending SET HumanId=$human,HumanSession=$session WHERE Hash=$hash AND HumanId IS NULL",("human",humanId),("session",humanSession),("hash",hash));
    public void SaveConsentReview(string hash,string reviewHash,ConsentBoard[] boards,bool refreshAllowed)=>Execute("UPDATE OAuthPending SET ReviewedBoards=$boards,ReviewHash=$review,RefreshAllowed=$refresh WHERE Hash=$hash AND Completed=0",
        ("hash",hash),("boards",JsonSerializer.Serialize(boards)),("review",reviewHash),("refresh",refreshAllowed?1:0));
    public void CompletePending(string hash)=>Execute("UPDATE OAuthPending SET Completed=1 WHERE Hash=$hash AND Completed=0",("hash",hash));
    bool HumanAllows(string id,ResourceAccess resource,BoardRole minimum) {
        if(!IsEnabled(id) || Convert.ToInt64(Scalar("SELECT COUNT(*) FROM Identities WHERE Id=$id AND Kind='Human'",("id",id)))!=1)return false;
        if(id==administrator)return true;
        var grant=ReadGrant(id,resource.BoardId);
        return grant is not null && grant.Role>=minimum && (resource.ColumnId is null || grant.Columns is null || grant.Columns.Contains(resource.ColumnId,StringComparer.Ordinal));
    }
    public ConsentBoard[] ConsentBoards(string humanId,string principal,string scopes) {
        if(!IsAgent(principal))return [];
        var result=new List<ConsentBoard>();
        foreach(var row in Rows("SELECT BoardId FROM BoardGrants WHERE PrincipalId=$p ORDER BY BoardId LIMIT 201",("p",principal))) {
            var board=(string)row[0];var target=ReadGrant(principal,board)!;
            if(!HumanAllows(humanId,new(board),BoardRole.Reader))continue;
            var role=target.Role>=BoardRole.Contributor && scopes.Split(' ').Contains(OAuthRules.WriteScope,StringComparer.Ordinal) && HumanAllows(humanId,new(board),BoardRole.Contributor)?BoardRole.Contributor:BoardRole.Reader;
            var columns=Rows("SELECT Id FROM Columns WHERE BoardId=$b ORDER BY Id",("b",board)).Select(r=>(string)r[0])
                .Where(id=>(target.Columns is null || target.Columns.Contains(id,StringComparer.Ordinal)) && HumanAllows(humanId,new(board,id),role)).ToArray();
            if(columns.Length>0)result.Add(new(ReadBoard(board)!,role,columns));
        }
        return result.Take(200).ToArray();
    }
    public DelegatedGrant SaveDelegation(string clientId,string principal,string human,string scopes,GrantBoardCap[] boards,bool allowRefresh) {
        var id=NewId();Execute("INSERT INTO DelegatedGrants(Id,Generation,ClientId,PrincipalId,HumanId,Scopes,Boards,AllowRefresh) VALUES($id,$generation,$client,$principal,$human,$scopes,$boards,$refresh)",
            ("id",id),("generation",Generation.ToString()),("client",clientId),("principal",principal),("human",human),("scopes",scopes),("boards",JsonSerializer.Serialize(boards)),("refresh",allowRefresh?1:0));
        return ReadDelegation(id)!;
    }
    public DelegatedGrant? ReadDelegation(string id) {
        var row=Rows("SELECT ClientId,PrincipalId,HumanId,Scopes,Boards,Revoked,Revision,Generation,AllowRefresh FROM DelegatedGrants WHERE Id=$id",("id",id)).SingleOrDefault();
        return row is null?null:new(id,(string)row[0],(string)row[1],(string)row[2],(string)row[3],JsonSerializer.Deserialize<GrantBoardCap[]>((string)row[4])!,
            (long)row[5]==1,Version("oauth-grant:"+id,RevisionDomain.Administration,(long)row[6]),Guid.Parse((string)row[7]),(long)row[8]==1);
    }
    public bool DelegationAllows(DelegatedGrant grant,ResourceAccess resource,BoardRole minimum) {
        var board=grant.Boards.SingleOrDefault(b=>b.BoardId==resource.BoardId);
        return !grant.Revoked && grant.Generation==Generation && board is not null && board.Role>=minimum &&
            (resource.ColumnId is null || board.Columns.Contains(resource.ColumnId,StringComparer.Ordinal)) && HumanAllows(grant.HumanId,resource,minimum);
    }
    public void RevokeDelegation(string id)=>Execute("UPDATE DelegatedGrants SET Revoked=1,Revision=Revision+1 WHERE Id=$id AND Revoked=0",("id",id));
    public void SaveCode(AuthorizationCode code)=>Execute("INSERT INTO AuthorizationCodes(Hash,Generation,ClientId,RedirectUri,Resource,Challenge,GrantId,ExpiresAt) VALUES($hash,$generation,$client,$redirect,$resource,$challenge,$grant,$expires)",
        ("hash",code.Hash),("generation",code.Generation.ToString()),("client",code.ClientId),("redirect",code.RedirectUri),("resource",code.Resource),("challenge",code.Challenge),("grant",code.GrantId),("expires",code.ExpiresAt.ToUnixTimeMilliseconds()));
    public AuthorizationCode? ReadCode(string hash) {
        var row=Rows("SELECT ClientId,RedirectUri,Resource,Challenge,GrantId,ExpiresAt,Consumed,Generation FROM AuthorizationCodes WHERE Hash=$hash",("hash",hash)).SingleOrDefault();
        return row is null?null:new(hash,(string)row[0],(string)row[1],(string)row[2],(string)row[3],(string)row[4],DateTimeOffset.FromUnixTimeMilliseconds((long)row[5]),(long)row[6]==1,Guid.Parse((string)row[7]));
    }
    public bool ConsumeCode(string hash)=>Execute("UPDATE AuthorizationCodes SET Consumed=1 WHERE Hash=$hash AND Consumed=0 AND ExpiresAt>$now",("hash",hash),("now",Now.ToUnixTimeMilliseconds()))==1;
    public void RevokeCodeTokens(string hash) {
        Execute("UPDATE RefreshFamilies SET Revoked=1 WHERE GrantId IN(SELECT GrantId FROM AuthorizationCodes WHERE Hash=$hash)",("hash",hash));
        Execute("UPDATE AccessTokens SET Revoked=1 WHERE CodeHash=$hash OR FamilyId IN(SELECT Id FROM RefreshFamilies WHERE GrantId IN(SELECT GrantId FROM AuthorizationCodes WHERE Hash=$hash))",("hash",hash));
    }
}
