// Phase 5 browser proof against built assets and isolated HTTP responses.
const {launch}=require('./browser.cjs');
const assert=require('node:assert/strict');
const test=require('node:test');

async function openBoard(t){
 const browser=await launch();
 t.after(()=>browser.close());
 const page=await browser.newPage({hasTouch:true,viewport:{width:1920,height:720},serviceWorkers:'block'});
 page.setDefaultTimeout(5000);
 const board={id:'sample',name:'Trail guide launch'};
 const columns=['Ready','Done'].map(kind=>({id:kind.toLowerCase(),kind,name:kind}));
 const cards=Array.from({length:32},(_,i)=>({
   id:'task'+i,boardId:board.id,columnId:'ready',title:'Route '+i,description:'Check trail conditions',
   tags:[],metadata:'m1',contentState:'v1',contentIfMatch:'"v1"'
 }));
 const edits=[];
 const reads={board:0,ready:0};
 const posts=[];
 await page.route('**/*',async route=>{
   const req=route.request();
   const {origin,pathname}=new URL(req.url());
   if(origin!=='https://fixture.invalid')return route.abort();
   if(pathname==='/boards/'+board.id)return route.fulfill({path:'src/Kanban.Web/dist/index.html'});
   if(pathname==='/'||/^\/assets\/[\w.-]+$/.test(pathname))
     return route.fulfill({path:'src/Kanban.Web/dist'+(pathname==='/'?'/index.html':pathname)});
   if(req.method()==='POST')posts.push(pathname);
   let json;
   switch(req.method()+' '+pathname){
     case 'GET /api/v2/session':json={principalId:'editor',csrfToken:'fixture'};break;
     case 'GET /api/v2/boards':json={boards:[board]};break;
     case 'GET /api/v2/boards/sample/states':reads.board++;json={board,columns,canOrganize:true};break;
     case 'GET /api/v2/columns/ready/cards':reads.ready++;json={cards,orderRevision:'o1'};break;
     case 'GET /api/v2/columns/done/cards':json={cards:[]};break;
     case 'GET /api/v2/cards/task24/activity':
       json={workerName:null,principalName:null,principalId:null,claimExpiresAt:null};break;
     case 'GET /api/v2/cards/task24':json=cards[24];break;
     case 'POST /api/v2/operation-contexts':json={operationContext:'fixture'};break;
     case 'POST /api/v2/cards/edit':
       edits.push({body:req.postDataJSON(),tag:req.headers()['if-match']});
       return route.fulfill({status:412,json:{outcome:'stale_precondition'}});
     default:return route.fulfill({status:404});
   }
   await route.fulfill({json});
 });
 await page.clock.install({time:new Date('2026-01-01T00:00:00Z')});
 await page.clock.pauseAt(new Date('2026-01-01T00:01:00Z'));
 await page.goto('https://fixture.invalid/');
 const lane=page.locator('.cards').first();
 const button=name=>page.getByRole('button',{name,exact:true});
 await lane.locator('.card').first().waitFor();
 return {page,lane,button,cards,edits,reads,posts};
}

