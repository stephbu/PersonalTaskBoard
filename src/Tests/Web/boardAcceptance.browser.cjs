// Production-bundle interaction proofs with isolated HTTP fixtures; no live identities.
const {launch}=require('./browser.cjs');
const assert=require('node:assert/strict');
const test=require('node:test');

async function fixture(t,{width=1920,height=720,reader=false}={}){
 const browser=await launch();t.after(()=>browser.close());
 const page=await browser.newPage({viewport:{width,height},hasTouch:true,serviceWorkers:'block'});
 page.setDefaultTimeout(5000);
 const board={id:'a'.repeat(32),name:'Acceptance board'};
 const columns=['Ready','Doing','Done'].map((name,i)=>({id:name.toLowerCase(),name,kind:i===1?'Intermediate':name,order:{counter:1}}));
 let serial=1;
 const make=(id,title,columnId='ready')=>({id,boardId:board.id,columnId,title,description:null,tags:[],deleted:false,
   contentState:{counter:serial++},metadata:{counter:serial++},contentIfMatch:'"content-'+serial+'"',metadataIfMatch:'"metadata-'+serial+'"'});
 const cards=[make('first','<img src=x onerror="window.injected=true">'),make('second','Second task'),make('hidden','Old Done task','done')];
 const writes=[];
 let historyReads=0;
 const live=column=>cards.filter(c=>!c.deleted&&c.columnId===column);
 const update=(card,fields)=>Object.assign(card,fields,{contentState:{counter:serial++},metadata:{counter:serial++},
   contentIfMatch:'"content-'+serial+'"',metadataIfMatch:'"metadata-'+serial+'"'});
 await page.route('**/*',async route=>{
   const req=route.request(),url=new URL(req.url()),path=url.pathname;
   if(url.origin!=='https://fixture.invalid')return route.abort();
   if(path==='/'||path==='/boards/'+board.id)return route.fulfill({path:'src/Kanban.Web/dist/index.html'});
   if(/^\/assets\/[\w.-]+$/.test(path))return route.fulfill({path:'src/Kanban.Web/dist'+path});
   let json;
   const method=req.method();
   if(method==='POST'){
     const body=req.postDataJSON();
     if(path==='/api/v2/operation-contexts')return route.fulfill({json:{operationContext:'fixture-context'}});
     assert.equal(reader,false,'Reader must not send a mutation');
     assert.equal(body.operationContext,'fixture-context');
     assert.match(body.operationNonce,/^[a-f0-9]{32}$/);
     writes.push({path,body,tag:req.headers()['if-match']});
     let card=cards.find(c=>c.id===body.cardId);
     if(path==='/api/v2/cards'){
       card=make('created',body.title,body.columnId);Object.assign(card,{description:body.description,tags:body.tags});cards.push(card);
     }else{
       assert(card,'Mutation must target an existing card');
       assert(req.headers()['if-match'],'Conditional card changes must send If-Match');
       if(path.endsWith('/edit'))update(card,{title:body.title,description:body.description});
       else if(path.endsWith('/tags'))update(card,{tags:body.tags});
       else if(path.endsWith('/move'))update(card,{columnId:body.destinationColumnId});
       else if(path.endsWith('/rank')){
         const anchor=cards.find(c=>c.id===body.anchorId);assert(anchor&&anchor!==card);
         assert.equal(anchor.columnId,card.columnId);
         cards.splice(cards.indexOf(card),1);cards.splice(cards.indexOf(anchor)+(body.before?0:1),0,card);update(card,{});
       }else if(path.endsWith('/delete'))update(card,{deleted:true});
       else if(path.endsWith('/restore'))update(card,{deleted:false,columnId:body.destinationColumnId});
       else throw new Error('Unexpected write '+path);
     }
     for(const column of columns)column.order={counter:serial++};
     return route.fulfill({json:{outcome:'success',replayed:false,data:{card}}});
   }
   if(path==='/api/v2/session')json={principalId:'owner',csrfToken:'fixture'};
   else if(path==='/api/v2/boards')json={boards:[board],canCreateBoard:!reader};
   else if(path===`/api/v2/boards/${board.id}/states`)json={board,columns,canOrganize:!reader,canChangeList:!reader,canManageDeletedCards:!reader};
   else if(path===`/api/v2/boards/${board.id}/columns`)json={columns};
   else if(/^\/api\/v2\/columns\/[^/]+$/.test(path))json=columns.find(c=>c.id===path.split('/')[4]);
   else if(path===`/api/v2/boards/${board.id}/search`){
     const q=url.searchParams.get('q')?.replace(/^tag:/,'').toLowerCase()||'';
     json={cards:cards.filter(c=>!c.deleted&&(c.title.toLowerCase().includes(q)||c.tags.some(tag=>tag.toLowerCase().includes(q)))),nextCursor:null};
   }else if(path===`/api/v2/admin/boards/${board.id}/deleted-cards`)json={entries:cards.filter(c=>c.deleted).map(card=>({card,contentIfMatch:card.contentIfMatch,formerStateRemoved:false})),nextCursor:null};
   else if(/^\/api\/v2\/columns\/[^/]+\/cards$/.test(path)){
     const id=path.split('/')[4],included=url.searchParams.get('includeHidden')==='true';
     json={cards:live(id).filter(c=>c.id!=='hidden'||included),hiddenCount:id==='done'?1:0,nextCursor:null,orderRevision:columns.find(c=>c.id===id).order};
   }else if(/^\/api\/v2\/cards\/[^/]+\/activity$/.test(path)){
     const card=cards.find(c=>c.id===path.split('/')[4]);
     json={card,contentIfMatch:card.contentIfMatch,workerName:null,principalName:null,principalId:null,claimExpiresAt:null};
   }else if(/^\/api\/v2\/cards\/[^/]+\/history$/.test(path)){
     historyReads++;
     json={entries:[{ordinal:historyReads,generation:'fixture',change:historyReads,eventIndex:0,resourceId:path.split('/')[4],actorId:'owner',eventType:'card.finished',
       reason:null,workerName:'Quality-1',at:'2026-01-01T00:00:00Z',completion:{summary:'<script>window.injected=true</script>',links:['https://example.test/result','javascript:alert(1)']}}],nextCursor:historyReads===1?'older':null};
   }else if(/^\/api\/v2\/cards\/[^/]+$/.test(path))json=cards.find(c=>c.id===path.split('/')[4]);
   else return route.fulfill({status:404});
   return route.fulfill({json});
 });
 await page.goto('https://fixture.invalid/');
 await page.locator('.card').first().waitFor();
 return {page,board,cards,writes,button:name=>page.getByRole('button',{name,exact:true})};
}

