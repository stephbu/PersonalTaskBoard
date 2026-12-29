using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Kanban.Application;

public static partial class OAuthRules {
    public const string CodexCallback="http://127.0.0.1:7444/callback";
    public const string Issuer="https://localhost:7443",Resource=Issuer+"/mcp/v3";
    public const string ReadScope="kanban.read",WriteScope="kanban.write";
    public static string RandomSecret()=>Encode(RandomNumberGenerator.GetBytes(32));
    public static string Hash(string secret)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
    public const string AccessTokenHashPrefix="board-role-v1:";
    public static string AccessTokenHash(string secret)=>AccessTokenHashPrefix+Hash(secret);
    public static string Encode(byte[] value)=>Convert.ToBase64String(value).TrimEnd('=').Replace('+','-').Replace('/','_');
    public static bool ValidPkceChallenge(string? challenge)=>challenge is {Length:43} && challenge.All(c=>char.IsAsciiLetterOrDigit(c) || c is '-' or '_') &&
        // A SHA-256 digest occupies exactly 256 bits; reject alternate encodings.
        "AEIMQUYcgkosw048".Contains(challenge[^1],StringComparison.Ordinal);
    public static bool VerifyPkce(string? challenge,string? verifier) {
        if(!ValidPkceChallenge(challenge) || verifier is not {Length:>=43 and <=128} || verifier.Any(c=>!char.IsAsciiLetterOrDigit(c) && c is not '-' and not '.' and not '_' and not '~')) return false;
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(challenge!),Encoding.ASCII.GetBytes(Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))));
    }
    public static string? NormalizeScopes(string? scopes) {
        if(scopes is null || scopes.Length>200) return null;
        var tokens=scopes.Split(' ',StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if(tokens.Length==0 || tokens.Any(s=>s is not (ReadScope or WriteScope)) || !tokens.Contains(ReadScope,StringComparer.Ordinal)) return null;
        return string.Join(' ',tokens);
    }
    public static bool ValidRegistration(RegisteredRedirect redirect) {
        if(redirect.Uri is not {Length:>0 and <=2048} value || value.Any(c=>char.IsControl(c)||c=='\\') || !Uri.TryCreate(value,UriKind.Absolute,out var uri) ||
            uri.UserInfo.Length>0 || uri.Fragment.Length>0) return false;
        if(redirect.DynamicLoopbackPort) return Loopback().IsMatch(value) && uri.Port is >0 and <=65535;
        return uri.Scheme=="https" && uri.Host.Length>0 && !uri.Host.Contains('*') && uri.HostNameType!=UriHostNameType.Unknown || Loopback().IsMatch(value);
    }
    public static bool RedirectMatches(RegisteredRedirect registered,string requested) {
        if(!ValidRegistration(registered) || requested.Length>2048 || requested.Any(c=>char.IsControl(c)||c=='\\')) return false;
        if(!registered.DynamicLoopbackPort) return registered.Uri==requested;
        var actual=Loopback().Match(requested);var expected=Loopback().Match(registered.Uri);
        return actual.Success && Uri.TryCreate(requested,UriKind.Absolute,out var uri) && uri.Port is >0 and <=65535 &&
            actual.Groups[1].Value==expected.Groups[1].Value && actual.Groups[2].Value==expected.Groups[2].Value;
    }
    [GeneratedRegex(@"\Ahttp://(127\.0\.0\.1|\[::1\])(?::[0-9]{1,5})?(/[^#\\]*)\z",RegexOptions.CultureInvariant)]
    private static partial Regex Loopback();
}
