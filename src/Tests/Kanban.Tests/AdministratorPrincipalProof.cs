using Kanban.Server;
using Kanban.Application;
using Microsoft.Extensions.Configuration;
using System.Net;
using System.Text.Json;
internal static class AdministratorPrincipalProof {
    static int checks;
    static void Check(bool condition,string name){if(!condition)throw new Exception("Administrator principal: "+name);checks++;Console.WriteLine("PASS Administrator principal "+name);}
    public static async Task RunAsync(){
        await using(var host=await PhaseThreeProof.Harness.Start(null,checkTls:false,administratorPrincipal:"test@example.test")) {
            var browser=new PhaseThreeProof.Browser(host);var pin=Path.Combine(host.Directory,"state","keys","administrator-binding.json");
            Check(await new PhaseThreeProof.Browser(host).Login("wrong-nonce",nonceOverride:"wrong-nonce")==HttpStatusCode.Unauthorized && !File.Exists(pin),"failed nonce validation cannot persist an Administrator binding");
            Check(await new PhaseThreeProof.Browser(host).Login("wrong-state",tamperState:true)==HttpStatusCode.Unauthorized && !File.Exists(pin),"failed state validation cannot persist an Administrator binding");
            host.Backchannel.HostedDomain=null;await new PhaseThreeProof.Browser(host).Login("third-party-email");
            Check(!File.Exists(pin),"historically verified third-party email without Google authority cannot enroll Administrator");
            host.Backchannel.HostedDomain="example.test";
            host.Backchannel.EmailVerified=false;await browser.Login("unverified");
            Check(!File.Exists(pin)&&!Directory.Exists(Path.Combine(host.Directory,"state","db")),"unverified email never creates an Administrator binding or database");
            host.Backchannel.EmailVerified=true;host.Backchannel.Email="other@example.test";await new PhaseThreeProof.Browser(host).Login("stranger");
            Check(!File.Exists(pin),"a different verified principal cannot become the configured Administrator");
            host.Backchannel.Email="test@example.test";Check(await new PhaseThreeProof.Browser(host).Login("selected-subject")==HttpStatusCode.Redirect,"the preconfigured verified principal completes Google sign-in");
            var settings=HostSettings.Read(host.App.Configuration);
            Check(settings.Owner?.PrincipalId==GoogleIdentity.PrincipalId(GoogleIdentity.Issuer,"selected-subject"),"restart resolution loads the pinned issuer/subject without manual subject configuration");
            if(!OperatingSystem.IsWindows())Check((File.GetUnixFileMode(pin)&(UnixFileMode.GroupRead|UnixFileMode.OtherRead))==0,"durable Administrator binding is private");
            Check(await new PhaseThreeProof.Browser(host).Login("reassigned-subject")==HttpStatusCode.Unauthorized,"a reassigned principal cannot overwrite the existing pin");
            Check(HostSettings.Read(host.App.Configuration).Owner==settings.Owner,"pin remains unchanged after rejected rebinding");
        }
        await using(var host=await PhaseThreeProof.Harness.Start(null,checkTls:false,administratorPrincipal:"test@example.test",pinnedSubject:"selected-subject")) {
            var owner=new PhaseThreeProof.Browser(host);await owner.Login("selected-subject");
            Check((await owner.Mutate("/api/v1/setup",(e,n)=>new SetupBoardMutation(e,n,"principal proof"))).Outcome==Outcome.Success,"pinned principal has Administrator access after startup");
            var stranger=new PhaseThreeProof.Browser(host);await stranger.Login("different-subject");
            Check((await stranger.Mutate("/api/v1/setup",(e,n)=>new SetupBoardMutation(e,n,"not owner"))).Outcome==Outcome.PermissionDenied,"matching email alone cannot acquire pinned Administrator authority");
            var different=new ConfigurationBuilder().AddConfiguration(host.App.Configuration).AddInMemoryCollection(new Dictionary<string,string?>{{"Security:Administrator:UserPrincipal","different@example.test"}}).Build();
            var rejected=false;try{HostSettings.Read(different);}catch(InvalidOperationException){rejected=true;}Check(rejected,"changing the configured principal requires explicit owner transfer");
            var pin=Path.Combine(host.Directory,"state","keys","administrator-binding.json");var backup=pin+".proof-backup";File.Move(pin,backup);
            try{rejected=false;try{HostSettings.Read(host.App.Configuration);}catch(InvalidOperationException){rejected=true;}Check(rejected,"missing pin with existing database fails closed rather than bootstrapping another owner");}finally{File.Move(backup,pin);}
        }
        await using(var host=await PhaseThreeProof.Harness.Start(null,checkTls:false,administratorPrincipal:"administrator@gmail.com")) {
            host.Backchannel.Email="administrator@gmail.com";host.Backchannel.HostedDomain=null;
            await new PhaseThreeProof.Browser(host).Login("gmail-subject");
            Check(HostSettings.Read(host.App.Configuration).Owner?.PrincipalId==GoogleIdentity.PrincipalId(GoogleIdentity.Issuer,"gmail-subject"),"verified Gmail enrolls without a managed-domain claim");
        }
        Console.WriteLine($"Administrator principal checks: {checks}");
    }
}