test('Touch workflows create, edit, rank, move, filter, inspect history and restore at 1920 × 720',async t=>{
 const {page,cards,writes,button}=await fixture(t);
 // Plain text remains inert; all essential moves use visible controls rather than dragging.
 assert.equal(await page.locator('.card img').count(),0);
 await button('New card').tap();
 const undersized=await page.getByRole('dialog',{name:'New card',exact:true}).locator('button,input,select,textarea').evaluateAll(elements=>elements
   .filter(e=>e.getBoundingClientRect().width>0&&e.getBoundingClientRect().height>0)
   .filter(e=>e.getBoundingClientRect().width<44||e.getBoundingClientRect().height<44).map(e=>e.getAttribute('aria-label')||e.textContent));
 assert.deepEqual(undersized,[],'Essential touch fields and buttons must be at least 44 × 44 CSS pixels');
 await page.getByLabel('Title (required)',{exact:true}).fill('Survey the east trail');
 await page.getByLabel('Description',{exact:true}).fill('Check water stops');
 await page.getByLabel('Routing tags (one per line)',{exact:true}).fill('FIELD');
 await button('Create card').tap();
 await page.getByRole('dialog',{name:'Card details',exact:true}).waitFor();
 await page.getByText('Not currently claimed').waitFor();
 await page.getByLabel('Title',{exact:true}).fill('Survey the west trail');
 await page.getByRole('textbox',{name:/Routing tags/}).fill('FIELD\nMAPS');
 await button('Save changes').tap();
 await page.getByRole('button',{name:/Dismiss notification: Card saved/}).waitFor();
 await button('Move up in priority').tap();
 await page.getByRole('button',{name:/Dismiss notification: Card priority updated/}).waitFor();
 const ranked=writes.find(w=>w.path.endsWith('/rank'));
 assert.equal(ranked.body.anchorId,'second');assert.equal(ranked.body.before,true);
 await page.getByLabel('Move to state').selectOption('doing');
 await button('Move').tap();
 await page.getByRole('button',{name:/Dismiss notification: Card moved/}).waitFor();
 await button('History').tap();
 const history=page.getByRole('dialog',{name:'Card history',exact:true});
 await history.getByText('Work finished').waitFor();
 assert.equal(await history.locator('script').count(),0);
 assert.equal(await history.getByRole('link').count(),1);
 assert.equal(await history.getByRole('link').getAttribute('rel'),'noopener noreferrer');
 await button('Load older').tap();await history.getByText('Work finished').nth(1).waitFor();
 assert.equal(await history.getByText('Work finished').count(),2);
 await button('Close history').tap();
 assert.equal(await button('History').evaluate(e=>document.activeElement===e),true);
 page.once('dialog',dialog=>dialog.dismiss());await button('Delete card').tap();
 assert.equal(writes.filter(w=>w.path.endsWith('/delete')).length,0);
 page.once('dialog',dialog=>dialog.accept());await button('Delete card').tap();
 await page.getByRole('dialog',{name:'Card details',exact:true}).waitFor({state:'detached'});
 await button('Deleted cards').tap();await button('Survey the west trail').tap();
 page.once('dialog',dialog=>dialog.accept());await button('Restore card').tap();
 await page.getByText('No deleted cards.').waitFor();
 await button('Close deleted cards').tap();
 await page.getByRole('searchbox',{name:'Search and filter',exact:true}).fill('tag:MAPS');
 await page.locator('.card').filter({hasText:'Survey the west trail'}).waitFor();
 assert.equal(await page.locator('.card').count(),1);
 await page.getByRole('button',{name:'Clear search',exact:true}).tap();
 await page.locator('.card').filter({hasText:cards[0].title}).waitFor();
 assert.equal(await page.getByText('Old Done task',{exact:true}).count(),0);
 await button('Include inactive Done').tap();
 await page.getByText('Old Done task',{exact:true}).waitFor();
 assert.equal(await page.evaluate(()=>window.injected),undefined);
 assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),true);
 assert.deepEqual(writes.map(w=>w.path),['/api/v2/cards','/api/v2/cards/edit','/api/v2/cards/tags','/api/v2/cards/rank','/api/v2/cards/move','/api/v2/admin/cards/delete','/api/v2/admin/cards/restore']);
});

