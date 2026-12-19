// Local verification only. This assembly is never copied into the application image.
using System.Globalization;

static void Require(bool ok, string field) {
    if (!ok) throw new InvalidOperationException($"Container invariant failed: {field}");
}

static void CheckProcess(string process) {
    var fields = File.ReadLines($"/proc/{process}/status")
        .Select(line => line.Split(':', 2)).ToDictionary(parts => parts[0], parts => parts[1].Trim());
    foreach (var field in new[]{"Uid", "Gid"})
        Require(fields[field].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).All(id => id == "1654"), field);
    foreach (var cap in new[]{"CapInh", "CapPrm", "CapEff", "CapBnd", "CapAmb"})
        Require(Convert.ToUInt64(fields[cap], 16) == 0, cap);
    if (process == "1")
        Console.WriteLine($"PID 1 UID/GID 1654, zero capabilities, NoNewPrivs={fields["NoNewPrivs"]}, Seccomp={fields["Seccomp"]}");
}

static void CheckWrite(string directory, bool allowed) {
    var path = Path.Combine(directory, ".ptb-check-" + Guid.NewGuid().ToString("N"));
    try {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
        stream.WriteByte(1);
    } catch (UnauthorizedAccessException) when (!allowed) { return; }
      catch (IOException ex) when (!allowed && ex.HResult == 30) { return; } // EROFS
    Require(allowed, directory);
}

if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException();
CheckProcess("1");
CheckProcess("self");
Require(File.ReadAllText("/etc/os-release").Contains("Azure Linux", StringComparison.OrdinalIgnoreCase), "Azure Linux");
foreach (var path in new[]{"/bin/sh", "/bin/bash", "/usr/bin/tdnf", "/usr/bin/rpm", "/usr/share/dotnet/sdk",
                            "/app/Program.cs", "/app/.git", "/app/RuntimeProbe.dll", "/run/secrets"})
    Require(!Path.Exists(path), path);
Require(CultureInfo.GetCultureInfo("de-DE").NumberFormat.NumberDecimalSeparator == ",", "ICU");
Require(TimeZoneInfo.FindSystemTimeZoneById("America/Los_Angeles").SupportsDaylightSavingTime, "tzdata");
var limits = File.ReadAllLines("/proc/1/limits");
foreach (var (label, value) in new[]{("Max open files","1024"), ("Max processes","128")}) {
    var line = limits.Single(l => l.StartsWith(label, StringComparison.Ordinal));
    var values = line[label.Length..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
    Require(values[0] == value && values[1] == value, label);
}
var mounts = File.ReadLines("/proc/1/mountinfo").Select(line => line.Split(' ')).ToArray();
void CheckMount(string path, string mode) {
    var entry = mounts.Single(row => row[4] == path);
    Require(entry[5].Split(',').Contains(mode), path + " mount " + mode);
}
CheckMount("/", "ro");
CheckMount("/probe", "ro");
CheckMount("/tmp", "rw");
CheckWrite("/app", false);
CheckWrite("/etc", false);
CheckWrite("/probe", false);
CheckWrite("/tmp", true);
var scratch = new DriveInfo("/tmp");
Require(scratch.DriveFormat == "tmpfs" && scratch.TotalSize == 64L * 1024 * 1024, "bounded tmpfs");
if (args is ["demo"]) {
    CheckMount("/run/ptb-demo", "ro");
    CheckMount("/data", "rw");
    CheckWrite("/run/ptb-demo", false);
    CheckWrite("/data", true);
    foreach (var file in new[]{"google.json","settings.json","localhost.pem","localhost.key"}) {
        var path = Path.Combine("/run/ptb-demo", file);
        Require(File.GetUnixFileMode(path) == (UnixFileMode.UserRead | UnixFileMode.UserWrite), "private mode");
        // Readable with 0600 and no DAC override implies ownership. Never read or print contents.
        using var handle = File.OpenRead(path);
    }
} else if (args is ["smoke"]) {
    // Only fill scratch on a disposable, unauthenticated instance.
    var full = false;
    try {
        using var file = new FileStream("/tmp/" + Guid.NewGuid().ToString("N"), FileMode.CreateNew,
            FileAccess.Write, FileShare.None, 4096, FileOptions.DeleteOnClose);
        var block = new byte[1024 * 1024];
        for (var i=0; i<65; i++) file.Write(block);
    } catch (IOException ex) when (ex.HResult == 28) { full = true; } // ENOSPC
    Require(full, "scratch overflow");
} else throw new ArgumentException("Expected smoke or demo");
Console.WriteLine("PASS Azure Linux distroless, ICU and tzdata, restricted writes, process limits and 64 MiB tmpfs");
