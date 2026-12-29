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
        var settings=(await f.App.ReadStateSettingsAsync(f.Owner,board.Id))!;
        Check((await f.Command((e,n)=>new RenameBoardMutation(e,n,board.Id,"Blank revision",null))).Outcome==Outcome.MissingPrecondition,"board rename requires a revision");
        Check((await f.Command((e,n)=>new RenameBoardMutation(e,n,board.Id,"   ",settings.Board.Administration))).Outcome==Outcome.InvalidInput,"board name cannot be blank");
        foreach(var actor in new[]{human,reader,bot}){
            var rename=new RenameBoardMutation(await f.Context(actor),PhaseOneProof.Fixture.Nonce(),board.Id,"Forbidden",settings.Board.Administration);
            Check((await f.App.ExecuteAsync(actor,rename)).Outcome==Outcome.PermissionDenied,"board rename denied to "+actor.PrincipalId);
        }
        var renameBoard=new RenameBoardMutation(await f.Context(),PhaseOneProof.Fixture.Nonce(),board.Id,"Updated",settings.Board.Administration);
        Check((await f.App.ExecuteAsync(f.Owner,renameBoard)).Outcome==Outcome.Success && (await f.App.ExecuteAsync(f.Owner,renameBoard)).Replayed &&
            (await f.App.HistoryAsync(f.Owner,board.Id)).Count(h=>h.EventType=="board.renamed")==1,"board rename replay writes one history entry");
        settings=(await f.App.ReadStateSettingsAsync(f.Owner,board.Id))!;
        var revision=settings.Board.Administration;
        Check((await f.Command((e,n)=>new AddStatesMutation(e,n,board.Id,["Test","test"],revision))).Outcome==Outcome.InvalidInput,"duplicate batch rejected atomically");
        var batch=await f.Command((e,n)=>new AddStatesMutation(e,n,board.Id,["Test","QA","Ship"],revision));
        settings=(await f.App.ReadStateSettingsAsync(f.Owner,board.Id))!;
        Check(batch.Outcome==Outcome.Success && settings.Columns.TakeLast(4).Select(c=>c.Name).SequenceEqual(["Test","QA","Ship","Done"]),"batch keeps input order before Done");
        var source=settings.Columns.Single(c=>c.Name=="Test");
        var target=settings.Columns.Single(c=>c.Name=="QA");
        var first=await f.Card(board.Id,source.Id);
        var second=await f.Card(board.Id,source.Id);
        var existing=await f.Card(board.Id,target.Id);
        var deleted=await f.Card(board.Id,source.Id);
        var deletion=new DeleteCardMutation(await f.Context(),PhaseOneProof.Fixture.Nonce(),deleted.Id,deleted.ContentState,deleted.Metadata,
            (await f.App.ReadColumnAsync(f.Owner,source.Id))!.Order);
        Check((await f.App.ExecuteAsync(f.Owner,deletion)).Outcome==Outcome.Success && (await f.App.ExecuteAsync(f.Owner,deletion)).Replayed,"delete replay succeeds");
        var limited=new PhaseOneProof.Actor("limited",true,"browser");
        f.Identity(limited.PrincipalId);
        var grant=await f.Command((e,n)=>new GrantBoardMutation(e,n,limited.PrincipalId,board.Id,BoardRole.Reader,null));
        f.Sql($"""
            UPDATE BoardGrants SET AllColumns=0,ClaimAllColumns=0,DestinationAllColumns=0 WHERE PrincipalId='{limited.PrincipalId}' AND BoardId='{board.Id}';
            INSERT INTO ColumnGrants VALUES('{limited.PrincipalId}','{board.Id}','{source.Id}');
            INSERT INTO ClaimSourceGrants VALUES('{limited.PrincipalId}','{board.Id}','{source.Id}');
            INSERT INTO MoveDestinationGrants VALUES('{limited.PrincipalId}','{board.Id}','{source.Id}');
            """);
        Check(grant.Outcome==Outcome.Success &&
            (await f.App.ExecuteAsync(limited,new CreateStateMutation(await f.Context(limited),PhaseOneProof.Fixture.Nonce(),board.Id,"Extra",settings.Board.Administration))).Outcome==Outcome.PermissionDenied &&
            (await f.App.ExecuteAsync(limited,new AddStatesMutation(await f.Context(limited),PhaseOneProof.Fixture.Nonce(),board.Id,["Extra"],settings.Board.Administration))).Outcome==Outcome.PermissionDenied,
            "Reader cannot add via either endpoint");
        await f.Store.Transactions.TransactAsync(tx=>{
            tx.AppendEvents(f.Owner.PrincipalId,[new(board.Id,source.Id,first.Id)],Enumerable.Repeat("card.test",51).ToArray(),null);
            return true;
        });
        var recent=await f.App.CardHistoryAsync(reader,first.Id);
        Check(recent.Entries.Length==50 && recent.NextCursor!=null && recent.Entries.All(h=>h.ResourceId==first.Id) &&
            recent.Entries.First().EventIndex==50 && recent.Entries.Last().EventIndex==1,"history pages by event order across equal timestamps");
        await f.Command((e,n)=>new TagCardMutation(e,n,first.Id,["later"],first.Metadata));
        var older=await f.App.CardHistoryAsync(human,first.Id,recent.NextCursor);
        Check(older.Entries.Length==2 && older.Entries[0].EventIndex==0 && older.Entries[1].EventType=="card.created" &&
            older.NextCursor is null,"older history survives concurrent append without duplicates");
        Check((await f.App.CardHistoryAsync(reader,second.Id,recent.NextCursor)).Outcome==Outcome.InvalidInput &&
            (await f.App.CardHistoryAsync(reader,first.Id,"bad")).Outcome==Outcome.InvalidInput,"history cursor rejects other cards and malformed input");
        Check((await f.App.CardHistoryAsync(reader,deleted.Id)).Outcome==Outcome.PermissionDenied &&
            (await f.App.CardHistoryAsync(human,deleted.Id)).Outcome==Outcome.PermissionDenied,"deleted history denies Reader and Contributor");
        var oldOrder=source.Order;
        source=(await f.App.ReadColumnAsync(f.Owner,source.Id))!;
        target=(await f.App.ReadColumnAsync(f.Owner,target.Id))!;
        RemoveStateMutation Remove(string e,string n)=>new(e,n,board.Id,source.Id,target.Id,settings.Board.Administration,source.Order,target.Order);
        Check((await f.Command((e,n)=>Remove(e,n) with {ExpectedSourceOrder=oldOrder})).Outcome==Outcome.StalePrecondition,"removal checks order");
        var remove=Remove(await f.Context(),PhaseOneProof.Fixture.Nonce());
        Check((await f.App.ExecuteAsync(f.Owner,remove)).Outcome==Outcome.Success && (await f.App.ExecuteAsync(f.Owner,remove)).Replayed,"removal replays after source is gone");
        Check((await f.App.ListCardsAsync(f.Owner,target.Id)).Cards.Select(c=>c.Id).SequenceEqual([existing.Id,first.Id,second.Id]),"removed cards append in priority order");
        Check(f.Number($"SELECT COUNT(*) FROM History WHERE ResourceId='{deleted.Id}' AND EventType='card.deleted_state_removed' AND Reason='{source.Id}'")==1 &&
            await f.App.ReadCardAsync(f.Owner,deleted.Id)==null,"deleted card retains removed state reference and stays hidden");
        Check(await f.Store.Transactions.TransactAsync(tx=>tx.ReadGrant(limited.PrincipalId,board.Id) is
            { Columns: null, ClaimSources: null, MoveDestinations: null, Administration.Counter: 2 }),"legacy state selections are cleaned up without restricting the board grant");
        Check((await f.App.ListDeletedCardsAsync(f.Owner,board.Id)).Entries.Single().FormerStateRemoved,
            "deleted view flags a removed former state");
        var hidden=(await f.App.ReadCardAsync(f.Owner,deleted.Id,true))!;
        var destination=(await f.App.ReadColumnAsync(f.Owner,target.Id))!;
        var restore=new RestoreCardMutation(await f.Context(),PhaseOneProof.Fixture.Nonce(),hidden.Id,destination.Id,
            hidden.ContentState,hidden.Metadata,destination.Order);
        Check((await f.App.ExecuteAsync(f.Owner,restore with {DestinationColumnId="",OperationNonce=PhaseOneProof.Fixture.Nonce()})).Outcome==Outcome.InvalidInput,
            "removed state requires an explicit restore destination");
        Check((await f.App.ExecuteAsync(f.Owner,restore)).Outcome==Outcome.Success && (await f.App.ExecuteAsync(f.Owner,restore)).Replayed &&
            (await f.App.ListCardsAsync(f.Owner,target.Id)).Cards.Select(c=>c.Id).SequenceEqual([existing.Id,first.Id,second.Id,deleted.Id]),
            "restore after state removal appends once at lowest priority");
        var (otherBoard,otherColumn)=await f.Board();
        f.Sql($"""
            WITH RECURSIVE ids(i) AS (VALUES(1) UNION ALL SELECT i+1 FROM ids WHERE i<51)
            INSERT INTO Cards(Id,BoardId,ColumnId,Title,Deleted,Rank,ChangedAt)
            SELECT printf('%032x',i),'{otherBoard.Id}','{otherColumn.Id}','paging',1,i,0 FROM ids;
            """);
        var page=await f.App.ListDeletedCardsAsync(f.Owner,otherBoard.Id);
        var last=await f.App.ListDeletedCardsAsync(f.Owner,otherBoard.Id,page.NextCursor);
        Check(page.Entries.Length==50 && last.Entries.Length==1 && last.NextCursor is null &&
            page.Entries.All(item=>item.Card.Id!=last.Entries[0].Card.Id) &&
            (await f.App.ListDeletedCardsAsync(f.Owner,board.Id,page.NextCursor)).Outcome==Outcome.InvalidInput,
            "deleted pages are bounded and board-specific");
        var item=page.Entries[0].Card;
        Check((await f.Command((e,n)=>new RestoreCardMutation(e,n,item.Id,target.Id,item.ContentState,item.Metadata,destination.Order))).Outcome==Outcome.InvalidInput,
            "restore cannot cross boards");
        Check((await f.Command((e,n)=>new RestoreCardMutation(e,n,item.Id,otherColumn.Id,item.ContentState,item.Metadata,otherColumn.Order))).Outcome==Outcome.Success &&
            (await f.App.ListDeletedCardsAsync(f.Owner,otherBoard.Id,page.NextCursor)).Outcome==Outcome.StalePrecondition,
            "restore invalidates deleted traversal");
        f.Claim(worker,first.Id);
        settings=(await f.App.ReadStateSettingsAsync(f.Owner,board.Id))!;
        source=settings.Columns.Single(c=>c.Name=="QA");
        target=settings.Columns.Single(c=>c.Name=="Ship");
        Check((await f.Command((e,n)=>Remove(e,n))).Outcome==Outcome.AlreadyProcessing && await f.App.ReadColumnAsync(f.Owner,source.Id)!=null,"active claim blocks removal");
        var middle=settings.Columns.Where(c=>c.Kind=="Intermediate").ToArray();
        var reorder=new ReorderStateMutation(await f.Context(),PhaseOneProof.Fixture.Nonce(),board.Id,
            middle[^1].Id,middle[0].Id,true,settings.Board.Administration);
        foreach(var denied in new[]{reader,limited,bot})
            Check((await f.App.ExecuteAsync(denied,reorder with {OperationContext=await f.Context(denied),OperationNonce=PhaseOneProof.Fixture.Nonce()})).Outcome==Outcome.PermissionDenied,
                "only board-wide humans can reorder states");
        Check((await f.Command((e,n)=>reorder with {OperationContext=e,OperationNonce=n,AnchorId=ready.Id})).Outcome==Outcome.InvalidInput,
            "fixed endpoints cannot be reorder anchors");
        Check((await f.App.ExecuteAsync(f.Owner,reorder)).Outcome==Outcome.Success && (await f.App.ExecuteAsync(f.Owner,reorder)).Replayed,
            "state reorder commits once with replay");
        var after=(await f.App.ReadStateSettingsAsync(f.Owner,board.Id))!;
        Check(after.Columns[0].Kind=="Ready" && after.Columns[1].Id==middle[^1].Id && after.Columns[^1].Kind=="Done" &&
            after.Columns.All(c=>settings.Columns.Contains(c)) && after.Board.Administration!=settings.Board.Administration,
            "persisted reorder changes only board administration");
        Check((await f.Command((e,n)=>reorder with {OperationContext=e,OperationNonce=n})).Outcome==Outcome.StalePrecondition,
            "stale reorder refused");
        f.Sql($"UPDATE Installation SET Generation='{Guid.NewGuid()}'");
        Check((await f.App.CardHistoryAsync(f.Owner,first.Id,recent.NextCursor)).Outcome==Outcome.StalePrecondition,"restore generation invalidates history cursor");
    }
}
