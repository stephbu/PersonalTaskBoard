using Kanban.Application;
using Microsoft.Data.Sqlite;
using System.Text.Json;
namespace Kanban.Storage.Sqlite;

internal sealed partial class SqliteBoardTransaction : IBoardTransaction {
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
    static string BehaviorScope(string? boardId)=>boardId is null?"global":"board:"+boardId;
    public StoredBehavior ReadBehavior(string? boardId) {
        var scope=BehaviorScope(boardId);
        var row=Rows("SELECT Mode,Hours,Revision FROM BehaviorSettings WHERE Scope=$scope",("scope",scope)).SingleOrDefault();
        return row is null?new("unset",null,Version("behavior:"+scope,RevisionDomain.Administration,1)):
            new((string)row[0],row[1] is DBNull?null:Convert.ToDouble(row[1]),Version("behavior:"+scope,RevisionDomain.Administration,(long)row[2]));
    }
    public StoredBehavior WriteBehavior(string? boardId,string mode,double? hours) {
        var scope=BehaviorScope(boardId);
        Execute("""
            INSERT INTO BehaviorSettings(Scope,Mode,Hours,Revision) VALUES($scope,$mode,$hours,2)
            ON CONFLICT(Scope) DO UPDATE SET Mode=excluded.Mode,Hours=excluded.Hours,Revision=Revision+1
            """,("scope",scope),("mode",mode),("hours",hours));
        return ReadBehavior(boardId);
    }
    static string NewId() => Guid.NewGuid().ToString("N");
    public bool RegisterHuman(string id, string issuer, string subject) {
        var existing=Rows("SELECT Issuer,Subject,Enabled FROM Identities WHERE Id=$id",("id",id)).SingleOrDefault();
        if(existing is null) {
            Execute("INSERT INTO Identities(Id,Issuer,Subject,Enabled) VALUES($id,$iss,$sub,1)",("id",id),("iss",issuer),("sub",subject));
            AppendEvents(id,[],["identity.registered"],null);
            return true;
        }
        if(existing[0] is DBNull && existing[1] is DBNull && id==administrator) {
            Execute("UPDATE Identities SET Issuer=$iss,Subject=$sub WHERE Id=$id",("iss",issuer),("sub",subject),("id",id));
            AppendEvents(id,[],["identity.bound"],null);
        } else if(!Equals(existing[0],issuer) || !Equals(existing[1],subject)) return false;
        return (long)existing[2]==1;
    }
    public BoardInfo? ReadInitialBoard() {
        var id=Scalar("SELECT BoardId FROM OwnerSetup WHERE Id=1") as string;
        return id is null ? null : ReadBoard(id);
    }
    public void SetInitialBoard(string id) => Execute("INSERT INTO OwnerSetup(Id,BoardId) VALUES(1,$id)",("id",id));
    public long DeletedCardsVersion(string boardId) => Convert.ToInt64(Scalar($"""
        SELECT COALESCE(MAX(Ordinal),0) FROM History WHERE BoardId=$board
        AND EventType IN {DeletionEvents}
        """,("board",boardId)));

    // Only a removal in the latest deletion cycle requires a replacement state.
    const string DeletionEvents = "('card.deleted','card.restored','card.deleted_state_removed')";
    public DeletedCard[] ListDeletedCards(string boardId,string afterId,int take) => Rows($"""
        WITH page AS (
            SELECT Id FROM Cards WHERE BoardId=$board AND Deleted=1 AND Id>$after ORDER BY Id LIMIT $take
        ), latest AS (
            SELECT ResourceId,MAX(Ordinal) AS LastEvent FROM History WHERE BoardId=$board
            AND EventType IN {DeletionEvents} AND ResourceId IN (SELECT Id FROM page) GROUP BY ResourceId
        )
        SELECT page.Id,h.EventType FROM page LEFT JOIN latest ON page.Id=latest.ResourceId
        LEFT JOIN History h ON h.Ordinal=latest.LastEvent ORDER BY page.Id
        """,("board",boardId),("after",afterId),("take",take))
        .Select(row=>new DeletedCard(ReadCard((string)row[0])!.Card,row[1] as string=="card.deleted_state_removed")).ToArray();

