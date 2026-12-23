using Kanban.Application;
using Kanban.Storage.Sqlite;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using System.Text.Json;
using Fixture = PhaseOneProof.Fixture;
using Actor = PhaseOneProof.Actor;

internal static class PhaseTwoProof {
    sealed record Worker(Actor Principal,SessionInfo Session,string Handle);
    static void Check(bool value,string name) { if(!value) throw new Exception(name);Console.WriteLine("PASS Workers "+name); }
    static MutationData Data(CommandResult result) {
        if(result.Outcome!=Outcome.Success) throw new Exception("Expected success, got "+result.Outcome);
        return JsonSerializer.Deserialize<MutationData>(result.Payload!)!;
    }
    static WorkerApplication App(Fixture f,WorkerPolicy? policy=null)=>new(f.Store.Transactions,f.Pipeline,policy);
    static WorkerApplication Reopen(Fixture f) {
        var provider=new SqliteBoardStore(f.Database,"owner",f.Clock);provider.Initialize();
        var keys=OperationKeys.LoadOrCreate(Path.Combine(Path.GetDirectoryName(f.Database)!,"keys"));
        return new(provider.Transactions,new(provider.Transactions,new(keys.Keys,keys.ActiveKey,f.Clock)));
    }
    static Actor Principal(Fixture f,string id="workers") { f.Sql($"INSERT OR IGNORE INTO Identities(Id,Enabled) VALUES('{id}',1)");return new(id,false); }
    static async Task Grant(Fixture f,Actor actor,string board,string[]? columns=null) {
        var result=await f.Command((e,n)=>new GrantBoardMutation(e,n,actor.PrincipalId,board,BoardRole.Contributor,columns));
        _=Data(result);
    }
    static async Task<(Worker Worker,StartSessionMutation Request,CommandResult Result)> Start(Fixture f,WorkerApplication app,Actor principal,string name,string[]? tags=null,TimeSpan? retention=null) {
        var context=await app.IssueStartContextAsync(principal,name,retention??TimeSpan.FromDays(1));
        var request=new StartSessionMutation(context,Fixture.Nonce(),name,tags);
        var result=await app.ExecuteAsync(principal,request);var data=Data(result).Worker!;
        return(new(principal,data.Session!,data.SessionHandle!),request,result);
    }
    static async Task<CommandResult> Call(WorkerApplication app,Worker worker,Func<string,string,WorkerMutation> build) =>
        await app.ExecuteAsync(worker.Principal,build(await app.IssueContextAsync(worker.Principal,worker.Handle,TimeSpan.FromDays(1)),Fixture.Nonce()));
    static Task<CommandResult> Next(WorkerApplication app,Worker worker,string column,string[]? preferences=null)=>
        Call(app,worker,(e,n)=>new ClaimNextMutation(e,n,worker.Handle,column,preferences));
    static async Task<CommandResult[]> Race(params Func<Task<CommandResult>>[] actions) {
        using var barrier=new Barrier(actions.Length);
        return await Task.WhenAll(actions.Select(action=>Task.Run(async()=> {
            if(!barrier.SignalAndWait(TimeSpan.FromSeconds(15))) throw new TimeoutException();return await action();
        })));
    }
    public static async Task RunAsync() {
        foreach (var (_, run) in Suites()) await run();
    }
    public static (string Name, Func<Task> Run)[] Suites() => [
        ("worker-sessions", Sessions),
        ("worker-claims-preferences", ClaimsAndPreferences),
        ("worker-capacity-races", CapacityRaces),
        ("worker-metadata-races", MetadataClaimRaces),
        ("worker-state-removal", StateRemovalRace),
        ("worker-finish-metadata", FinishAndMetadata),
        ("worker-terminal-races", TerminalRaces),
        ("worker-permissions-activity", PermissionsAndActivity),
        ("worker-capability-grants", CapabilityGrants),
        ("worker-clock-idle", ClockAndIdlePolicy),
        ("worker-replay-protection", ReplayProtection),
        ("worker-expiry-cleanup", ExpiryAndCleanup),
        ("worker-opportunistic-expiry", OpportunisticExpiry),
        ("worker-atomic-failures", AtomicFailures)
    ];
    static async Task Sessions() {
        using var f=new Fixture();var app=App(f);var principal=Principal(f);
        var start=await Start(f,app,principal," Quality-1 ",[" Skill ","SKILL"]);
        Check(start.Worker.Session.DisplayName=="Quality-1" && start.Worker.Session.NormalizedName=="QUALITY-1" && start.Worker.Session.DefaultTags.SequenceEqual(new[]{"SKILL"}),"start normalizes unique name/defaults and returns a bound opaque handle");
        var restartInput=new WorkerRestartInput(start.Request,principal.PrincipalId,Convert.ToHexString(SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(start.Worker.Handle))),f.Clock.Utc.ToUnixTimeMilliseconds());
        var inputPath=Path.Combine(Path.GetDirectoryName(f.Database)!,"worker-replay-proof.json");
        var options=new FileStreamOptions { Mode=FileMode.CreateNew,Access=FileAccess.Write };
        if(!OperatingSystem.IsWindows()) options.UnixCreateMode=UnixFileMode.UserRead|UnixFileMode.UserWrite;
        using(var file=new FileStream(inputPath,options)) JsonSerializer.Serialize(file,restartInput);
        var process=new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) { RedirectStandardOutput=true,RedirectStandardError=true,UseShellExecute=false };
        if(Path.GetFileNameWithoutExtension(Environment.ProcessPath)=="dotnet") process.ArgumentList.Add(typeof(PhaseTwoProof).Assembly.Location);
        foreach(var argument in new[]{"--worker-replay-proof",f.Database,Path.Combine(Path.GetDirectoryName(f.Database)!,"keys"),inputPath}) process.ArgumentList.Add(argument);
        using(var child=System.Diagnostics.Process.Start(process)!) {
            var output=child.StandardOutput.ReadToEndAsync();var error=child.StandardError.ReadToEndAsync();
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(20));
            try { await child.WaitForExitAsync(timeout.Token); } catch { child.Kill(entireProcessTree:true);throw; }
            Check(child.ExitCode==0 && (await output).Contains("REPLAY_OK",StringComparison.Ordinal),"fresh child process decrypts original start replay using only durable database/key files: "+(await error));
        }
        var context=await app.IssueStartContextAsync(principal,"quality-1",TimeSpan.FromDays(1));
        Check((await app.ExecuteAsync(principal,new StartSessionMutation(context,Fixture.Nonce(),"quality-1"))).Outcome==Outcome.AlreadyProcessing,"another operation cannot take over an active normalized name");
        Check((await app.ExecuteAsync(principal,start.Request with { DefaultTags=["other"] })).Outcome==Outcome.OperationConflict,"changed start inputs conflict under original identity");
        var sequence=f.Counts().Sequence;var last=start.Worker.Session.LastActivity;f.Clock.Utc+=TimeSpan.FromMinutes(10);
        var replay=await app.ExecuteAsync(principal,start.Request);
        Check(replay.Replayed && Data(replay).Worker!.SessionHandle==start.Worker.Handle && Data(replay).Worker!.Session!.LastActivity==last && f.Counts().Sequence==sequence,"start replay recovers original protected handle without activity or sequence changes");
        using(var c=f.Open()) { using var query=c.CreateCommand();query.CommandText="SELECT Result FROM OperationResults";
            using var rows=query.ExecuteReader();var safe=true;while(rows.Read()) safe&=!rows.GetString(0).Contains(start.Worker.Handle,StringComparison.Ordinal);
            Check(safe,"stored replay payload never contains the plaintext session handle"); }
        var other=Principal(f,"other-principal");
        Check((await app.ExecuteAsync(other,new ResumeSessionMutation(context,Fixture.Nonce(),start.Worker.Handle))).Outcome==Outcome.OwnershipLost,"session handle remains principal-bound");
        var resumeContext=await app.IssueContextAsync(principal,start.Worker.Handle,TimeSpan.FromDays(1));
        var resume=Data(await app.ExecuteAsync(principal,new ResumeSessionMutation(resumeContext,Fixture.Nonce(),start.Worker.Handle))).Worker!;
        Check(resume.Session!.InstanceId==start.Worker.Session.InstanceId && resume.Session.LastActivity==f.Clock.Utc,"resume preserves instance and refreshes successful activity");
        var endContext=await app.IssueContextAsync(principal,start.Worker.Handle,TimeSpan.FromDays(1));
        var end=new EndSessionMutation(endContext,Fixture.Nonce(),start.Worker.Handle);
        Check(Data(await app.ExecuteAsync(principal,end)).Worker!.Session!.Status=="Ended","end terminates the original instance");
        var replacement=await Start(f,app,principal,"QUALITY-1");
        Check(replacement.Worker.Session.InstanceId!=start.Worker.Session.InstanceId,"same visible name creates a distinct later session");
        var oldStart=await app.ExecuteAsync(principal,start.Request);
        Check(oldStart.Replayed && Data(oldStart).Worker!.Session!.Status=="Ended" && Data(oldStart).Worker!.SessionHandle==start.Worker.Handle,"old start replay reports ended state without reactivation or name takeover");
        Check((await app.ExecuteAsync(principal,end)).Replayed && (await app.ExecuteAsync(principal,new ResumeSessionMutation(endContext,Fixture.Nonce(),start.Worker.Handle))).Outcome==Outcome.SessionEnded,"ended original handle can replay end but cannot resume");
        Check(f.Number("SELECT COUNT(*) FROM Sessions WHERE Status='Active'")==1,"replacement active session survives old-handle operations");
        var noDefaults=await Start(f,app,principal,"different");
        Check(noDefaults.Worker.Session.DefaultTags.Length==0,"omitted session defaults mean ordinary priority");
    }
    sealed record WorkerRestartInput(StartSessionMutation Request,string Principal,string ExpectedHandleHash,long ClockMilliseconds);
    public static void CheckRestartProcess(string[] args) {
        var input=JsonSerializer.Deserialize<WorkerRestartInput>(File.ReadAllText(args[3]))!;
        var clock=new PhaseOneProof.ProofClock { Utc=DateTimeOffset.FromUnixTimeMilliseconds(input.ClockMilliseconds) };
        var provider=new SqliteBoardStore(args[1],"owner",clock);provider.Initialize();var keys=OperationKeys.LoadOrCreate(args[2]);
        var app=new WorkerApplication(provider.Transactions,new(provider.Transactions,new(keys.Keys,keys.ActiveKey,clock)));
        var result=app.ExecuteAsync(new Actor(input.Principal,false),input.Request).GetAwaiter().GetResult();
        var handle=Data(result).Worker!.SessionHandle!;
        if(!result.Replayed || Convert.ToHexString(SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(handle)))!=input.ExpectedHandleHash) throw new Exception("Restart handle replay mismatch");
        Console.WriteLine("REPLAY_OK");
    }
    static async Task ClaimsAndPreferences() {
        using var f=new Fixture();var app=App(f);var (board,column)=await f.Board();var principal=Principal(f);await Grant(f,principal,board.Id);
        var a=await f.Card(board.Id,column.Id,"first");var b=await f.Card(board.Id,column.Id,"matching");var c=await f.Card(board.Id,column.Id,"other hint");
        _=Data(await f.Command((e,n)=>new TagCardMutation(e,n,b.Id,["skill"],b.Metadata)));
        _=Data(await f.Command((e,n)=>new TagCardMutation(e,n,c.Id,["someone-else"],c.Metadata)));
        var w=(await Start(f,app,principal,"routing",["skill"])).Worker;
        var selected=Data(await Next(app,w,column.Id));
        Check(selected.Card!.Id==b.Id && selected.Worker!.EffectivePreferences!.SequenceEqual(new[]{"SKILL"}),"any matching default tag wins its tier ahead of higher-priority nonmatch");
        var claim=selected.Worker!.Claim!;
        var rank=f.Number($"SELECT Rank FROM Cards WHERE Id='{b.Id}'");
        var released=Data(await Call(app,w,(e,n)=>new ReleaseClaimMutation(e,n,w.Handle,claim.Claim.Id,claim.Claim.Lease,"yield")));
        Check(released.Worker!.Claim!.Status=="Released" && f.Number($"SELECT Rank FROM Cards WHERE Id='{b.Id}'")==rank && released.Card!.ColumnId==column.Id,"voluntary release preserves rank and column");
        selected=Data(await Next(app,w,column.Id,[]));
        Check(selected.Card!.Id==a.Id && selected.Worker!.EffectivePreferences!.Length==0,"explicit empty preference disables session defaults");
        claim=selected.Worker!.Claim!;await Call(app,w,(e,n)=>new ReleaseClaimMutation(e,n,w.Handle,claim.Claim.Id,claim.Claim.Lease));
        selected=Data(await Next(app,w,column.Id,["absent"]));
        Check(selected.Card!.Id==a.Id,"nonmatching preference falls back to complete permitted priority queue");
        var aOwner=selected.Worker!.Claim!;
        var second=(await Start(f,app,principal,"second")).Worker;
        Check(Data(await Next(app,second,column.Id)).Card!.Id==b.Id,"active claims are excluded before selection");
        var third=(await Start(f,app,principal,"third",["unmatched"])).Worker;
        Check(Data(await Next(app,third,column.Id)).Card!.Id==c.Id,"fallback permits work hinting at other workers");
        var fourth=(await Start(f,app,principal,"fourth")).Worker;
        var emptyContext=await app.IssueContextAsync(principal,fourth.Handle,TimeSpan.FromDays(1));
        var emptyRequest=new ClaimNextMutation(emptyContext,Fixture.Nonce(),fourth.Handle,column.Id);
        var before=f.Counts().Sequence;var empty=await app.ExecuteAsync(principal,emptyRequest);
        Check(empty.Outcome==Outcome.NoWork && JsonSerializer.Deserialize<MutationData>(empty.Payload!)!.Worker!.RetryAfterSeconds==30 && f.Counts().Sequence==before,"no-work returns default retry suggestion without a business change");
        await Call(app,w,(e,n)=>new ReleaseClaimMutation(e,n,w.Handle,aOwner.Claim.Id,aOwner.Claim.Lease));
        Check((await app.ExecuteAsync(principal,emptyRequest)).Replayed && (await app.ExecuteAsync(principal,emptyRequest)).Outcome==Outcome.NoWork,"old no-work replay stays empty even after availability changes");
        Check(Data(await Next(app,fourth,column.Id)).Card!.Id==a.Id,"fresh polling nonce observes newly released work");
        var done=f.Text("SELECT Id FROM Columns WHERE Kind='Done'");
        Check((await Next(app,fourth,done)).Outcome==Outcome.InvalidInput,"Done cannot be claimed even by a permitted worker");
    }
    static async Task CapacityRaces() {
        using var f=new Fixture();var app=App(f);var (board,column)=await f.Board();var principal=Principal(f);await Grant(f,principal,board.Id);
        var card=await f.Card(board.Id,column.Id);var first=(await Start(f,app,principal,"one")).Worker;var second=(await Start(f,app,principal,"two")).Worker;
        var contexts=await Task.WhenAll(app.IssueContextAsync(principal,first.Handle,TimeSpan.FromDays(1)),app.IssueContextAsync(principal,second.Handle,TimeSpan.FromDays(1)));
        var results=await Race(()=>app.ExecuteAsync(principal,new ClaimNextMutation(contexts[0],Fixture.Nonce(),first.Handle,column.Id)),()=>App(f).ExecuteAsync(principal,new ClaimNextMutation(contexts[1],Fixture.Nonce(),second.Handle,column.Id)));
        Check(results.Count(r=>r.Outcome==Outcome.Success)==1 && results.Count(r=>r.Outcome==Outcome.NoWork)==1 && f.Number("SELECT COUNT(*) FROM Claims WHERE Status='Live'")==1,"two independent workers race for one card with exactly one owner");
        var winning=results.Single(r=>r.Outcome==Outcome.Success);var owner=Data(winning).Worker!.Claim!.Claim.Owner.SessionInstance==first.Session.InstanceId?first:second;
        var (anotherBoard,anotherColumn)=await f.Board();await Grant(f,principal,anotherBoard.Id);await f.Card(anotherBoard.Id,anotherColumn.Id);
        Check((await Next(app,owner,anotherColumn.Id)).Outcome==Outcome.AlreadyProcessing,"one worker cannot hold work across two boards");
        var end=await Call(app,owner,(e,n)=>new EndSessionMutation(e,n,owner.Handle));
        Check(Data(end).Worker!.Claim!.Status=="Released" && (await f.App.ReadCardAsync(f.Owner,card.Id))!.ColumnId==column.Id,"ending original session releases its live claim in place");
        var many=new List<Worker>();for(var i=0;i<5;i++) many.Add((await Start(f,app,principal,"batch-"+i)).Worker);
        for(var i=0;i<4;i++) await f.Card(board.Id,column.Id,"batch card "+i);
        var requests=new List<(Worker Worker,string Context)>();foreach(var worker in many) requests.Add((worker,await app.IssueContextAsync(principal,worker.Handle,TimeSpan.FromDays(1))));
        var batch=await Race(requests.Select(item=>(Func<Task<CommandResult>>)(()=>App(f).ExecuteAsync(principal,new ClaimNextMutation(item.Context,Fixture.Nonce(),item.Worker.Handle,column.Id)))).ToArray());
        Check(batch.All(r=>r.Outcome==Outcome.Success) && batch.Select(r=>Data(r).Card!.Id).Distinct().Count()==5,"parallel workers drain the full ordered column without duplicate assignments or false no-work");
        var fresh=(await Start(f,app,principal,"cross-board")).Worker;
        var ctx=await app.IssueContextAsync(principal,fresh.Handle,TimeSpan.FromDays(1));
        await f.Card(board.Id,column.Id,"cross board available");
        var cross=await Race(()=>app.ExecuteAsync(principal,new ClaimNextMutation(ctx,Fixture.Nonce(),fresh.Handle,column.Id)),()=>App(f).ExecuteAsync(principal,new ClaimNextMutation(ctx,Fixture.Nonce(),fresh.Handle,anotherColumn.Id)));
        Check(cross.Count(r=>r.Outcome==Outcome.Success)==1 && cross.Count(r=>r.Outcome==Outcome.AlreadyProcessing)==1,"same session racing across boards respects installation-wide capacity");
    }
    static async Task StateRemovalRace() {
        using var f=new Fixture();
        var setup=Data(await f.Command((e,n)=>new SetupBoardMutation(e,n,"race")));
        var board=setup.Board!;
        var sourceId=setup.Columns!.Single(c=>c.Kind=="Intermediate").Id;
        var app=App(f);
        var principal=Principal(f);
        await Grant(f,principal,board.Id,[sourceId]);
        var worker=(await Start(f,app,principal,"removal-race")).Worker;
        var first=await f.Card(board.Id,sourceId);
        var second=await f.Card(board.Id,sourceId);
        var settings=(await f.App.ReadStateSettingsAsync(f.Owner,board.Id))!;
        var source=settings.Columns.Single(c=>c.Id==sourceId);
        var target=settings.Columns.Single(c=>c.Kind=="Ready");
        var remove=new RemoveStateMutation(await f.Context(),Fixture.Nonce(),board.Id,source.Id,target.Id,
            settings.Board.Administration,source.Order,target.Order);
        var context=await app.IssueContextAsync(principal,worker.Handle,TimeSpan.FromDays(1));
        var claim=new ClaimNextMutation(context,Fixture.Nonce(),worker.Handle,source.Id);
        var results=await Race(()=>app.ExecuteAsync(principal,claim),()=>f.App.ExecuteAsync(f.Owner,remove));
        var claimed=results[0].Outcome==Outcome.Success;
        Check(claimed ? results[1].Outcome==Outcome.AlreadyProcessing :
            results[0].Outcome==Outcome.PermissionDenied && results[1].Outcome==Outcome.Success,
            "only claim or state removal succeeds");
        var remaining=await f.App.ReadColumnAsync(f.Owner,source.Id);
        var cards=await f.App.ListCardsAsync(f.Owner,claimed?source.Id:target.Id);
        var grant=await f.Store.Transactions.TransactAsync(tx=>tx.ReadGrant(principal.PrincipalId,board.Id));
        Check((remaining!=null)==claimed && cards.Cards.Select(c=>c.Id).SequenceEqual([first.Id,second.Id]) &&
            f.Number($"SELECT COUNT(*) FROM Claims WHERE CardId='{first.Id}' AND Status='Live'")==(claimed?1:0) &&
            (claimed ? grant?.Columns is [var id] && id==source.Id : grant?.Columns is []),
            "claim race leaves cards, order and selected grant consistent");
    }
    static async Task MetadataClaimRaces() {
        foreach(var tags in new[]{true,false}) {
            using var f=new Fixture();var app=App(f);var (board,column)=await f.Board();var principal=Principal(f);await Grant(f,principal,board.Id);
            var first=await f.Card(board.Id,column.Id,"priority A");var second=await f.Card(board.Id,column.Id,"priority B");
            var worker=(await Start(f,app,principal,"metadata-race")).Worker;
            var workerContext=await app.IssueContextAsync(principal,worker.Handle,TimeSpan.FromDays(1));var humanContext=await f.Context();
            var order=(await f.App.ReadColumnAsync(f.Owner,column.Id))!.Order;
            BoardMutation metadata=tags?new TagCardMutation(humanContext,Fixture.Nonce(),first.Id,["routing"],first.Metadata)
                :new RankCardMutation(humanContext,Fixture.Nonce(),first.Id,second.Id,false,first.Metadata,order);
            var outcomes=await Race(()=>app.ExecuteAsync(principal,new ClaimNextMutation(workerContext,Fixture.Nonce(),worker.Handle,column.Id)),()=>f.App.ExecuteAsync(f.Owner,metadata));
            var acquired=Data(outcomes[0]);
            Check(outcomes.All(r=>r.Outcome==Outcome.Success) && f.Text($"SELECT SessionInstanceId FROM Claims WHERE CardId='{acquired.Card!.Id}' AND Status='Live'")==worker.Session.InstanceId.ToString() && (await f.App.ReadCardAsync(f.Owner,first.Id))!.ContentState==first.ContentState,
                (tags?"tag":"rank")+" mutation racing claim preserves unique ownership and independent content revision");
        }
    }
    static async Task FinishAndMetadata() {
        using var f=new Fixture();var app=App(f);var (board,column)=await f.Board();var principal=Principal(f);await Grant(f,principal,board.Id);
        var card=await f.Card(board.Id,column.Id);var other=await f.Card(board.Id,column.Id,"anchor");
        var worker=(await Start(f,app,principal,"finisher")).Worker;var claimed=Data(await Next(app,worker,column.Id));var claim=claimed.Worker!.Claim!;
        var context=await app.IssueContextAsync(principal,worker.Handle,TimeSpan.FromDays(1));
        var changed=Data(await f.Command((e,n)=>new TagCardMutation(e,n,card.Id,["preserve"],card.Metadata))).Card!;
        var order=(await f.App.ReadColumnAsync(f.Owner,column.Id))!.Order;
        _=Data(await f.Command((e,n)=>new RankCardMutation(e,n,card.Id,other.Id,false,changed.Metadata,order)));
        f.Clock.Utc+=TimeSpan.FromMinutes(5);
        var renewed=Data(await app.ExecuteAsync(principal,new RenewClaimMutation(context,Fixture.Nonce(),worker.Handle,claim.Claim.Id,claim.Claim.Lease))).Worker!.Claim!;
        Check(renewed.Claim.Lease.Counter==claim.Claim.Lease.Counter+1 && renewed.Claim.ExpiresAt==f.Clock.Utc+TimeSpan.FromMinutes(30) && (await f.App.ReadCardAsync(f.Owner,card.Id))!.ContentState==card.ContentState,"heartbeat extends server-time lease and changes lease revision only");
        var done=f.Text("SELECT Id FROM Columns WHERE Kind='Done'");var existing=await f.Card(board.Id,done,"existing done");
        var finish=new FinishClaimMutation(context,Fixture.Nonce(),worker.Handle,claim.Claim.Id,card.Id,done,card.ContentState,null,["https://example.org/result"]);
        var result=await app.ExecuteAsync(principal,finish);var completed=Data(result);
        Check(completed.Card!.ColumnId==done && completed.Card.Tags.SequenceEqual(new[]{"PRESERVE"}) && completed.Worker!.Claim!.Status=="Finished" && completed.Worker.Completion!.Summary is null && completed.Worker.Completion.Links.Length==1,"finish preserves latest metadata after rank/heartbeat and saves independent links");
        Check((await f.App.HistoryAsync(f.Owner,board.Id)).Any(h=>h.EventType=="card.finished" && h.WorkerName==worker.Session.DisplayName && h.SessionInstanceId==worker.Session.InstanceId),"immutable history exposes original named worker and session-instance attribution");
        var doneCards=await f.App.ListCardsAsync(f.Owner,done);
        Check(doneCards.Cards.Select(c=>c.Id).SequenceEqual(new[]{existing.Id,card.Id}),"finish appends at destination lowest priority");
        var counts=f.Counts();var replay=await app.ExecuteAsync(principal,finish);
        Check(replay.Replayed && f.Counts()==counts && f.Number("SELECT COUNT(*) FROM CardCompletions")==1,"finish replay never duplicates completion/history/result");
        var grant=await f.Store.Transactions.TransactAsync(tx=>tx.ReadGrant(principal.PrincipalId,board.Id)!);
        var narrowed=Data(await f.Command((e,n)=>new GrantBoardMutation(e,n,principal.PrincipalId,board.Id,BoardRole.Contributor,[done],grant.Administration))).Grant!;
        Check((await app.ExecuteAsync(principal,finish)).Outcome==Outcome.PermissionDenied,"finish replay cannot disclose returned source-column metadata after access narrowing");
        _=Data(await f.Command((e,n)=>new GrantBoardMutation(e,n,principal.PrincipalId,board.Id,BoardRole.Contributor,null,narrowed.Administration)));

        Check((await app.ExecuteAsync(principal,new RenewClaimMutation(context,Fixture.Nonce(),worker.Handle,claim.Claim.Id,renewed.Claim.Lease))).Outcome==Outcome.OwnershipLost,"finished claim cannot be resurrected by renewal");
        var invalidWorker=(await Start(f,app,principal,"invalid-finish")).Worker;var active=Data(await Next(app,invalidWorker,column.Id));var activeClaim=active.Worker!.Claim!;
        var invalid=await Call(app,invalidWorker,(e,n)=>new FinishClaimMutation(e,n,invalidWorker.Handle,activeClaim.Claim.Id,active.Card!.Id,done,active.Card.ContentState,"summary",["file:///private/data"]));
        Check(invalid.Outcome==Outcome.InvalidInput && f.Number("SELECT COUNT(*) FROM CardCompletions")==1,"unsafe links reject without a partial finish");
        var bound=Data(await app.ExecuteBoardAsync(principal,invalidWorker.Handle,new EditCardMutation(await app.IssueContextAsync(principal,invalidWorker.Handle,TimeSpan.FromDays(1)),Fixture.Nonce(),active.Card!.Id,"edited by original owner",null,active.Card.ContentState))).Card!;
        Check((await Call(app,invalidWorker,(e,n)=>new FinishClaimMutation(e,n,invalidWorker.Handle,activeClaim.Claim.Id,bound.Id,done,active.Card.ContentState))).Outcome==Outcome.StalePrecondition,"changed protected content invalidates cached finish revision");
        var sourceOrder=(await f.App.ReadColumnAsync(f.Owner,column.Id))!.Order;
        var destOrder=(await f.App.ReadColumnAsync(f.Owner,done))!.Order;
        var completedAgain=Data(await Call(app,invalidWorker,(e,n)=>new FinishClaimMutation(e,n,invalidWorker.Handle,activeClaim.Claim.Id,bound.Id,done,bound.ContentState,"summary only")));
        Check(completedAgain.Worker!.Completion!.Summary=="summary only" && completedAgain.Worker.Completion.Links.Length==0 && completedAgain.Columns!.Single(c=>c.Id==column.Id).Order.Counter==sourceOrder.Counter+1 && completedAgain.Columns!.Single(c=>c.Id==done).Order.Counter==destOrder.Counter+1,"summary-only finish atomically advances both column orders");
        async Task<HistoryEntry[]> Finished() => (await f.App.CardHistoryAsync(f.Owner,card.Id)).Entries.Where(h=>h.EventType=="card.finished").ToArray();
        Check((await Finished()).Single().Completion is {Summary:null,Links:["https://example.org/result"]} &&
            (await f.App.CardHistoryAsync(f.Owner,bound.Id)).Entries.Single(h=>h.EventType=="card.finished").Completion is {Summary:"summary only",Links:[]},
            "independent links and summaries remain attached to their own card history");
        // Simulate a legacy finish at the same millisecond with a random result ID.
        var legacy=$"""
            INSERT INTO CardCompletions SELECT lower(hex(randomblob(16))),CardId,PrincipalId,WorkerName,SessionInstanceId,'legacy','[]',At
            FROM CardCompletions WHERE CardId='{card.Id}' LIMIT 1;
            """;
        f.Sql(legacy + $"""
            INSERT INTO History(Generation,ChangeNumber,EventIndex,BoardId,ResourceId,ActorId,EventType,At,WorkerName,SessionInstanceId)
            SELECT Generation,99999,99,BoardId,ResourceId,ActorId,EventType,At,WorkerName,SessionInstanceId
            FROM History WHERE ResourceId='{card.Id}' AND EventType='card.finished';
            """);
        Check((await Finished()) is [{Completion.Summary:"legacy"},{Completion.Links:["https://example.org/result"]}],"legacy results do not displace an exact finish");
        f.Sql(legacy);
        Check((await Finished()) is [{Completion:null},{Completion.Links:["https://example.org/result"]}],"ambiguous legacy results are not attributed by timestamp");
    }
    static async Task TerminalRaces() {
        using var f=new Fixture();var app=App(f);var (board,column)=await f.Board();var principal=Principal(f);await Grant(f,principal,board.Id);
        var done=f.Text("SELECT Id FROM Columns WHERE Kind='Done'");
        for(var i=0;i<3;i++) {
            var card=await f.Card(board.Id,column.Id,"race "+i);var worker=(await Start(f,app,principal,"race-"+i)).Worker;
            var active=Data(await Next(app,worker,column.Id));var claim=active.Worker!.Claim!;var ctx=await app.IssueContextAsync(principal,worker.Handle,TimeSpan.FromDays(1));
            if(i==0) {
                var outcomes=await Race(()=>app.ExecuteAsync(principal,new RenewClaimMutation(ctx,Fixture.Nonce(),worker.Handle,claim.Claim.Id,claim.Claim.Lease)),()=>app.ExecuteAsync(principal,new FinishClaimMutation(ctx,Fixture.Nonce(),worker.Handle,claim.Claim.Id,card.Id,done,card.ContentState)));
                Check(outcomes[1].Outcome==Outcome.Success && outcomes[0].Outcome is Outcome.Success or Outcome.OwnershipLost && f.Text($"SELECT Status FROM Claims WHERE Id='{claim.Claim.Id}'")=="Finished","renew versus finish cannot resurrect the terminal claim");
            } else if(i==1) {
                var humanContext=await f.Context();
                var outcomes=await Race(()=>app.ExecuteAsync(f.Owner,new RecoverClaimMutation(humanContext,Fixture.Nonce(),claim.Claim.Id,claim.Claim.Lease,"recovery race")),()=>app.ExecuteAsync(principal,new FinishClaimMutation(ctx,Fixture.Nonce(),worker.Handle,claim.Claim.Id,card.Id,done,card.ContentState)));
                Check(outcomes.Count(r=>r.Outcome==Outcome.Success)==1 && outcomes.Count(r=>r.Outcome==Outcome.OwnershipLost)==1,"human recovery versus finish has exactly one terminal outcome");
                if(outcomes[0].Outcome==Outcome.Success) {
                    // Remove this released card from the next fixture iteration's candidate queue.
                    f.Sql($"UPDATE Cards SET ColumnId='{done}' WHERE Id='{card.Id}'");
                }
            } else {
                var end=new EndSessionMutation(ctx,Fixture.Nonce(),worker.Handle);
                var other=(await Start(f,app,principal,"after-end")).Worker;var otherContext=await app.IssueContextAsync(principal,other.Handle,TimeSpan.FromDays(1));
                var outcomes=await Race(()=>app.ExecuteAsync(principal,end),()=>app.ExecuteAsync(principal,new ClaimNextMutation(otherContext,Fixture.Nonce(),other.Handle,column.Id)));
                Check(outcomes[0].Outcome==Outcome.Success && outcomes[1].Outcome is Outcome.Success or Outcome.NoWork,"end versus reassignment releases only the original instance's claim");
                if(outcomes[1].Outcome==Outcome.NoWork) _=Data(await Next(app,other,column.Id));
                var replacementId=f.Text($"SELECT Id FROM Claims WHERE CardId='{card.Id}' AND Status='Live'");
                Check((await app.ExecuteAsync(principal,end)).Replayed && f.Text($"SELECT Id FROM Claims WHERE CardId='{card.Id}' AND Status='Live'")==replacementId,"old end replay cannot clear a replacement claim");
            }
        }
    }
    static async Task PermissionsAndActivity() {
        using var f=new Fixture();var app=App(f);var (board,column)=await f.Board();var principal=Principal(f);
        var grant=Data(await f.Command((e,n)=>new GrantBoardMutation(e,n,principal.PrincipalId,board.Id,BoardRole.Contributor,[column.Id]))).Grant!;
        var worker=(await Start(f,app,principal,"permission-proof")).Worker;var card=await f.Card(board.Id,column.Id);
        var acquisition=Data(await Next(app,worker,column.Id));var claim=acquisition.Worker!.Claim!;
        Check(claim.Claim.ExpiresAt==f.Clock.Utc+TimeSpan.FromMinutes(30) && acquisition.Worker.RenewAfterSeconds==300,"acquisition returns 30-minute lease and 5-minute renewal guidance");
        Check((await app.ReadClaimAsync(f.Owner,card.Id))?.Claim.Owner==worker.Session.Binding,"authorized claim query exposes actual owner and lease without exposing a handle");
        var context=await app.IssueContextAsync(principal,worker.Handle,TimeSpan.FromDays(1));
        var before=f.Number($"SELECT LastActivity FROM Sessions WHERE InstanceId='{worker.Session.InstanceId}'");
        f.Clock.Utc+=TimeSpan.FromMinutes(5);
        var stale=await app.ExecuteAsync(principal,new RenewClaimMutation(context,Fixture.Nonce(),worker.Handle,claim.Claim.Id,claim.Claim.Lease with { Domain=RevisionDomain.Metadata }));
        Check(stale.Outcome==Outcome.StalePrecondition && f.Number($"SELECT LastActivity FROM Sessions WHERE InstanceId='{worker.Session.InstanceId}'")==before,"rejected renewal does not refresh session activity");
        var done=f.Text("SELECT Id FROM Columns WHERE Kind='Done'");
        Check((await app.ExecuteAsync(principal,new FinishClaimMutation(context,Fixture.Nonce(),worker.Handle,claim.Claim.Id,card.Id,done,card.ContentState))).Outcome==Outcome.PermissionDenied,"finish checks destination-column permission atomically");
        var narrowed=Data(await f.Command((e,n)=>new GrantBoardMutation(e,n,principal.PrincipalId,board.Id,BoardRole.Reader,[column.Id],grant.Administration))).Grant!;
        Check((await app.ExecuteAsync(principal,new RenewClaimMutation(context,Fixture.Nonce(),worker.Handle,claim.Claim.Id,claim.Claim.Lease))).Outcome==Outcome.PermissionDenied && f.Number($"SELECT LeaseRevision FROM Claims WHERE Id='{claim.Claim.Id}'")==1,"revoked contributor grant immediately denies renewal without lease change");
        var adminContext=await f.Context();
        Check((await app.ExecuteAsync(principal,new RecoverClaimMutation(context,Fixture.Nonce(),claim.Claim.Id,claim.Claim.Lease,"not a human"))).Outcome==Outcome.PermissionDenied,"bot cannot invoke human-only recovery even with a correct current revision");
        var recovery=await app.ExecuteAsync(f.Owner,new RecoverClaimMutation(adminContext,Fixture.Nonce(),claim.Claim.Id,claim.Claim.Lease,"human recovery"));
        Check(recovery.Outcome==Outcome.Success && f.Number($"SELECT LastActivity FROM Sessions WHERE InstanceId='{worker.Session.InstanceId}'")==before,"human recovery does not refresh the affected worker's activity");
        _=Data(await f.Command((e,n)=>new GrantBoardMutation(e,n,principal.PrincipalId,board.Id,BoardRole.Contributor,null,narrowed.Administration)));
        claim=Data(await Next(app,worker,column.Id)).Worker!.Claim!;
        var originalExpiry=claim.Claim.ExpiresAt;
        for(var i=0;i<4;i++) {
            f.Clock.Utc+=TimeSpan.FromMinutes(20);
            claim=Data(await Call(app,worker,(e,n)=>new RenewClaimMutation(e,n,worker.Handle,claim.Claim.Id,claim.Claim.Lease))).Worker!.Claim!;
        }
        Check(claim.Claim.ExpiresAt>originalExpiry+TimeSpan.FromHours(1),"authorized live renewals have no absolute processing-time cap");
        var restarted=Reopen(f);
        var resumed=Data(await Call(restarted,worker,(e,n)=>new ResumeSessionMutation(e,n,worker.Handle))).Worker!;
        Check(resumed.Claim!.Claim.Id==claim.Claim.Id && resumed.Session!.InstanceId==worker.Session.InstanceId,"reconnected application resumes original handle/defaults/live claim");
    }
    static async Task CapabilityGrants() {
        using var f=new Fixture();var app=App(f);var (board,column)=await f.Board();var principal=Principal(f);
        var doing=f.Text("SELECT Id FROM Columns WHERE Kind='Intermediate'");
        var grant=Data(await f.Command((e,n)=>new GrantBoardMutation(e,n,principal.PrincipalId,board.Id,BoardRole.Contributor,null,ClaimSources:new(false,[column.Id]),MoveDestinations:new(false,[doing])))).Grant!;
        var card=await f.Card(board.Id,column.Id);var worker=(await Start(f,app,principal,"capabilities")).Worker;
        Check((await Next(app,worker,doing)).Outcome==Outcome.PermissionDenied,"destination-only column never grants claim-source permission");
        var context=await app.IssueContextAsync(principal,worker.Handle,TimeSpan.FromDays(1));
        Check((await app.ExecuteBoardAsync(principal,worker.Handle,new CreateCardMutation(context,Fixture.Nonce(),board.Id,column.Id,"forbidden create"))).Outcome==Outcome.PermissionDenied,"agent creation checks destination grants even for Ready");
        Check((await app.ExecuteBoardAsync(principal,worker.Handle,new CreateCardMutation(context,Fixture.Nonce(),board.Id,doing,"allowed create"))).Outcome==Outcome.Success,"destination grant permits creation without a claim-source grant");
        var rework=Guid.NewGuid().ToString("N");f.Sql($"INSERT INTO Columns(Id,BoardId,Name,Kind) VALUES('{rework}','{board.Id}','Rework','Intermediate')");
        Check((await Next(app,worker,rework)).Outcome==Outcome.PermissionDenied,"new column does not expand a selected claim-source allowlist");
        grant=Data(await f.Command((e,n)=>new GrantBoardMutation(e,n,principal.PrincipalId,board.Id,BoardRole.Contributor,null,grant.Administration,ClaimSources:new(false,[column.Id,rework])))).Grant!;
        Check(grant.MoveDestinations!.SequenceEqual(new[]{doing}),"omitted capability update preserves the existing narrow destination grant");
        var claim=Data(await Next(app,worker,column.Id)).Worker!.Claim!;
        var released=Data(await Call(app,worker,(e,n)=>new ReleaseClaimMutation(e,n,worker.Handle,claim.Claim.Id,claim.Claim.Lease)));
        Check(released.Card!.ColumnId==column.Id,"in-place release needs no move-to-Ready destination grant");
        claim=Data(await Next(app,worker,column.Id)).Worker!.Claim!;
        Check((await Call(app,worker,(e,n)=>new FinishClaimMutation(e,n,worker.Handle,claim.Claim.Id,card.Id,rework,card.ContentState))).Outcome==Outcome.PermissionDenied,"source-only column never grants move-destination permission");
        Check((await Call(app,worker,(e,n)=>new FinishClaimMutation(e,n,worker.Handle,claim.Claim.Id,card.Id,doing,card.ContentState))).Outcome==Outcome.Success,"independently permitted destination accepts atomic finish");
        grant=Data(await f.Command((e,n)=>new GrantBoardMutation(e,n,principal.PrincipalId,board.Id,BoardRole.Contributor,null,grant.Administration,ClaimSources:new(false,[])))).Grant!;
        Check((await Next(app,worker,column.Id)).Outcome==Outcome.PermissionDenied,"empty selected claim-source grant permits no claims");
        _=Data(await f.Command((e,n)=>new GrantBoardMutation(e,n,principal.PrincipalId,board.Id,BoardRole.Contributor,null,grant.Administration,MoveDestinations:new(true,[]))));
        Check((await app.ExecuteBoardAsync(principal,worker.Handle,new CreateCardMutation(context,Fixture.Nonce(),board.Id,column.Id,"explicit all destination"))).Outcome==Outcome.Success,"explicit all destination mode remains independent of empty claim sources");
    }
    static async Task ClockAndIdlePolicy() {
        using var f=new Fixture();var app=App(f,new WorkerPolicy { IdleTimeout=TimeSpan.FromMinutes(1) });var principal=Principal(f);
        var worker=(await Start(f,app,principal,"clock",retention:TimeSpan.FromDays(7))).Worker;
        var context=await app.IssueContextAsync(principal,worker.Handle,TimeSpan.FromDays(7));var initial=f.Clock.Utc;
        f.Clock.Utc=initial+TimeSpan.FromMinutes(2);var denied=false;
        try { await app.IssueContextAsync(principal,worker.Handle,TimeSpan.FromDays(7)); } catch(UnauthorizedAccessException) { denied=true; }
        f.Clock.Utc=initial+TimeSpan.FromSeconds(30);
        Check(denied && (await app.ExecuteAsync(principal,new ResumeSessionMutation(context,Fixture.Nonce(),worker.Handle))).Outcome==Outcome.Contention,"denied idle context issuance durably records time and blocks clock-rollback revival");
        f.Clock.Utc=initial+TimeSpan.FromMinutes(2);
        var longer=App(f,new WorkerPolicy { IdleTimeout=TimeSpan.FromHours(1) });
        Check((await longer.ExecuteAsync(principal,new ResumeSessionMutation(context,Fixture.Nonce(),worker.Handle))).Outcome==Outcome.SessionEnded,"increasing configured idle timeout cannot revive an existing expired session before cleanup");
        var newer=(await Start(f,longer,principal,"new-window")).Worker;
        Check(newer.Session.IdleTimeoutMilliseconds==(long)TimeSpan.FromHours(1).TotalMilliseconds,"new sessions adopt the new configured idle window");
        var (board,column)=await f.Board();await Grant(f,principal,board.Id);
        var newContext=await longer.IssueContextAsync(principal,newer.Handle,TimeSpan.FromDays(1));var before=f.Counts();f.Clock.Utc+=TimeSpan.FromSeconds(30);
        var empty=new ClaimNextMutation(newContext,Fixture.Nonce(),newer.Handle,column.Id);var result=await longer.ExecuteAsync(principal,empty);
        var activity=f.Number($"SELECT LastActivity FROM Sessions WHERE InstanceId='{newer.Session.InstanceId}'");
        Check(result.Outcome==Outcome.NoWork && f.Counts().Sequence==before.Sequence+1 && f.Counts().History==before.History && activity==f.Clock.Utc.ToUnixTimeMilliseconds(),"fresh no-work that updates activity receives one global change without card history");
        f.Clock.Utc+=TimeSpan.FromSeconds(30);var seq=f.Counts().Sequence;
        Check((await longer.ExecuteAsync(principal,empty)).Replayed && f.Counts().Sequence==seq && f.Number($"SELECT LastActivity FROM Sessions WHERE InstanceId='{newer.Session.InstanceId}'")==activity,"pure replay advances neither activity nor the application change sequence");
    }
    static async Task ReplayProtection() {
        using var f=new Fixture();var app=App(f);var principal=Principal(f);
        var a=await Start(f,app,principal,"cipher-A");var b=await Start(f,app,principal,"cipher-B");
        string Scope(Worker worker)=>MutationPipeline.Scope(new Actor(principal.PrincipalId,false,null,new(principal.PrincipalId,worker.Session.NormalizedName,Guid.Empty)));
        string Read(string scope) { using var c=f.Open();using var q=c.CreateCommand();q.CommandText="SELECT Result FROM OperationResults WHERE Scope=$scope";q.Parameters.AddWithValue("$scope",scope);return (string)q.ExecuteScalar()!; }
        void Replace(string scope,string value) { using var c=f.Open();using var q=c.CreateCommand();q.CommandText="UPDATE OperationResults SET Result=$result WHERE Scope=$scope";q.Parameters.AddWithValue("$scope",scope);q.Parameters.AddWithValue("$result",value);q.ExecuteNonQuery(); }
        var originalA=Read(Scope(a.Worker));var originalB=Read(Scope(b.Worker));var count=f.Counts();
        // Privileged fixture-only corruption; ordinary application updates remain forbidden.
        f.Sql("DROP TRIGGER ResultNoUpdate");Replace(Scope(b.Worker),originalA);
        var swapped=false;try { await app.ExecuteAsync(principal,b.Request); } catch(CryptographicException) { swapped=true; }
        Replace(Scope(b.Worker),originalB);
        var sealedResult=JsonSerializer.Deserialize<CommandResult>(originalA)!;var parts=sealedResult.Payload!.Split('.');var cipher=Convert.FromBase64String(parts[4]);cipher[0]^=1;parts[4]=Convert.ToBase64String(cipher);
        Replace(Scope(a.Worker),JsonSerializer.Serialize(sealedResult with { Payload=string.Join('.',parts) }));
        var tampered=false;try { await app.ExecuteAsync(principal,a.Request); } catch(CryptographicException) { tampered=true; }
        Check(swapped && tampered && f.Counts()==count && f.Number("SELECT COUNT(*) FROM Sessions")==2,"authenticated payload protection rejects cross-operation swaps and ciphertext tampering without re-execution");
    }
    static async Task ExpiryAndCleanup() {
        using var f=new Fixture();var app=App(f,new WorkerPolicy { IdleTimeout=TimeSpan.FromMinutes(1) });var (board,column)=await f.Board();var principal=Principal(f);await Grant(f,principal,board.Id);var card=await f.Card(board.Id,column.Id);
        var owner=await Start(f,app,principal,"live-owner",retention:TimeSpan.FromDays(7));var idle=await Start(f,app,principal,"idle",retention:TimeSpan.FromDays(7));
        var claimed=Data(await Next(app,owner.Worker,column.Id));var claim=claimed.Worker!.Claim!;
        var oldContext=await app.IssueContextAsync(principal,owner.Worker.Handle,TimeSpan.FromDays(7));f.Clock.Utc+=TimeSpan.FromMinutes(2);
        var report=await app.CleanupAsync();
        Check(report.ExpiredSessions==1 && f.Text($"SELECT Status FROM Sessions WHERE InstanceId='{owner.Worker.Session.InstanceId}'")=="Active","idle cleanup never expires a live-lease owner");
        var replay=await app.ExecuteAsync(principal,idle.Request);
        Check(replay.Replayed && Data(replay).Worker!.Session!.Status=="Expired","start replay reports expired idle session without reactivation");
        var reused=(await Start(f,app,principal,"IDLE")).Worker;
        Check(reused.Session.InstanceId!=idle.Worker.Session.InstanceId,"expired name reuse creates fresh ownership identity");
        f.Clock.Utc=claim.Claim.ExpiresAt;
        Check((await app.ExecuteAsync(principal,new RenewClaimMutation(oldContext,Fixture.Nonce(),owner.Worker.Handle,claim.Claim.Id,claim.Claim.Lease))).Outcome is Outcome.OwnershipLost or Outcome.SessionEnded,"exact lease expiry cannot renew or revive ownership");
        await app.CleanupAsync();
        var replacement=(await Start(f,app,principal,"replacement")).Worker;var newClaim=Data(await Next(app,replacement,column.Id)).Worker!.Claim!;
        Check(newClaim.Claim.Id!=claim.Claim.Id && newClaim.Claim.Owner.SessionInstance!=claim.Claim.Owner.SessionInstance,"expired work can be assigned only as a new claim/instance");
        Check((await app.ExecuteAsync(principal,new ReleaseClaimMutation(oldContext,Fixture.Nonce(),owner.Worker.Handle,claim.Claim.Id,claim.Claim.Lease))).Outcome is Outcome.OwnershipLost or Outcome.SessionEnded,"old handle cannot release replacement work");
        var sequence=f.Counts().Sequence;
        await app.CleanupAsync();Check(f.Counts().Sequence==sequence,"cleanup with no lifecycle changes is a no-op");
    }
    static async Task OpportunisticExpiry() {
        using var f=new Fixture();var app=App(f);var (board,column)=await f.Board();var principal=Principal(f);await Grant(f,principal,board.Id);var card=await f.Card(board.Id,column.Id);
        var original=(await Start(f,app,principal,"expired-owner")).Worker;var waiter=(await Start(f,app,principal,"waiting")).Worker;
        var claim=Data(await Next(app,original,column.Id)).Worker!.Claim!;
        var oldContext=await app.IssueContextAsync(principal,original.Handle,TimeSpan.FromDays(1));f.Clock.Utc=claim.Claim.ExpiresAt;
        Check((await app.ExecuteAsync(principal,new RenewClaimMutation(oldContext,Fixture.Nonce(),original.Handle,claim.Claim.Id,claim.Claim.Lease))).Outcome==Outcome.OwnershipLost,"default-policy exact expiry rejects renewal even before cleanup");
        var waiterContext=await app.IssueContextAsync(principal,waiter.Handle,TimeSpan.FromDays(1));
        var before=f.Counts();var reassigned=Data(await app.ExecuteAsync(principal,new ClaimNextMutation(waiterContext,Fixture.Nonce(),waiter.Handle,column.Id)));
        Check(reassigned.Card!.Id==card.Id && reassigned.Worker!.Claim!.Claim.Id!=claim.Claim.Id && f.Counts().Sequence==before.Sequence+1 && f.Counts().History==before.History+2,"claim-next retires expired ownership and acquires work atomically without a cleanup prerequisite");
        _=Data(await app.ExecuteAsync(principal,new EndSessionMutation(oldContext,Fixture.Nonce(),original.Handle)));
        Check(f.Text($"SELECT Status FROM Claims WHERE Id='{reassigned.Worker!.Claim!.Claim.Id}'")=="Live","ending expired original instance never clears reassigned ownership");
    }
    static async Task AtomicFailures() {
        using var f=new Fixture();var app=App(f);var (board,column)=await f.Board();var principal=Principal(f);await Grant(f,principal,board.Id);var card=await f.Card(board.Id,column.Id);var worker=(await Start(f,app,principal,"atomic")).Worker;
        var active=Data(await Next(app,worker,column.Id));var claim=active.Worker!.Claim!;var done=f.Text("SELECT Id FROM Columns WHERE Kind='Done'");
        var finish=new FinishClaimMutation(await app.IssueContextAsync(principal,worker.Handle,TimeSpan.FromDays(1)),Fixture.Nonce(),worker.Handle,claim.Claim.Id,card.Id,done,card.ContentState,"atomic result",["https://example.org/result"]);
        var before=f.Counts();f.Sql("CREATE TRIGGER FinishFault BEFORE INSERT ON OperationResults BEGIN SELECT RAISE(ABORT,'finish proof failure'); END");
        var failed=false;try { await app.ExecuteAsync(principal,finish); } catch(SqliteException) { failed=true; }
        f.Sql("DROP TRIGGER FinishFault");
        Check(failed && f.Counts()==before && f.Number("SELECT COUNT(*) FROM CardCompletions")==0 && f.Text($"SELECT Status FROM Claims WHERE Id='{claim.Claim.Id}'")=="Live" && (await f.App.ReadCardAsync(f.Owner,card.Id))!.ColumnId==column.Id,"finish failure rolls back move/order/claim/completion/history/result together");
        Check((await app.ExecuteAsync(principal,finish)).Outcome==Outcome.Success,"rolled-back finish retries without duplicated effects");
        var current=(await f.App.ReadCardAsync(f.Owner,card.Id))!;
        var ctx=await f.Context();before=f.Counts();
        var rejection=await f.Pipeline.ExecuteAsync(f.Owner,ctx,Fixture.Nonce(),"proof.late-reject.v1","{}",tx=>Outcome.Success,tx=> {
            _=tx.WriteTags(current,["must rollback"],current.Metadata);return new(Outcome.InvalidInput);
        });
        Check(rejection.Outcome==Outcome.InvalidInput && f.Counts()==before && (await f.App.ReadCardAsync(f.Owner,card.Id))!.Metadata==current.Metadata,"policy rejection rolls back preliminary writes using a real savepoint");
        var lockedContext=await app.IssueContextAsync(principal,worker.Handle,TimeSpan.FromDays(1));
        using var connection=f.Open();using var blocker=connection.BeginTransaction(deferred:false);
        var blocked=await app.ExecuteAsync(principal,new ClaimNextMutation(lockedContext,Fixture.Nonce(),worker.Handle,column.Id));
        Check(blocked.Outcome==Outcome.Contention,"claim polling under exhausted real lock contention never returns false no-work");
        blocker.Rollback();
    }
}
