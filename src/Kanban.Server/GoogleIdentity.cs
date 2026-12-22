using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Kanban.Application;
using Claim = System.Security.Claims.Claim;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace Kanban.Server;

public static class GoogleIdentity {
    public const string Issuer="https://accounts.google.com";
    internal const string RevisionClaim="kanban:human-revision";
    internal const string SourceClaim="kanban:source", IssuerClaim="kanban:issuer", SubjectClaim="kanban:subject", SessionClaim="kanban:session";
    internal const string AuthoritativeEmailClaim="kanban:google-email-authoritative";
    public static bool ValidSubject(string? subject)=>subject is {Length:>0 and <=255} && !subject.Any(char.IsControl);
    public static string PrincipalId(string issuer,string subject)=>"google:"+Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new[]{issuer,subject})));
    internal static ClaimsPrincipal FromValidatedToken(ClaimsPrincipal token) {
        var issuer=token.FindFirst("iss")?.Value;
        var subject=token.FindFirst("sub")?.Value;
        if(issuer is not (Issuer or "accounts.google.com") || !ValidSubject(subject)) throw new InvalidOperationException("Invalid Google identity");
        var claims=new List<Claim>{new(SourceClaim,"google-oidc"),new(IssuerClaim,Issuer),new(SubjectClaim,subject!),
            new(ClaimTypes.NameIdentifier,PrincipalId(Issuer,subject!)),new(SessionClaim,Convert.ToHexString(RandomNumberGenerator.GetBytes(32)))};
        if(token.FindFirst("email_verified")?.Value is "true" or "True" && token.FindFirst("email")?.Value is {Length:>0 and <=320} email)
        {
            claims.Add(new(ClaimTypes.Name,email));
            // Google is authoritative for Gmail and managed Google-hosted accounts, not
            // every third-party email that was verified at some point in the past.
            if(email.EndsWith("@gmail.com",StringComparison.OrdinalIgnoreCase) || token.FindFirst("hd")?.Value is {Length:>0 and <=253} domain && !domain.Any(char.IsControl))
                claims.Add(new(AuthoritativeEmailClaim,"true"));
        }
        return new(new ClaimsIdentity(claims,CookieAuthenticationDefaults.AuthenticationScheme));
    }
    internal static HumanActor? Actor(ClaimsPrincipal principal) {
        if(principal.Identity?.IsAuthenticated!=true || principal.FindFirst(SourceClaim)?.Value!="google-oidc" ||
            principal.FindFirst(IssuerClaim)?.Value!=Issuer || !ValidSubject(principal.FindFirst(SubjectClaim)?.Value) ||
            principal.FindFirst(SessionClaim)?.Value is not {Length:64} sid) return null;
        var subject=principal.FindFirst(SubjectClaim)!.Value;
        var id=PrincipalId(Issuer,subject);
        // Cookies issued before account status management belong to the initial revision.
        if(!long.TryParse(principal.FindFirst(RevisionClaim)?.Value??"1",out var revision)||revision<1)return null;
        return principal.FindFirst(ClaimTypes.NameIdentifier)?.Value==id ? new(id,sid,revision) : null;
    }
    public static bool SafeReturnUrl(string? value) {
        if(value is null) return true;
        // Only application paths; disallow encoded URL delimiters and backslashes too.
        if(value.Length is <1 or >2048 || value[0]!='/' || value.Any(c=>char.IsControl(c) || c=='\\') || value.StartsWith("//",StringComparison.Ordinal)) return false;
        var decoded=Uri.UnescapeDataString(value);
        return !decoded.Any(c=>char.IsControl(c) || c=='\\') && !decoded.StartsWith("//",StringComparison.Ordinal) &&
            !value.Contains("%25",StringComparison.OrdinalIgnoreCase) && !value.Contains("%2f",StringComparison.OrdinalIgnoreCase) && !value.Contains("%5c",StringComparison.OrdinalIgnoreCase);
    }
}

// Created only from the server-protected Google cookie. Never a request DTO or auth flag.
internal sealed record HumanActor(string PrincipalId,string HumanSessionId,long? HumanRevision):IAuthenticatedActor {
    public bool IsDirectHuman=>true;
    public WorkerBinding? Worker=>null;
}
