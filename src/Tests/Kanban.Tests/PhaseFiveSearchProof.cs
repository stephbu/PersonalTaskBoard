using Kanban.Application;
using Microsoft.Extensions.Configuration;
using System.Text;
using System.Text.Json;
internal static class PhaseFiveSearchProof {
    static int checks;
    static void Check(bool value,string name){if(!value)throw new Exception("Search: "+name);checks++;Console.WriteLine("PASS Search "+name);}
    static Card Data(CommandResult result)=>JsonSerializer.Deserialize<MutationData>(result.Payload!)!.Card!;
    public static async Task RunAsync(){
        var terms=SearchExpression.Parse("tag:\"UI,UX\" state:Doing assignedto:\"Codex CLI\" café");
        Check(terms.Tags.SequenceEqual(new[]{"UI,UX"})&&terms.States.SequenceEqual(new[]{"Doing"})&&terms.AssignedTo.SequenceEqual(new[]{"Codex CLI"})&&terms.Text=="café","prefix parser preserves quoted values and literal card text");
        Check(SearchExpression.Parse("column:Doing").Text=="column:Doing","unknown prefixes remain literal; state is the supported prefix");
        foreach(var bad in new[]{"tag:","assignedto:\"unfinished","state:\"\""}){var rejected=false;try{SearchExpression.Parse(bad);}catch(ArgumentException){rejected=true;}Check(rejected,"malformed prefix value rejects: "+bad);}
        using(var configStream=new MemoryStream(Encoding.UTF8.GetBytes("{\"Visibility\":{\"InactiveHours\":null,\"BoardHours\":{\"proof-board\":12}}}"))) {
            var policy=new ConfigurationBuilder().AddJsonStream(configStream).Build().GetSection("Visibility").Get<DoneVisibilityPolicy>()!;policy.Validate();
            Check(policy.InactiveHours is null && policy.InactivityMilliseconds("proof-board")==43200000,"operator configuration binds disablement and per-board overrides");
        }
        using var f=new PhaseOneProof.Fixture();var search=new BoardSearch(f.Store.Transactions);var (board,ready)=await f.Board();
        var columns=await f.App.ListColumnsAsync(f.Owner,board.Id);var doing=columns.Single(c=>c.Kind=="Intermediate");var done=columns.Single(c=>c.Kind=="Done");var started=f.Clock.Utc;
        for(var i=0;i<51;i++)await f.Card(board.Id,ready.Id,"background "+i);
        var target=await f.Card(board.Id,ready.Id,"Café target literal%_");
        target=Data(await f.Command((e,n)=>new EditCardMutation(e,n,target.Id,target.Title,"needle in description",target.ContentState)));
        target=Data(await f.Command((e,n)=>new TagCardMutation(e,n,target.Id,["UI,UX","BUG"],target.Metadata)));
        var active=await f.Card(board.Id,doing.Id,"processing card");await f.Card(board.Id,done.Id,"finished card");
        Check((await search.ReadAsync(f.Owner,board.Id,new("cAFÉ"))).Cards.Single().Id==target.Id,"Unicode case-insensitive search finds a match beyond the initial 50 cards");
        Check((await search.ReadAsync(f.Owner,board.Id,new("%_"))).Cards.Single().Id==target.Id,"wildcard characters are literal substrings");
        Check((await search.ReadAsync(f.Owner,board.Id,new("needle"))).Cards.Single().Id==target.Id,"descriptions participate in literal search");
        Check((await search.ReadAsync(f.Owner,board.Id,new("ui,ux"))).Cards.Single().Id==target.Id,"unprefixed text also matches routing tags");
        Check((await search.ReadAsync(f.Owner,board.Id,new("Doing"))).Cards.Single().Id==active.Id,"unprefixed text also matches state names");
        Check((await search.ReadAsync(f.Owner,board.Id,new("tag:bug state:Ready"))).Cards.Single().Id==target.Id,"tag and state prefixes intersect");
        Check((await search.ReadAsync(f.Owner,board.Id,new("tag:missing state:Ready"))).Cards.Length==0,"categories impose AND rather than broadening results");
        Check((await search.ReadAsync(f.Owner,board.Id,new("finished"))).Cards.Length==1 && (await search.ReadAsync(f.Owner,board.Id,new("state:Done"))).Cards.Length==1,"fresh Done cards remain visible in default and explicit state searches");
        var worker=new WorkerBinding("search-agent","QUALITY-1",Guid.NewGuid());f.Identity(worker.PrincipalId);f.Session(worker);f.Claim(worker,active.Id);var secondWorker=new WorkerBinding(worker.PrincipalId,"QUALITY-2",Guid.NewGuid());f.Session(secondWorker);f.Claim(secondWorker,target.Id);
        Check((await search.ReadAsync(f.Owner,board.Id,new("assignedto:proof"))).Cards.Length==2,"assignedto uses actual live worker display name");
        Check((await search.ReadAsync(f.Owner,board.Id,new("assignedto:BUG"))).Cards.Length==0,"routing tags never imply claim ownership");
        var first=await search.ReadAsync(f.Owner,board.Id,new(),1);
        Check(first.NextCursor is not null && (await search.ReadAsync(f.Owner,board.Id,new("different"),1,first.NextCursor)).Outcome==Outcome.StalePrecondition,"cursor binds the normalized query");
        var all=new List<Card>();string? cursor=null;
        do{var page=await search.ReadAsync(f.Owner,board.Id,new(IncludeDone:true),7,cursor);Check(page.Outcome==Outcome.Success,"bounded search page succeeds");all.AddRange(page.Cards);cursor=page.NextCursor;}while(cursor is not null);
        Check(all.Count==54&&all.Select(c=>c.Id).Distinct().Count()==54&&all[^1].ColumnId==done.Id,"complete traversal is unique and ordered by state then priority");
        var reader=new PhaseOneProof.Actor("search-reader",true,"reader-session");f.Identity(reader.PrincipalId);
        await f.Command((e,n)=>new GrantBoardMutation(e,n,reader.PrincipalId,board.Id,BoardRole.Reader,[ready.Id]));
        Check((await search.ReadAsync(reader,board.Id,new("state:Doing",IncludeDone:true))).Cards.Length==0,"selected-column grants filter before paging");
        Check((await search.ReadAsync(reader,"missing-board",new())).Outcome==Outcome.PermissionDenied,"inaccessible and missing boards reveal no search data");
        var pending=await search.ReadAsync(f.Owner,board.Id,new(),1);
        var changedCard=pending.Cards[0];await f.Command((e,n)=>new EditCardMutation(e,n,changedCard.Id,"changed match",null,changedCard.ContentState));
        Check((await search.ReadAsync(f.Owner,board.Id,new(),1,pending.NextCursor)).Outcome==Outcome.StalePrecondition,"content changes explicitly invalidate search traversal");
        var assigned=await search.ReadAsync(f.Owner,board.Id,new("assignedto:proof"),1);
        var before=f.Counts();var changed=f.Number("SELECT ChangedAt FROM Cards WHERE Id='"+active.Id+"'");f.Clock.Utc=f.Clock.Utc.AddMinutes(31);
        Check((await search.ReadAsync(f.Owner,board.Id,new("assignedto:proof"),1,assigned.NextCursor)).Outcome==Outcome.StalePrecondition,"claim expiry invalidates assignment traversal without a mutation");
        Check(f.Counts()==before&&f.Number("SELECT ChangedAt FROM Cards WHERE Id='"+active.Id+"'")==changed,"search and time-based filtering do not mutate history or card inactivity");
        var recent=await f.Card(board.Id,done.Id,"recent done");
        var oldDone=(await f.App.ListCardsAsync(f.Owner,done.Id)).Cards.First();
        var visibilityCursor=await search.ReadAsync(f.Owner,board.Id,new(),1);
        var doneCursor=await f.App.ListCardsAsync(f.Owner,done.Id,1);
        var readCounts=f.Counts();f.Clock.Utc=started.AddHours(24);
        Check((await search.ReadAsync(f.Owner,board.Id,new("finished"))).Cards.Length==0 && (await search.ReadAsync(f.Owner,board.Id,new("recent done"))).Cards.Length==1,"Done inactivity uses an exact 24-hour cutoff and preserves newer cards");
        Check((await search.ReadAsync(f.Owner,board.Id,new("state:Done"))).Cards.Length==2,"explicit Done state includes inactive cards");
        Check((await f.App.ListCardsAsync(f.Owner,done.Id)).HiddenCount==1 && (await f.App.ListCardsAsync(f.Owner,done.Id)).Cards.Length==1 && (await f.App.ListCardsAsync(f.Owner,done.Id,includeHidden:true)).Cards.Length==2,"column queries share hiding and explicit include-hidden behavior");
        Check((await f.App.ReadCardAsync(f.Owner,oldDone.Id)) is not null,"hidden is filtering and direct card reads remain authorized");
        Check((await search.ReadAsync(f.Owner,board.Id,new(),1,visibilityCursor.NextCursor)).Outcome==Outcome.StalePrecondition && (await f.App.ListCardsAsync(f.Owner,done.Id,1,doneCursor.NextCursor)).Outcome==Outcome.StalePrecondition,"time-based visibility transitions invalidate both search and column traversal");
        Check(f.Counts()==readCounts,"time-based Done hiding does not create history, audit or operation results");
        var disabled=new BoardSearch(f.Store.Transactions,new(){InactiveHours=null});
        var overridden=new BoardSearch(f.Store.Transactions,new(){BoardHours=new(){[board.Id]=null}});
        Check((await disabled.ReadAsync(f.Owner,board.Id,new("finished"))).Cards.Length==1 && (await overridden.ReadAsync(f.Owner,board.Id,new("finished"))).Cards.Length==1,"global and per-board policies can disable Done inactivity hiding");
        await f.Command((e,n)=>new TagCardMutation(e,n,oldDone.Id,["reactivated"],oldDone.Metadata));
        Check((await search.ReadAsync(f.Owner,board.Id,new("finished"))).Cards.Length==1,"an actual metadata change in Done restores visibility");
        Console.WriteLine($"Phase 5 search checks: {checks}");
    }
}
