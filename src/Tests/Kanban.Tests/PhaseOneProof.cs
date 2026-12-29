using Kanban.Application;
using Kanban.Storage.Sqlite;
using Microsoft.Data.Sqlite;
using System.Security.Cryptography;
using System.Text.Json;

internal static class PhaseOneProof {
    static void Check(bool value, string name) { if (!value) throw new Exception(name); Console.WriteLine("PASS SQLite " + name); }
    static MutationData Data(CommandResult result) {
        if (result.Outcome != Outcome.Success) throw new Exception("Expected success, got " + result.Outcome);
        return JsonSerializer.Deserialize<MutationData>(result.Payload!)!;
    }
    static async Task<CommandResult[]> Race(Func<Task<CommandResult>> first, Func<Task<CommandResult>> second) {
        using var barrier = new Barrier(2);
        Task<CommandResult> Start(Func<Task<CommandResult>> action) => Task.Run(async () => { if (!barrier.SignalAndWait(TimeSpan.FromSeconds(10))) throw new TimeoutException(); return await action(); });
        return await Task.WhenAll(Start(first), Start(second));
    }
    public static async Task RunAsync() {
        foreach (var (_, run) in Suites()) await run();
    }
    public static (string Name, Func<Task> Run)[] Suites() => [
        ("sqlite-revisions", RevisionsAndRaces),
        ("sqlite-atomic-replay", AtomicFailureAndReplay),
        ("sqlite-permissions-claims", PermissionsAndClaims),
        ("sqlite-worker-scope", WorkerScopeProof),
        ("sqlite-expiry-restart", ExpiryAndRestart),
        ("sqlite-ordering-history", OrderingAndHistory),
        ("sqlite-contention", Contention)
    ];
    static async Task RevisionsAndRaces() {
        using var f = new Fixture(); Console.WriteLine("SQLite engine: " + f.Text("SELECT sqlite_version()")); var (board, column) = await f.Board(); var card = await f.Card(board.Id, column.Id);
        var context = await f.Context();
        var a = new EditCardMutation(context, Fixture.Nonce(), card.Id, "winner A", null, card.ContentState);
        var b = new EditCardMutation(context, Fixture.Nonce(), card.Id, "winner B", null, card.ContentState);
        var second = f.NewApplication(); var sequence = f.Number("SELECT ChangeSequence FROM Installation");
        var results = await Race(() => f.App.ExecuteAsync(f.Owner, a), () => second.ExecuteAsync(f.Owner, b));
        Check(results.Count(r => r.Outcome == Outcome.Success) == 1 && results.Count(r => r.Outcome == Outcome.StalePrecondition) == 1, "independent-connection same-revision race has exactly one winner");
        var current = (await f.App.ReadCardAsync(f.Owner, card.Id))!;
        Check(current.ContentState.Counter == card.ContentState.Counter + 1 && f.Number("SELECT ChangeSequence FROM Installation") == sequence + 1, "no lost update or duplicate journal change");
        foreach (var expected in new Revision?[] { null, current.Metadata, current.ContentState with { Generation = Guid.NewGuid() }, current.ContentState with { ResourceId = "another" }, card.ContentState }) {
            var before = f.Counts();
            var rejected = await f.Command((e,n) => new EditCardMutation(e,n,card.Id,"must not write",null,expected,"explicit Admin override"));
            Check(rejected.Outcome == (expected is null ? Outcome.MissingPrecondition : Outcome.StalePrecondition) && f.Counts() == before, "Admin cannot bypass missing/domain/resource/generation/stale revision");
        }
        var tagged = Data(await f.Command((e,n) => new TagCardMutation(e,n,card.Id,[" work ","WORK","Other"],current.Metadata))).Card!;
        Check(tagged.ContentState == current.ContentState && tagged.Metadata.Counter == current.Metadata.Counter + 1 && tagged.Tags.SequenceEqual(new[]{"OTHER","WORK"}), "metadata edit preserves content revision and normalizes tags");
        var edited = Data(await f.Command((e,n) => new EditCardMutation(e,n,card.Id,"content after tags",null,current.ContentState))).Card!;
        Check(edited.Metadata == tagged.Metadata, "content mutation preserves metadata revision");
        Check(RevisionCodec.Decode(RevisionCodec.Encode(edited.ContentState)) == edited.ContentState && RevisionCodec.Decode("*") is null && RevisionCodec.Decode("W/\"token\"") is null, "opaque revision codec rejects unconditional/weak inputs");
        var beforeNoop = f.Number("SELECT ChangeSequence FROM Installation");
        var noop = await f.Command((e,n)=>new EditCardMutation(e,n,card.Id,edited.Title,edited.Description,edited.ContentState));
        Check(noop.Outcome==Outcome.Success && f.Number("SELECT ChangeSequence FROM Installation")==beforeNoop, "successful no-op records result without advancing sequence");
        var raceContext=await f.Context();
        var independent=await Race(
            ()=>f.App.ExecuteAsync(f.Owner,new EditCardMutation(raceContext,Fixture.Nonce(),card.Id,"parallel content",null,edited.ContentState)),
            ()=>f.NewApplication().ExecuteAsync(f.Owner,new TagCardMutation(raceContext,Fixture.Nonce(),card.Id,["parallel"],edited.Metadata)));
        var combined=(await f.App.ReadCardAsync(f.Owner,card.Id))!;
        Check(independent.All(r=>r.Outcome==Outcome.Success) && combined.Title=="parallel content" && combined.Tags.SequenceEqual(new[]{"PARALLEL"}),"concurrent independent revision domains both commit without overwriting each other");
    }
    static async Task AtomicFailureAndReplay() {
        using var f = new Fixture(); var (board, column)=await f.Board(); var card=await f.Card(board.Id,column.Id);
        foreach(var table in new[]{"History","OperationResults"}) {
            var context=await f.Context(); var request=new EditCardMutation(context,Fixture.Nonce(),card.Id,"after "+table,null,card.ContentState);
            var before=f.Counts();
            f.Sql($"CREATE TRIGGER ProofFailure BEFORE INSERT ON {table} BEGIN SELECT RAISE(ABORT,'proof injected failure'); END;");
            var failed=false;
            try { await f.App.ExecuteAsync(f.Owner,request); } catch(SqliteException) { failed=true; }
            f.Sql("DROP TRIGGER ProofFailure");
            Check(failed && f.Counts()==before && (await f.App.ReadCardAsync(f.Owner,card.Id))!.ContentState==card.ContentState,"failure before "+table+" rolls back state/history/audit/result/sequence");
            card=Data(await f.App.ExecuteAsync(f.Owner,request)).Card!;
            Check(card.Title=="after "+table,"rolled-back operation identity can succeed after fault removed");
        }
        var envelope=await f.Context(); var command=new EditCardMutation(envelope,Fixture.Nonce(),card.Id,"execute once",null,card.ContentState);
        var second=f.NewApplication(); var baseline=f.Counts();
        var results=await Race(()=>f.App.ExecuteAsync(f.Owner,command),()=>second.ExecuteAsync(f.Owner,command));
        Check(results.All(r=>r.Outcome==Outcome.Success) && results.Count(r=>r.Replayed)==1 && results[0].Payload==results[1].Payload && results[0].RetainUntil==results[1].RetainUntil,"identical concurrent operation commits once and replays historical result");
        Check(f.Counts()==(baseline.Sequence+1,baseline.History+1,baseline.Audit+1,baseline.Results+1),"replay does not duplicate any transactional record");
        var changed=await f.App.ExecuteAsync(f.Owner,command with { Title="changed input" });
        Check(changed.Outcome==Outcome.OperationConflict,"same identity with changed canonical inputs conflicts");
        var historical=await f.App.ExecuteAsync(f.Owner,command);
        Check(historical.Replayed && Data(historical).Card!.ContentState==Data(results[0]).Card!.ContentState,"replay succeeds even when its original expected revision is now stale");
        var destination=f.Text("SELECT Id FROM Columns WHERE Kind='Intermediate'");
        f.Sql($"UPDATE Cards SET ColumnId='{destination}',ContentRevision=ContentRevision+1 WHERE Id='{card.Id}'");
        Check((await f.App.ExecuteAsync(f.Owner,command)).Replayed,"historical result remains readable after current card location changes");
        var workContext=await f.Context(); var nonce=Fixture.Nonce(); var beforeNoWork=f.Number("SELECT ChangeSequence FROM Installation");
        Task<CommandResult> NoWork()=>f.Pipeline.ExecuteAsync(f.Owner,workContext,nonce,"proof.no-work.v1","{}",tx=>tx.CanAccess(f.Owner,new(board.Id),BoardRole.Reader)?Outcome.Success:Outcome.PermissionDenied,tx=>new(Outcome.NoWork, Access:[new(board.Id)]));
        var empty=await NoWork(); var again=await NoWork();
        Check(empty.Outcome==Outcome.NoWork && again.Replayed && again.Outcome==Outcome.NoWork && f.Number("SELECT ChangeSequence FROM Installation")==beforeNoWork,"shared pipeline atomically retains successful no-work without a journal change");
        var otherOperation=await f.Pipeline.ExecuteAsync(f.Owner,workContext,nonce,"proof.other.v1","{}",tx=>Outcome.Success,tx=>new(Outcome.NoWork));
        Check(otherOperation.Outcome==Outcome.OperationConflict,"same-shaped requests with different operation names cannot replay each other");
        foreach(var table in new[]{"History","Audit"}) {
            var rejected=false; try { f.Sql($"DELETE FROM {table}"); } catch(SqliteException) { rejected=true; }
            Check(rejected,"immutable "+table+" cannot be deleted");
        }
        var early=false; try { f.Sql("DELETE FROM OperationResults"); } catch(SqliteException) { early=true; }
        Check(early,"database retention guard prevents early result deletion");
    }
    static async Task PermissionsAndClaims() {
        using var f=new Fixture(); var (board,column)=await f.Board(); var card=await f.Card(board.Id,column.Id);
        var alice=new Actor("alice",true,"alice-session"); f.Identity("alice");
        Check(await f.App.ReadCardAsync(alice,card.Id) is null,"new identity has no implicit private-board access");
        var grant=Data(await f.Command((e,n)=>new GrantBoardMutation(e,n,"alice",board.Id,BoardRole.Contributor,null))).Grant!;
        var aliceContext=await f.Context(alice); var tag=new TagCardMutation(aliceContext,Fixture.Nonce(),card.Id,["alice"],card.Metadata);
        var success=await f.App.ExecuteAsync(alice,tag); Check(success.Outcome==Outcome.Success,"board Contributor grant permits metadata mutation");
        var current=(await f.App.ReadCardAsync(alice,card.Id))!;
        Check((await f.App.ExecuteAsync(alice,new EditCardMutation(aliceContext,Fixture.Nonce(),card.Id,"human without claim",null,current.ContentState))).Outcome==Outcome.Success,"human Contributor can edit unclaimed card directly");
        await f.Command((e,n)=>new GrantBoardMutation(e,n,"alice",board.Id,BoardRole.Reader,null,grant.Administration));
        Check((await f.App.ExecuteAsync(alice,tag)).Outcome==Outcome.PermissionDenied,"current authorization is checked before replay");
        f.Sql($"UPDATE BoardGrants SET AllColumns=0 WHERE PrincipalId='alice' AND BoardId='{board.Id}'; INSERT INTO ColumnGrants VALUES('alice','{board.Id}','{column.Id}')");
        var otherColumn=f.Text("SELECT Id FROM Columns WHERE Kind='Intermediate'");
        var hidden=await f.Card(board.Id,otherColumn,"restricted column card");
        Check((await f.App.ReadCardAsync(alice,hidden.Id))?.Id==hidden.Id,"legacy human state selections do not restrict board Readers");
        Check((await f.App.HistoryAsync(alice,board.Id)).Any(h=>h.ResourceId==hidden.Id),"board Reader can read history across states");
        f.Sql($"UPDATE Cards SET Deleted=1 WHERE Id='{card.Id}'");
        Check((await f.App.HistoryAsync(alice,board.Id)).All(h=>h.ResourceId!=card.Id) && (await f.App.HistoryAsync(f.Owner,board.Id)).Any(h=>h.ResourceId==card.Id),"deleted-card history is visible only to direct human Admin");
        Check(await f.App.ReadCardAsync(f.Owner,card.Id) is null && (await f.App.ReadCardAsync(f.Owner,card.Id,includeDeleted:true))?.Deleted==true && await f.App.ReadCardAsync(alice,card.Id,includeDeleted:true) is null,"normal direct reads hide deleted cards; explicit deleted reads require human Admin");
        f.Sql($"UPDATE Cards SET Deleted=0 WHERE Id='{card.Id}'");
        f.Sql("UPDATE Identities SET Enabled=0 WHERE Id='alice'");
        Check(await f.App.ReadCardAsync(alice,card.Id) is null && (await f.App.ExecuteAsync(alice,tag)).Outcome==Outcome.PermissionDenied,"disabled principal cannot read or replay");
        var botBinding=new WorkerBinding("worker","QUALITY-1",Guid.NewGuid()); var bot=new Actor("worker",false,null,botBinding); f.Identity("worker");
        f.Session(botBinding);
        var botContext=await f.Context(bot);
        Check((await f.App.ExecuteAsync(bot,new CreateBoardMutation(botContext,Fixture.Nonce(),"forbidden"))).Outcome==Outcome.PermissionDenied,"bot cannot create a board through human Admin policy");
        await f.Command((e,n)=>new GrantBoardMutation(e,n,"worker",board.Id,BoardRole.Contributor,null));
        current=(await f.App.ReadCardAsync(f.Owner,card.Id))!;
        Check((await f.App.ExecuteAsync(bot,new EditCardMutation(botContext,Fixture.Nonce(),card.Id,"unclaimed bot edit",null,current.ContentState))).Outcome==Outcome.OwnershipLost,"bot Contributor still needs original live claim for protected edit");
        var claim=f.Claim(botBinding,card.Id);
        f.Sql("UPDATE Claims SET LeaseRevision=LeaseRevision+1");
        claim=claim with { Lease=claim.Lease with { Counter=2 } };
        var afterHeartbeat=await f.App.ExecuteAsync(bot,new EditCardMutation(botContext,Fixture.Nonce(),card.Id,"original owner after heartbeat",null,current.ContentState));
        current=Data(afterHeartbeat).Card!;
        Check(current.Metadata==card.Metadata with { Counter=card.Metadata.Counter+1 },"lease revision changes do not invalidate owning worker content precondition");
        var baseline=f.Counts();
        var stale=await f.Command((e,n)=>new EditCardMutation(e,n,card.Id,"Admin stale claim",null,current.ContentState,"required recovery reason",claim.Lease with { Counter=1 }));
        Check(stale.Outcome==Outcome.StalePrecondition && f.Counts()==baseline,"stale Admin lease cannot clear current claim");
        var overrideResult=await f.Command((e,n)=>new EditCardMutation(e,n,card.Id,"Admin override",null,current.ContentState,"operator correction",claim.Lease));
        Check(overrideResult.Outcome==Outcome.Success && f.Number("SELECT COUNT(*) FROM Claims WHERE Status='Live'")==0 && f.Counts().Sequence==baseline.Sequence+1 && f.Counts().History==baseline.History+2,"human override atomically invalidates claim and appends two indexed events in one change");
        Check((await f.App.HistoryAsync(f.Owner,board.Id)).Any(h=>h.EventType=="claim.overridden" && h.Reason=="operator correction"),"override reason is stored as immutable event data separate from event type");
        var after=Data(overrideResult).Card!;
        var afterCounts=f.Counts();
        var ended=await f.Command((e,n)=>new EditCardMutation(e,n,card.Id,"must not change",null,
            after.ContentState,"claim ended",claim.Lease));
        Check(ended.Outcome==Outcome.StalePrecondition && f.Counts()==afterCounts,
            "a previously observed lease cannot authorize an override after the claim ends");
        Check((await f.App.ExecuteAsync(bot,new EditCardMutation(botContext,Fixture.Nonce(),card.Id,"old owner",null,after.ContentState))).Outcome==Outcome.OwnershipLost,"recovered original worker cannot edit work");
        // Shared credentials never inherit direct-human owner's installation-wide authority.
        var ownerBot=new Actor("owner",false,null,new("owner","BOT",Guid.NewGuid())); f.Session(ownerBot.Worker!);
        var ownerBotContext=await f.Context(ownerBot);
        Check((await f.App.ExecuteAsync(ownerBot,new CreateCardMutation(ownerBotContext,Fixture.Nonce(),board.Id,column.Id,"forbidden"))).Outcome==Outcome.PermissionDenied,"owner principal used as bot does not inherit human global access");
    }
    static async Task WorkerScopeProof() {
        using var f=new Fixture(); var (board,column)=await f.Board(); var card=await f.Card(board.Id,column.Id);
        f.Identity("shared-worker"); var binding=new WorkerBinding("shared-worker","BUILD-1",Guid.NewGuid()); f.Session(binding);
        var actor=new Actor(binding.PrincipalId,false,null,binding);
        await f.Command((e,n)=>new GrantBoardMutation(e,n,binding.PrincipalId,board.Id,BoardRole.Contributor,null));
        var context=await f.Context(actor); var command=new TagCardMutation(context,Fixture.Nonce(),card.Id,["build"],card.Metadata);
        var result=await f.App.ExecuteAsync(actor,command);
        var refreshed=new Actor(binding.PrincipalId,false,null,binding);
        Check(result.Outcome==Outcome.Success && (await f.App.ExecuteAsync(refreshed,command)).Replayed,"worker retry scope survives authentication-context refresh for the same session instance");
        f.Sql($"UPDATE Sessions SET Status='Ended' WHERE InstanceId='{binding.SessionInstance}'");
        var replacement=binding with { SessionInstance=Guid.NewGuid() }; f.Session(replacement);
        Check((await f.App.ExecuteAsync(new Actor(binding.PrincipalId,false,null,replacement),command)).Outcome==Outcome.OperationConflict,"reused worker name cannot replay another session instance's canonical operation");
        var latest=(await f.App.ReadCardAsync(f.Owner,card.Id))!;
        Check((await f.App.ExecuteAsync(actor,command with { OperationNonce=Fixture.Nonce(), ExpectedMetadata=latest.Metadata })).Outcome==Outcome.SessionEnded,"ended worker cannot use a still-valid context for fresh mutations");
        Check((await f.App.ExecuteAsync(actor,command)).Replayed,"ended original session can retrieve historical result without reactivation");
        Check(f.Number("SELECT COUNT(*) FROM Sessions WHERE Status='Active'")==1,"historical replay leaves replacement session unchanged");
    }
    static async Task ExpiryAndRestart() {
        using var f=new Fixture(); var (board,column)=await f.Board(); var card=await f.Card(board.Id,column.Id);
        var initialContext=await f.Context();
        var futureEnvelopeClock=new ProofClock { Utc=f.Clock.Utc+TimeSpan.FromDays(2) };
        var ring=OperationKeys.LoadOrCreate(Path.Combine(Path.GetDirectoryName(f.Database)!,"keys"));
        var snapshotPipeline=new MutationPipeline(f.Store.Transactions,new(ring.Keys,ring.ActiveKey,futureEnvelopeClock));
        var snapshotApp=new BoardApplication(f.Store.Transactions,snapshotPipeline);
        var snapshotResult=await snapshotApp.ExecuteAsync(f.Owner,new EditCardMutation(initialContext,Fixture.Nonce(),card.Id,"transaction time",null,card.ContentState));
        Check(snapshotResult.Outcome==Outcome.Success,"envelope validation uses persisted transaction instant, not a second forward-jumped clock observation");
        card=Data(snapshotResult).Card!;
        var context=await f.Context(); var command=new EditCardMutation(context,Fixture.Nonce(),card.Id,"retained",null,card.ContentState);
        var result=await f.App.ExecuteAsync(f.Owner,command); var deadline=result.RetainUntil!.Value;
        f.Clock.Utc+=TimeSpan.FromHours(1);
        _=await f.Pipeline.IssueAsync(f.Owner,TimeSpan.FromMinutes(1));
        await f.Store.Transactions.TransactAsync(tx=>tx.PurgeExpiredResults());
        var restarted=f.NewApplication(); var replay=await restarted.ExecuteAsync(f.Owner,command);
        Check(replay.Replayed && replay.RetainUntil==deadline,"file-backed key ring and original result deadline survive provider restart and retention decrease");
        var sequence=f.Number("SELECT ChangeSequence FROM Installation");
        f.Clock.Utc=deadline;
        await f.Store.Transactions.TransactAsync(tx=>tx.PurgeExpiredResults());
        Check(f.Number("SELECT COUNT(*) FROM OperationResults")==0,"cleanup purges only at original deadlines");
        var expired=await restarted.ExecuteAsync(f.Owner,command);
        Check(expired.Outcome==Outcome.OperationExpired && f.Number("SELECT ChangeSequence FROM Installation")==sequence,"expired operation rejects after purge without rerunning");
        f.Clock.Utc-=TimeSpan.FromSeconds(1);
        Check((await f.NewApplication().ExecuteAsync(f.Owner,command)).Outcome==Outcome.Contention,"durable server-clock floor blocks backwards-clock replay after restart");
        f.Clock.Utc=deadline+TimeSpan.FromSeconds(1);
        _=await f.Pipeline.IssueAsync(f.Owner,TimeSpan.FromDays(7));
        Check((await restarted.ExecuteAsync(f.Owner,command)).Outcome==Outcome.OperationExpired,"retention increase cannot revive expired operations");
        var current=(await f.App.ReadCardAsync(f.Owner,card.Id))!;
        f.Sql("UPDATE Installation SET Generation='"+Guid.NewGuid()+"'");
        var generationRequest=new EditCardMutation(await f.Context(),Fixture.Nonce(),card.Id,"old generation",null,current.ContentState);
        Check((await f.App.ExecuteAsync(f.Owner,generationRequest)).Outcome==Outcome.StalePrecondition,"new envelope cannot authorize old-generation revision after generation boundary");
        Check((await f.App.ExecuteAsync(f.Owner,command)).Outcome==Outcome.InvalidEnvelope,"previous-generation operation context is rejected");
    }
    static async Task OrderingAndHistory() {
        using var f=new Fixture(); var (board,column)=await f.Board(); var a=await f.Card(board.Id,column.Id,"A"); var b=await f.Card(board.Id,column.Id,"B"); var c=await f.Card(board.Id,column.Id,"C");
        var first=await f.App.ListCardsAsync(f.Owner,column.Id,1);
        var next=await f.App.ListCardsAsync(f.Owner,column.Id,1,first.NextCursor);
        Check(first.Cards.Single().Id==a.Id && next.Cards.Single().Id==b.Id,"bounded keyset pages preserve incoming lowest-priority order");
        // Force adjacent ranks using fixture-only SQL to exercise actual provider compaction.
        f.Sql($"UPDATE Cards SET Rank=101 WHERE Id='{a.Id}'; UPDATE Cards SET Rank=102 WHERE Id='{b.Id}'; UPDATE Cards SET Rank=103 WHERE Id='{c.Id}'");
        var baseline=f.Counts(); var order=(await f.App.ReadColumnAsync(f.Owner,column.Id))!.Order;
        var result=await f.Command((e,n)=>new RankCardMutation(e,n,c.Id,b.Id,true,c.Metadata,order)); var ranked=Data(result).Card!;
        var page=await f.App.ListCardsAsync(f.Owner,column.Id);
        Check(page.Cards.Select(x=>x.Id).SequenceEqual(new[]{a.Id,c.Id,b.Id}) && ranked.Metadata.Counter==c.Metadata.Counter+1 && ranked.ContentState==c.ContentState,"anchor rank compacts internally while preserving content and observable requested order");
        Check((await f.App.ReadCardAsync(f.Owner,a.Id))!.Metadata==a.Metadata && f.Counts().Sequence==baseline.Sequence+1,"compaction does not invalidate unaffected card revisions or allocate extra journal changes");
        Check((await f.App.ListCardsAsync(f.Owner,column.Id,1,first.NextCursor)).Outcome==Outcome.StalePrecondition,"order changes explicitly invalidate old cursors");
        var stale=await f.Command((e,n)=>new RankCardMutation(e,n,c.Id,a.Id,true,ranked.Metadata,order));
        Check(stale.Outcome==Outcome.StalePrecondition,"rank uses separate current column-order predicate");
        var fresh=f.NewApplication(); var read=await fresh.ReadCardAsync(f.Owner,c.Id);
        Check(read!.ContentState==ranked.ContentState && read.Metadata==ranked.Metadata && f.Counts().Sequence==baseline.Sequence+1,"revision domains and journal survive reopening database");
        var start = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) { RedirectStandardOutput=true, RedirectStandardError=true, UseShellExecute=false };
        if (Path.GetFileNameWithoutExtension(Environment.ProcessPath)=="dotnet") start.ArgumentList.Add(typeof(PhaseOneProof).Assembly.Location);
        foreach(var argument in new[] { "--sqlite-restart-proof",f.Database,Path.Combine(Path.GetDirectoryName(f.Database)!,"keys"),c.Id,
            RevisionCodec.Encode(ranked.ContentState),RevisionCodec.Encode(ranked.Metadata),f.Counts().Sequence.ToString(System.Globalization.CultureInfo.InvariantCulture),f.Clock.Utc.ToUnixTimeMilliseconds().ToString(System.Globalization.CultureInfo.InvariantCulture) }) start.ArgumentList.Add(argument);
        using(var child=System.Diagnostics.Process.Start(start)!) {
            var output=child.StandardOutput.ReadToEndAsync(); var error=child.StandardError.ReadToEndAsync();
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(20));
            try { await child.WaitForExitAsync(timeout.Token); } catch { child.Kill(entireProcessTree:true); throw; }
            Check(child.ExitCode==0 && (await output).Contains("RESTART_OK",StringComparison.Ordinal),"fresh child process reloads key file, database revisions and journal unchanged: "+(await error));
        }
        var history=await f.App.HistoryAsync(f.Owner,board.Id,limit:1);
        var older=await f.App.HistoryAsync(f.Owner,board.Id,history[0].Ordinal,1);
        Check(older.Length==1 && older[0].Ordinal<history[0].Ordinal,"history cursor uses stable event ordinal without dropping multi-event changes");
    }
    public static void CheckRestartProcess(string[] args) {
        var clock=new ProofClock { Utc=DateTimeOffset.FromUnixTimeMilliseconds(long.Parse(args[7],System.Globalization.CultureInfo.InvariantCulture)) };
        var store=new SqliteBoardStore(args[1],"owner",clock); store.Initialize();
        var keys=OperationKeys.LoadOrCreate(args[2]);
        var app=new BoardApplication(store.Transactions,new(store.Transactions,new(keys.Keys,keys.ActiveKey,clock)));
        var card=app.ReadCardAsync(new Actor("owner",true,"owner-browser-session"),args[3]).GetAwaiter().GetResult()!;
        if(RevisionCodec.Encode(card.ContentState)!=args[4] || RevisionCodec.Encode(card.Metadata)!=args[5]) throw new Exception("Restart revision mismatch");
        using var c=new SqliteConnection(new SqliteConnectionStringBuilder { DataSource=args[1],Pooling=false }.ToString());c.Open();
        using var command=c.CreateCommand();command.CommandText="SELECT ChangeSequence FROM Installation";
        if(Convert.ToInt64(command.ExecuteScalar()).ToString(System.Globalization.CultureInfo.InvariantCulture)!=args[6]) throw new Exception("Restart journal mismatch");
        Console.WriteLine("RESTART_OK");
    }
    static async Task Contention() {
        using var f=new Fixture(); var (board,column)=await f.Board(); var card=await f.Card(board.Id,column.Id);
        var request=new EditCardMutation(await f.Context(),Fixture.Nonce(),card.Id,"blocked",null,card.ContentState);
        using var connection=f.Open(); using var blocker=connection.BeginTransaction(deferred:false);
        var result=await f.App.ExecuteAsync(f.Owner,request);
        Check(result.Outcome==Outcome.Contention,"bounded real writer-lock exhaustion maps to contention, never no-work or stale revision");
        blocker.Rollback();
        Check((await f.App.ExecuteAsync(f.Owner,request)).Outcome==Outcome.Success,"contention leaves no reservation or partial result");
    }
    internal sealed record Actor(string PrincipalId,bool IsDirectHuman,string? HumanSessionId=null,WorkerBinding? Worker=null):IAuthenticatedActor;
    internal sealed class ProofClock : TimeProvider {
        long ticks=DateTimeOffset.Parse("2026-12-16T12:00:00Z").UtcTicks;
        public DateTimeOffset Utc { get=>new(Interlocked.Read(ref ticks),TimeSpan.Zero); set=>Interlocked.Exchange(ref ticks,value.UtcTicks); }
        public override DateTimeOffset GetUtcNow()=>Utc;
    }
    internal sealed class Fixture : IDisposable {
        readonly string directory=Path.Combine(Path.GetTempPath(),"ptb-sqlite-"+Guid.NewGuid().ToString("N"));
        public string Database { get; }
        public ProofClock Clock { get; }=new();
        public Actor Owner { get; }=new("owner",true,"owner-browser-session");
        public SqliteBoardStore Store { get; }
        public MutationPipeline Pipeline { get; }
        public BoardApplication App { get; }
        public Fixture() {
            Directory.CreateDirectory(directory); Database=Path.Combine(directory,"proof.db");
            Store=new(Database,"owner",Clock); Store.Initialize();
            Pipeline=NewPipeline(Store); App=new(Store.Transactions,Pipeline);
        }
        MutationPipeline NewPipeline(SqliteBoardStore store) {
            var ring=OperationKeys.LoadOrCreate(Path.Combine(directory,"keys"));
            return new(store.Transactions,new(ring.Keys,ring.ActiveKey,Clock));
        }
        public BoardApplication NewApplication() { var store=new SqliteBoardStore(Database,"owner",Clock); store.Initialize(); return new(store.Transactions,NewPipeline(store)); }
        public Task<string> Context(Actor? actor=null)=>Pipeline.IssueAsync(actor??Owner,TimeSpan.FromHours(24));
        public static string Nonce()=>Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        public async Task<CommandResult> Command(Func<string,string,BoardMutation> build)=>await App.ExecuteAsync(Owner,build(await Context(),Nonce()));
        public async Task<(BoardInfo,ColumnInfo)> Board() { var data=Data(await Command((e,n)=>new CreateBoardMutation(e,n,"proof board"))); return(data.Board!,data.Columns!.Single(c=>c.Kind=="Ready")); }
        public async Task<Card> Card(string board,string column,string title="card")=>Data(await Command((e,n)=>new CreateCardMutation(e,n,board,column,title))).Card!;
        public SqliteConnection Open() { var c=new SqliteConnection(new SqliteConnectionStringBuilder { DataSource=Database,Pooling=false,ForeignKeys=true }.ToString()); c.Open(); return c; }
        public void Sql(string sql) { using var c=Open(); using var command=c.CreateCommand(); command.CommandText=sql; command.ExecuteNonQuery(); }
        public long Number(string sql) { using var c=Open(); using var command=c.CreateCommand(); command.CommandText=sql; return Convert.ToInt64(command.ExecuteScalar()); }
        public (long Sequence,long History,long Audit,long Results) Counts()=>(Number("SELECT ChangeSequence FROM Installation"),Number("SELECT COUNT(*) FROM History"),Number("SELECT COUNT(*) FROM Audit"),Number("SELECT COUNT(*) FROM OperationResults"));
        public void Identity(string id)=>Sql($"INSERT INTO Identities(Id,Enabled) VALUES('{id}',1)");
        public void Session(WorkerBinding owner)=>Sql($"INSERT INTO Sessions(InstanceId,PrincipalId,NormalizedName,DisplayName,HandleHash,LastActivity,Status) VALUES('{owner.SessionInstance}','{owner.PrincipalId}','{owner.NormalizedName}','proof',randomblob(32),{Clock.Utc.ToUnixTimeMilliseconds()},'Active')");
        public Claim Claim(WorkerBinding owner,string card) {
            var id=Guid.NewGuid(); var expires=Clock.Utc+TimeSpan.FromMinutes(30);
            Sql($"INSERT INTO Claims(Id,CardId,SessionInstanceId,PrincipalId,NormalizedName,ExpiresAt,Status) VALUES('{id}','{card}','{owner.SessionInstance}','{owner.PrincipalId}','{owner.NormalizedName}',{expires.ToUnixTimeMilliseconds()},'Live')");
            return new(id,card,owner,expires,new(Guid.Parse(ScalarText("SELECT Generation FROM Installation")),id.ToString(),RevisionDomain.Lease,1));
        }
        public string Text(string sql)=>ScalarText(sql);
        string ScalarText(string sql) { using var c=Open(); using var command=c.CreateCommand(); command.CommandText=sql; return (string)command.ExecuteScalar()!; }
        public void Dispose()=>Directory.Delete(directory,true);
    }
}
