using System.Text.Json;
using Kanban.Application;
internal static class BoardStatesProof {
    static void Check(bool value,string message){if(!value)throw new Exception(message);Console.WriteLine("PASS Board states "+message);}
    public static async Task RunAsync(){
        using var f=new PhaseOneProof.Fixture();
        var initial=JsonSerializer.Deserialize<MutationData>((await f.Command((e,n)=>new SetupBoardMutation(e,n,"states"))).Payload!)!;
        var board=initial.Board!;var doing=initial.Columns!.Single(c=>c.Kind=="Intermediate");
        var added=await f.Command((e,n)=>new CreateStateMutation(e,n,board.Id,"Waiting for review",board.Administration));
        Check(added.Outcome==Outcome.Success,"free-form state created");
        Check((await f.Command((e,n)=>new CreateStateMutation(e,n,board.Id,"Blocked",board.Administration))).Outcome==Outcome.StalePrecondition,"concurrent structure edit rejected");
        var duplicateBoard=JsonSerializer.Deserialize<MutationData>(added.Payload!)!.Board!;
        Check((await f.Command((e,n)=>new CreateStateMutation(e,n,board.Id,"waiting for review",duplicateBoard.Administration))).Outcome==Outcome.InvalidInput,"ambiguous duplicate state rejected");
        var card=await f.Card(board.Id,doing.Id);
        var sameName=await f.Command((e,n)=>new RenameStateMutation(e,n,doing.Id,"Doing ",doing.Administration));
        Check(sameName.Outcome==Outcome.Success && JsonSerializer.Deserialize<MutationData>(sameName.Payload!)!.Board is not null,"normalized no-op rename retains setup revision context");
        var command=new RenameStateMutation(await f.Context(),PhaseOneProof.Fixture.Nonce(),doing.Id,"In progress",doing.Administration);
        Check((await f.App.ExecuteAsync(f.Owner,command)).Outcome==Outcome.Success,"Doing renamed without changing its identity");
        var unchanged=(await f.App.ReadCardAsync(f.Owner,card.Id))!;
        Check(unchanged.ColumnId==doing.Id && unchanged.ContentState==card.ContentState,"rename preserves card state identity and revision");
        Check((await f.App.ExecuteAsync(f.Owner,command)).Replayed,"rename replay does not duplicate effects");
        Check((await f.Command((e,n)=>new RenameStateMutation(e,n,doing.Id,"Other",doing.Administration))).Outcome==Outcome.StalePrecondition,"stale rename rejected");
        var ready=initial.Columns!.Single(c=>c.Kind=="Ready");
        Check((await f.Command((e,n)=>new RenameStateMutation(e,n,ready.Id,"Other",ready.Administration))).Outcome==Outcome.InvalidInput,"Ready role protected");
        var worker=new WorkerBinding("bot","STATE-1",Guid.NewGuid());f.Identity(worker.PrincipalId);f.Session(worker);
        var bot=new PhaseOneProof.Actor(worker.PrincipalId,false,null,worker);
        await f.Command((e,n)=>new GrantBoardMutation(e,n,bot.PrincipalId,board.Id,BoardRole.Contributor,null));
        Check((await f.App.ExecuteAsync(bot,new RenameStateMutation(await f.Context(bot),PhaseOneProof.Fixture.Nonce(),doing.Id,"Bot state",doing.Administration))).Outcome==Outcome.PermissionDenied,"agent cannot organize states");
        var human=new PhaseOneProof.Actor("human",true,"browser");f.Identity(human.PrincipalId);
        await f.Command((e,n)=>new GrantBoardMutation(e,n,human.PrincipalId,board.Id,BoardRole.Contributor,null));
        var current=(await f.App.ListColumnsAsync(human,board.Id)).Single(c=>c.Id==doing.Id);
        Check((await f.App.ExecuteAsync(human,new RenameStateMutation(await f.Context(human),PhaseOneProof.Fixture.Nonce(),doing.Id,"Human state",current.Administration))).Outcome==Outcome.Success,"human Contributor can rename states");
        var reader=new PhaseOneProof.Actor("reader",true,"browser");f.Identity(reader.PrincipalId);
        await f.Command((e,n)=>new GrantBoardMutation(e,n,reader.PrincipalId,board.Id,BoardRole.Reader,null));
        Check((await f.App.ExecuteAsync(reader,new RenameStateMutation(await f.Context(reader),PhaseOneProof.Fixture.Nonce(),doing.Id,"Reader state",current.Administration))).Outcome==Outcome.PermissionDenied,"Reader cannot organize states");
    }
}
