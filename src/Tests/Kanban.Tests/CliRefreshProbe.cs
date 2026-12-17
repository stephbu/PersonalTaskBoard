using System.Text.Json;
using Kanban.Application;
using Kanban.Server;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

// Native, isolated compatibility probe only. The production image does not contain this assembly.
// It retains the real Google OIDC handler, explicit owner, private state and trusted HTTPS.
internal static class CliRefreshProbe {
    public static async Task RunAsync() {
        var config=Environment.GetEnvironmentVariable("KANBAN_CONFIG_FILE")??throw new InvalidOperationException("Private probe configuration required");
        using var settings=JsonDocument.Parse(File.ReadAllText(config));
        var state=Path.GetFullPath(settings.RootElement.GetProperty("Storage").GetProperty("StateDirectory").GetString()!);
        if(!Path.GetFileName(state).StartsWith("phase4-",StringComparison.Ordinal))throw new InvalidOperationException("Probe requires a separately named Phase 4 state directory");
        var app=ServerHost.Build(["--webroot",Path.GetFullPath("src/Kanban.Server/wwwroot")],builder=> {
            builder.Services.AddSingleton<IRefreshIssuanceGate,PhaseFourProof.ProbeRefreshGate>();
            builder.Services.AddSingleton(new OAuthTimingPolicy{AccessLifetime=TimeSpan.FromMinutes(1),RefreshIdle=TimeSpan.FromDays(30)});
        });
        var markerDirectory=Path.Combine(state,"probe");
        if(OperatingSystem.IsWindows())Directory.CreateDirectory(markerDirectory);
        else Directory.CreateDirectory(markerDirectory,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);
        var dropMarker=Path.Combine(markerDirectory,"drop-next-refresh-response");
        long attempts=0,successes=0,dropped=0,invalidGrants=0;
        app.Use(async(context,next)=> {
            if(context.Request.Path!="/oauth/token" || context.Request.Method!="POST" || !context.Request.HasFormContentType) {await next(context);return;}
            var form=await context.Request.ReadFormAsync(context.RequestAborted);
            if(form["grant_type"]!="refresh_token") {await next(context);return;}
            Interlocked.Increment(ref attempts);
            var original=context.Response.Body;
            using var buffer=new MemoryStream();context.Response.Body=buffer;
            try {
                await next(context);
                if(context.Response.StatusCode==200)Interlocked.Increment(ref successes);
                if(context.Response.StatusCode==400) {
                    using var body=JsonDocument.Parse(buffer.ToArray());
                    if(body.RootElement.TryGetProperty("error",out var error)&&error.GetString()=="invalid_grant")Interlocked.Increment(ref invalidGrants);
                }
                context.Response.Body=original;
                if(context.Response.StatusCode==200 && File.Exists(dropMarker)) {
                    File.Delete(dropMarker);Interlocked.Increment(ref dropped);context.Abort();return;
                }
                buffer.Position=0;await buffer.CopyToAsync(original,context.RequestAborted);
            } finally {context.Response.Body=original;}
        });
        app.MapGet("/health/probe",()=>Results.Json(new {refreshAttempts=Interlocked.Read(ref attempts),successfulRotations=Interlocked.Read(ref successes),droppedResponses=Interlocked.Read(ref dropped),invalidGrants=Interlocked.Read(ref invalidGrants)}));
        Console.WriteLine("Isolated CLI refresh compatibility probe: real Google authentication, one-minute access tokens, strict family replay revocation. Production uses its separately verified default profile.");
        await app.RunAsync();
    }
}
