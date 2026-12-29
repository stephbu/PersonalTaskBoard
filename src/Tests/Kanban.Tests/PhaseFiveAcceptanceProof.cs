using System.Text.Json;
using Kanban.Application;

internal static class PhaseFiveAcceptanceProof {
    static void Check(bool condition,string name) {
        if(!condition)throw new InvalidOperationException("Phase 5 acceptance: "+name);
        Console.WriteLine("PASS Phase 5 acceptance "+name);
    }
    static MutationData Data(CommandResult result) {
        if(result.Outcome!=Outcome.Success)throw new InvalidOperationException("Fixture expected success, got "+result.Outcome);
        return JsonSerializer.Deserialize<MutationData>(result.Payload!)!;
    }
    public static async Task RunAsync() {
        await ReopenDone();
        await InterruptedTraversal();
    }
    static async Task ReopenDone() {
        using var f=new PhaseOneProof.Fixture();var (board,ready)=await f.Board();
        var done=(await f.App.ListColumnsAsync(f.Owner,board.Id)).Single(c=>c.Kind=="Done");
        var card=await f.Card(board.Id,done.Id,"Completed work");
        done=(await f.App.ReadColumnAsync(f.Owner,done.Id))!;
        var human=new PhaseOneProof.Actor("acceptance-human",true,"acceptance-browser");
        var agent=new PhaseOneProof.Actor("acceptance-agent",false,null);
        f.Identity(human.PrincipalId);f.Identity(agent.PrincipalId);
        foreach(var actor in new[]{human,agent})await f.Command((e,n)=>new GrantBoardMutation(e,n,actor.PrincipalId,board.Id,BoardRole.Contributor,null));
        var workers=new WorkerApplication(f.Store.Transactions,f.Pipeline);
        var start=await workers.IssueStartContextAsync(agent,"Acceptance-1",TimeSpan.FromHours(24));
        var handle=Data(await workers.ExecuteAsync(agent,new StartSessionMutation(start,PhaseOneProof.Fixture.Nonce(),"Acceptance-1"))).Worker!.SessionHandle!;
        var context=await workers.IssueContextAsync(agent,handle,TimeSpan.FromHours(24));
        Check((await workers.ExecuteAsync(agent,new ClaimNextMutation(context,PhaseOneProof.Fixture.Nonce(),handle,done.Id))).Outcome==Outcome.InvalidInput,
            "Done rejects claim-next before reopening");
        var move=new MoveCardMutation(context,PhaseOneProof.Fixture.Nonce(),card.Id,ready.Id,card.ContentState,done.Order,ready.Order);
        Check((await workers.ExecuteBoardAsync(agent,handle,move)).Outcome==Outcome.PermissionDenied,"an agent cannot reopen unclaimed Done work");
        card=Data(await f.App.ExecuteAsync(human,move with {OperationContext=await f.Context(human),OperationNonce=PhaseOneProof.Fixture.Nonce()})).Card!;
        Check(card.ColumnId==ready.Id,"a human Contributor reopens Done into Ready");
        var claim=Data(await workers.ExecuteAsync(agent,new ClaimNextMutation(context,PhaseOneProof.Fixture.Nonce(),handle,ready.Id)));
        Check(claim.Card!.Id==card.Id,"reopened card becomes claimable through the ordinary worker path");
        await workers.ExecuteAsync(agent,new EndSessionMutation(context,PhaseOneProof.Fixture.Nonce(),handle));
    }
    static async Task InterruptedTraversal() {
        using var f=new PhaseOneProof.Fixture();var (board,ready)=await f.Board();
        var done=(await f.App.ListColumnsAsync(f.Owner,board.Id)).Single(c=>c.Kind=="Done");
        var search=new BoardSearch(f.Store.Transactions);
        for(var i=0;i<4;i++)await f.Card(board.Id,ready.Id,"Traversal "+i);
        foreach(var action in new[]{"rank","move","delete"}) {
            var page=await f.App.ListCardsAsync(f.Owner,ready.Id,1);
            var found=await search.ReadAsync(f.Owner,board.Id,new(),1);
            Check(page.NextCursor is not null&&found.NextCursor is not null,"multiple-page fixture for "+action);
            var card=page.Cards[0];var source=(await f.App.ReadColumnAsync(f.Owner,ready.Id))!;
            BoardMutation Make(string e,string n)=>action switch {
                "rank"=>new RankCardMutation(e,n,card.Id,f.Text($"SELECT Id FROM Cards WHERE ColumnId='{ready.Id}' AND Id!='{card.Id}' ORDER BY Rank DESC LIMIT 1"),false,card.Metadata,source.Order),
                "move"=>new MoveCardMutation(e,n,card.Id,done.Id,card.ContentState,source.Order,done.Order),
                _=>new DeleteCardMutation(e,n,card.Id,card.ContentState,card.Metadata,source.Order)
            };
            Data(await f.Command(Make));
            Check((await f.App.ListCardsAsync(f.Owner,ready.Id,1,page.NextCursor)).Outcome==Outcome.StalePrecondition&&
                (await search.ReadAsync(f.Owner,board.Id,new(),1,found.NextCursor)).Outcome==Outcome.StalePrecondition,
                action+" invalidates both column and search traversal");
            var all=new List<string>();string? cursor=null;
            do {
                var next=await search.ReadAsync(f.Owner,board.Id,new(),1,cursor);
                Check(next.Outcome==Outcome.Success,"reconciled page after "+action);
                all.AddRange(next.Cards.Select(c=>c.Id));cursor=next.NextCursor;
            }while(cursor is not null);
            Check(all.Count==all.Distinct().Count()&&all.Count==(action=="delete"?3:4),"restarting traversal after "+action+" has no duplicates or omissions");
        }
    }
}
