using Kanban.Application;

internal static class BehaviorSettingsProof {
    static void Check(bool condition,string name) {
        if(!condition)throw new Exception("Behavior settings: "+name);
        Console.WriteLine("PASS Behavior "+name);
    }
    public static async Task RunAsync() {
        using var f=new PhaseOneProof.Fixture();
        var (board,_)=await f.Board();
        var done=(await f.App.ListColumnsAsync(f.Owner,board.Id)).Single(c=>c.Kind=="Done");
        await f.Card(board.Id,done.Id,"old done");
        await f.Card(board.Id,done.Id,"other old done");
        f.Clock.Utc=f.Clock.Utc.AddHours(25);
        var initial=(await f.App.ReadBehaviorAsync(f.Owner,null))!;
        Check(initial.EffectiveHours==24 && initial.Source=="operator default","initial operator default");
        var context=await f.Context();
        var command=new SetBehaviorMutation(context,PhaseOneProof.Fixture.Nonce(),null,"disabled",null,initial.Setting.Revision);
        var first=await f.App.ExecuteAsync(f.Owner,command);
        Check(first.Outcome==Outcome.Success && (await f.App.ExecuteAsync(f.Owner,command)).Replayed,"exact replay");
        Check((await f.App.ExecuteAsync(f.Owner,command with {OperationNonce=PhaseOneProof.Fixture.Nonce()})).Outcome==Outcome.StalePrecondition,"stale revision rejected");
        Check((await f.App.ListCardsAsync(f.Owner,done.Id)).Cards.Length==2 &&
              (await new BoardSearch(f.Store.Transactions).ReadAsync(f.Owner,board.Id,new("old done"))).Cards.Length==2,"global disable applies to list and search");
        var search=new BoardSearch(f.Store.Transactions);
        var searchCursor=await search.ReadAsync(f.Owner,board.Id,new(),1);
        var listCursor=await f.App.ListCardsAsync(f.Owner,done.Id,1);
        var boardSetting=(await f.App.ReadBehaviorAsync(f.Owner,board.Id))!;
        var set=await f.Command((e,n)=>new SetBehaviorMutation(e,n,board.Id,"value",1,boardSetting.Setting.Revision));
        Check(set.Outcome==Outcome.Success && (await f.App.ListCardsAsync(f.Owner,done.Id)).HiddenCount==2,"board value overrides disabled global");
        Check((await search.ReadAsync(f.Owner,board.Id,new(),1,searchCursor.NextCursor)).Outcome==Outcome.StalePrecondition &&
              (await f.App.ListCardsAsync(f.Owner,done.Id,1,listCursor.NextCursor)).Outcome==Outcome.StalePrecondition,"policy changes invalidate search and column cursors");
        var saved=(await f.NewApplication().ReadBehaviorAsync(f.Owner,board.Id))!;
        Check(saved.EffectiveHours==1 && saved.Source=="board","value survives restart");
        var reader=new PhaseOneProof.Actor("behavior-reader",true,"behavior-reader-session");
        var contributor=new PhaseOneProof.Actor("behavior-contributor",true,"behavior-contributor-session");
        f.Identity(reader.PrincipalId);f.Identity(contributor.PrincipalId);
        await f.Command((e,n)=>new GrantBoardMutation(e,n,reader.PrincipalId,board.Id,BoardRole.Reader,null));
        await f.Command((e,n)=>new GrantBoardMutation(e,n,contributor.PrincipalId,board.Id,BoardRole.Contributor,null));
        var readerContext=await f.Context(reader);var contributorContext=await f.Context(contributor);
        var binding=new WorkerBinding("behavior-agent","WORKER",Guid.NewGuid());
        var agent=new PhaseOneProof.Actor(binding.PrincipalId,false,null,binding);f.Identity(binding.PrincipalId);f.Session(binding);
        await f.Command((e,n)=>new GrantBoardMutation(e,n,binding.PrincipalId,board.Id,BoardRole.Contributor,null));
        var agentContext=await f.Context(agent);
        var reset=new SetBehaviorMutation(readerContext,PhaseOneProof.Fixture.Nonce(),board.Id,"inherit",null,saved.Setting.Revision);
        Check((await f.App.ExecuteAsync(reader,reset)).Outcome==Outcome.PermissionDenied &&
              await f.App.ReadBehaviorAsync(reader,null) is null,"reader cannot mutate board or read global settings");
        Check((await f.App.ExecuteAsync(agent,reset with {OperationContext=agentContext,OperationNonce=PhaseOneProof.Fixture.Nonce()})).Outcome==Outcome.PermissionDenied,
            "agent cannot edit board behavior");
        Check((await f.App.ExecuteAsync(contributor,reset with {OperationContext=contributorContext,OperationNonce=PhaseOneProof.Fixture.Nonce()})).Outcome==Outcome.Success,
            "human Contributor can reset override");
        Check((await f.App.ReadBehaviorAsync(f.Owner,board.Id)) is {EffectiveHours:null,Source:"global"},"reset inherits explicit global disable");
        var configured=new BoardApplication(f.Store.Transactions,f.Pipeline,new(){InactiveHours=48,BoardHours=new(){[board.Id]=2}});
        Check((await configured.ReadBehaviorAsync(f.Owner,board.Id)) is {EffectiveHours:null,Source:"global"},
            "explicit board inherit bypasses an operator board override");
        var global=(await f.App.ReadBehaviorAsync(f.Owner,null))!;
        Check((await f.App.ExecuteAsync(contributor,new SetBehaviorMutation(contributorContext,PhaseOneProof.Fixture.Nonce(),null,"value",1,global.Setting.Revision))).Outcome==Outcome.PermissionDenied,"Contributor cannot change global settings");
        Check((await f.Command((e,n)=>new SetBehaviorMutation(e,n,null,"value",0,global.Setting.Revision))).Outcome==Outcome.InvalidInput,"bounds enforced");
        var current=(await f.App.ReadBehaviorAsync(f.Owner,board.Id))!;
        var left=new SetBehaviorMutation(context,PhaseOneProof.Fixture.Nonce(),board.Id,"value",2,current.Setting.Revision);
        var right=left with {OperationNonce=PhaseOneProof.Fixture.Nonce(),Hours=3};
        var raced=await Task.WhenAll(f.App.ExecuteAsync(f.Owner,left),f.App.ExecuteAsync(f.Owner,right));
        Check(raced.Count(r=>r.Outcome==Outcome.Success)==1 && raced.Count(r=>r.Outcome==Outcome.StalePrecondition)==1,"concurrent changes serialize by revision");
        var before=f.Counts();
        await f.App.ReadBehaviorAsync(f.Owner,board.Id);
        await f.App.ListCardsAsync(f.Owner,done.Id);
        await search.ReadAsync(f.Owner,board.Id,new());
        Check(f.Counts()==before,"reads do not append history, audit or operation results");
    }
}
