// Optional browser proof. Run from the repository root after building the web app.
const {chromium}=require('playwright');
const assert=require('node:assert/strict');
const test=require('node:test');

test('Register, revoke and re-enable one of two same-name clients on touch',async t=>{
 const browser=await chromium.launch({chromiumSandbox:true});
 t.after(()=>browser.close());
 const page=await browser.newPage({hasTouch:true,viewport:{width:320,height:680},serviceWorkers:'block'});
 page.setDefaultTimeout(5000);
 const board={id:'sample',name:'Trail guide launch'};
 const columns=['Ready','Done'].map(kind=>({id:kind.toLowerCase(),name:kind,kind}));
 const existing={principalId:'agent:one',id:'codex-0000000012345678',name:'Codex CLI',role:2,administration:'existing'};
 const settings={board,columns,codexClients:[existing],disabledCodexClients:[],codexCallback:'http://127.0.0.1:7444/callback',
   mcpServerUrl:'https://fixture.invalid/mcp/v2'};
 const identities=[{id:'agent:one',name:'Codex CLI',enabled:true,administration:'first'},
   {id:'agent:two',name:'Codex CLI',enabled:true,administration:'second'}];
 const changes=[],agentRegistrations=[],clientRegistrations=[];
 const workload={id:'workload-1',principalId:'agent:one',name:'Sync worker',enabled:true,agentEnabled:true,administration:'client-revision'};
 const key={id:'credential-1',clientId:workload.id,revoked:false,administration:'credential-revision'};
 const workloadChanges=[],rotations=[];
 const fixtureSecret='fixture-'+('x'.repeat(35));
 const provisions=[],revocations=[];
 let createdClient,failRefresh=false;
 const pending=Promise.withResolvers();
 t.after(()=>pending.resolve());
 await page.route('**/*',async route=>{
   const request=route.request();
   const {origin,pathname,search}=new URL(request.url());
   if(origin!=='https://fixture.invalid')return route.abort();
   if(pathname==='/'||/^\/assets\/[\w.-]+$/.test(pathname))
     return route.fulfill({path:'src/Kanban.Web/dist'+(pathname==='/'?'/index.html':pathname)});
   let json;
   switch(request.method()+' '+pathname){
     case 'GET /api/v1/admin/confidential-clients':json={entries:[workload]};break;
     case 'GET /api/v1/admin/credentials':
       assert.equal(new URLSearchParams(search).get('clientId'),workload.id);
       json={entries:[key]};break;
     case 'POST /api/v1/admin/credentials/rotate':{
       rotations.push(request.postDataJSON());
       if(rotations.length===2)return route.abort();
       json={replayed:rotations.length===3,data:{security:{issuedCredential:{
         credential:{clientId:workload.id,id:'fresh-'+rotations.length},secret:fixtureSecret}}}};
       break;
     }
     case 'POST /api/v1/admin/credentials/revoke':
       workloadChanges.push(request.postDataJSON());key.revoked=true;json={data:{}};break;
     case 'GET /api/v1/admin/agents':json={entries:identities};break;
     case 'POST /api/v1/admin/agents':{
       const body=request.postDataJSON();
       agentRegistrations.push(body);
       const agent={id:agentRegistrations.length===1?'agent:three':'agent:four',name:body.name,enabled:true,administration:'agent-revision'};
       if(!identities.some(item=>item.id===agent.id))identities.push(agent);
       if(agentRegistrations.length===2)return route.abort();
       json={replayed:agentRegistrations.length===3,data:{security:{principalId:agent.id,agent}}};break;
     }
     case 'POST /api/v1/admin/agents/status':{
       const body=request.postDataJSON();
       changes.push(body);
       failRefresh=!body.enabled;
       identities[1].enabled=body.enabled;
       identities[1].administration='changed';
       settings.codexClients=body.enabled?[existing,createdClient]:[existing];
       json={data:{}};break;
     }
     case 'POST /api/v1/admin/oauth-clients':{
       const body=request.postDataJSON();
       clientRegistrations.push(body);
       if(clientRegistrations.length===2||clientRegistrations.length===6)return route.abort();
       if(clientRegistrations.length===7)return route.fulfill({status:410,json:{outcome:'operation_expired'}});
       const client={id:body.clientId,principalId:clientRegistrations.length===4?'agent:wrong':body.principalId,confidential:body.confidential};
       const issuedCredential=body.confidential?{credential:{clientId:body.clientId,id:'registered-key'},secret:fixtureSecret}:null;
       json={replayed:clientRegistrations.length===3||clientRegistrations.length===5,data:{security:{client,issuedCredential}}};break;
     }
     case 'GET /api/v1/session':json={};break;
     case 'GET /api/v1/boards':json={boards:[board]};break;
     case 'GET /api/v1/boards/sample/states':
       if(failRefresh&&search==='?includeClients=true'){failRefresh=false;return route.fulfill({status:503});}
       json=search==='?includeClients=true'?settings:{board,columns};break;
     case 'GET /api/v1/columns/ready/cards':
     case 'GET /api/v1/columns/done/cards':json={cards:[]};break;
     case 'POST /api/v1/operation-contexts':json={operationContext:'test'};break;
     case 'POST /api/v1/admin/oauth-clients/provision':{
       const body=request.postDataJSON();
       provisions.push(body);
       await pending.promise;
       createdClient={name:body.name,id:body.clientId,principalId:'agent:two',role:1,administration:'new'};
       json={data:{security:{client:createdClient}}};
       break;
     }
     case 'POST /api/v1/admin/oauth-clients/status':{
       const body=request.postDataJSON();
       if(body.clientId===workload.id){
         workloadChanges.push(body);workload.enabled=body.enabled;json={data:{}};break;
       }
       revocations.push(body);
       json={data:{security:{client:{id:body.clientId,enabled:body.enabled,administration:body.enabled?'enabled':'disabled'}}}};
       break;
     }
     default:return route.fulfill({status:404});
   }
   await route.fulfill({json});
 });
 await page.addInitScript(()=>Object.defineProperty(navigator,'clipboard',{value:{
   writeText:async()=>{throw new Error('Clipboard denied');}
 }}));
 await page.goto('https://fixture.invalid/');
 const button=name=>page.getByRole('button',{name,exact:true});
 await button('Board setup').tap();
 await button('AI Agents').tap();
 const contributor=page.getByRole('button',{name:/Contributor.*12345678/});
 await contributor.press('Enter');
 const login=page.getByRole('textbox',{name:/Login command/});
 assert.match(await login.inputValue(),/kanban.read,kanban.write$/);
 await button('Connect AI Agent').tap();
 const submit=button('Register agent');
 await submit.scrollIntoViewIfNeeded();
 await submit.tap();
 await page.locator('button:disabled',{hasText:'Register agent'}).waitFor();
 const box=await submit.boundingBox();
 await page.touchscreen.tap(box.x+box.width/2,box.y+box.height/2);
 pending.resolve();
 await button('Copy Codex configuration').tap();
 assert.equal(provisions.length,1);
 const [created]=provisions;
 assert.equal(created.name,existing.name);
 assert.equal(created.boardId,board.id);
 assert.deepEqual(created.redirects,[{uri:settings.codexCallback}]);
 assert.match(created.clientId,/^codex-[a-f0-9]{32}$/);
 assert.equal(created.role,1);
 assert.equal(created.confidential,false);
 assert.notEqual(created.clientId,existing.id);
 assert.equal(await login.inputValue(),'codex mcp login '+created.clientId+' --scopes kanban.read');
 await page.locator('button').getByText(/Copy unavailable/).waitFor();
 const config=page.getByRole('textbox',{name:/Codex configuration/});
 const text=await config.inputValue();
 assert(text.includes('client_id = "'+created.clientId+'"'));
 assert(text.includes('callback_url = "'+settings.codexCallback+'"'));
 assert(text.includes('url = "'+settings.mcpServerUrl+'"'));
 assert(await config.evaluate(field=>field===document.activeElement&&
   field.selectionStart===0&&field.selectionEnd===field.value.length));
 assert(await page.locator('#board-setup').evaluate(e=>e.scrollWidth<=e.clientWidth));
 let confirmation;
 page.once('dialog',dialog=>{confirmation=dialog.message();return dialog.accept();});
 const revoke=button('Revoke client access');
 await revoke.tap();
 await revoke.waitFor({state:'detached'});
 assert(confirmation.includes(created.clientId.slice(-8)));
 assert.equal(revocations.length,1);
 assert.equal(revocations[0].clientId,created.clientId);
 assert.equal(revocations[0].enabled,false);
 assert.equal(revocations[0].expectedAdministration,'new');
 assert.equal(await page.locator('.agent-row').count(),1);
 await contributor.waitFor();
 await page.getByText('Disabled clients (1)').tap();
 assert(await page.locator('#board-setup').evaluate(e=>e.scrollWidth<=e.clientWidth));
 page.once('dialog',dialog=>dialog.dismiss());
 await button('Enable client').tap();
 assert.equal(revocations.length,1);
 page.once('dialog',dialog=>dialog.accept());
 await button('Enable client').tap();
 await login.waitFor();
 assert.equal(revocations[1].clientId,created.clientId);
 assert.equal(revocations[1].expectedAdministration,'disabled');
 assert.equal(revocations[1].enabled,true);
 assert.equal(await login.inputValue(),'codex mcp login '+created.clientId+' --scopes kanban.read');
 assert.equal(await page.locator('.agent-row').count(),2);
 await button('All agents').tap();
 const target=page.locator('article').filter({hasText:'agent:two'});
 await target.waitFor();
 assert(await page.locator('#board-setup').evaluate(e=>e.scrollWidth<=e.clientWidth));
 for(const enabled of [false,true]){
   page.once('dialog',dialog=>{assert(dialog.message().includes('agent:two'));return dialog.accept();});
   await target.getByRole('button',{name:enabled?'Enable agent':'Disable agent'}).tap();
   await target.getByRole('button',{name:enabled?'Disable agent':'Enable agent'}).waitFor();
   const change=changes.at(-1);
   assert.equal(change.principalId,'agent:two');
   assert.equal(change.enabled,enabled);
   assert.equal(change.expectedAdministration,enabled?'changed':'second');
   await button('Board clients').tap();
   if(!enabled){
     await button('Retry loading clients').waitFor();
     assert.equal(await page.getByText('Codex registrations (0)').count(),0);
     await button('Retry loading clients').tap();
     await contributor.waitFor();
   }
   assert.equal(await page.locator('.agent-row').count(),enabled?2:1);
   await button('All agents').tap();
 }
 await button('Confidential clients').tap();
 await page.getByRole('button',{name:/Sync worker/}).tap();
 await button('Revoke credential '+key.id).waitFor();
 assert(await page.locator('#board-setup').evaluate(e=>e.scrollWidth<=e.clientWidth));
 const dialog=page.getByRole('dialog',{name:'New client secret'});
 const secret=dialog.getByRole('textbox',{name:'Client secret'});
 page.once('dialog',d=>d.dismiss());
 await button('Rotate credential').tap();
 assert.equal(rotations.length,0);
 page.once('dialog',d=>d.accept());
 await button('Rotate credential').tap();
 await dialog.waitFor();
 assert.equal(await secret.count(),0);
 assert.equal(rotations[0].expectedAdministration,workload.administration);
 assert.equal(rotations[0].clientId,workload.id);
 await button('Show secret').tap();
 assert(await secret.evaluate((e,value)=>e.value===value,fixtureSecret));
 assert(await dialog.evaluate(e=>e.scrollWidth<=e.clientWidth));
 await button('Hide secret').tap();
 assert.equal(await secret.count(),0);
 await button('Copy secret').tap();
 await dialog.getByText(/Clipboard unavailable/).waitFor();
 assert(await secret.evaluate(e=>document.activeElement===e&&e.selectionEnd===e.value.length));
 page.once('dialog',d=>d.accept());
 await button('Close and discard secret').tap();
 await dialog.waitFor({state:'detached'});
 assert(await page.evaluate(value=>![document.body.innerHTML,location.href,JSON.stringify(localStorage),JSON.stringify(sessionStorage)].some(s=>s.includes(value)),fixtureSecret));
 page.once('dialog',d=>d.dismiss());
 await button('Revoke credential '+key.id).tap();
 assert.equal(workloadChanges.length,0);
 page.once('dialog',d=>{assert(d.message().includes(key.id));return d.accept();});
 await button('Revoke credential '+key.id).tap();
 await page.getByText(/· Revoked/).waitFor();
 assert.equal(workloadChanges[0].credentialId,key.id);
 assert.equal(workloadChanges[0].expectedAdministration,key.administration);
 page.once('dialog',d=>d.accept());
 await button('Disable client').tap();
 await button('Enable client').waitFor();
 assert.equal(workloadChanges[1].clientId,workload.id);
 assert.equal(workloadChanges[1].expectedAdministration,workload.administration);
 assert.equal(workloadChanges[1].enabled,false);
 assert(await button('Rotate credential').isDisabled());
 page.once('dialog',d=>d.accept());
 await button('Enable client').tap();
 await button('Disable client').waitFor();
 page.once('dialog',d=>d.accept());
 await button('Rotate credential').tap();
 await button('Close board setup').tap();
 await button('Retry original save').tap();
 await dialog.getByText(/Recovered the original response/).waitFor();
 assert.equal(rotations.length,3);
 assert.deepEqual(rotations[1],rotations[2]);
 assert.notEqual(rotations[0].operationNonce,rotations[1].operationNonce);
 assert.equal(await secret.count(),0);
 page.once('dialog',d=>d.accept());
 await page.keyboard.press('Escape');
 await dialog.waitFor({state:'detached'});
 await button('Board setup').tap();
 await button('AI Agents').tap();
 await button('All agents').tap();
 await button('Register standalone agent').tap();
 const standalone=page.getByRole('textbox',{name:'Standalone agent name'});
 await standalone.fill('Independent worker');
 page.once('dialog',d=>d.dismiss());
 await button('Create standalone agent').tap();
 assert.equal(agentRegistrations.length,0);
 page.once('dialog',d=>{assert.match(d.message(),/without board access or a client/);return d.accept();});
 await button('Create standalone agent').tap();
 await page.getByText('agent:three',{exact:true}).waitFor();
 assert.equal(agentRegistrations[0].name,'Independent worker');
 await button('Register standalone agent').tap();
 await standalone.fill('Retry worker');
 page.once('dialog',d=>d.accept());
 await button('Create standalone agent').tap();
 await page.getByRole('button',{name:/Dismiss notification: Error: Registration unconfirmed/}).waitFor();
 await button('Close board setup').tap();
 await button('Retry original save').tap();
 await page.getByRole('button',{name:/Dismiss notification: Agent change confirmed/}).waitFor();
 assert.deepEqual(agentRegistrations[1],agentRegistrations[2]);
 await button('Board setup').tap();
 await button('AI Agents').tap();
 await button('All agents').tap();
 await page.getByText('agent:four',{exact:true}).waitFor();
 const independent=page.locator('article').filter({hasText:'agent:four'});
 await independent.getByRole('button',{name:'Register client for agent:four'}).tap();
 await page.getByRole('textbox',{name:'Client name'}).fill('Public tool');
 await page.getByRole('combobox',{name:'Client type'}).selectOption('public');
 await page.getByRole('textbox',{name:'Exact OAuth callback URL'}).fill('https://client.example/callback');
 page.once('dialog',d=>d.dismiss());
 await button('Create client').tap();
 assert.equal(clientRegistrations.length,0);
 page.once('dialog',d=>{assert.match(d.message(),/agent:four.*No board grant.*Exact callback: https:\/\/client.example\/callback/);return d.accept();});
 await button('Create client').tap();
 await page.getByRole('button',{name:/Dismiss notification: Client registered/}).waitFor();
 assert.equal(clientRegistrations[0].principalId,'agent:four');
 assert.equal(clientRegistrations[0].confidential,false);
 assert.deepEqual(clientRegistrations[0].redirects,[{uri:'https://client.example/callback',dynamicLoopbackPort:false}]);
 assert.match(clientRegistrations[0].clientId,/^client-[a-f0-9]{32}$/);
 await independent.getByRole('button',{name:'Register client for agent:four'}).tap();
 await page.getByRole('textbox',{name:'Client name'}).fill('Headless worker');
 page.once('dialog',d=>d.accept());
 await button('Create client').tap();
 await page.getByRole('button',{name:/Dismiss notification: Error: Client registration unconfirmed/}).waitFor();
 await button('Close board setup').tap();
 await button('Retry original save').tap();
 await dialog.getByText(/Recovered the original response/).waitFor();
 assert.equal(clientRegistrations[1].confidential,true);
 assert.deepEqual(clientRegistrations[1].redirects,[]);
 assert.deepEqual(clientRegistrations[1],clientRegistrations[2]);
 assert.notEqual(clientRegistrations[0].clientId,clientRegistrations[1].clientId);
 assert.equal(await secret.count(),0);
 await button('Copy secret').tap();
 assert(await secret.evaluate((e,value)=>e.value===value,fixtureSecret));
 page.once('dialog',d=>d.accept());
 await button('Close and discard secret').tap();
 await dialog.waitFor({state:'detached'});
 assert(await page.evaluate(value=>![document.body.innerHTML,location.href,JSON.stringify(localStorage),JSON.stringify(sessionStorage)].some(s=>s.includes(value)),fixtureSecret));
 await button('Board setup').tap();
 await button('AI Agents').tap();
 await button('All agents').tap();
 await independent.getByRole('button',{name:'Register client for agent:four'}).tap();
 await page.getByRole('textbox',{name:'Client name'}).fill('Mismatched response');
 page.once('dialog',d=>d.accept());
 await button('Create client').tap();
 await page.getByRole('button',{name:/Dismiss notification: Error: Client registration unconfirmed/}).waitFor();
 assert.equal(await dialog.count(),0);
 await button('Close board setup').tap();
 await button('Retry original save').tap();
 await dialog.getByText(/Recovered the original response/).waitFor();
 assert.deepEqual(clientRegistrations[3],clientRegistrations[4]);
 page.once('dialog',d=>d.accept());
 await button('Close and discard secret').tap();
 await dialog.waitFor({state:'detached'});
 await button('Board setup').tap();
 await button('AI Agents').tap();
 await button('All agents').tap();
 await independent.getByRole('button',{name:'Register client for agent:four'}).tap();
 await page.getByRole('textbox',{name:'Client name'}).fill('Expired response');
 page.once('dialog',d=>d.accept());
 await button('Create client').tap();
 await page.getByRole('button',{name:/Dismiss notification: Error: Client registration unconfirmed/}).waitFor();
 await button('Close board setup').tap();
 await button('Retry original save').tap();
 const unresolved=page.locator('section').filter({has:page.getByRole('heading',{name:'Check unresolved save'})});
 await unresolved.waitFor();
 assert((await unresolved.innerText()).includes(clientRegistrations[5].clientId));
 assert((await unresolved.innerText()).includes('/api/v1/admin/oauth-clients/'+clientRegistrations[5].clientId));
 assert.deepEqual(clientRegistrations[5],clientRegistrations[6]);
 await button('Refresh board').tap();
 page.once('dialog',d=>d.accept());
 await button('Discard expired retry after checking').tap();
 await unresolved.waitFor({state:'detached'});
});
