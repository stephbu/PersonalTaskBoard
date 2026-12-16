using Kanban.Application;
using Microsoft.Data.Sqlite;
using System.Text.Json;
namespace Kanban.Storage.Sqlite;

internal sealed class SqliteBoardTransaction : IBoardTransaction {
    readonly SqliteConnection connection;
    readonly SqliteTransaction transaction;
    readonly string? administrator;
    public Guid Generation { get; }
    public DateTimeOffset Now { get; }
    long? change;
    int eventIndex;
    public SqliteBoardTransaction(SqliteConnection connection, SqliteTransaction transaction, string? administrator, DateTimeOffset now) {
        this.connection = connection; this.transaction = transaction; this.administrator = administrator; Now = now;
        var state = Rows("SELECT Generation,ClockFloor FROM Installation WHERE Id=1").Single();
        Generation = Guid.Parse((string)state[0]);
        if (now.ToUnixTimeMilliseconds() < (long)state[1]) throw new ServerClockException();
        Execute("UPDATE Installation SET ClockFloor=$now WHERE Id=1", ("now", now.ToUnixTimeMilliseconds()));
    }
    SqliteCommand Command(string sql, params (string Name, object? Value)[] args) {
        var command = connection.CreateCommand(); command.Transaction = transaction; command.CommandText = sql;
        foreach (var arg in args) command.Parameters.AddWithValue("$" + arg.Name, arg.Value ?? DBNull.Value);
        return command;
    }
    int Execute(string sql, params (string Name, object? Value)[] args) { using var command = Command(sql,args); return command.ExecuteNonQuery(); }
    object? Scalar(string sql, params (string Name, object? Value)[] args) { using var command = Command(sql,args); return command.ExecuteScalar(); }
    List<object[]> Rows(string sql, params (string Name, object? Value)[] args) {
        using var command = Command(sql,args); using var reader = command.ExecuteReader(); var rows = new List<object[]>();
        while (reader.Read()) { var values = new object[reader.FieldCount]; reader.GetValues(values); rows.Add(values); }
        return rows;
    }
    Revision Version(string resource, RevisionDomain domain, long counter) => new(Generation, resource, domain, counter);
    static string NewId() => Guid.NewGuid().ToString("N");
    public bool IsEnabled(string id) => Convert.ToInt64(Scalar("SELECT COUNT(*) FROM Identities WHERE Id=$id AND Enabled=1",("id",id))) == 1;
    public bool IsHumanAdministrator(IAuthenticatedActor actor) => actor.IsDirectHuman && actor.PrincipalId == administrator && IsEnabled(actor.PrincipalId);
    public bool CanAccess(IAuthenticatedActor actor, ResourceAccess resource, BoardRole minimum) {
        if (!IsEnabled(actor.PrincipalId) || ReadBoard(resource.BoardId) is null) return false;
        var admin = IsHumanAdministrator(actor);
        if (resource.CardId is not null) {
            var card = ReadCard(resource.CardId)?.Card;
            if (card is null || card.BoardId != resource.BoardId || (resource.ColumnId is not null && card.ColumnId != resource.ColumnId) || (card.Deleted && !admin)) return false;
        }
        if (resource.ColumnId is not null && ReadColumn(resource.ColumnId)?.BoardId != resource.BoardId) return false;
        if (admin) return true;
        var grant = ReadGrant(actor.PrincipalId,resource.BoardId);
        return grant is not null && grant.Role >= minimum && (resource.ColumnId is null || grant.Columns is null || grant.Columns.Contains(resource.ColumnId,StringComparer.Ordinal));
    }
    public bool CanReadHistoricalResult(IAuthenticatedActor actor, ResourceAccess resource) {
        if (resource.CardId is null) return CanAccess(actor, resource, BoardRole.Reader);
        var current = ReadCard(resource.CardId)?.Card;
        return current is not null && current.BoardId == resource.BoardId &&
            CanAccess(actor, new(current.BoardId, current.ColumnId, current.Id), BoardRole.Reader);
    }
    public BoardInfo? ReadBoard(string id) {
        var row = Rows("SELECT Name,Revision FROM Boards WHERE Id=$id",("id",id)).SingleOrDefault();
        return row is null ? null : new(id,(string)row[0],Version(id,RevisionDomain.Administration,(long)row[1]));
    }
    public ColumnInfo? ReadColumn(string id) {
        var row = Rows("SELECT BoardId,Name,Kind,Revision,OrderRevision FROM Columns WHERE Id=$id",("id",id)).SingleOrDefault();
        return row is null ? null : new(id,(string)row[0],(string)row[1],(string)row[2],Version(id,RevisionDomain.Administration,(long)row[3]),Version(id,RevisionDomain.ColumnOrder,(long)row[4]));
    }
    public CardInfo? ReadCard(string id) {
        var r = Rows("SELECT BoardId,ColumnId,Title,Description,Deleted,ContentRevision,MetadataRevision,Rank FROM Cards WHERE Id=$id",("id",id)).SingleOrDefault();
        if (r is null) return null;
        var tags = Rows("SELECT Tag FROM CardTags WHERE CardId=$id ORDER BY Tag",("id",id)).Select(row=>(string)row[0]).ToArray();
        return new(new(id,(string)r[0],(string)r[1],(string)r[2],r[3] is DBNull ? null : (string)r[3],tags,(long)r[4]!=0,Version(id,RevisionDomain.ContentState,(long)r[5]),Version(id,RevisionDomain.Metadata,(long)r[6])),(long)r[7]);
    }
    public GrantInfo? ReadGrant(string principal, string board) {
        var r = Rows("SELECT Role,AllColumns,Revision FROM BoardGrants WHERE PrincipalId=$p AND BoardId=$b",("p",principal),("b",board)).SingleOrDefault();
        return r is null ? null : new(principal,board,(BoardRole)(long)r[0],(long)r[1]==1 ? null : Rows("SELECT ColumnId FROM ColumnGrants WHERE PrincipalId=$p AND BoardId=$b ORDER BY ColumnId",("p",principal),("b",board)).Select(row=>(string)row[0]).ToArray(),Version("grant:"+principal+":"+board,RevisionDomain.Administration,(long)r[2]));
    }
    public IReadOnlyList<BoardInfo> ListBoards(IAuthenticatedActor actor,string afterId,int take) => IsEnabled(actor.PrincipalId)
        ? Rows("SELECT Id FROM Boards WHERE Id>$after AND ($admin=1 OR EXISTS(SELECT 1 FROM BoardGrants g WHERE g.BoardId=Boards.Id AND g.PrincipalId=$p)) ORDER BY Id LIMIT $take",("after",afterId),("admin",IsHumanAdministrator(actor)?1:0),("p",actor.PrincipalId),("take",take)).Select(r=>ReadBoard((string)r[0])!).ToArray() : [];
    public IReadOnlyList<CardInfo> ListCards(string column, long afterRank, string afterId, int take) => Rows("""
SELECT Id FROM Cards WHERE ColumnId=$column AND Deleted=0 AND (Rank>$rank OR (Rank=$rank AND Id>$id)) ORDER BY Rank,Id LIMIT $take
""",("column",column),("rank",afterRank),("id",afterId),("take",take)).Select(r=>ReadCard((string)r[0])!).ToArray();
    public Claim? ReadLiveClaim(string id) {
        var r=Rows("SELECT Id,SessionInstanceId,PrincipalId,NormalizedName,ExpiresAt,LeaseRevision FROM Claims WHERE CardId=$id AND Status='Live' AND ExpiresAt>$now",("id",id),("now",Now.ToUnixTimeMilliseconds())).SingleOrDefault();
        return r is null ? null : new(Guid.Parse((string)r[0]),id,new((string)r[2],(string)r[3],Guid.Parse((string)r[1])),DateTimeOffset.FromUnixTimeMilliseconds((long)r[4]),Version((string)r[0],RevisionDomain.Lease,(long)r[5]));
    }
    public bool IsOriginalSessionActive(WorkerBinding worker) => Convert.ToInt64(Scalar("SELECT COUNT(*) FROM Sessions WHERE InstanceId=$id AND PrincipalId=$p AND NormalizedName=$n AND Status='Active'",("id",worker.SessionInstance.ToString()),("p",worker.PrincipalId),("n",worker.NormalizedName)))==1;
    public BoardInfo CreateBoard(string name) {
        var id=NewId(); Execute("INSERT INTO Boards(Id,Name) VALUES($id,$name)",("id",id),("name",name)); return ReadBoard(id)!;
    }
    public ColumnInfo[] CreateInitialColumns(string board) => new[] { ("Ready","Ready"),("Doing","Intermediate"),("Done","Done") }.Select(item=> {
        var id=NewId(); Execute("INSERT INTO Columns(Id,BoardId,Name,Kind) VALUES($id,$b,$name,$kind)",("id",id),("b",board),("name",item.Item1),("kind",item.Item2)); return ReadColumn(id)!;
    }).ToArray();
    public Card CreateCard(string board, string column, string title, string? description) {
        var id=NewId(); var rank=AppendRank(column);
        Execute("INSERT INTO Cards(Id,BoardId,ColumnId,Title,Description,Rank,ChangedAt) VALUES($id,$b,$c,$t,$d,$rank,$now)",("id",id),("b",board),("c",column),("t",title),("d",description),("rank",rank),("now",Now.ToUnixTimeMilliseconds()));
        Execute("UPDATE Columns SET OrderRevision=OrderRevision+1 WHERE Id=$id",("id",column)); return ReadCard(id)!.Card;
    }
    bool Matches(Revision expected,string id,RevisionDomain domain,long counter) => expected==Version(id,domain,counter);
    public bool WriteContent(Card card,string title,string? description,Revision expected) => Matches(expected,card.Id,RevisionDomain.ContentState,card.ContentState.Counter) && Execute("UPDATE Cards SET Title=$t,Description=$d,ContentRevision=ContentRevision+1,ChangedAt=$now WHERE Id=$id AND ContentRevision=$version AND Deleted=0",("t",title),("d",description),("now",Now.ToUnixTimeMilliseconds()),("id",card.Id),("version",expected.Counter))==1;
    public bool WriteTags(Card card,string[] tags,Revision expected) {
        if (!Matches(expected,card.Id,RevisionDomain.Metadata,card.Metadata.Counter) || Execute("UPDATE Cards SET MetadataRevision=MetadataRevision+1,ChangedAt=$now WHERE Id=$id AND MetadataRevision=$version AND Deleted=0",("id",card.Id),("version",expected.Counter),("now",Now.ToUnixTimeMilliseconds()))!=1) return false;
        Execute("DELETE FROM CardTags WHERE CardId=$id",("id",card.Id));
        foreach(var tag in tags) { Execute("INSERT OR IGNORE INTO Tags(Name) VALUES($name)",("name",tag)); Execute("INSERT INTO CardTags(CardId,Tag) VALUES($id,$tag)",("id",card.Id),("tag",tag)); }
        return true;
    }
    long AppendRank(string column) {
        var max=Convert.ToInt64(Scalar("SELECT COALESCE(MAX(Rank),0) FROM Cards WHERE ColumnId=$c AND Deleted=0",("c",column)));
        if(max>long.MaxValue-1024) { Compact(column); max=Convert.ToInt64(Scalar("SELECT COALESCE(MAX(Rank),0) FROM Cards WHERE ColumnId=$c AND Deleted=0",("c",column))); }
        return checked(max+1024);
    }
    void Compact(string column) {
        var ids=Rows("SELECT Id FROM Cards WHERE ColumnId=$c AND Deleted=0 ORDER BY Rank,Id",("c",column)); long rank=0;
        foreach(var r in ids) Execute("UPDATE Cards SET Rank=$rank WHERE Id=$id",("rank",rank=checked(rank+1024)),("id",r[0]));
    }
    public bool Rerank(Card card,string anchor,bool before,Revision metadata,Revision order) {
        if (ReadCard(card.Id)!.Card.Metadata!=metadata || ReadColumn(card.ColumnId)!.Order!=order) throw new InvalidOperationException("Lost transaction precondition");
        var ids=Rows("SELECT Id FROM Cards WHERE ColumnId=$c AND Deleted=0 ORDER BY Rank,Id",("c",card.ColumnId)).Select(r=>(string)r[0]).ToList();
        var original=ids.ToArray(); ids.Remove(card.Id); var index=ids.IndexOf(anchor)+(before?0:1); ids.Insert(index,card.Id);
        if(ids.SequenceEqual(original)) return false;
        long Position(string id)=>ReadCard(id)!.Rank;
        long? candidate=null;
        for(var attempt=0;attempt<2 && candidate is null;attempt++) {
            var low=index==0 ? (long?)null : Position(ids[index-1]); var high=index==ids.Count-1 ? (long?)null : Position(ids[index+1]);
            if(low is null && high>long.MinValue+1024) candidate=high-1024;
            else if(high is null && low<long.MaxValue-1024) candidate=low+1024;
            else if(low is not null && high is not null && (decimal)high-low>1) candidate=(long)(((decimal)low+high)/2);
            if(candidate is null) Compact(card.ColumnId);
        }
        if(candidate is null) throw new InvalidOperationException("Unable to allocate rank");
        if(Execute("UPDATE Cards SET Rank=$rank,MetadataRevision=MetadataRevision+1,ChangedAt=$now WHERE Id=$id AND MetadataRevision=$v AND Deleted=0",("rank",candidate.Value),("now",Now.ToUnixTimeMilliseconds()),("id",card.Id),("v",metadata.Counter))!=1) throw new InvalidOperationException("Lost rank predicate");
        if(Execute("UPDATE Columns SET OrderRevision=OrderRevision+1 WHERE Id=$id AND OrderRevision=$v",("id",card.ColumnId),("v",order.Counter))!=1) throw new InvalidOperationException("Lost order predicate");
        return true;
    }
    public void ClearClaim(Claim claim) {
        if(Execute("UPDATE Claims SET Status='Recovered',LeaseRevision=LeaseRevision+1 WHERE Id=$id AND SessionInstanceId=$session AND Status='Live' AND LeaseRevision=$lease AND ExpiresAt>$now",("id",claim.Id.ToString()),("session",claim.Owner.SessionInstance.ToString()),("lease",claim.Lease.Counter),("now",Now.ToUnixTimeMilliseconds()))!=1) throw new InvalidOperationException("Lost claim predicate");
    }
    public GrantInfo WriteGrant(string principal,string board,BoardRole role,string[]? columns,GrantInfo? previous) {
        if(previous is null) Execute("INSERT INTO BoardGrants(PrincipalId,BoardId,Role,AllColumns) VALUES($p,$b,$role,$all)",("p",principal),("b",board),("role",(int)role),("all",columns is null ? 1 : 0));
        else if(Execute("UPDATE BoardGrants SET Role=$role,AllColumns=$all,Revision=Revision+1 WHERE PrincipalId=$p AND BoardId=$b AND Revision=$v",("role",(int)role),("all",columns is null?1:0),("p",principal),("b",board),("v",previous.Administration.Counter))!=1) throw new InvalidOperationException("Lost grant predicate");
        Execute("DELETE FROM ColumnGrants WHERE PrincipalId=$p AND BoardId=$b",("p",principal),("b",board));
        foreach(var column in columns ?? []) Execute("INSERT INTO ColumnGrants(PrincipalId,BoardId,ColumnId) VALUES($p,$b,$c)",("p",principal),("b",board),("c",column));
        return ReadGrant(principal,board)!;
    }
    public StoredResult? FindResult(OperationKey key) {
        var r=Rows("SELECT InputHash,Result,Access FROM OperationResults WHERE Scope=$scope AND Nonce=$nonce",("scope",key.Scope),("nonce",key.Nonce)).SingleOrDefault();
        return r is null?null:new((string)r[0],JsonSerializer.Deserialize<CommandResult>((string)r[1])!,JsonSerializer.Deserialize<ResourceAccess[]>((string)r[2])!);
    }
    public void StoreResult(OperationKey key,string hash,CommandResult result,ResourceAccess[] access) => Execute("INSERT INTO OperationResults(Scope,Nonce,InputHash,Result,Access,RetainUntil) VALUES($scope,$nonce,$hash,$result,$access,$until)",("scope",key.Scope),("nonce",key.Nonce),("hash",hash),("result",JsonSerializer.Serialize(result)),("access",JsonSerializer.Serialize(access)),("until",result.RetainUntil!.Value.ToUnixTimeMilliseconds()));
    public void AppendEvents(string actor,ResourceAccess[] resources,string[] events,string? reason) {
        if(resources.Length==0 || events.Length==0) throw new InvalidOperationException("Changed transaction requires attributed history");
        change ??= Convert.ToInt64(Scalar("UPDATE Installation SET ChangeSequence=ChangeSequence+1 WHERE Id=1 RETURNING ChangeSequence"));
        foreach(var type in events) {
            var resource=resources[0]; var index=eventIndex++;
            Execute("INSERT INTO History(Generation,ChangeNumber,EventIndex,BoardId,ResourceId,ActorId,EventType,Reason,At) VALUES($g,$change,$index,$b,$resource,$actor,$type,$reason,$now)",("g",Generation.ToString()),("change",change), ("index",index),("b",resource.BoardId),("resource",resource.CardId??resource.ColumnId??resource.BoardId),("actor",actor),("type",type),("reason",reason),("now",Now.ToUnixTimeMilliseconds()));
            Execute("INSERT INTO Audit VALUES($g,$change,$index,$actor,$type,$reason,$now)",("g",Generation.ToString()),("change",change),("index",index),("actor",actor),("type",type),("reason",reason),("now",Now.ToUnixTimeMilliseconds()));
        }
    }
    public void ObserveIssuedWindow(string key,DateTimeOffset deadline) => Execute("INSERT INTO EnvelopeKeys VALUES($key,$deadline) ON CONFLICT(KeyId) DO UPDATE SET LastIssuedDeadline=MAX(LastIssuedDeadline,excluded.LastIssuedDeadline)",("key",key),("deadline",deadline.ToUnixTimeMilliseconds()));
    public int PurgeExpiredResults() => Execute("DELETE FROM OperationResults WHERE RetainUntil<=$now",("now",Now.ToUnixTimeMilliseconds()));
    public IReadOnlyList<HistoryEntry> ReadHistory(IAuthenticatedActor actor,string board,long before,int take) => Rows("""
SELECT h.Ordinal,h.Generation,h.ChangeNumber,h.EventIndex,h.ResourceId,h.ActorId,h.EventType,h.Reason
FROM History h LEFT JOIN Cards c ON c.Id=h.ResourceId
WHERE h.BoardId=$b AND h.Ordinal<$before
AND (c.Id IS NULL OR ((c.Deleted=0 OR $admin=1) AND
 ($admin=1 OR EXISTS(SELECT 1 FROM BoardGrants g WHERE g.PrincipalId=$p AND g.BoardId=$b AND
  (g.AllColumns=1 OR EXISTS(SELECT 1 FROM ColumnGrants cg WHERE cg.PrincipalId=$p AND cg.BoardId=$b AND cg.ColumnId=c.ColumnId))))))
ORDER BY h.Ordinal DESC LIMIT $take
""",("b",board),("before",before),("take",take),("p",actor.PrincipalId),("admin",IsHumanAdministrator(actor)?1:0))
        .Select(r=>new HistoryEntry((long)r[0],Guid.Parse((string)r[1]),(long)r[2],(int)(long)r[3],(string)r[4],(string)r[5],(string)r[6],r[7] is DBNull?null:(string)r[7])).ToArray();
}