    public bool FormerStateRemoved(string cardId) => Scalar($"""
        SELECT EventType FROM History WHERE ResourceId=$id AND EventType IN {DeletionEvents}
        ORDER BY Ordinal DESC LIMIT 1
        """,("id",cardId)) as string=="card.deleted_state_removed";

    public bool SetDeleted(Card current,bool deleted,ColumnInfo column) {
        if(Execute("""
            UPDATE Cards SET Deleted=$deleted,ColumnId=$column,Rank=COALESCE($rank,Rank),ChangedAt=$now,
                ContentRevision=ContentRevision+1,MetadataRevision=MetadataRevision+1
            WHERE Id=$id AND BoardId=$board AND Deleted<>$deleted AND ColumnId=$source
                AND ContentRevision=$content AND MetadataRevision=$metadata
            """,("deleted",deleted?1:0),("column",column.Id),("rank",deleted?null:AppendRank(column.Id)),
            ("now",Now.ToUnixTimeMilliseconds()),("id",current.Id),("board",column.BoardId),("source",current.ColumnId),
            ("content",current.ContentState.Counter),("metadata",current.Metadata.Counter))!=1)return false;
        return Execute("UPDATE Columns SET OrderRevision=OrderRevision+1 WHERE Id=$id AND OrderRevision=$version",
            ("id",column.Id),("version",column.Order.Counter))==1;
    }
    public bool MoveCard(Card card,string destination,Revision content,Revision sourceOrder,Revision destinationOrder) {
        if(ReadColumn(card.ColumnId)?.Order!=sourceOrder || ReadColumn(destination)?.Order!=destinationOrder || card.ContentState!=content) return false;
        var rank=AppendRank(destination);
        if(Execute("UPDATE Cards SET ColumnId=$dest,Rank=$rank,ContentRevision=ContentRevision+1,MetadataRevision=MetadataRevision+1,ChangedAt=$now WHERE Id=$id AND ContentRevision=$v AND ColumnId=$source",("dest",destination),("rank",rank),("now",Now.ToUnixTimeMilliseconds()),("id",card.Id),("v",content.Counter),("source",card.ColumnId))!=1) return false;
        Execute("UPDATE Columns SET OrderRevision=OrderRevision+1 WHERE Id=$source OR Id=$dest",("source",card.ColumnId),("dest",destination));
        return true;
    }
    HumanAccount Account(object[] row) {
        var id=(string)row[0];
        return new(id,(long)row[1]==1,id==administrator,Version("identity:"+id,RevisionDomain.Administration,(long)row[2]));
    }
    public HumanAccount? ReadHuman(string principalId)=>Rows(
        "SELECT Id,Enabled,Revision FROM Identities WHERE Kind='Human' AND Id=$id",("id",principalId)).Select(Account).SingleOrDefault();
    public long HumanVersion()=>Convert.ToInt64(Scalar("SELECT COALESCE(SUM(Revision),0) FROM Identities WHERE Kind='Human'"));
    public HumanAccount[] ListHumans(string after,int take)=>Rows(
        "SELECT Id,Enabled,Revision FROM Identities WHERE Kind='Human' AND Id>$after ORDER BY Id LIMIT $take",
        ("after",after),("take",take)).Select(Account).ToArray();
    public void SetHumanStatus(HumanAccount account,bool enabled) {
        var id=account.PrincipalId;
        if(id==administrator||Execute("UPDATE Identities SET Enabled=$enabled,Revision=Revision+1 WHERE Kind='Human' AND Id=$id AND Revision=$v",
            ("id",id),("enabled",enabled?1:0),("v",account.Administration.Counter))!=1)
            throw new InvalidOperationException("Invalid human status change");
        if(enabled)return;
        Execute("UPDATE DelegatedGrants SET Revoked=1,Revision=Revision+1 WHERE HumanId=$id AND Revoked=0",("id",id));
        Execute("UPDATE RefreshFamilies SET Revoked=1 WHERE GrantId IN (SELECT Id FROM DelegatedGrants WHERE HumanId=$id)",("id",id));
        Execute("UPDATE AccessTokens SET Revoked=1 WHERE GrantId IN (SELECT Id FROM DelegatedGrants WHERE HumanId=$id)",("id",id));
    }
    public bool IsEnabled(string id) => Convert.ToInt64(Scalar("SELECT COUNT(*) FROM Identities WHERE Id=$id AND Enabled=1",("id",id))) == 1;
    public bool IsHumanAdministrator(IAuthenticatedActor actor) => actor.IsDirectHuman && actor.Authorization is null && actor.PrincipalId == administrator && IsEnabled(actor.PrincipalId);
    public bool CanAccess(IAuthenticatedActor actor, ResourceAccess resource, BoardRole minimum, ColumnCapability capability=ColumnCapability.General) {
        if (!IsActorActive(actor) || ReadBoard(resource.BoardId) is null || !TokenAllows(actor,resource,minimum)) return false;
        var admin = IsHumanAdministrator(actor);
        if (resource.CardId is not null) {
            var card = ReadCard(resource.CardId)?.Card;
            if (card is null || card.BoardId != resource.BoardId || (resource.ColumnId is not null && card.ColumnId != resource.ColumnId) || (card.Deleted && !admin)) return false;
        }
        if (resource.ColumnId is not null && ReadColumn(resource.ColumnId)?.BoardId != resource.BoardId) return false;
        if (admin) return true;
        var grant = ReadGrant(actor.PrincipalId,resource.BoardId);
        return grant is not null && grant.Role>=minimum;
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
    public IReadOnlyList<ColumnInfo> ListColumns(string boardId) => Rows("SELECT Id FROM Columns WHERE BoardId=$board ORDER BY CASE Kind WHEN 'Ready' THEN 0 WHEN 'Done' THEN 2 ELSE 1 END,rowid",("board",boardId)).Select(r=>ReadColumn((string)r[0])!).ToArray();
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
    // Immutable issue and terminal events are read under the same immediate
    // transaction as the grant. Ignore unrelated audit reasons, which need not be JSON.
    public string[] PendingInvitations(string boardId) => Rows("""
        WITH issued AS MATERIALIZED (
            SELECT Reason FROM Audit WHERE Generation=$generation AND EventType='invitation.issued'
        )
        SELECT json_extract(Reason,'$.sealedTicket') FROM issued
        WHERE json_extract(Reason,'$.boardId')=$board AND json_extract(Reason,'$.expires')>$now
          AND json_extract(Reason,'$.id') NOT IN (
            SELECT Reason FROM Audit WHERE Generation=$generation
              AND EventType IN ('invitation.accepted','invitation.canceled') AND Reason IS NOT NULL
          )
        ORDER BY json_extract(Reason,'$.expires'),json_extract(Reason,'$.id')
        """,("generation",Generation.ToString()),("board",boardId),("now",Now.ToUnixTimeMilliseconds()))
        .Select(row=>(string)row[0]).ToArray();

    const string HumanGrants = " FROM BoardGrants g JOIN Identities i ON i.Id=g.PrincipalId WHERE g.BoardId=$board AND i.Kind='Human'";
    // The immutable removal receipt keeps both grant validators and member cursors
    // monotonic across delete/recreate, even after operation results expire.
    const string RemovedMembers = """
        WITH removed AS MATERIALIZED (
            SELECT Reason FROM Audit WHERE Generation=$generation AND EventType='member.removed'
        )
        """;
    public long HumanGrantVersion(string boardId) {
        var active=Convert.ToInt64(Scalar("SELECT COALESCE(SUM(g.Revision+i.Revision),0)"+HumanGrants,("board",boardId)));
        return checked(active+Convert.ToInt64(Scalar(RemovedMembers+"""
            SELECT COALESCE(SUM(json_extract(Reason,'$.weight')+1),0) FROM removed
            WHERE json_extract(Reason,'$.BoardId')=$board
            """,("generation",Generation.ToString()),("board",boardId))));
    }
    public long? RemoveHumanGrant(GrantInfo grant) {
        if(grant.PrincipalId==administrator)return null;
        var weight=Scalar("SELECT g.Revision+i.Revision"+HumanGrants+" AND g.PrincipalId=$p",
            ("board",grant.BoardId),("p",grant.PrincipalId));
        if(weight is not long value)return null;
        if(Execute("DELETE FROM BoardGrants WHERE BoardId=$board AND PrincipalId=$p AND Revision=$v",
            ("board",grant.BoardId),("p",grant.PrincipalId),("v",grant.Administration.Counter))!=1)
            throw new InvalidOperationException("Lost membership predicate");
        return value;
    }
    public BoardMember[] ListHumanGrants(string boardId,string afterId,int take) =>
        Rows("SELECT g.PrincipalId,i.Enabled"+HumanGrants+" AND g.PrincipalId>$after ORDER BY g.PrincipalId LIMIT $take",
            ("board",boardId),("after",afterId),("take",take))
            .Select(row=>new BoardMember(ReadGrant((string)row[0],boardId)!,(long)row[1]==1)).ToArray();

    public GrantInfo? ReadGrant(string principal, string board) {
        var r=Rows("SELECT Role,Revision FROM BoardGrants WHERE PrincipalId=$p AND BoardId=$b",("p",principal),("b",board)).SingleOrDefault();
        if(r is null) return null;
        return new(principal,board,(BoardRole)(long)r[0],null,Version("grant:"+principal+":"+board,RevisionDomain.Administration,(long)r[1]));
    }
    public IReadOnlyList<BoardInfo> ListBoards(IAuthenticatedActor actor,string afterId,int take) {
        if(!IsActorActive(actor))return [];
        var token=actor.Authorization is null?null:ReadAccessToken(actor.Authorization.TokenHash);
        var delegation=token?.GrantId is null?null:ReadDelegation(token.GrantId);
        // Apply the consent and current human-membership boundary before LIMIT, so
        // an unconsented board cannot hide later permitted boards behind a cursor.
        return Rows("""
SELECT Id FROM Boards WHERE Id>$after
AND ($admin=1 OR EXISTS(SELECT 1 FROM BoardGrants g WHERE g.BoardId=Boards.Id AND g.PrincipalId=$p))
AND ($grant IS NULL OR (
    EXISTS(SELECT 1 FROM DelegatedGrants d,json_each(d.Boards) b WHERE d.Id=$grant AND json_extract(b.value,'$.BoardId')=Boards.Id)
    AND ($humanAdmin=1 OR EXISTS(SELECT 1 FROM BoardGrants h WHERE h.BoardId=Boards.Id AND h.PrincipalId=$human))))
ORDER BY Id LIMIT $take
""",("after",afterId),("admin",IsHumanAdministrator(actor)?1:0),("p",actor.PrincipalId),("take",take),
            ("grant",delegation?.Id),("humanAdmin",delegation?.HumanId==administrator?1:0),("human",delegation?.HumanId)).Select(r=>ReadBoard((string)r[0])!).ToArray();
    }
    public IReadOnlyList<CardInfo> ListCards(string column, long afterRank, string afterId, int take,long? visibleAfter=null) => Rows("""
SELECT Id FROM Cards WHERE ColumnId=$column AND Deleted=0 AND ($visibleAfter IS NULL OR ChangedAt>$visibleAfter) AND (Rank>$rank OR (Rank=$rank AND Id>$id)) ORDER BY Rank,Id LIMIT $take
""",("column",column),("visibleAfter",visibleAfter),("rank",afterRank),("id",afterId),("take",take)).Select(r=>ReadCard((string)r[0])!).ToArray();
    public Claim? ReadLiveClaim(string id) {
        var r=Rows("SELECT Id,SessionInstanceId,PrincipalId,NormalizedName,ExpiresAt,LeaseRevision FROM Claims WHERE CardId=$id AND Status='Live' AND ExpiresAt>$now",("id",id),("now",Now.ToUnixTimeMilliseconds())).SingleOrDefault();
        return r is null ? null : new(Guid.Parse((string)r[0]),id,new((string)r[2],(string)r[3],Guid.Parse((string)r[1])),DateTimeOffset.FromUnixTimeMilliseconds((long)r[4]),Version((string)r[0],RevisionDomain.Lease,(long)r[5]));
    }
    public bool IsOriginalSessionActive(WorkerBinding worker) => Convert.ToInt64(Scalar("""
SELECT COUNT(*) FROM Sessions s WHERE InstanceId=$id AND PrincipalId=$p AND NormalizedName=$n AND Status='Active'
AND (s.LastActivity+s.IdleTimeoutMs>$now OR EXISTS(SELECT 1 FROM Claims cl WHERE cl.SessionInstanceId=s.InstanceId AND cl.Status='Live' AND cl.ExpiresAt>$now))
""",("id",worker.SessionInstance.ToString()),("p",worker.PrincipalId),("n",worker.NormalizedName),("now",Now.ToUnixTimeMilliseconds())))==1;
    public BoardInfo RenameBoard(string id,string name) {
        Execute("UPDATE Boards SET Name=$name,Revision=Revision+1 WHERE Id=$id",("name",name),("id",id));
        return ReadBoard(id)!;
    }
    public BoardInfo CreateBoard(string name) {
        var id=NewId(); Execute("INSERT INTO Boards(Id,Name) VALUES($id,$name)",("id",id),("name",name)); return ReadBoard(id)!;
    }
    public ColumnInfo[] CreateInitialColumns(string board) => new[] { ("Ready","Ready"),("Doing","Intermediate"),("Done","Done") }.Select(item=> {
        var id=NewId(); Execute("INSERT INTO Columns(Id,BoardId,Name,Kind) VALUES($id,$b,$name,$kind)",("id",id),("b",board),("name",item.Item1),("kind",item.Item2)); return ReadColumn(id)!;
    }).ToArray();
    public bool RemoveState(ColumnInfo source, ColumnInfo destination, string actor) {
        if(Scalar("""
            SELECT 1 FROM Claims cl JOIN Cards c ON c.Id=cl.CardId
            WHERE c.ColumnId=$id AND cl.Status='Live' AND cl.ExpiresAt>$now LIMIT 1
            """,("id",source.Id),("now",Now.ToUnixTimeMilliseconds())) is not null)return false;
        var cards=Rows("SELECT Id FROM Cards WHERE ColumnId=$id AND Deleted=0 ORDER BY Rank,Id",("id",source.Id));
        foreach(var row in cards) {
            var id=(string)row[0];
            Execute("""
                UPDATE Cards SET ColumnId=$to,Rank=$rank,ContentRevision=ContentRevision+1,
                    MetadataRevision=MetadataRevision+1,ChangedAt=$now WHERE Id=$id
                """,("to",destination.Id),("rank",AppendRank(destination.Id)),("now",Now.ToUnixTimeMilliseconds()),("id",id));
            AppendEvents(actor,[new(source.BoardId,destination.Id,id)],["card.moved"],null);
        }
        if(cards.Count>0)Execute("UPDATE Columns SET OrderRevision=OrderRevision+1 WHERE Id=$id",("id",destination.Id));
        // The foreign key must remain valid. Preserve the removed ID separately for explicit restore.
        foreach(var row in Rows("SELECT Id FROM Cards WHERE ColumnId=$id AND Deleted=1 ORDER BY Id",("id",source.Id)))
            AppendEvents(actor,[new(source.BoardId,source.Id,(string)row[0])],["card.deleted_state_removed"],source.Id);
        Execute("UPDATE Cards SET ColumnId=$to,ContentRevision=ContentRevision+1 WHERE ColumnId=$id AND Deleted=1",("to",destination.Id),("id",source.Id));
        Execute("""
            UPDATE BoardGrants SET Revision=Revision+1 WHERE BoardId=$board AND PrincipalId IN (
                SELECT PrincipalId FROM ColumnGrants WHERE ColumnId=$id UNION
                SELECT PrincipalId FROM ClaimSourceGrants WHERE ColumnId=$id UNION
                SELECT PrincipalId FROM MoveDestinationGrants WHERE ColumnId=$id)
            """,("board",source.BoardId),("id",source.Id));
        foreach(var table in new[]{"ColumnGrants","ClaimSourceGrants","MoveDestinationGrants"})
            Execute($"DELETE FROM {table} WHERE ColumnId=$id",("id",source.Id));
        Execute("DELETE FROM Columns WHERE Id=$id",("id",source.Id));
        Execute("UPDATE Boards SET Revision=Revision+1 WHERE Id=$id",("id",source.BoardId));
        return true;
    }
    public ColumnInfo CreateState(string boardId,string name) {
        var id=NewId();
        Execute("INSERT INTO Columns(Id,BoardId,Name,Kind) VALUES($id,$board,$name,'Intermediate')",("id",id),("board",boardId),("name",name));
        Execute("UPDATE Boards SET Revision=Revision+1 WHERE Id=$id",("id",boardId));
        return ReadColumn(id)!;
    }
    public void OrderStates(string boardId,string[] intermediateIds) {
        // ListColumns uses rowid for intermediate order. Only the physical sort
        // slots move. All references use the immutable text Id.
        long slot=Convert.ToInt64(Scalar("SELECT MAX(rowid) FROM Columns"));
        foreach(var id in intermediateIds){
            if(Execute("UPDATE Columns SET rowid=$slot WHERE BoardId=$board AND Id=$id AND Kind='Intermediate'",
                ("slot",checked(++slot)),("board",boardId),("id",id))!=1)
                throw new InvalidOperationException("State disappeared during reorder");
        }
        Execute("UPDATE Boards SET Revision=Revision+1 WHERE Id=$id",("id",boardId));
    }
    public ColumnInfo RenameState(string columnId,string name) {
        Execute("UPDATE Columns SET Name=$name,Revision=Revision+1 WHERE Id=$id",("name",name),("id",columnId));
        var state=ReadColumn(columnId)!;
        Execute("UPDATE Boards SET Revision=Revision+1 WHERE Id=$id",("id",state.BoardId));
        return state;
    }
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
    public GrantInfo WriteGrant(string principal,string board,BoardRole role,string[]? columns,string[]? claimSources,string[]? destinations,GrantInfo? previous) {
        var args=new (string,object?)[] { ("p",principal),("b",board),("role",(int)role),("all",columns is null?1:0),("claims",claimSources is null?1:0),("destinations",destinations is null?1:0),("v",previous?.Administration.Counter) };
        if(previous is null) Execute(RemovedMembers+"""
            INSERT INTO BoardGrants(PrincipalId,BoardId,Role,AllColumns,ClaimAllColumns,DestinationAllColumns,Revision)
            SELECT $p,$b,$role,$all,$claims,$destinations,COALESCE(MAX(json_extract(Reason,'$.Counter')),0)+1
            FROM removed WHERE json_extract(Reason,'$.PrincipalId')=$p AND json_extract(Reason,'$.BoardId')=$b
            """,[..args,("generation",Generation.ToString())]);
        else if(Execute("UPDATE BoardGrants SET Role=$role,AllColumns=$all,ClaimAllColumns=$claims,DestinationAllColumns=$destinations,Revision=Revision+1 WHERE PrincipalId=$p AND BoardId=$b AND Revision=$v",args)!=1) throw new InvalidOperationException("Lost grant predicate");
        void ReplaceColumns(string table,string[]? values) {
            Execute("DELETE FROM "+table+" WHERE PrincipalId=$p AND BoardId=$b",("p",principal),("b",board));
            foreach(var column in values??[]) Execute("INSERT INTO "+table+"(PrincipalId,BoardId,ColumnId) VALUES($p,$b,$c)",("p",principal),("b",board),("c",column));
        }
        ReplaceColumns("ColumnGrants",columns);ReplaceColumns("ClaimSourceGrants",claimSources);ReplaceColumns("MoveDestinationGrants",destinations);
        return ReadGrant(principal,board)!;
    }
    public StoredResult? FindResult(OperationKey key) {
        var r=Rows("SELECT InputHash,Result,Access FROM OperationResults WHERE Scope=$scope AND Nonce=$nonce",("scope",key.Scope),("nonce",key.Nonce)).SingleOrDefault();
        return r is null?null:new((string)r[0],JsonSerializer.Deserialize<CommandResult>((string)r[1])!,JsonSerializer.Deserialize<ResourceAccess[]>((string)r[2])!);
    }
    public void StoreResult(OperationKey key,string hash,CommandResult result,ResourceAccess[] access) => Execute("INSERT INTO OperationResults(Scope,Nonce,InputHash,Result,Access,RetainUntil) VALUES($scope,$nonce,$hash,$result,$access,$until)",("scope",key.Scope),("nonce",key.Nonce),("hash",hash),("result",JsonSerializer.Serialize(result)),("access",JsonSerializer.Serialize(access)),("until",result.RetainUntil!.Value.ToUnixTimeMilliseconds()));
    public MutationEffect ApplyAtomically(Func<MutationEffect> action) {
        var previousChange=change; var previousIndex=eventIndex;
        transaction.Save("application_mutation");
        var effect=action();
        if(effect.Outcome is not (Outcome.Success or Outcome.NoWork)) {
            transaction.Rollback("application_mutation"); change=previousChange; eventIndex=previousIndex;
        }
        transaction.Release("application_mutation");
        return effect;
    }
    long EnsureChange() => change ??= Convert.ToInt64(Scalar("UPDATE Installation SET ChangeSequence=ChangeSequence+1 WHERE Id=1 RETURNING ChangeSequence"));

    public void AppendEvents(string actor,ResourceAccess[] resources,string[] events,string? reason,WorkerBinding? worker=null) {
        if(events.Length==0) throw new InvalidOperationException("Changed transaction requires attributed audit");
        EnsureChange();
        var workerLabel=worker is null?null:ReadSession(worker.SessionInstance)?.DisplayName??worker.NormalizedName;
        foreach(var type in events) {
            var index=eventIndex++;
            if(resources.Length>0) {
                var resource=resources[0];
                Execute("INSERT INTO History(Generation,ChangeNumber,EventIndex,BoardId,ResourceId,ActorId,EventType,Reason,At,WorkerName,SessionInstanceId) VALUES($g,$change,$index,$b,$resource,$actor,$type,$reason,$now,$worker,$session)",
                    ("g",Generation.ToString()),("change",change),("index",index),("b",resource.BoardId),("resource",resource.CardId??resource.ColumnId??resource.BoardId),("actor",actor),("type",type),("reason",reason),("now",Now.ToUnixTimeMilliseconds()),("worker",workerLabel),("session",worker?.SessionInstance.ToString()));
            }
            Execute("INSERT INTO Audit(Generation,ChangeNumber,EventIndex,ActorId,EventType,Reason,At,WorkerName,SessionInstanceId) VALUES($g,$change,$index,$actor,$type,$reason,$now,$worker,$session)",
                ("g",Generation.ToString()),("change",change),("index",index),("actor",actor),("type",type),("reason",reason),("now",Now.ToUnixTimeMilliseconds()),("worker",workerLabel),("session",worker?.SessionInstance.ToString()));
        }
    }
    public void ObserveIssuedWindow(string key,DateTimeOffset deadline) => Execute("INSERT INTO EnvelopeKeys VALUES($key,$deadline) ON CONFLICT(KeyId) DO UPDATE SET LastIssuedDeadline=MAX(LastIssuedDeadline,excluded.LastIssuedDeadline)",("key",key),("deadline",deadline.ToUnixTimeMilliseconds()));
    public int PurgeExpiredResults() => Execute("DELETE FROM OperationResults WHERE RetainUntil<=$now",("now",Now.ToUnixTimeMilliseconds()));
    public (long Change,long Moves) ReadBoardMovements(IAuthenticatedActor actor,string boardId,long? afterChange) {
        var admin=IsHumanAdministrator(actor)?1:0;
        var latest=Convert.ToInt64(Scalar("""
SELECT h.ChangeNumber FROM History h LEFT JOIN Cards c ON c.Id=h.ResourceId
WHERE h.BoardId=$b AND h.Generation=$g AND (c.Id IS NULL OR c.Deleted=0 OR $admin=1)
ORDER BY h.ChangeNumber DESC,h.EventIndex DESC LIMIT 1
""",("b",boardId),("g",Generation.ToString()),("admin",admin)));
        if(afterChange is null || afterChange>=latest)return(latest,0);
        var moves=Convert.ToInt64(Scalar("""
SELECT COUNT(*) FROM History h JOIN Cards c ON c.Id=h.ResourceId
WHERE h.BoardId=$b AND h.Generation=$g AND h.ChangeNumber>$after AND h.ChangeNumber<=$through
 AND h.EventType IN ('card.moved','card.finished') AND (c.Deleted=0 OR $admin=1)
""",("b",boardId),("g",Generation.ToString()),("after",afterChange.Value),("through",latest),("admin",admin)));
        return(latest,moves);
    }

    public IReadOnlyList<HistoryEntry> ReadHistory(IAuthenticatedActor actor,string board,long before,int take,string? cardId=null) => Rows("""
SELECT h.Ordinal,h.Generation,h.ChangeNumber,h.EventIndex,h.ResourceId,h.ActorId,h.EventType,h.Reason,h.WorkerName,h.SessionInstanceId,h.At,
       result.Summary,result.Links
FROM History h LEFT JOIN Cards c ON c.Id=h.ResourceId
LEFT JOIN CardCompletions result ON h.EventType='card.finished' AND result.CardId=h.ResourceId
 AND result.SessionInstanceId=h.SessionInstanceId AND result.PrincipalId=h.ActorId
 AND result.Id=COALESCE(
   (SELECT Id FROM CardCompletions WHERE Id=h.Generation||':'||h.ChangeNumber),
   -- Legacy random IDs have no change number. Never guess between simultaneous finishes.
   (SELECT min(old.Id) FROM CardCompletions old WHERE old.CardId=h.ResourceId AND old.At=h.At
      AND old.SessionInstanceId=h.SessionInstanceId AND length(old.Id)=32 HAVING count(*)=1)
 )
WHERE h.BoardId=$b AND h.Ordinal<$before AND ($card IS NULL OR h.ResourceId=$card)
AND (c.Id IS NULL OR ((c.Deleted=0 OR $admin=1) AND
 ($admin=1 OR EXISTS(SELECT 1 FROM BoardGrants g WHERE g.PrincipalId=$p AND g.BoardId=$b))))
ORDER BY h.Ordinal DESC LIMIT $take
""",("b",board),("card",cardId),("before",before),("take",take),("p",actor.PrincipalId),("admin",IsHumanAdministrator(actor)?1:0))
        .Select(r=>new HistoryEntry((long)r[0],Guid.Parse((string)r[1]),(long)r[2],(int)(long)r[3],(string)r[4],(string)r[5],(string)r[6],r[7] is DBNull?null:(string)r[7],r[8] is DBNull?null:(string)r[8],r[9] is DBNull?null:Guid.Parse((string)r[9]),DateTimeOffset.FromUnixTimeMilliseconds((long)r[10]),
            r[12] is DBNull?null:new CompletionResult(r[11] as string,JsonSerializer.Deserialize<string[]>((string)r[12])!))).ToArray();
}
