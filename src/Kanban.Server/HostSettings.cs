using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace Kanban.Server;

public sealed record OwnerBinding(string PrincipalName, string Issuer, string Subject) {
    public string PrincipalId => GoogleIdentity.PrincipalId(Issuer, Subject);
}

public sealed record HostSettings(string Origin, string? ClientId, string? ClientSecret, string StateDirectory, OwnerBinding? Owner,string? AdministratorPrincipal=null) {
    public const string Callback = "/signin-google";
    public bool HasGoogle => ClientId is not null;
    public override string ToString()=>$"HostSettings(Origin={Origin}, HasGoogle={HasGoogle}, OwnerConfigured={Owner is not null})";
    public static HostSettings Read(IConfiguration config) {
        var origin=config["Security:CanonicalOrigin"]??"https://localhost:7443";
        if(!Uri.TryCreate(origin,UriKind.Absolute,out var uri) || uri.Scheme!="https" || uri.Host!="localhost" ||
            uri.Port!=7443 || uri.AbsolutePath!="/" || uri.UserInfo.Length>0 || uri.Query.Length>0 || uri.Fragment.Length>0)
            throw new InvalidOperationException("Phase 3 requires canonical https://localhost:7443");
        origin=uri.GetLeftPart(UriPartial.Authority);
        string? id=null,secret=null;
        var clientFile=config["Security:Google:ClientFile"];
        if(!string.IsNullOrEmpty(clientFile)) {
            PrivateFiles.RequireFile(clientFile);
            using var document=JsonDocument.Parse(File.ReadAllText(clientFile));
            var web=document.RootElement.GetProperty("web");
            id=web.GetProperty("client_id").GetString(); secret=web.GetProperty("client_secret").GetString();
            if(string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(secret) ||
                !web.GetProperty("redirect_uris").EnumerateArray().Any(v=>v.GetString()==origin+Callback))
                throw new InvalidOperationException("Google registration must contain the canonical callback and web credentials");
        }
        if(id is not null) ValidateHttps(config,origin);
        var state=Path.GetFullPath(config["Storage:StateDirectory"]??"data");
        var principal=config["Security:Administrator:UserPrincipal"];
        var label=config["Security:Administrator:PrincipalName"];
        var issuer=config["Security:Administrator:Issuer"];
        var subject=config["Security:Administrator:Subject"];
        OwnerBinding? owner=null;
        if(principal is not null) {
            if(id is null || issuer is not null || subject is not null || !AdministratorBootstrap.ValidPrincipal(principal))throw new InvalidOperationException("Administrator UserPrincipal requires Google and cannot be combined with legacy subject configuration");
            owner=AdministratorBootstrap.Resolve(principal,state);
        } else if(new[]{label,issuer,subject}.Any(v=>v is not null)) {
            if(string.IsNullOrWhiteSpace(label) || label.Length>200 || issuer!=GoogleIdentity.Issuer || !GoogleIdentity.ValidSubject(subject))
                throw new InvalidOperationException("Administrator binding requires label, canonical Google issuer and subject");
            if(id is null) throw new InvalidOperationException("Administrator binding requires Google registration");
            owner=new(label,issuer,subject!);
        }
        return new(origin,id,secret,state,owner,principal);
    }
    static void ValidateHttps(IConfiguration config,string origin) {
        const string endpoint="Kestrel:Endpoints:LocalHttps:";
        var containerListener=config[endpoint+"Url"]=="https://0.0.0.0:7443" && config["Hosting:ListenerMode"]=="Container" && Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER")=="true";
        if(config[endpoint+"Url"]!=origin && !containerListener) throw new InvalidOperationException("Google sign-in requires canonical HTTPS or the explicit container listener mode");
        var certificatePath=config[endpoint+"Certificate:Path"];
        var keyPath=config[endpoint+"Certificate:KeyPath"];
        if(string.IsNullOrEmpty(certificatePath) || string.IsNullOrEmpty(keyPath)) throw new InvalidOperationException("HTTPS certificate and private key files are required");
        PrivateFiles.RequireFile(certificatePath);PrivateFiles.RequireFile(keyPath);
        try {
            using var certificate=X509Certificate2.CreateFromPemFile(certificatePath,keyPath);
            var now=DateTime.UtcNow;
            if(!certificate.HasPrivateKey || certificate.NotBefore.ToUniversalTime()>now || certificate.NotAfter.ToUniversalTime()<=now ||
                !certificate.MatchesHostname("localhost",allowWildcards:false,allowCommonName:false))
                throw new InvalidOperationException("A current certificate covering localhost is required");
        } catch(CryptographicException) {throw new InvalidOperationException("Invalid HTTPS certificate or private key");}
    }
}

internal static class PrivateFiles {
    static readonly UnixFileMode Forbidden=UnixFileMode.GroupRead|UnixFileMode.GroupWrite|UnixFileMode.GroupExecute|UnixFileMode.OtherRead|UnixFileMode.OtherWrite|UnixFileMode.OtherExecute;
    public static void RequireFile(string path) {
        if(!Path.IsPathFullyQualified(path) || !File.Exists(path) || new FileInfo(path).LinkTarget is not null)
            throw new InvalidOperationException("A private absolute secret file is required");
        if(!OperatingSystem.IsWindows() && (File.GetUnixFileMode(path)&Forbidden)!=0)
            throw new InvalidOperationException("Secret file must be restricted to its owner");
    }
    public static string Directory(string path) {
        var info=new DirectoryInfo(path);
        if(info.LinkTarget is not null) throw new InvalidOperationException("Private state must not be a symbolic link");
        if(!info.Exists) {
            if(OperatingSystem.IsWindows()) System.IO.Directory.CreateDirectory(path);
            else System.IO.Directory.CreateDirectory(path,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);
        }
        if(!OperatingSystem.IsWindows() && (File.GetUnixFileMode(path)&Forbidden)!=0)
            throw new InvalidOperationException("State directories must be restricted to their owner");
        return path;
    }
    public static byte[] EnvelopeKey(string directory) {
        var path=Path.Combine(directory,"operation-v1.key");
        if(!File.Exists(path)) {
            var options=new FileStreamOptions{Mode=FileMode.CreateNew,Access=FileAccess.Write};
            if(!OperatingSystem.IsWindows()) options.UnixCreateMode=UnixFileMode.UserRead|UnixFileMode.UserWrite;
            using var stream=new FileStream(path,options);stream.Write(RandomNumberGenerator.GetBytes(32));stream.Flush(true);
        }
        RequireFile(path);
        var key=File.ReadAllBytes(path);
        if(key.Length!=32) throw new InvalidOperationException("Invalid operation key");
        return key;
    }
}
