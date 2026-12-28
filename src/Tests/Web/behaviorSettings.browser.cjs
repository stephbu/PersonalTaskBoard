// Optional browser proof. Run from the repository root after building the web app.
const {chromium}=require('playwright');
const assert=require('node:assert/strict');
const test=require('node:test');

test('Admin and Contributor behavior controls save and retry unchanged',async t=>{
  const browser=await chromium.launch({chromiumSandbox:true});t.after(()=>browser.close());
  const page=await browser.newPage({viewport:{width:360,height:720},serviceWorkers:'block'});
  page.setDefaultTimeout(5000);
  const board={id:'one',name:'Board',role:2},columns=['Ready','Done'].map(kind=>({id:kind.toLowerCase(),name:kind,kind}));
  const saves=[];let global={mode:'unset',hours:null,revision:{counter:1}},local={mode:'unset',hours:null,revision:{counter:1}};
  await page.route('**/*',async route=>{
    const req=route.request(),{origin,pathname}=new URL(req.url());
    if(origin!=='https://fixture.invalid')return route.abort();
    if(pathname==='/'||/^\/assets\/[\w.-]+$/.test(pathname))
      return route.fulfill({path:'src/Kanban.Web/dist'+(pathname==='/'?'/index.html':pathname)});
    let json;
    switch(req.method()+' '+pathname){
      case 'GET /api/v1/session':json={principalId:'human:owner',csrfToken:'csrf'};break;
      case 'GET /api/v1/boards':json={boards:[board],canCreateBoard:true};break;
      case 'GET /api/v1/boards/one/states':json={board,columns,canOrganize:true,canChangeList:true};break;
      case 'GET /api/v1/columns/ready/cards':
      case 'GET /api/v1/columns/done/cards':json={cards:[]};break;
      case 'GET /api/v1/agent-boards':json={entries:[board],nextCursor:null};break;
      case 'GET /api/v1/agents':json={entries:[],nextCursor:null};break;
      case 'GET /.well-known/oauth-protected-resource/mcp/v2':json={resource:'https://fixture.invalid/mcp/v2'};break;
      case 'GET /.well-known/oauth-authorization-server':json={grant_types_supported:[]};break;
      case 'GET /api/v1/admin/behavior':json={setting:global,effectiveHours:global.mode==='disabled'?null:24,source:global.mode==='disabled'?'global':'operator default',canEdit:true};break;
      case 'GET /api/v1/boards/one/behavior':json={setting:local,effectiveHours:local.mode==='value'?local.hours:null,source:local.mode==='value'?'board':'global',canEdit:true};break;
      case 'POST /api/v1/operation-contexts':json={operationContext:'test'};break;
      case 'POST /api/v1/behavior':{
        const body=req.postDataJSON();saves.push(body);
        if(saves.length===5)return route.fulfill({status:410,json:{outcome:'operation_expired'}});
        const setting={mode:body.mode,hours:body.hours,revision:{counter:2}};
        if(body.boardId)local=setting;else global=setting;
        if(saves.length===1)return route.abort();
        json={outcome:'success',data:{behavior:setting}};break;
      }
      default:return route.fulfill({status:404});
    }
    return route.fulfill({json});
  });
  const button=name=>page.getByRole('button',{name,exact:true});
  await page.goto('https://fixture.invalid/');
  await button('System settings').click();await button('Behavior').click();
  await page.getByText('Effective: 24 hours (operator default).').waitFor();
  await page.getByLabel('Inactivity policy').selectOption('disabled');
  await button('Save behavior').click();await button('Retry unchanged').waitFor();
  assert(await page.getByLabel('Inactivity policy').isDisabled());
  await button('Retry unchanged').click();await page.getByText('Behavior saved.').waitFor();
  assert.deepEqual(saves[0],saves[1]);
  assert.equal(saves[0].boardId,null);assert.equal(saves[0].mode,'disabled');
  await button('Close system settings').click();await button('Board setup').click();
  await button('Behavior').click();await page.getByText('Effective: disabled (global).').waitFor();
  await page.getByLabel('Inactivity policy').selectOption('value');await page.getByLabel('Hours').fill('12');
  await button('Save behavior').click();await page.getByText('Effective: 12 hours (board).').waitFor();
  assert.equal(saves[2].boardId,'one');assert.equal(saves[2].hours,12);
  await page.getByLabel('Inactivity policy').selectOption('inherit');await button('Save behavior').click();
  await page.getByText('Effective: disabled (global).').waitFor();
  assert.equal(saves[3].mode,'inherit');assert.equal(saves[3].hours,null);
  await page.getByLabel('Inactivity policy').selectOption('disabled');await button('Save behavior').click();
  await button('Retry unchanged').waitFor();await button('Close board setup').click();
  await button('Refresh saved behavior').click();
  await page.getByRole('button',{name:/Dismiss notification: Warning: Saved behavior: inherit/}).waitFor();
  assert.equal(await button('Discard expired retry after checking').count(),1);
});
