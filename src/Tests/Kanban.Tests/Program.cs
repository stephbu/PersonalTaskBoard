using Kanban.Application;
using System.Diagnostics;
using System.Security.Cryptography;
if (args is ["--invitation-proof"]) { await InvitationProof.RunAsync(); return; }
if (args is ["--human-contract",var path]) { await HumanContractProof.RunAsync(path); return; }
if (args is ["--sqlite-proof"]) { await PhaseOneProof.RunAsync(); return; }
if (args is ["--sqlite-restart-proof", ..]) { PhaseOneProof.CheckRestartProcess(args); return; }
if (args is ["--worker-replay-proof", ..]) { PhaseTwoProof.CheckRestartProcess(args); return; }
if (args is ["--human-auth-proof"]) { await PhaseThreeProof.RunAsync().WaitAsync(TimeSpan.FromSeconds(25)); return; }
if (args is ["--oauth-proof"]) { await PhaseFourProof.RunAsync().WaitAsync(TimeSpan.FromSeconds(60)); return; }
if (args is ["--administrator-proof"]) { await AdministratorPrincipalProof.RunAsync().WaitAsync(TimeSpan.FromSeconds(30)); return; }
if (args is ["--search-proof"]) { await PhaseFiveSearchProof.RunAsync().WaitAsync(TimeSpan.FromSeconds(30)); return; }
if (args is ["--cli-refresh-probe"]) { await CliRefreshProbe.RunAsync(); return; }
if (args is ["--states-proof"]) { await BoardStatesProof.RunAsync(); return; }
(string Name, Func<Task> Run)[] suites = new (string Name, Func<Task> Run)[] { ("envelopes", Envelopes) }
    .Concat(PhaseOneProof.Suites())
    .Concat(PhaseTwoProof.Suites())
    .Concat([("human-auth", PhaseThreeProof.RunAsync)])
    .Concat(PhaseFourProof.Suites())
    .Concat([
        ("search", PhaseFiveSearchProof.RunAsync),
        ("behavior-settings", BehaviorSettingsProof.RunAsync),
        ("administrator", AdministratorPrincipalProof.RunAsync),
        ("states", BoardStatesProof.RunAsync),
        ("invitations", InvitationProof.RunAsync),
        ("phase-five-acceptance", PhaseFiveAcceptanceProof.RunAsync),
        ("board-movements", BoardMovementProof.RunAsync),
        ("human-contract", HumanContractProof.RunEmbeddedAsync)
    ]).ToArray();
var byName = suites.ToDictionary(suite => suite.Name, suite => suite.Run, StringComparer.Ordinal);
if (args is ["--list-suites"]) {
    foreach (var (name, _) in suites) Console.WriteLine(name);
    return;
}
string[] selected;
if (args.Length == 0) selected = suites.Select(suite => suite.Name).ToArray();
else if (args is ["--suite", _, ..]) selected = args[1..];
else {
    Console.Error.WriteLine("Usage: Kanban.Tests [--list-suites | --suite NAME [NAME ...]]");
    Environment.ExitCode = 2;
    return;
}
if (selected.Any(name => !byName.ContainsKey(name)) || selected.Distinct(StringComparer.Ordinal).Count() != selected.Length) {
    Console.Error.WriteLine("Unknown or duplicate suite name. Use --list-suites to see available suites.");
    Environment.ExitCode = 2;
    return;
}
foreach (var name in selected) {
    Console.WriteLine("RUN suite " + name);
    var timer = Stopwatch.StartNew();
    await byName[name]();
    Console.WriteLine($"PASS suite {name} ({timer.Elapsed.TotalSeconds:F2}s)");
}

static Task Envelopes() {
    var clock = new Clock();
    var keys = new Dictionary<string,byte[]> { ["one"]=RandomNumberGenerator.GetBytes(32) };
    var envelopes = new OperationEnvelope(keys,"one",clock);
    var generation=Guid.NewGuid(); var scope="principal/worker"; var nonce=Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
    var token=envelopes.Issue(generation,scope,TimeSpan.FromHours(24));
    void Check(bool condition,string name) { if(!condition) throw new Exception(name); Console.WriteLine("PASS "+name); }
    Check(envelopes.Validate(token,nonce,generation,scope).Outcome==Outcome.Success,"fresh envelope");
    var deadline=envelopes.Validate(token,nonce,generation,scope).Accepted!.Deadline;
    var restarted=new OperationEnvelope(keys,"one",clock);
    Check(restarted.Validate(token,nonce,generation,scope).Accepted!.Deadline==deadline,"restart preserves original deadline");
    _ = envelopes.Issue(generation,scope,TimeSpan.FromMinutes(1));
    Check(envelopes.Validate(token,nonce,generation,scope).Accepted!.Deadline==deadline,"retention change cannot shorten issued deadline");
    Check(envelopes.Validate(token,nonce,Guid.NewGuid(),scope).Outcome==Outcome.InvalidEnvelope,"restore generation invalidates");
    Check(envelopes.Validate(token,nonce,generation,"other").Outcome==Outcome.InvalidEnvelope,"scope binding");
    Check(envelopes.Validate(token+"x",nonce,generation,scope).Outcome==Outcome.InvalidEnvelope,"tamper rejection");
    clock.Utc=deadline;
    // No result store is consulted: deletion cannot make an expired ID new again.
    Check(restarted.Validate(token,nonce,generation,scope).Outcome==Outcome.OperationExpired,"purged-result expiry at exact boundary after restart");
    _ = envelopes.Issue(generation,scope,TimeSpan.FromDays(7));
    Check(restarted.Validate(token,nonce,generation,scope).Outcome==Outcome.OperationExpired,"retention increase cannot revive envelope");
    return Task.CompletedTask;
}
sealed class Clock : TimeProvider { public DateTimeOffset Utc=DateTimeOffset.Parse("2026-12-15T12:00:00Z"); public override DateTimeOffset GetUtcNow()=>Utc; }
