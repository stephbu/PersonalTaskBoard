using System.Security.Cryptography;
using System.Text.Json;
namespace Kanban.Application;

// Deployment security state, intentionally outside the exportable database. Callers
// supply a restricted durable directory; portable snapshots must never include it.
public sealed record OperationKeys(string ActiveKey, Dictionary<string, byte[]> Keys) {
    public static OperationKeys LoadOrCreate(string directory) {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(directory);
        else Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        if (!OperatingSystem.IsWindows() && (File.GetUnixFileMode(directory) & (UnixFileMode.GroupRead | UnixFileMode.GroupWrite |
            UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute)) != 0)
            throw new InvalidOperationException("Operation key directory must be restricted to the owner");
        var path = Path.Combine(directory, "operation-keys.json");
        if (!File.Exists(path)) {
            var key = Guid.NewGuid().ToString("N");
            var material = new OperationKeys(key, new() { [key] = RandomNumberGenerator.GetBytes(32) });
            var temporary = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
            try {
                var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
                if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                using (var file = new FileStream(temporary, options)) {
                    JsonSerializer.Serialize(file, material); file.Flush(flushToDisk: true);
                }
                try { File.Move(temporary, path); } catch (IOException) when (File.Exists(path)) { }
            } finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        if (!OperatingSystem.IsWindows() && (File.GetUnixFileMode(path) & (UnixFileMode.GroupRead | UnixFileMode.GroupWrite |
            UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute)) != 0)
            throw new InvalidOperationException("Operation key permissions must be restricted to the owner");
        var loaded = JsonSerializer.Deserialize<OperationKeys>(File.ReadAllBytes(path)) ?? throw new InvalidOperationException("Invalid key ring");
        if (!loaded.Keys.ContainsKey(loaded.ActiveKey) || loaded.Keys.Values.Any(k => k.Length != 32)) throw new InvalidOperationException("Invalid key material");
        return loaded;
    }
}
