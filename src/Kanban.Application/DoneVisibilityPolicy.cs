namespace Kanban.Application;

// Null disables inactivity hiding.
public sealed class DoneVisibilityPolicy {
    public double? InactiveHours {get;init;}=24;
    public Dictionary<string,double?> BoardHours {get;init;}=new(StringComparer.Ordinal);
    public void Validate(){
        static bool Valid(double? hours)=>hours is null || double.IsFinite(hours.Value)&&hours>0&&hours<=87600;
        if(!Valid(InactiveHours)||BoardHours is null||BoardHours.Any(p=>p.Key.Length is <1 or >128||!Valid(p.Value)))throw new ArgumentException("Invalid Done inactivity policy");
    }
    public long? InactivityMilliseconds(string boardId){var hours=BoardHours.TryGetValue(boardId,out var value)?value:InactiveHours;return hours is null?null:(long)TimeSpan.FromHours(hours.Value).TotalMilliseconds;}
    public (double? Hours,string Source) Effective(IBoardTransaction tx,string? boardId) {
        if(boardId is not null) {
            var board=tx.ReadBehavior(boardId);
            if(board.Mode=="value")return(board.Hours,"board");
            if(board.Mode=="disabled")return(null,"board");
            if(board.Mode=="unset"&&BoardHours.TryGetValue(boardId,out var configured))return(configured,"operator board");
        }
        var global=tx.ReadBehavior(null);
        if(global.Mode=="value")return(global.Hours,"global");
        if(global.Mode=="disabled")return(null,"global");
        return(InactiveHours,"operator default");
    }
    public long? InactivityMilliseconds(IBoardTransaction tx,string boardId) {
        var hours=Effective(tx,boardId).Hours;
        return hours is null?null:(long)TimeSpan.FromHours(hours.Value).TotalMilliseconds;
    }
}
