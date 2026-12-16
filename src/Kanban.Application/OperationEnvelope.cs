using System.Security.Cryptography;
using System.Text.Json;
namespace Kanban.Application;
public sealed record EnvelopeContext(int Version, string KeyId, Guid Generation, string Scope,
    long IssuedAt, long ExpiresAt);
public sealed record AcceptedOperation(OperationKey Key, DateTimeOffset Deadline);
// Key ring is durable deployment security state, never portable snapshot data.
public sealed class OperationEnvelope(IReadOnlyDictionary<string, byte[]> keys, string activeKey, TimeProvider clock) {
    public string ActiveKeyId => activeKey;
    static string Encode(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    static byte[] Decode(string s) => Convert.FromBase64String(s.Replace('-', '+').Replace('_', '/') + new string('=', (4-s.Length%4)%4));
    public string Issue(Guid generation, string scope, TimeSpan retention) => IssueAt(generation, scope, retention, clock.GetUtcNow());
    internal string IssueAt(Guid generation, string scope, TimeSpan retention, DateTimeOffset at) {
        if (retention < TimeSpan.FromMinutes(1) || retention > TimeSpan.FromDays(7)) throw new ArgumentOutOfRangeException(nameof(retention));
        var now = at.ToUnixTimeSeconds();
        var payload = Encode(JsonSerializer.SerializeToUtf8Bytes(new EnvelopeContext(1, activeKey, generation, scope, now, now+(long)retention.TotalSeconds)));
        return payload+"."+Encode(HMACSHA256.HashData(keys[activeKey], System.Text.Encoding.ASCII.GetBytes(payload)));
    }
    public (Outcome Outcome, AcceptedOperation? Accepted) Validate(string envelope, string nonce, Guid generation, string scope) =>
        ValidateAt(envelope, nonce, generation, scope, clock.GetUtcNow());
    internal (Outcome Outcome, AcceptedOperation? Accepted) ValidateAt(string envelope, string nonce, Guid generation, string scope, DateTimeOffset at) {
        if (string.IsNullOrEmpty(envelope) || string.IsNullOrEmpty(nonce) || envelope.Length > 2048 || nonce.Length != 32 || nonce.Any(c => !char.IsAsciiHexDigit(c))) return (Outcome.InvalidEnvelope, null);
        try {
            var parts=envelope.Split('.'); if(parts.Length!=2) return (Outcome.InvalidEnvelope,null);
            var context=JsonSerializer.Deserialize<EnvelopeContext>(Decode(parts[0]));
            if(context is null || context.Version!=1 || !keys.TryGetValue(context.KeyId,out var key)) return (Outcome.InvalidEnvelope,null);
            var signature=HMACSHA256.HashData(key,System.Text.Encoding.ASCII.GetBytes(parts[0]));
            if(!CryptographicOperations.FixedTimeEquals(signature,Decode(parts[1])) || context.Generation!=generation || context.Scope!=scope) return (Outcome.InvalidEnvelope,null);
            var now=at.ToUnixTimeSeconds();
            if(context.ExpiresAt<=now) return (Outcome.OperationExpired,null);
            if(context.IssuedAt>now || context.ExpiresAt<=context.IssuedAt || context.ExpiresAt-context.IssuedAt>604800) return (Outcome.InvalidEnvelope,null);
            return (Outcome.Success,new(new(scope,Convert.ToHexString(SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(envelope)))+":"+nonce),DateTimeOffset.FromUnixTimeSeconds(context.ExpiresAt)));
        } catch (Exception e) when(e is FormatException or JsonException or ArgumentException) { return (Outcome.InvalidEnvelope,null); }
    }
    internal string? SealPayload(string? payload, string binding) {
        if (payload is null) return null;
        var nonce=RandomNumberGenerator.GetBytes(12); var tag=new byte[16];
        var plain=System.Text.Encoding.UTF8.GetBytes(payload); var cipher=new byte[plain.Length];
        var derived=HMACSHA256.HashData(keys[activeKey],System.Text.Encoding.UTF8.GetBytes("Kanban.operation-result.encryption.v1"));
        using var aes=new AesGcm(derived,16);
        aes.Encrypt(nonce,plain,cipher,tag,System.Text.Encoding.UTF8.GetBytes(binding));
        return string.Join('.',"rp1",activeKey,Convert.ToBase64String(nonce),Convert.ToBase64String(tag),Convert.ToBase64String(cipher));
    }
    internal string? OpenPayload(string? payload, string binding) {
        if(payload is null) return null;
        var parts=payload.Split('.');
        if(parts.Length!=5 || parts[0]!="rp1" || !keys.TryGetValue(parts[1],out var key)) throw new CryptographicException("Invalid protected result");
        var derived=HMACSHA256.HashData(key,System.Text.Encoding.UTF8.GetBytes("Kanban.operation-result.encryption.v1"));
        var cipher=Convert.FromBase64String(parts[4]); var plain=new byte[cipher.Length];
        using var aes=new AesGcm(derived,16);
        aes.Decrypt(Convert.FromBase64String(parts[2]),cipher,Convert.FromBase64String(parts[3]),plain,System.Text.Encoding.UTF8.GetBytes(binding));
        return System.Text.Encoding.UTF8.GetString(plain);
    }

}
