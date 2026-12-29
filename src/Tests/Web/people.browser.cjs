const assert=require('node:assert/strict');
const {launch}=require('./browser.cjs');
const test=require('node:test');

test('People separates authorized users, new invitations and pending responses',async t=>{
 const browser=await launch();
 t.after(()=>browser.close());
 const page=await browser.newPage({hasTouch:true,viewport:{width:320,height:680},serviceWorkers:'block'});
 page.setDefaultTimeout(5000);
 const board={id:'a'.repeat(32),name:'Trail guide launch'};
 const otherBoard={id:'b'.repeat(32),name:'First listed board'};
 const columns=['Ready','Done'].map(kind=>({id:kind.toLowerCase(),kind,name:kind}));
 const base='/api/v2/admin/boards/'+board.id;
 const recipient='walker@example.test';
 const url='https://fixture.invalid/?invitation#invite=fixture-only';
 const expiresAt='2030-04-30T12:00:00Z';
 const administration={counter:1};
 const writes=[],adminReads=[];
 let enabled=true,serviceDeleted=false;
 let removed=false,role=1;
 let pending=[],admin=true,signedIn=true;
 await page.route('**/*',async route=>{
   const req=route.request();
   const {origin,pathname}=new URL(req.url());
   if(origin!=='https://fixture.invalid')return route.abort();
   assert(!req.url().includes('fixture-only'));
   if(pathname==='/'||pathname==='/boards/'+board.id)return route.fulfill({path:'src/Kanban.Web/dist/index.html'});
   if(/^\/assets\/[\w.-]+$/.test(pathname))return route.fulfill({path:'src/Kanban.Web/dist'+pathname});
   let json;
   if(req.method()==='GET'&&pathname.startsWith('/api/v2/admin/'))adminReads.push(pathname);
   if(req.method()==='POST'&&pathname!=='/api/v2/operation-contexts')writes.push(req.postDataJSON());
   switch(req.method()+' '+pathname){
     case 'GET /auth/login':
       assert.equal(new URL(req.url()).searchParams.get('returnUrl'),'/?invitation');
       signedIn=true;
       return route.fulfill({contentType:'text/html',body:'<script>location.replace("/?invitation")</script>'});
     case 'GET /api/v2/session':
       if(!signedIn)return route.fulfill({status:401,json:{}});
       json={principalId:'editor',csrfToken:'test'};break;
     case 'GET /api/v2/boards':json={boards:admin?[otherBoard,board]:[board],canCreateBoard:admin};break;
     case 'GET /api/v2/agent-boards':json={entries:(admin?[otherBoard,board]:[board]).map(b=>({...b,role:admin?2:1})),nextCursor:null};break;
     case 'GET /api/v2/agents':json={entries:[],nextCursor:null};break;
     case 'GET /.well-known/oauth-protected-resource/mcp/v3':json={resource:'https://fixture.invalid/mcp/v3'};break;
     case 'GET /.well-known/oauth-authorization-server':json={grant_types_supported:['authorization_code']};break;
     case 'GET /api/v2/boards/'+board.id+'/states':
       assert.equal(new URL(req.url()).searchParams.has('includeClients'),false);
       json={board,columns,canViewMembers:admin};break;
     case 'GET /api/v2/boards/'+otherBoard.id+'/states':json={board:otherBoard,columns,canViewMembers:true};break;
     case 'GET /api/v2/admin/boards/'+otherBoard.id+'/members':json={entries:[]};break;
     case 'GET /api/v2/columns/ready/cards':
     case 'GET /api/v2/columns/done/cards':json={cards:[]};break;
     case 'GET '+base+'/members':json={entries:removed?[]:[{enabled:true,grant:{principalId:'google:alex',boardId:board.id,
       role,administration,administrationIfMatch:'"v1"',columns:null}}]};break;
     case 'GET /api/v2/admin/accounts':
       json={entries:[{principalId:'owner',administrator:true,enabled:true,administration},
         {principalId:'google:alex',administrator:false,enabled,administration}]};break;
     case 'GET /api/v2/admin/confidential-clients':
       json={entries:serviceDeleted?[]:[{id:'service-one',name:'Service one',principalId:'agent:one',enabled:true,agentEnabled:true,administration}],nextCursor:null};break;
     case 'GET /api/v2/admin/credentials':json={entries:[],nextCursor:null};break;
     case 'POST /api/v2/admin/oauth-clients/delete':
       serviceDeleted=true;json={outcome:'success',data:{security:{deletedClientId:'service-one'}}};break;
     case 'POST /api/v2/admin/accounts/status':
       enabled=req.postDataJSON().enabled;json={data:{}};break;
     case 'POST /api/v2/admin/members/remove':
       assert.equal(req.headers()['if-match'],'"v1"');
       removed=true;json={data:{}};break;
     case 'POST /api/v2/grants':
       assert.equal(req.headers()['if-match'],'"v1"');
       role=req.postDataJSON().role;
       json={data:{}};break;
     case 'GET '+base+'/invitations':json={entries:pending};break;
     case 'POST /api/v2/operation-contexts':json={operationContext:'fixture'};break;
     case 'POST /api/v2/admin/invitations':
       pending=[{email:recipient,role:1,expiresAt,administration}];
       json={data:{invitation:{url,expiresAt}}};break;
     case 'POST /api/v2/admin/invitations/cancel':pending=[];json={data:{}};break;
     case 'POST /api/v2/invitations/preview':json={boardName:board.name,role:1,expiresAt};break;
     case 'POST /api/v2/invitations/accept':json={data:{grant:{boardId:board.id}}};break;
     default:return route.fulfill({status:404});
   }
   await route.fulfill({json});
 });
 const button=name=>page.getByRole('button',{name,exact:true});
 const fits=async()=>assert(await page.locator('#system-settings').evaluate(e=>e.scrollWidth<=e.clientWidth));
 await page.goto('https://fixture.invalid/boards/'+board.id);
 await button('System settings').tap();
 const settings=page.getByRole('dialog',{name:'System settings',exact:true});
 assert.equal(await settings.getAttribute('data-action-labels'),'false');
 assert.equal(await button('Users').locator('.action-label').isVisible(),false);
 await button('Show action labels').focus();await page.keyboard.press('Enter');
 assert.equal(await button('Users').locator('.action-label').isVisible(),true);
 assert.equal(await page.evaluate(()=>localStorage.getItem('ptb.toolbarLabels')),'true');
 await fits();
 await button('Close system settings').tap();await button('System settings').tap();
 assert.equal(await settings.getAttribute('data-action-labels'),'true','The device preference must survive reopening');
 await button('Hide action labels').tap();
 assert.equal(await button('Legacy agents').count(),0);
 await button('Service accounts').tap();
 await page.getByRole('button',{name:/Service one/}).tap();
 await fits();
 assert.equal(await page.getByRole('group',{name:'Client actions'}).getByRole('button').count(),3);
 page.once('dialog',d=>{assert.match(d.message(),/other clients, existing claims and activity history remain/);return d.accept();});
 await button('Delete client').tap();
 await page.getByText('No confidential clients.').waitFor();
 const deleted=writes.shift();
 assert.equal(deleted.clientId,'service-one');
 assert.deepEqual(deleted.expectedAdministration,administration);
 await button('Users').tap();
 const scope=page.getByRole('dialog',{name:'System settings',exact:true}).getByRole('combobox',{name:'Board',exact:true});
 assert.equal(await scope.inputValue(),board.id,'Users must default to the open board, not the first listed board');
 await scope.selectOption(otherBoard.id);
 await button('Invites').tap();
 assert.equal(await scope.inputValue(),otherBoard.id,'Changing Users tabs must preserve a deliberate board selection');
 await scope.selectOption(board.id);
 await button('Authorized Users').tap();
 await page.getByText('google:alex').waitFor();
 const smallTargets=await settings.locator('.action-button').evaluateAll(elements=>elements.filter(e=>e.getBoundingClientRect().width>0)
   .filter(e=>e.getBoundingClientRect().width<44||e.getBoundingClientRect().height<44).map(e=>e.getAttribute('aria-label')));
 assert.deepEqual(smallTargets,[],'Icon actions must retain 44 × 44 touch targets');
 assert.equal(await button('Authorized Users').getAttribute('aria-pressed'),'true');
 await fits();
 assert.equal(await page.getByText('Edit state access').count(),0);
 await fits();
 page.once('dialog',d=>d.accept());
 await button('Make Contributor').tap();
 await button('Make Reader').waitFor();
 const grant=writes.shift();
 assert.equal(grant.columns,null);
 assert.equal(grant.role,2);
 assert.deepEqual(grant.expectedAdministration,administration);
 page.once('dialog',d=>d.dismiss());
 await button('Remove member').tap();
 assert.equal(writes.length,0);
 page.once('dialog',d=>d.accept());
 await button('Remove member').tap();
 await page.getByText('No explicit human grants.').waitFor();
 const removal=writes.shift();
 assert.equal(removal.principalId,'google:alex');
 assert.deepEqual(removal.expectedAdministration,administration);
 await button('All Accounts').tap();
 await button('Disable account').waitFor();
 await fits();
 for(const value of [false,true]){
   page.once('dialog',d=>{assert.match(d.message(),/across this installation/);return d.accept();});
   await button(value?'Enable account':'Disable account').tap();
   await button(value?'Disable account':'Enable account').waitFor();
   const status=writes.shift();
   assert.equal(status.principalId,'google:alex');
   assert.equal(status.enabled,value);
   assert.deepEqual(status.expectedAdministration,administration);
 }
 await button('Invites').tap();
 await page.getByLabel('Google account email').fill(recipient);
 await button('Create invitation link').tap();
 const link=page.getByRole('textbox',{name:'Invitation link'});
 assert.equal(await link.inputValue(),url);
 assert.equal(writes[0].role,1);
 assert.equal(writes[0].boardId,board.id,'The invitation must target the selected board');
 assert.equal(writes[0].email,recipient);
 await fits();
 await scope.selectOption(otherBoard.id);await button('Invites').tap();
 assert.equal(await page.getByLabel('Google account email').inputValue(),'','Switching boards clears the prior recipient draft');
 assert.equal(await link.count(),0,'An invitation link must not remain visible under a different board');
 await scope.selectOption(board.id);
 await button('Pending Responses').tap();
 await page.getByText(recipient).waitFor();
 await fits();
 await button('Show link').tap();
 await link.waitFor();
 assert.deepEqual(writes[1].expectedAdministration,administration);
 await button('Pending Responses').tap();
 page.once('dialog',d=>d.accept());
 await button('Cancel invitation').tap();
 await page.getByText('No pending invitations.').waitFor();
 assert.deepEqual(writes[2].expectedAdministration,administration);
 admin=false;signedIn=false;adminReads.length=0;
 await page.goto(url);
 await button('Sign in with Google').tap();
 await button('Accept invitation').waitFor();
 assert.equal(page.url(),'https://fixture.invalid/');
 assert.equal(await page.evaluate(()=>sessionStorage.getItem('ptb.pendingInvitation')),null);
 assert.equal(writes.length,4);
 await button('Accept invitation').tap();
 await page.waitForURL('**/boards/'+board.id);
 assert.equal(writes[4].token,'fixture-only');
 assert(!('email' in writes[4]));
 await button('System settings').tap();
 await button('My agents').waitFor();
 assert.equal(await button('Users').count(),0);
 assert.equal(await button('Service accounts').count(),0);
 assert.equal(await button('Legacy agents').count(),0);
 assert.deepEqual(adminReads,[]);
});
