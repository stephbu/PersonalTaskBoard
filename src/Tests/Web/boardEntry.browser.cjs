const {launch}=require('./browser.cjs');
const assert=require('node:assert/strict');
const test=require('node:test');

async function fixture(t,mode){
 const browser=await launch();t.after(()=>browser.close());
 const page=await browser.newPage({viewport:{width:1280,height:720},hasTouch:true});
 page.setDefaultTimeout(5000);
 const board={id:'b'.repeat(32),name:'Beyond first picker'};
 const columns=[{id:'ready',name:'Ready',kind:'Ready',order:{counter:1}}];
 let stateCalls=0;
 await page.route('**/*',async route=>{
  const req=route.request(),url=new URL(req.url()),path=url.pathname;
  if(url.origin!=='https://fixture.invalid')return route.abort();
  if(path==='/'||/^\/boards\/[a-f0-9]{32}$/.test(path))return route.fulfill({path:'src/Kanban.Web/dist/index.html'});
  if(/^\/assets\/[^/]+$/.test(path))return route.fulfill({path:'src/Kanban.Web/dist'+path});
  if(path==='\/api\/v2\/session'){
   if(mode==='connection')return route.abort('failed');
   if(mode==='signed-out')return route.fulfill({status:401,json:{outcome:'unauthorized'}});
   return route.fulfill({json:{principalId:'fixture-principal',principalName:'Fixture User',csrfToken:'fixture'}});
  }
  if(path==='\/api\/v2\/boards'){
   if(mode==='authorized'||mode==='beyond'||mode==='expired')return route.fulfill({json:{boards:mode==='beyond'?[{id:'a'.repeat(32),name:'First page'}]:[board],nextCursor:mode==='beyond'?'next-page':null,canCreateBoard:false}});
   if(mode==='owner-empty')return route.fulfill({json:{boards:[],nextCursor:null,canCreateBoard:true}});
   if(mode==='500')return route.fulfill({status:500,json:{outcome:'service_unavailable'}});
   return route.fulfill({json:{boards:[],nextCursor:null,canCreateBoard:false}});
  }
  if(path===`\/api\/v2\/boards\/${board.id}\/states`){
   stateCalls++;
   if(mode==='access'||mode==='unknown')return route.fulfill({status:404,json:{outcome:'not_found'}});
   if(mode==='500')return route.fulfill({status:500,json:{outcome:'service_unavailable'}});
   if(mode==='expired'&&stateCalls>1)return route.fulfill({status:401,json:{outcome:'unauthorized'}});
   return route.fulfill({json:{board,columns,canOrganize:true,canManageDeletedCards:false}});
  }
  if(/^\/api\/v2\/columns\/ready\/cards/.test(path))return route.fulfill({json:{cards:[],hiddenCount:0,nextCursor:null,orderRevision:{counter:1}}});
  return route.fulfill({status:404,json:{outcome:'not_found'}});
 });
 return {page,board};
}

test('Signed-out home and board entry preserve a canonical board return URL',async t=>{
 const {page}=await fixture(t,'signed-out');
 await page.goto('https://fixture.invalid/');
 await page.getByRole('heading',{name:'Your board starts here'}).waitFor();
 await page.getByRole('link',{name:'Sign in with Google'}).waitFor();
 await page.goto('https://fixture.invalid/boards/'+('b'.repeat(32)));
 await page.getByRole('heading',{name:'Sign in to open this board'}).waitFor();
 const link=page.getByRole('link',{name:'Sign in with Google'});
 assert.equal(new URL(await link.getAttribute('href'),'https://fixture.invalid').searchParams.get('returnUrl'),'/boards/'+('b'.repeat(32)));
});

test('Signed-in access-needed and 401 expiry use non-disclosing states',async t=>{
 const {page,board}=await fixture(t,'access');
 await page.goto('https://fixture.invalid/boards/'+board.id);
 await page.getByRole('heading',{name:'Board access needed'}).waitFor();
 await page.getByText('Signed in as Fixture User.',{exact:false}).waitFor();
 assert.equal(await page.getByRole('link',{name:'Request access'}).count(),0);
 await page.goto('https://fixture.invalid/boards/'+board.id);

 const expired=await fixture(t,'expired');
 await expired.page.goto('https://fixture.invalid/boards/'+board.id);
 await expired.page.getByRole('navigation',{name:'Board navigation'}).waitFor();
 await expired.page.getByRole('button',{name:'Refresh',exact:true}).click();
 await expired.page.getByRole('heading',{name:'Sign in to open this board'}).waitFor();
 assert.equal(new URL(await expired.page.getByRole('link',{name:'Sign in with Google'}).getAttribute('href'),'https://fixture.invalid').searchParams.get('returnUrl'),'/boards/'+board.id);
});

test('Transient 5xx and a valid linked board beyond the first picker page',async t=>{
 const failed=await fixture(t,'500');
 await failed.page.goto('https://fixture.invalid/boards/'+('b'.repeat(32)));
 await failed.page.getByRole('heading',{name:'Board temporarily unavailable'}).waitFor();
 await failed.page.getByRole('button',{name:'Retry'}).waitFor();

 const connection=await fixture(t,'connection');
 await connection.page.goto('https://fixture.invalid/boards/'+('b'.repeat(32)));
 await connection.page.getByRole('heading',{name:'Board temporarily unavailable'}).waitFor();
 assert.equal(await connection.page.getByRole('link',{name:'Sign in with Google'}).count(),0);

 const beyond=await fixture(t,'beyond');
 await beyond.page.goto('https://fixture.invalid/boards/'+beyond.board.id);
 await beyond.page.getByRole('navigation',{name:'Board navigation'}).waitFor();
 await beyond.page.getByLabel('Board',{exact:true}).waitFor();
 assert.equal(await beyond.page.getByLabel('Board',{exact:true}).inputValue(),beyond.board.id);
});


test('Only an eligible owner is offered initial setup on an empty home',async t=>{
 const owner=await fixture(t,'owner-empty');
 await owner.page.goto('https://fixture.invalid/');
 await owner.page.getByText('No boards are shared with you yet.').waitFor();
 assert.equal(await owner.page.getByRole('link',{name:'Create initial board'}).getAttribute('href'),'/setup');
 const reader=await fixture(t,'empty');
 await reader.page.goto('https://fixture.invalid/');
 await reader.page.getByText('No boards are shared with you yet.').waitFor();
 assert.equal(await reader.page.getByRole('link',{name:'Create initial board'}).count(),0);
});
