namespace Kanban.Application;

// Null disables inactivity hiding. Operator defaults/overrides precede the full administration UI.
public sealed class DoneVisibilityPolicy {
    public double? InactiveHours {get;init;}=24;
    public Dictionary<string,double?> BoardHours {get;init;}=new(StringComparer.Ordinal);
    public void Validate(){
        static bool Valid(double? hours)=>hours is null || double.IsFinite(hours.Value)&&hours>0&&hours<=87600;
        if(!Valid(InactiveHours)||BoardHours is null||BoardHours.Any(p=>p.Key.Length is <1 or >128||!Valid(p.Value)))throw new ArgumentException("Invalid Done inactivity policy");
    }
    public long? InactivityMilliseconds(string boardId){var hours=BoardHours.TryGetValue(boardId,out var value)?value:InactiveHours;return hours is null?null:(long)TimeSpan.FromHours(hours.Value).TotalMilliseconds;}
}