test('Polling retains selection, scroll and draft until a stale edit is reconciled',async t=>{
 const {page,lane,button,cards,edits,reads}=await openBoard(t);
 const card=lane.locator('.card').nth(24);
 await card.tap();
 await page.getByText('Not currently claimed').waitFor();
 const title=page.locator('.details input').first();
 const draft='Route 24 — check northern entrance';
 await title.fill(draft);
 const scroll=await lane.evaluate(e=>e.scrollTop);
 assert(scroll>0);
 cards[24]={...cards[24],title:'Updated by another editor',contentState:'v2',contentIfMatch:'"v2"'};
 const initialBoardReads=reads.board,initialReadyReads=reads.ready;
 await page.clock.fastForward(4999);
 assert.equal(reads.board,initialBoardReads);
 assert.equal(reads.ready,initialReadyReads);
 assert.equal(await card.locator('strong').innerText(),'Route 24');
 await page.clock.fastForward(1);
 await card.getByText(cards[24].title).waitFor();
 assert.equal(reads.board,initialBoardReads+1);
 assert.equal(reads.ready,initialReadyReads+1);
 assert.equal(await card.getAttribute('aria-pressed'),'true');
 assert.equal(await lane.evaluate(e=>e.scrollTop),scroll);
 assert.equal(await title.inputValue(),draft);
 assert.equal(edits.length,0);
 await button('Save changes').tap();
 await page.locator('button').getByText(/Your draft is kept/).waitFor();
 assert.equal(edits.length,1);
 assert.equal(edits[0].body.cardId,'task24');
 assert.equal(edits[0].body.expectedContent,'v1');
 assert.equal(edits[0].tag,'"v1"');
 assert.equal(edits[0].body.title,draft);
 assert.equal(await title.inputValue(),draft);
 const reload=button('Reload current card');
 for(const replace of [false,true]){
   page.once('dialog',dialog=>replace?dialog.accept():dialog.dismiss());
   await reload.tap();
   await page.locator('button[aria-label="Reload current card"]:enabled').waitFor();
   assert.equal(await title.inputValue(),replace?cards[24].title:draft);
 }
 assert.equal(edits.length,1);
});

test('Device intervals preserve a new card through polling, disconnection and reconnect',async t=>{
 const {page,lane,button,cards,reads,posts}=await openBoard(t);
 await lane.locator('.card').last().scrollIntoViewIfNeeded();
 const scroll=await lane.evaluate(e=>e.scrollTop);
 assert(scroll>0);
 cards[0].title='Refreshed manually';
 await button('Refresh').tap();
 await lane.getByText(cards[0].title).waitFor();
 assert.equal(await lane.evaluate(e=>e.scrollTop),scroll);
 await button('New card').tap();
 const draft=page.getByLabel('Title (required)',{exact:true});
 const title='Survey the east trail';
 await draft.fill(title);
 const setup=page.getByRole('dialog',{name:'New card'}).getByRole('button',{name:'Board setup'});
 const interval=page.getByLabel('Auto-refresh on this device');
 for(const seconds of [10,30,60]){
   await setup.tap();
   await interval.selectOption(String(seconds));
   await button('Close board setup').tap();
   const before={...reads};
   cards[0].title='Update at '+seconds;
   await page.clock.fastForward(seconds*1000-1);
   assert.deepEqual(reads,before);
   await page.clock.fastForward(1);
   await lane.getByText(cards[0].title).waitFor();
   assert.deepEqual(reads,{board:before.board+1,ready:before.ready+1});
   assert.equal(await draft.inputValue(),title);
 }
 const before={...reads};
 await page.context().setOffline(true);
 await page.locator('.offline-status').waitFor();
 assert(await button('Create card').isDisabled());
 const revised=title+' at sunrise';
 await draft.fill(revised);
 await draft.evaluate(field=>field.form.requestSubmit());
 await page.clock.fastForward(60000);
 assert.deepEqual(posts,[]);
 assert.deepEqual(reads,before);
 cards[0].title='Reconnected';
 await page.context().setOffline(false);
 await lane.getByText('Reconnected').waitFor();
 assert.deepEqual(reads,{board:before.board+1,ready:before.ready+1});
 assert.equal(await draft.inputValue(),revised);
 assert(await button('Create card').isEnabled());
 assert.deepEqual(posts,[]);
 await draft.fill('');
 await page.reload();
 await button('Board setup').tap();
 assert.equal(await interval.inputValue(),'60');
});