test('Keyboard focus and draft remain reachable when the viewport shrinks',async t=>{
 const {page,button,writes}=await fixture(t,{width:320,height:680});
 await button('New card').focus();await page.keyboard.press('Enter');
 const title=page.getByLabel('Title (required)',{exact:true});
 assert.equal(await title.evaluate(e=>document.activeElement===e),true);
 await title.fill('Keep this keyboard draft');
 await page.setViewportSize({width:320,height:320});
 await page.getByLabel('Routing tags (one per line)',{exact:true}).focus();
 await page.keyboard.press('Tab');await page.keyboard.press('Tab');
 assert.equal(await button('Create card').evaluate(e=>document.activeElement===e),true);
 const box=await button('Create card').boundingBox();
 assert(box.y>=0&&box.y+box.height<=320,'Focused save must remain in the reduced viewport');
 const modal=page.getByRole('dialog',{name:'New card',exact:true});
 for(let i=0;i<12;i++){
   await page.keyboard.press('Tab');
   assert(await modal.evaluate(e=>e.contains(document.activeElement)||document.activeElement===document.body),'Tab must not reach the inert board behind the modal');
 }
 assert.equal(await title.inputValue(),'Keep this keyboard draft');
 page.once('dialog',dialog=>dialog.dismiss());await page.keyboard.press('Escape');
 assert.equal(await title.inputValue(),'Keep this keyboard draft');
 await title.fill('');await page.keyboard.press('Escape');
 await modal.waitFor({state:'detached'});
 assert.equal(await button('New card').evaluate(e=>document.activeElement===e),true);
 assert.deepEqual(writes,[]);
});

test('Readers can inspect safe history without mutation controls',async t=>{
 const {page,button,writes}=await fixture(t,{reader:true,width:320,height:680});
 await page.locator('.card').first().tap();
 await page.getByText('Not currently claimed').waitFor();
 assert.equal(await page.getByLabel('Title',{exact:true}).isEditable(),false);
 for(const name of ['Save changes','Delete card','Move','Move up in priority','Move down in priority'])assert.equal(await button(name).count(),0,name);
 await button('History').tap();await page.getByText('Work finished').waitFor();
 await button('Close history').tap();await button('Close card details').tap();
 assert.equal(await button('New card').count(),0);
 assert.equal(await button('Deleted cards').count(),0);
 assert.deepEqual(writes,[]);
});
