// Optional browser proof. Run from the repository root after building the web app.
const {chromium}=require('playwright');
const assert=require('node:assert/strict');
const test=require('node:test');

test('A member configures a private multi-board agent in system settings',async t=>{
  const browser=await chromium.launch({chromiumSandbox:true});
  t.after(()=>browser.close());
  const page=await browser.newPage({viewport:{width:360,height:720},serviceWorkers:'block'});
  page.setDefaultTimeout(5000);
  const boards=[{id:'one',name:'First board',role:1},{id:'two',name:'Second board',role:2}];
  const columns=['Ready','Done'].map(kind=>({id:kind.toLowerCase(),name:kind,kind}));
  const provisions=[],accessChanges=[],deletions=[];let entry;
  await page.route('**/*',async route=>{
    const req=route.request(),{origin,pathname}=new URL(req.url());
    if(origin!=='https://fixture.invalid')return route.abort();
    if(pathname==='/'||/^\/assets\/[\w.-]+$/.test(pathname))
      return route.fulfill({path:'src/Kanban.Web/dist'+(pathname==='/'?'/index.html':pathname)});
    let json;
    switch(req.method()+' '+pathname){
      case 'GET /api/v1/session':json={principalId:'human:member'};break;
      case 'GET /api/v1/boards':json={boards,canCreateBoard:false};break;
      case 'GET /api/v1/boards/one/states':json={board:boards[0],columns};break;
      case 'GET /api/v1/boards/two/states':json={board:boards[1],columns};break;
      case 'GET /api/v1/columns/ready/cards':
      case 'GET /api/v1/columns/done/cards':json={cards:[]};break;
      case 'GET /api/v1/agent-boards':json={entries:boards,nextCursor:null};break;
      case 'GET /api/v1/agents':json={entries:entry?[entry]:[],nextCursor:null};break;
      case 'GET /.well-known/oauth-protected-resource/mcp/v2':json={resource:'https://fixture.invalid/mcp/v2'};break;
      case 'GET /.well-known/oauth-authorization-server':json={grant_types_supported:['authorization_code','refresh_token']};break;
      case 'POST /api/v1/operation-contexts':json={operationContext:'test'};break;
      case 'POST /api/v1/admin/oauth-clients/provision':{
        const body=req.postDataJSON();provisions.push(body);
        const principalId='agent:private',saved=[{boardId:body.boardId,role:body.role,claimSources:body.claimSources,moveDestinations:body.moveDestinations},...body.additionalBoards];
        const grants=saved.map(b=>({boardId:b.boardId,role:b.role,principalId,claimSources:b.claimSources?.all===false?b.claimSources.columns:null,moveDestinations:b.moveDestinations?.all===false?b.moveDestinations.columns:null}));
        const client={id:body.clientId,name:body.name,principalId,confidential:false,enabled:true,administration:'revision',
          preauthorized:true,ownerId:'human:member',redirects:body.redirects};
        entry={client,boards:saved};
        if(provisions.length===1||provisions.length===4)return route.abort();
        const reportedClient=provisions.length===5?{...client,redirects:client.redirects.slice(0,1)}:client;
        json={outcome:'success',data:{grant:grants[0],grants:provisions.length===2?grants.slice(0,1):grants,
          security:{principalId,agent:{id:principalId},client:reportedClient}}};break;
      }
      case 'POST /api/v1/agents/access':{
        const body=req.postDataJSON();accessChanges.push(body);
        const saved=body.boards.map(b=>({...entry.boards.find(previous=>previous.boardId===b.boardId),...b}));
        const grants=saved.map(b=>({boardId:b.boardId,role:b.role,principalId:entry.client.principalId,claimSources:b.claimSources?.all===false?b.claimSources.columns:null,moveDestinations:b.moveDestinations?.all===false?b.moveDestinations.columns:null}));
        entry={client:{...entry.client,administration:'access-revision'},boards:saved};
        if(accessChanges.length===1)return route.abort();
        json={outcome:'success',data:{security:{client:entry.client},grants:accessChanges.length===2?grants.map(g=>({...g,moveDestinations:null})):grants}};break;
      }
      case 'POST /api/v1/admin/oauth-clients/delete':{
        const body=req.postDataJSON();deletions.push(body);entry=undefined;
        if(deletions.length===1)return route.abort();
        json={outcome:'success',data:{security:{deletedClientId:body.clientId}}};break;
      }
      default:return route.fulfill({status:404});
    }
    await route.fulfill({json});
  });
  await page.addInitScript(()=>Object.defineProperty(navigator,'clipboard',{value:{writeText:async()=>{throw new Error('denied');}}}));
  const button=name=>page.getByRole('button',{name,exact:true});
  await page.goto('https://fixture.invalid/');
  await button('System settings').click();await button('Connect AI Agent').click();
  assert.equal(await page.getByLabel('Agent name').inputValue(),'Personal Task Board: Codex CLI');
  await page.getByLabel('Agent type').selectOption('copilot');
  assert.equal(await page.getByLabel('Agent name').inputValue(),'Personal Task Board: Copilot CLI and VS Code');
  await page.getByLabel('Agent name').fill('Research Agent');
  assert.equal(await page.getByLabel('OAuth callback URI').inputValue(),'http://127.0.0.1:33418/');
  assert.equal(await page.getByLabel('Allow varying loopback port').isChecked(),true);
  assert.equal(await page.getByLabel('Access to First board').locator('option[value="2"]').count(),0);
  await page.getByLabel('Access to First board').selectOption('1');
  await page.getByLabel('Access to Second board').selectOption('2');
  await page.getByLabel('Claim sources for Second board').selectOption('selected');
  await page.getByLabel('Claim sources: Ready for Second board').check();
  await page.getByLabel('Move destinations for Second board').selectOption('selected');
  await page.getByLabel('Move destinations: Done for Second board').check();
  assert(await page.locator('#system-settings').evaluate(e=>e.scrollWidth<=e.clientWidth));
  await button('Authorize and create agent').click();
  await page.getByRole('button',{name:/Dismiss notification: Error: Registration unconfirmed/}).waitFor();
  await button('Close system settings').click();await button('System settings').click();
  await button('Retry authorization').click();
  await page.getByRole('button',{name:/Dismiss notification: Error: Registration unconfirmed/}).waitFor();
  await button('Retry authorization').click();
  await button('Copy agent configuration').waitFor();
  assert.deepEqual(provisions[0],provisions[1]);assert.deepEqual(provisions[1],provisions[2]);
  assert.deepEqual(provisions[0].redirects,[{uri:'http://127.0.0.1:33418/',dynamicLoopbackPort:true},{uri:'https://vscode.dev/redirect'}]);
  assert.deepEqual(provisions[0].additionalBoards,[{boardId:'two',role:2,claimSources:{all:false,columns:['ready']},moveDestinations:{all:false,columns:['done']}}]);
  assert.equal(provisions[0].preauthorized,true);
  const config=JSON.parse(await page.getByLabel('Agent configuration').inputValue());
  assert.deepEqual(config.mcpServers['research-agent'],{type:'http',url:'https://fixture.invalid/mcp/v2',tools:['*'],oauthClientId:provisions[0].clientId});
  await button('Copy agent configuration').click();
  assert(await page.getByLabel('Agent configuration').evaluate(e=>document.activeElement===e&&e.selectionEnd===e.value.length));
  assert.equal(await button('Users').count(),0);
  await button('Edit board access').click();
  await page.getByLabel('Access to First board').selectOption('0');
  assert(await page.getByLabel('Claim sources: Ready for Second board').isChecked());
  assert(await page.getByLabel('Move destinations: Done for Second board').isChecked());
  await page.getByLabel('Move destinations: Ready for Second board').check();
  await page.getByLabel('Access to Second board').selectOption('1');
  page.once('dialog',dialog=>{assert.match(dialog.message(),/revokes existing connections/);return dialog.accept();});
  await button('Save access').click();
  await page.getByRole('button',{name:/Dismiss notification: Error: Access change unconfirmed/}).waitFor();
  await button('Close system settings').click();await button('System settings').click();
  await button('Retry access change').click();
  await page.getByRole('button',{name:/Dismiss notification: Error: Access change unconfirmed/}).waitFor();
  await button('Retry access change').click();
  await button('Edit board access').waitFor();
  assert.deepEqual(accessChanges[0],accessChanges[1]);assert.deepEqual(accessChanges[1],accessChanges[2]);
  assert.deepEqual(accessChanges[0].boards,[{boardId:'two',role:1,moveDestinations:{all:false,columns:['done','ready']}}]);
  assert.equal(accessChanges[0].expectedAdministration,'revision');
  assert(await page.getByText('Second board: Reader').count());

  await button('Connect AI Agent').click();
  await page.getByLabel('Agent type').selectOption('copilot');
  assert.equal(await page.getByLabel('Agent name').inputValue(),'Personal Task Board: Copilot CLI and VS Code');
  const callback=page.getByLabel('OAuth callback URI'),dynamic=page.getByLabel('Allow varying loopback port');
  assert.equal(await callback.inputValue(),'http://127.0.0.1:33418/');
  assert.equal(await dynamic.isChecked(),true);
  await callback.fill('http://127.0.0.1:4567/');await dynamic.uncheck();
  await page.getByLabel('Agent type').selectOption('codex');
  await page.getByLabel('Agent type').selectOption('copilot');
  assert.equal(await callback.inputValue(),'http://127.0.0.1:33418/');
  assert.equal(await dynamic.isChecked(),true);
  await page.getByLabel('Access to First board').selectOption('1');
  await button('Authorize and create agent').click();
  await page.getByRole('button',{name:/Dismiss notification: Error: Registration unconfirmed/}).waitFor();
  await button('Close system settings').click();await button('System settings').click();
  assert.equal(await callback.inputValue(),'http://127.0.0.1:33418/');
  assert.equal(await dynamic.isChecked(),true);
  await button('Retry authorization').click();
  await page.getByRole('button',{name:/Dismiss notification: Error: Registration unconfirmed/}).waitFor();
  await button('Retry authorization').click();
  await button('Copy agent configuration').waitFor();
  const vscodeConfig=JSON.parse(await page.getByLabel('Agent configuration').inputValue());
  assert.equal(vscodeConfig.mcpServers['personal-task-board-copilot-cli-and-vs-code'].oauthClientId,provisions[3].clientId);
  assert.deepEqual(provisions[3],provisions[4]);
  assert.deepEqual(provisions[4],provisions[5]);
  assert.deepEqual(provisions[3].redirects,[{uri:'http://127.0.0.1:33418/',dynamicLoopbackPort:true},{uri:'https://vscode.dev/redirect'}]);
  await button('Connect AI Agent').click();
  await page.getByLabel('Agent type').selectOption('copilot');
  await dynamic.uncheck();
  await page.getByLabel('Access to First board').selectOption('1');
  await Promise.all([
    page.waitForResponse(response=>response.url().endsWith('/api/v1/admin/oauth-clients/provision')&&response.request().method()==='POST'),
    button('Authorize and create agent').click()
  ]);
  assert.deepEqual(provisions[6].redirects,[{uri:'http://127.0.0.1:33418/',dynamicLoopbackPort:false},{uri:'https://vscode.dev/redirect'}]);
  await callback.waitFor({state:'detached'});
  const actions=page.getByRole('group',{name:'Client actions'});
  assert.equal(await actions.getByRole('button').count(),3);
  assert(await page.locator('#system-settings').evaluate(e=>e.scrollWidth<=e.clientWidth));
  page.once('dialog',dialog=>dialog.dismiss());
  await actions.getByRole('button',{name:'Delete client'}).click();
  assert.equal(deletions.length,0);
  page.once('dialog',dialog=>{assert.match(dialog.message(),/claims remain/);return dialog.accept();});
  await actions.getByRole('button',{name:'Delete client'}).click();
  await page.getByRole('button',{name:/Dismiss notification: Error: Deletion unconfirmed/}).waitFor();
  await button('Close system settings').click();
  await button('Retry original save').click();
  await page.getByRole('button',{name:/Dismiss notification: Client deletion confirmed/}).waitFor();
  assert.deepEqual(deletions[0],deletions[1]);
  entry={client:{id:'custom-client',name:'Custom client',principalId:'agent:custom',enabled:true,administration:'revision',redirects:[{uri:'https://example.test/callback'}]},boards:[]};
  await button('System settings').click();
  await page.getByRole('button',{name:/Custom client/}).click();
  assert.equal(await page.getByLabel('Agent configuration').count(),0);
  assert(await page.getByText('Configuration is unavailable for this client.',{exact:false}).count());
});
