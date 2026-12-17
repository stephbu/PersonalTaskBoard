using System.Text.Json;
using Kanban.Application;
namespace Kanban.Storage.Sqlite;

internal sealed partial class SqliteBoardTransaction {
    public long CountInactiveCards(string columnId,long visibleAfter)=>Convert.ToInt64(Scalar("SELECT COUNT(*) FROM Cards WHERE ColumnId=$column AND Deleted=0 AND ChangedAt<=$cutoff",("column",columnId),("cutoff",visibleAfter)));
    public long? SearchVisibilityDeadline(string boardId,string[] columns,long? hideAfter) {
        if(hideAfter is null)return null;
        var value=Scalar("SELECT MIN(c.ChangedAt+$duration) FROM Cards c JOIN Columns col ON col.Id=c.ColumnId WHERE c.BoardId=$board AND c.Deleted=0 AND col.Kind='Done' AND c.ColumnId IN(SELECT value FROM json_each($columns)) AND c.ChangedAt+$duration>$now",("board",boardId),("columns",JsonSerializer.Serialize(columns)),("duration",hideAfter),("now",Now.ToUnixTimeMilliseconds()));
        return value is null or DBNull?null:Convert.ToInt64(value);
    }
    public long? SearchDeadline(string boardId,string[] columns) {
        var value=Scalar("SELECT MIN(cl.ExpiresAt) FROM Claims cl JOIN Cards c ON c.Id=cl.CardId WHERE c.BoardId=$board AND c.Deleted=0 AND c.ColumnId IN(SELECT value FROM json_each($columns)) AND cl.Status='Live' AND cl.ExpiresAt>$now",("board",boardId),("columns",JsonSerializer.Serialize(columns)),("now",Now.ToUnixTimeMilliseconds()));
        return value is null or DBNull?null:Convert.ToInt64(value);
    }
    public long SearchStamp(string boardId)=>Convert.ToInt64(Scalar("SELECT COALESCE(MAX(Ordinal),0) FROM History WHERE BoardId=$board",("board",boardId)));
    public IReadOnlyList<SearchCardInfo> SearchCards(string boardId,string text,string[] tags,string[] assignedTo,string[] columns,long? visibleAfter,int afterColumn,long afterRank,string afterId,int take)=>Rows("""
SELECT c.Id,CAST(p.key AS INTEGER),c.Rank
FROM Cards c JOIN Columns col ON col.Id=c.ColumnId JOIN json_each($columns) p ON p.value=c.ColumnId
WHERE c.BoardId=$board AND c.Deleted=0
AND ($visibleAfter IS NULL OR col.Kind!='Done' OR c.ChangedAt>$visibleAfter)
AND ($text='' OR ptb_contains(c.Title,$text) OR ptb_contains(c.Description,$text) OR ptb_contains(col.Name,$text)
    OR EXISTS(SELECT 1 FROM CardTags t WHERE t.CardId=c.Id AND ptb_contains(t.Tag,$text)))
AND (json_array_length($tags)=0 OR EXISTS(SELECT 1 FROM CardTags t JOIN json_each($tags) q ON q.value=t.Tag WHERE t.CardId=c.Id))
AND (json_array_length($assigned)=0 OR EXISTS(
    SELECT 1 FROM Claims cl JOIN Sessions s ON s.InstanceId=cl.SessionInstanceId JOIN Identities i ON i.Id=cl.PrincipalId JOIN json_each($assigned) a
    WHERE cl.CardId=c.Id AND cl.Status='Live' AND cl.ExpiresAt>$now
    AND (ptb_equal(a.value,s.DisplayName) OR ptb_equal(a.value,cl.NormalizedName) OR ptb_equal(a.value,i.DisplayName) OR ptb_equal(a.value,cl.PrincipalId))))
AND (CAST(p.key AS INTEGER)>$afterColumn OR (CAST(p.key AS INTEGER)=$afterColumn AND (c.Rank>$rank OR (c.Rank=$rank AND c.Id>$id))))
ORDER BY CAST(p.key AS INTEGER),c.Rank,c.Id LIMIT $take
""",("visibleAfter",visibleAfter),("columns",JsonSerializer.Serialize(columns)),("tags",JsonSerializer.Serialize(tags)),("assigned",JsonSerializer.Serialize(assignedTo)),("now",Now.ToUnixTimeMilliseconds()),("board",boardId),("text",text),("afterColumn",afterColumn),("rank",afterRank),("id",afterId),("take",take))
        .Select(r=>new SearchCardInfo(ReadCard((string)r[0])!.Card,(int)(long)r[1],(long)r[2])).ToArray();
}
