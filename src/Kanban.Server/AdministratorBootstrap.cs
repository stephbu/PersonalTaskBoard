using System.Security.Claims;
using System.Text.Json;
namespace Kanban.Server;

// Operator-selected verified Google email is convenient input; durable authority stays iss/sub.
internal static class AdministratorBootstrap {
    internal sealed record Binding(string UserPrincipal,string Issuer,string Subject);
    public static bool ValidPrincipal(string value)=>value.Length is >3 and <=320 && value==value.Trim() && value.Count(c=>c=='@')==1 && value.IndexOf('@')>0 && value.IndexOf('@')<value.Length-1 && !value.Any(c=>char.IsControl(c)||char.IsWhiteSpace(c));
    static string PathFor(string state)=>Path.Combine(state,"keys","administrator-binding.json");
    public static OwnerBinding? Resolve(string principal,string state) {
        if(new DirectoryInfo(state).LinkTarget is not null || new DirectoryInfo(Path.Combine(state,"keys")).LinkTarget is not null)throw new InvalidOperationException("Administrator security state must not use symbolic links");
        var path=PathFor(state);
        if(!File.Exists(path)) {
            if(File.Exists(Path.Combine(state,"db","kanban.db")))throw new InvalidOperationException("Administrator binding is missing for existing data; restore its durable security state");
            return null;
        }
        PrivateFiles.RequireFile(path);
        Binding? binding;
        try{binding=JsonSerializer.Deserialize<Binding>(File.ReadAllText(path));}catch(JsonException){throw new InvalidOperationException("Invalid Administrator binding");}
        if(binding is null || !binding.UserPrincipal.Equals(principal,StringComparison.OrdinalIgnoreCase)||binding.Issuer!=GoogleIdentity.Issuer||!GoogleIdentity.ValidSubject(binding.Subject))throw new InvalidOperationException("Administrator principal differs from its pinned identity; explicit owner transfer is required");
        return new(principal,binding.Issuer,binding.Subject);
    }
    public static void TryPin(HostSettings settings,ClaimsPrincipal verified) {
        if(settings.AdministratorPrincipal is not {} principal || settings.Owner is not null || verified.Identity?.Name?.Equals(principal,StringComparison.OrdinalIgnoreCase)!=true || verified.FindFirst(GoogleIdentity.AuthoritativeEmailClaim)?.Value!="true")return;
        var actor=GoogleIdentity.Actor(verified)??throw new InvalidOperationException("Verified Google identity required");
        var subject=verified.FindFirst(GoogleIdentity.SubjectClaim)!.Value;
        PrivateFiles.Directory(settings.StateDirectory);var keys=PrivateFiles.Directory(Path.Combine(settings.StateDirectory,"keys"));
        var destination=PathFor(settings.StateDirectory);var temporary=Path.Combine(keys,".administrator-"+Guid.NewGuid().ToString("N"));
        try {
            var options=new FileStreamOptions{Mode=FileMode.CreateNew,Access=FileAccess.Write};
            if(!OperatingSystem.IsWindows())options.UnixCreateMode=UnixFileMode.UserRead|UnixFileMode.UserWrite;
            using(var file=new FileStream(temporary,options)){JsonSerializer.Serialize(file,new Binding(principal,GoogleIdentity.Issuer,subject));file.Flush(true);}
            try{File.Move(temporary,destination,overwrite:false);}catch(IOException)when(File.Exists(destination)){}
            if(Resolve(principal,settings.StateDirectory)?.PrincipalId!=actor.PrincipalId)throw new InvalidOperationException("Administrator principal is already pinned to another Google identity");
        }finally{if(File.Exists(temporary))File.Delete(temporary);}
    }
}
