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
 const existing={id:'codex-0000000012345678',name:'Codex CLI',role:2,administration:'existing'};
 const settings={board,columns,codexClients:[existing],codexCallback:'http://127.0.0.1:7444/callback',
   mcpServerUrl:'https://fixture.invalid/mcp/v2'};
 const provisions=[],revocations=[];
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
     case 'GET /api/v1/session':json={};break;
     case 'GET /api/v1/boards':json={boards:[board]};break;
     case 'GET /api/v1/boards/sample/states':json=search==='?includeClients=true'?settings:{board,columns};break;
     case 'GET /api/v1/columns/ready/cards':
     case 'GET /api/v1/columns/done/cards':json={cards:[]};break;
     case 'POST /api/v1/operation-contexts':json={operationContext:'test'};break;
     case 'POST /api/v1/admin/oauth-clients/provision':{
       const body=request.postDataJSON();
       provisions.push(body);
       await pending.promise;
       json={data:{security:{client:{name:body.name,id:body.clientId,administration:'new'}}}};
       break;
     }
     case 'POST /api/v1/admin/oauth-clients/status':{
       const body=request.postDataJSON();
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
});
