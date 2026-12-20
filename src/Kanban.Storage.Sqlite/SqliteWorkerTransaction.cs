using Kanban.Application;
using System.Text.Json;
namespace Kanban.Storage.Sqlite;

internal sealed partial class SqliteBoardTransaction {
    public SessionInfo? FindSessionByName(string principal,string normalizedName) {
        var id=Scalar("SELECT InstanceId FROM Sessions WHERE PrincipalId=$p AND NormalizedName=$n AND Status='Active'",("p",principal),("n",normalizedName));
        return id is string value ? ReadSession(Guid.Parse(value)) : null;
    }
    public SessionInfo? FindSessionByHandle(string principal,byte[] hash) {
        var id=Scalar("SELECT InstanceId FROM Sessions WHERE PrincipalId=$p AND HandleHash=$hash",("p",principal),("hash",hash));
        return id is string value ? ReadSession(Guid.Parse(value)) : null;
    }
    public SessionInfo? ReadSession(Guid id) {
        var row=Rows("SELECT PrincipalId,NormalizedName,DisplayName,DefaultTags,LastActivity,Status,IdleTimeoutMs FROM Sessions WHERE InstanceId=$id",("id",id.ToString())).SingleOrDefault();
        return row is null ? null : new(id,(string)row[0],(string)row[1],(string)row[2],JsonSerializer.Deserialize<string[]>((string)row[3])!,DateTimeOffset.FromUnixTimeMilliseconds((long)row[4]),(string)row[5],(long)row[6]);
    }
    public SessionInfo CreateSession(string principal,string name,string display,string[] defaults,byte[] hash,TimeSpan idleTimeout) {
        var id=Guid.NewGuid();
        Execute("INSERT INTO Sessions(InstanceId,PrincipalId,NormalizedName,DisplayName,HandleHash,DefaultTags,LastActivity,Status,IdleTimeoutMs) VALUES($id,$p,$n,$display,$hash,$defaults,$now,'Active',$idle)",
            ("id",id.ToString()),("p",principal),("n",name),("display",display),("hash",hash),("defaults",JsonSerializer.Serialize(defaults)),("now",Now.ToUnixTimeMilliseconds()),("idle",(long)idleTimeout.TotalMilliseconds));
        return ReadSession(id)!;
    }
    public void SetSessionStatus(SessionInfo session,string status) {
        if(status is not ("Ended" or "Expired")) throw new ArgumentException("Invalid terminal session status");
        if(Execute("UPDATE Sessions SET Status=$status WHERE InstanceId=$id AND PrincipalId=$p AND NormalizedName=$n AND Status='Active'",
            ("status",status),("id",session.InstanceId.ToString()),("p",session.PrincipalId),("n",session.NormalizedName))!=1) throw new InvalidOperationException("Lost session predicate");
    }
    public bool TouchSession(WorkerBinding worker) => Execute("UPDATE Sessions SET LastActivity=$now WHERE InstanceId=$id AND PrincipalId=$p AND NormalizedName=$n AND Status='Active' AND LastActivity<$now",
        ("now",Now.ToUnixTimeMilliseconds()),("id",worker.SessionInstance.ToString()),("p",worker.PrincipalId),("n",worker.NormalizedName))==1;
    public ClaimInfo? ReadClaim(Guid id) {
        var row=Rows("SELECT CardId,SessionInstanceId,PrincipalId,NormalizedName,ExpiresAt,LeaseRevision,Status FROM Claims WHERE Id=$id",("id",id.ToString())).SingleOrDefault();
        return row is null ? null : new(new(id,(string)row[0],new((string)row[2],(string)row[3],Guid.Parse((string)row[1])),DateTimeOffset.FromUnixTimeMilliseconds((long)row[4]),Version(id.ToString(),RevisionDomain.Lease,(long)row[5])),(string)row[6],ReadSession(Guid.Parse((string)row[1]))?.DisplayName);
    }
    public ClaimInfo? ReadWorkerClaim(WorkerBinding worker) {
        var id=Scalar("SELECT Id FROM Claims WHERE PrincipalId=$p AND NormalizedName=$n AND SessionInstanceId=$session AND Status='Live' AND ExpiresAt>$now",
            ("p",worker.PrincipalId),("n",worker.NormalizedName),("session",worker.SessionInstance.ToString()),("now",Now.ToUnixTimeMilliseconds()));
        return id is string value ? ReadClaim(Guid.Parse(value)) : null;
    }
    public Card? FindCandidate(string column,string[] preferences) {
        var id=Scalar("""
SELECT c.Id FROM Cards c JOIN Columns col ON c.ColumnId=col.Id
WHERE c.ColumnId=$column AND c.Deleted=0 AND col.Kind!='Done'
AND NOT EXISTS(SELECT 1 FROM Claims cl WHERE cl.CardId=c.Id AND cl.Status='Live' AND cl.ExpiresAt>$now)
ORDER BY CASE WHEN EXISTS(SELECT 1 FROM CardTags t JOIN json_each($tags) j ON t.Tag=j.value WHERE t.CardId=c.Id) THEN 0 ELSE 1 END,c.Rank,c.Id LIMIT 1
""",("column",column),("now",Now.ToUnixTimeMilliseconds()),("tags",JsonSerializer.Serialize(preferences)));
        return id is string value ? ReadCard(value)!.Card : null;
    }
    public ClaimInfo[] RetireExpiredClaims(WorkerBinding? worker,string? card,int limit) {
        var ids=Rows("""
SELECT Id FROM Claims WHERE Status='Live' AND ExpiresAt<=$now AND
($all=1 OR (PrincipalId=$p AND NormalizedName=$n) OR CardId=$card) ORDER BY ExpiresAt,Id LIMIT $limit
""",("now",Now.ToUnixTimeMilliseconds()),("all",worker is null && card is null?1:0),("p",worker?.PrincipalId),("n",worker?.NormalizedName),("card",card),("limit",limit));
        return ids.Select(row=> {
            var id=Guid.Parse((string)row[0]);
            if(Execute("UPDATE Claims SET Status='Expired',LeaseRevision=LeaseRevision+1 WHERE Id=$id AND Status='Live' AND ExpiresAt<=$now",("id",id.ToString()),("now",Now.ToUnixTimeMilliseconds()))!=1) throw new InvalidOperationException("Lost expiry predicate");
            return ReadClaim(id)!;
        }).ToArray();
    }
    public ClaimInfo AssignClaim(WorkerBinding worker,Card card,DateTimeOffset expires) {
        var id=Guid.NewGuid();
        if(Execute("""
INSERT INTO Claims(Id,CardId,SessionInstanceId,PrincipalId,NormalizedName,ExpiresAt,Status)
SELECT $id,c.Id,$session,$p,$n,$expires,'Live' FROM Cards c JOIN Columns col ON col.Id=c.ColumnId
WHERE c.Id=$card AND c.Deleted=0 AND col.Kind!='Done' AND NOT EXISTS(SELECT 1 FROM Claims cl WHERE cl.CardId=c.Id AND cl.Status='Live' AND cl.ExpiresAt>$now)
""",("id",id.ToString()),("session",worker.SessionInstance.ToString()),("p",worker.PrincipalId),("n",worker.NormalizedName),("expires",expires.ToUnixTimeMilliseconds()),("card",card.Id),("now",Now.ToUnixTimeMilliseconds()))!=1) throw new InvalidOperationException("Lost claim selection predicate");
        return ReadClaim(id)!;
    }
    public ClaimInfo RenewClaim(ClaimInfo claim,DateTimeOffset expires) {
        if(Execute("UPDATE Claims SET ExpiresAt=$expires,LeaseRevision=LeaseRevision+1 WHERE Id=$id AND SessionInstanceId=$session AND Status='Live' AND LeaseRevision=$lease AND ExpiresAt>$now",
            ("expires",expires.ToUnixTimeMilliseconds()),("id",claim.Claim.Id.ToString()),("session",claim.Claim.Owner.SessionInstance.ToString()),("lease",claim.Claim.Lease.Counter),("now",Now.ToUnixTimeMilliseconds()))!=1) throw new InvalidOperationException("Lost renewal predicate");
        return ReadClaim(claim.Claim.Id)!;
    }
    public ClaimInfo EndClaim(ClaimInfo claim,string status) {
        if(status is not ("Released" or "Finished" or "Recovered")) throw new ArgumentException("Invalid terminal claim status");
        if(Execute("UPDATE Claims SET Status=$status,LeaseRevision=LeaseRevision+1 WHERE Id=$id AND SessionInstanceId=$session AND Status='Live' AND LeaseRevision=$lease AND ExpiresAt>$now",
            ("status",status),("id",claim.Claim.Id.ToString()),("session",claim.Claim.Owner.SessionInstance.ToString()),("lease",claim.Claim.Lease.Counter),("now",Now.ToUnixTimeMilliseconds()))!=1) throw new InvalidOperationException("Lost terminal claim predicate");
        return ReadClaim(claim.Claim.Id)!;
    }
    public Card FinishClaim(ClaimInfo claim,Card card,string destination,string? summary,string[] links) {
        var rank=AppendRank(destination);
        if(Execute("UPDATE Cards SET ColumnId=$dest,Rank=$rank,ContentRevision=ContentRevision+1,MetadataRevision=MetadataRevision+1,ChangedAt=$now WHERE Id=$id AND ContentRevision=$version AND ColumnId=$source AND Deleted=0",
            ("dest",destination),("rank",rank),("now",Now.ToUnixTimeMilliseconds()),("id",card.Id),("version",card.ContentState.Counter),("source",card.ColumnId))!=1) throw new InvalidOperationException("Lost finish content predicate");
        Execute("UPDATE Columns SET OrderRevision=OrderRevision+1 WHERE Id=$source OR Id=$dest",("source",card.ColumnId),("dest",destination));
        EndClaim(claim,"Finished");
        Execute("INSERT INTO CardCompletions VALUES($id,$card,$p,$n,$session,$summary,$links,$now)",
            // One finish per mutation. Bind its result to the immutable change, even at identical timestamps.
            ("id",FormattableString.Invariant($"{Generation}:{EnsureChange()}")),("card",card.Id),("p",claim.Claim.Owner.PrincipalId),("n",claim.Claim.Owner.NormalizedName),("session",claim.Claim.Owner.SessionInstance.ToString()),("summary",summary),("links",JsonSerializer.Serialize(links)),("now",Now.ToUnixTimeMilliseconds()));
        return ReadCard(card.Id)!.Card;
    }
    public SessionInfo[] ExpireIdleSessions(int limit) {
        var rows=Rows("""
SELECT s.InstanceId FROM Sessions s WHERE s.Status='Active' AND s.LastActivity+s.IdleTimeoutMs<=$now AND
NOT EXISTS(SELECT 1 FROM Claims cl WHERE cl.SessionInstanceId=s.InstanceId AND cl.Status='Live' AND cl.ExpiresAt>$now)
ORDER BY s.LastActivity,s.InstanceId LIMIT $limit
""",("now",Now.ToUnixTimeMilliseconds()),("limit",limit));
        return rows.Select(r=> {
            var session=ReadSession(Guid.Parse((string)r[0]))!;SetSessionStatus(session,"Expired");return ReadSession(session.InstanceId)!;
        }).ToArray();
    }
}
