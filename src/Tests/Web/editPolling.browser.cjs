// Phase 5 browser proof against built assets and isolated HTTP responses.
const {chromium}=require('playwright');
const assert=require('node:assert/strict');
const test=require('node:test');

test('Polling retains selection, scroll and draft until a stale edit is reconciled',async t=>{
 const browser=await chromium.launch({chromiumSandbox:true});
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
 let boardReads=0,readyReads=0;
 await page.route('**/*',async route=>{
   const req=route.request();
   const {origin,pathname}=new URL(req.url());
   if(origin!=='https://fixture.invalid')return route.abort();
   if(pathname==='/'||/^\/assets\/[\w.-]+$/.test(pathname))
     return route.fulfill({path:'src/Kanban.Web/dist'+(pathname==='/'?'/index.html':pathname)});
   let json;
   switch(req.method()+' '+pathname){
     case 'GET /api/v1/session':json={principalId:'editor',csrfToken:'fixture'};break;
     case 'GET /api/v1/boards':json={boards:[board]};break;
     case 'GET /api/v1/boards/sample/states':boardReads++;json={board,columns,canOrganize:true};break;
     case 'GET /api/v1/columns/ready/cards':readyReads++;json={cards,orderRevision:'o1'};break;
     case 'GET /api/v1/columns/done/cards':json={cards:[]};break;
     case 'GET /api/v1/cards/task24/activity':
       json={workerName:null,principalName:null,principalId:null,claimExpiresAt:null};break;
     case 'GET /api/v1/cards/task24':json=cards[24];break;
     case 'POST /api/v1/operation-contexts':json={operationContext:'fixture'};break;
     case 'POST /api/v1/cards/edit':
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
 const card=lane.locator('.card').nth(24);
 await card.tap();
 await page.getByText('Not currently claimed').waitFor();
 const title=page.locator('.details input').first();
 const draft='Route 24 — check northern entrance';
 await title.fill(draft);
 const scroll=await lane.evaluate(e=>e.scrollTop);
 assert(scroll>0);
 cards[24]={...cards[24],title:'Updated by another editor',contentState:'v2',contentIfMatch:'"v2"'};
 const initialBoardReads=boardReads,initialReadyReads=readyReads;
 await page.clock.fastForward(4999);
 assert.equal(boardReads,initialBoardReads);
 assert.equal(readyReads,initialReadyReads);
 assert.equal(await card.locator('strong').innerText(),'Route 24');
 await page.clock.fastForward(1);
 await card.getByText(cards[24].title).waitFor();
 assert.equal(boardReads,initialBoardReads+1);
 assert.equal(readyReads,initialReadyReads+1);
 assert.equal(await card.getAttribute('aria-pressed'),'true');
 assert.equal(await lane.evaluate(e=>e.scrollTop),scroll);
 assert.equal(await title.inputValue(),draft);
 assert.equal(edits.length,0);
 const button=name=>page.getByRole('button',{name,exact:true});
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
