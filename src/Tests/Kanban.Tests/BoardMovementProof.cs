using System.Text.Json;
using Kanban.Application;

internal static class BoardMovementProof {
    static void Check(bool condition,string name) {
        if(!condition)throw new InvalidOperationException("Board movements: "+name);
        Console.WriteLine("PASS Board movements "+name);
    }
    static MutationData Data(CommandResult result) {
        Check(result.Outcome==Outcome.Success,"fixture mutation succeeds");
        return JsonSerializer.Deserialize<MutationData>(result.Payload!)!;
    }
    public static async Task RunAsync() {
        using var f=new PhaseOneProof.Fixture();var (board,ready)=await f.Board();
        var states=await f.App.ListColumnsAsync(f.Owner,board.Id);
        var doing=states.Single(c=>c.Kind=="Intermediate");var done=states.Single(c=>c.Kind=="Done");
        var reader=new PhaseOneProof.Actor("movement-reader",true,"movement-browser");f.Identity(reader.PrincipalId);
        var grant=Data(await f.Command((e,n)=>new GrantBoardMutation(e,n,reader.PrincipalId,board.Id,BoardRole.Reader,null))).Grant!;
        var baseline=await f.App.BoardMovementsAsync(f.Owner,board.Id);
        Check(baseline.Outcome==Outcome.Success&&baseline.Moves==0&&baseline.Cursor is not null,"initial read is a quiet baseline");
        var readerStart=await f.App.BoardMovementsAsync(reader,board.Id);
        var card=await f.Card(board.Id,ready.Id,"Movement proof");
        card=Data(await f.Command((e,n)=>new TagCardMutation(e,n,card.Id,["quiet"],card.Metadata))).Card!;
        Check((await f.App.BoardMovementsAsync(f.Owner,board.Id,baseline.Cursor)).Moves==0,"creation and metadata edits are silent");
        async Task<MoveCardMutation> Move(string destination) {
            var source=(await f.App.ReadColumnAsync(f.Owner,card.ColumnId))!;
            var target=(await f.App.ReadColumnAsync(f.Owner,destination))!;
            var request=new MoveCardMutation(await f.Context(),PhaseOneProof.Fixture.Nonce(),card.Id,destination,card.ContentState,source.Order,target.Order);
            card=Data(await f.App.ExecuteAsync(f.Owner,request)).Card!;
            return request;
        }
        await Move(doing.Id);var back=await Move(ready.Id);
        var observed=await f.App.BoardMovementsAsync(f.Owner,board.Id,baseline.Cursor);
        Check(observed.Moves==2,"round-trip moves between polls both count even when the final state is unchanged");
        var before=f.Counts();
        Check((await f.App.BoardMovementsAsync(f.Owner,board.Id,observed.Cursor)).Moves==0&&f.Counts()==before,"cursor advancement and reads produce no new movement or business history");
        Check((await f.App.ExecuteAsync(f.Owner,back)).Replayed&&
            (await f.App.BoardMovementsAsync(f.Owner,board.Id,observed.Cursor)).Moves==0,"replayed mutation does not sound twice");
        var agent=new PhaseOneProof.Actor("movement-agent",false,null);f.Identity(agent.PrincipalId);
        await f.Command((e,n)=>new GrantBoardMutation(e,n,agent.PrincipalId,board.Id,BoardRole.Contributor,null));
        Check((await f.App.BoardMovementsAsync(agent,board.Id)).Outcome==Outcome.PermissionDenied,"movement feedback is a human-only query");
        var workers=new WorkerApplication(f.Store.Transactions,f.Pipeline);
        var start=await workers.IssueStartContextAsync(agent,"Mover",TimeSpan.FromHours(24));
        var handle=Data(await workers.ExecuteAsync(agent,new StartSessionMutation(start,PhaseOneProof.Fixture.Nonce(),"Mover"))).Worker!.SessionHandle!;
        var context=await workers.IssueContextAsync(agent,handle,TimeSpan.FromHours(24));
        var claimed=Data(await workers.ExecuteAsync(agent,new ClaimNextMutation(context,PhaseOneProof.Fixture.Nonce(),handle,ready.Id)));
        var claim=claimed.Worker!.Claim!.Claim;
        card=Data(await workers.ExecuteAsync(agent,new FinishClaimMutation(context,PhaseOneProof.Fixture.Nonce(),handle,claim.Id,card.Id,done.Id,card.ContentState))).Card!;
        Check((await f.App.BoardMovementsAsync(f.Owner,board.Id,observed.Cursor)).Moves==1,"worker finish counts one state transition");
        await f.Card(board.Id,doing.Id,"Migrated one");await f.Card(board.Id,doing.Id,"Migrated two");
        var setup=(await f.App.ReadStateSettingsAsync(f.Owner,board.Id))!;
        doing=(await f.App.ReadColumnAsync(f.Owner,doing.Id))!;ready=(await f.App.ReadColumnAsync(f.Owner,ready.Id))!;
        Data(await f.Command((e,n)=>new RemoveStateMutation(e,n,board.Id,doing.Id,ready.Id,setup.Board.Administration,doing.Order,ready.Order)));
        var all=await f.App.BoardMovementsAsync(reader,board.Id,readerStart.Cursor);
        Check(all.Moves==5,"Reader counts human, worker and each live-card state-removal transition");
        var fresh=await f.App.BoardMovementsAsync(f.Owner,board.Id);
        Check(fresh.Moves==0,"opening a board never replays its historical moves");
        var (other,_)=await f.Board();
        Check((await f.App.BoardMovementsAsync(f.Owner,other.Id,fresh.Cursor)).Outcome==Outcome.InvalidInput&&
            (await f.App.BoardMovementsAsync(f.Owner,board.Id,"not-a-cursor")).Outcome==Outcome.InvalidInput,"cursors reject wrong board and malformed input");
        var ungranted=new PhaseOneProof.Actor("movement-stranger",true,"stranger-browser");f.Identity(ungranted.PrincipalId);
        var denied=await f.App.BoardMovementsAsync(ungranted,board.Id);
        Check(denied.Outcome==Outcome.PermissionDenied&&denied.Moves==0&&denied.Cursor is null,"ungranted humans receive no movement metadata");
        var changed=Data(await f.Command((e,n)=>new GrantBoardMutation(e,n,reader.PrincipalId,board.Id,BoardRole.Contributor,null,grant.Administration))).Grant!;
        Check((await f.App.BoardMovementsAsync(reader,board.Id,all.Cursor)).Outcome==Outcome.StalePrecondition,"role changes require a new quiet baseline");
        var afterRole=await f.App.BoardMovementsAsync(reader,board.Id);
        await Move(ready.Id);
        var state=(await f.App.ReadColumnAsync(f.Owner,ready.Id))!;
        Data(await f.Command((e,n)=>new DeleteCardMutation(e,n,card.Id,card.ContentState,card.Metadata,state.Order)));
        Check((await f.App.BoardMovementsAsync(f.Owner,board.Id,fresh.Cursor)).Moves==1&&
            (await f.App.BoardMovementsAsync(reader,board.Id,afterRole.Cursor)).Moves==0,"deleted-card movement history remains Admin-only");
        Data(await f.Command((e,n)=>new RemoveMemberMutation(e,n,reader.PrincipalId,board.Id,changed.Administration)));
        Check((await f.App.BoardMovementsAsync(reader,board.Id,afterRole.Cursor)).Outcome==Outcome.PermissionDenied,"membership revocation denies an existing cursor immediately");
        f.Sql("UPDATE Installation SET Generation='"+Guid.NewGuid()+"'");
        Check((await f.App.BoardMovementsAsync(f.Owner,board.Id,fresh.Cursor)).Outcome==Outcome.StalePrecondition,"generation replacement invalidates movement cursors");
    }
}
