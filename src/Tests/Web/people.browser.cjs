const assert=require('node:assert/strict');
const {chromium}=require('playwright');
const test=require('node:test');

test('People separates authorized users, new invitations and pending responses',async t=>{
 const browser=await chromium.launch({chromiumSandbox:true});
 t.after(()=>browser.close());
 const page=await browser.newPage({hasTouch:true,viewport:{width:320,height:680},serviceWorkers:'block'});
 page.setDefaultTimeout(5000);
 const board={id:'a'.repeat(32),name:'Trail guide launch'};
 const columns=['Ready','Done'].map(kind=>({id:kind.toLowerCase(),kind,name:kind}));
 const base='/api/v1/admin/boards/'+board.id;
 const recipient='walker@example.test';
 const url='https://fixture.invalid/?invitation#invite=fixture-only';
 const expiresAt='2030-04-30T12:00:00Z';
 const administration={counter:1};
 const writes=[],adminReads=[];
 let enabled=true,serviceDeleted=false;
 let removed=false,scope=null;
 let pending=[],admin=true,signedIn=true;
 await page.route('**/*',async route=>{
   const req=route.request();
   const {origin,pathname}=new URL(req.url());
   if(origin!=='https://fixture.invalid')return route.abort();
   assert(!req.url().includes('fixture-only'));
   if(pathname==='/'||pathname==='/boards/'+board.id)return route.fulfill({path:'src/Kanban.Web/dist/index.html'});
   if(/^\/assets\/[\w.-]+$/.test(pathname))return route.fulfill({path:'src/Kanban.Web/dist'+pathname});
   let json;
   if(req.method()==='GET'&&pathname.startsWith('/api/v1/admin/'))adminReads.push(pathname);
   if(req.method()==='POST'&&pathname!=='/api/v1/operation-contexts')writes.push(req.postDataJSON());
   switch(req.method()+' '+pathname){
     case 'GET /auth/login':
       assert.equal(new URL(req.url()).searchParams.get('returnUrl'),'/?invitation');
       signedIn=true;
       return route.fulfill({contentType:'text/html',body:'<script>location.replace("/?invitation")</script>'});
     case 'GET /api/v1/session':
       if(!signedIn)return route.fulfill({status:401,json:{}});
       json={principalId:'editor',csrfToken:'test'};break;
     case 'GET /api/v1/boards':json={boards:[board],canCreateBoard:admin};break;
     case 'GET /api/v1/agent-boards':json={entries:[{...board,role:admin?2:1}],nextCursor:null};break;
     case 'GET /api/v1/agents':json={entries:[],nextCursor:null};break;
     case 'GET /.well-known/oauth-protected-resource/mcp/v2':json={resource:'https://fixture.invalid/mcp/v2'};break;
     case 'GET /.well-known/oauth-authorization-server':json={grant_types_supported:['authorization_code']};break;
     case 'GET /api/v1/boards/'+board.id+'/states':
       assert.equal(new URL(req.url()).searchParams.has('includeClients'),false);
       json={board,columns,canViewMembers:admin};break;
     case 'GET /api/v1/columns/ready/cards':
     case 'GET /api/v1/columns/done/cards':json={cards:[]};break;
     case 'GET '+base+'/members':json={entries:removed?[]:[{enabled:true,grant:{principalId:'google:alex',boardId:board.id,
       role:1,administration,administrationIfMatch:'"v1"',columns:scope}}]};break;
     case 'GET /api/v1/admin/accounts':
       json={entries:[{principalId:'owner',administrator:true,enabled:true,administration},
         {principalId:'google:alex',administrator:false,enabled,administration}]};break;
     case 'GET /api/v1/admin/confidential-clients':
       json={entries:serviceDeleted?[]:[{id:'service-one',name:'Service one',principalId:'agent:one',enabled:true,agentEnabled:true,administration}],nextCursor:null};break;
     case 'GET /api/v1/admin/credentials':json={entries:[],nextCursor:null};break;
     case 'POST /api/v1/admin/oauth-clients/delete':
       serviceDeleted=true;json={outcome:'success',data:{security:{deletedClientId:'service-one'}}};break;
     case 'POST /api/v1/admin/accounts/status':
       enabled=req.postDataJSON().enabled;json={data:{}};break;
     case 'POST /api/v1/admin/members/remove':
       assert.equal(req.headers()['if-match'],'"v1"');
       removed=true;json={data:{}};break;
     case 'POST /api/v1/grants':
       assert.equal(req.headers()['if-match'],'"v1"');
       scope=req.postDataJSON().columns;
       json={data:{}};break;
     case 'GET '+base+'/invitations':json={entries:pending};break;
     case 'POST /api/v1/operation-contexts':json={operationContext:'fixture'};break;
     case 'POST /api/v1/admin/invitations':
       pending=[{email:recipient,role:1,expiresAt,administration}];
       json={data:{invitation:{url,expiresAt}}};break;
     case 'POST /api/v1/admin/invitations/cancel':pending=[];json={data:{}};break;
     case 'POST /api/v1/invitations/preview':json={boardName:board.name,role:1,expiresAt};break;
     case 'POST /api/v1/invitations/accept':json={data:{grant:{boardId:board.id}}};break;
     default:return route.fulfill({status:404});
   }
   await route.fulfill({json});
 });
 const button=name=>page.getByRole('button',{name,exact:true});
 const fits=async()=>assert(await page.locator('#system-settings').evaluate(e=>e.scrollWidth<=e.clientWidth));
 await page.goto('https://fixture.invalid/');
 await button('System settings').tap();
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
 await page.getByText('google:alex').waitFor();
 assert.equal(await button('Authorized Users').getAttribute('aria-pressed'),'true');
 await fits();
 await page.getByText('Edit state access').tap();
 assert(await button('Save state access').isDisabled());
 await page.getByLabel('All current and future states').tap();
 await page.getByRole('checkbox',{name:'Done'}).tap();
 await fits();
 page.once('dialog',d=>d.accept());
 await button('Save state access').tap();
 await page.locator('.members article p').getByText('Ready',{exact:true}).waitFor();
 const grant=writes.shift();
 assert.deepEqual(grant.columns,['ready']);
 assert.equal(grant.role,1);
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
 assert.equal(writes[0].email,recipient);
 await fits();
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