test('An offline edit keeps drafts and rechecks ownership on reconnect',async t=>{
 const {page,lane,button,posts}=await openBoard(t);
 await lane.locator('.card').nth(24).tap();
 await page.getByText('Not currently claimed').waitFor();
 const title=page.getByRole('textbox',{name:'Title',exact:true});
 const tags=page.getByRole('textbox',{name:/Routing tags/});
 await title.fill('Review east gate');
 await tags.fill('FIELD');
 const controls=['Move up in priority','Move down in priority','Reload current card'];
 for(const name of controls)assert(await button(name).isEnabled(),name);
 await page.context().setOffline(true);
 await page.locator('.offline-status').waitFor();
 await tags.fill('FIELD\nMAPS');
 await tags.evaluate(field=>field.form.requestSubmit());
 for(const name of [...controls,'Save tags'])assert(await button(name).isDisabled(),name);
 assert.equal(await title.isEditable(),false);
 assert.deepEqual(posts,[]);
 await page.route('https://fixture.invalid/api/v2/cards/task24/activity',route=>route.fulfill({json:{
   principalId:'agent',principalName:'Field notes',workerName:'Surveyor',claimExpiresAt:'2026-01-01T00:12:00Z'
 }}),{times:1});
 await page.context().setOffline(false);
 await page.getByText(/Processing: Surveyor/).waitFor();
 assert.equal(await title.inputValue(),'Review east gate');
 assert.equal(await tags.inputValue(),'FIELD\nMAPS');
 assert.equal(await title.isEditable(),false);
 assert(await button('Save tags').isEnabled());
 for(const name of controls)assert(await button(name).isEnabled(),name);
 await page.clock.fastForward(5000);
 await page.getByText('Not currently claimed').waitFor();
 assert.equal(await title.inputValue(),'Review east gate');
 assert.equal(await tags.inputValue(),'FIELD\nMAPS');
 assert(await title.isEditable());
 assert(await button('Save changes').isEnabled());
 assert.deepEqual(posts,[]);
});

test('A Reader downgrade blocks an uncertain v2 card retry and preserves the draft',async t=>{
 const {page,lane,button,posts}=await openBoard(t);
 await lane.locator('.card').nth(24).tap();
 await page.getByText('Not currently claimed').waitFor();
 const title=page.getByRole('textbox',{name:'Title',exact:true});
 await title.fill('Keep this uncertain edit');
 await page.route('https://fixture.invalid/api/v2/cards/edit',route=>{posts.push('/api/v2/cards/edit');return route.fulfill({status:503,json:{outcome:'contention'}});});
 await button('Save changes').tap();
 await button('Retry original save').waitFor();
 assert.equal(posts.filter(path=>path==='/api/v2/cards/edit').length,1);
 await page.route('https://fixture.invalid/api/v2/boards/sample/states',route=>route.fulfill({json:{
   board:{id:'sample',name:'Trail guide launch'},columns:['Ready','Done'].map(kind=>({id:kind.toLowerCase(),name:kind,kind})),canOrganize:false
 }}));
 await page.clock.fastForward(5000);
 await page.getByText('Read-only access. Copy your edits before closing.').waitFor();
 assert.equal(await button('Retry original save').count(),0,'A Reader must reconcile without resending a v2 card mutation');
 assert.equal(await button('Refresh saved cards').count(),1);
 assert.equal(await title.inputValue(),'Keep this uncertain edit');
 assert.equal(posts.filter(path=>path==='/api/v2/cards/edit').length,1);
});


test('Failed board polls and missing column pages preserve an open draft',async t=>{
 const {page,lane,button,posts}=await openBoard(t);
 await button('New card').tap();
 const title=page.getByLabel('Title (required)',{exact:true});
 await title.fill('Keep this draft through failures');
 await page.route('https://fixture.invalid/api/v2/boards/sample/states',route=>route.fulfill({status:503,json:{outcome:'service_unavailable'}}),{times:1});
 await page.clock.fastForward(5000);
 await page.getByRole('button',{name:/Dismiss notification: Error: service_unavailable/}).waitFor();
 assert.equal(await title.inputValue(),'Keep this draft through failures');
 assert.equal(await page.getByRole('heading',{name:'Board temporarily unavailable'}).count(),0);
 await page.route('https://fixture.invalid/api/v2/columns/ready/cards?*',route=>route.fulfill({status:404,json:{outcome:'not_found'}}),{times:1});
 await page.clock.fastForward(5000);
 await page.getByRole('button',{name:/Dismiss notification: Warning: not_found/}).waitFor();
 assert.equal(await title.inputValue(),'Keep this draft through failures');
 assert.equal(await page.getByRole('heading',{name:'Board access needed'}).count(),0);
 assert.equal(await lane.locator('.card').count(),32);
 assert.deepEqual(posts,[]);
});
