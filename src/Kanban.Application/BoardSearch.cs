using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace Kanban.Application;

public sealed record BoardSearchQuery(string Text="",string[]? Tags=null,string[]? ColumnIds=null,bool IncludeDone=false);
public sealed record BoardSearchPage(Outcome Outcome,Card[] Cards,string? NextCursor);
public sealed record SearchCardInfo(Card Card,int ColumnOrdinal,long Rank);

// Authorization, query binding and the traversal watermark share one storage transaction.
public sealed class BoardSearch(IBoardStore store,DoneVisibilityPolicy? visibility=null) {
    readonly DoneVisibilityPolicy hiding=Checked(visibility??new());
    static DoneVisibilityPolicy Checked(DoneVisibilityPolicy value){value.Validate();return value;}
    public Task<BoardSearchPage> ReadAsync(IAuthenticatedActor actor,string boardId,BoardSearchQuery query,int limit=50,string? cursor=null,CancellationToken ct=default) {
        try {
            if(boardId is not {Length:>0 and <=128} || limit is <1 or >200 || query.Text is null || query.Text.Length>1000 || query.Text.Any(char.IsControl) || query.ColumnIds is {Length:>200} || cursor is {Length:>4096})return Task.FromResult(new BoardSearchPage(Outcome.InvalidInput,[],null));
            var terms=SearchExpression.Parse(query.Text);var text=terms.Text;
            var tags=RoutingTags.Normalize((query.Tags??[]).Concat(terms.Tags).ToArray());
            var selected=(query.ColumnIds??[]).Select(id=>id is {Length:>0 and <=128}?id:throw new ArgumentException("Invalid column")).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            return store.TransactAsync(tx=> {
                var visible=tx.ListColumns(boardId).Where(c=>tx.CanAccess(actor,new(boardId,c.Id),BoardRole.Reader)).ToArray();
                if(visible.Length==0)return new BoardSearchPage(Outcome.PermissionDenied,[],null);
                var columns=visible.Where(c=>(terms.States.Length==0||terms.States.Contains(c.Name,StringComparer.OrdinalIgnoreCase)) && (selected.Length==0||selected.Contains(c.Id,StringComparer.Ordinal))).Select(c=>c.Id).ToArray();
                var hideAfter=query.IncludeDone||visible.Any(c=>c.Kind=="Done"&&terms.States.Contains(c.Name,StringComparer.OrdinalIgnoreCase))?null:hiding.InactivityMilliseconds(tx,boardId);
                var visibleAfter=hideAfter is {} duration?tx.Now.ToUnixTimeMilliseconds()-duration:(long?)null;
                var binding=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new{boardId,text,tags,hideAfter,terms.States,terms.AssignedTo,selected,query.IncludeDone,actor.PrincipalId,columns})));
                var stamp=tx.SearchStamp(boardId);
                var claimDeadline=terms.AssignedTo.Length==0?null:tx.SearchDeadline(boardId,columns);
                var hiddenDeadline=tx.SearchVisibilityDeadline(boardId,columns,hideAfter);
                var deadline=claimDeadline is null?hiddenDeadline:hiddenDeadline is null?claimDeadline:Math.Min(claimDeadline.Value,hiddenDeadline.Value);
                SearchCursor? position=null;
                if(cursor is not null) {
                    try{position=JsonSerializer.Deserialize<SearchCursor>(Convert.FromBase64String(cursor));}
                    catch(Exception e)when(e is JsonException or FormatException){return new BoardSearchPage(Outcome.InvalidInput,[],null);}
                    if(position is null || position.Generation!=tx.Generation || position.Binding!=binding || position.Stamp!=stamp || position.Deadline is {} expires&&expires<=tx.Now.ToUnixTimeMilliseconds() || position.Column<0 || position.Column>=columns.Length || string.IsNullOrEmpty(position.Id))return new BoardSearchPage(Outcome.StalePrecondition,[],null);
                }
                if(columns.Length==0)return new BoardSearchPage(Outcome.Success,[],null);
                var rows=tx.SearchCards(boardId,text,tags,terms.AssignedTo,columns,visibleAfter,position?.Column??-1,position?.Rank??long.MinValue,position?.Id??"",limit+1);
                var page=rows.Take(limit).ToArray();
                var next=rows.Count>limit?Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(new SearchCursor(tx.Generation,binding,stamp,deadline,page[^1].ColumnOrdinal,page[^1].Rank,page[^1].Card.Id))):null;
                return new BoardSearchPage(Outcome.Success,page.Select(c=>c.Card).ToArray(),next);
            },ct);
        }catch(ArgumentException){return Task.FromResult(new BoardSearchPage(Outcome.InvalidInput,[],null));}
    }
    sealed record SearchCursor(Guid Generation,string Binding,long Stamp,long? Deadline,int Column,long Rank,string Id);
}
