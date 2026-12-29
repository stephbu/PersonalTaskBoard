const {launch}=require('./browser.cjs');
const assert=require('node:assert/strict');
const test=require('node:test');
test('Opt-in movement sounds use quiet baselines, count remote moves and stop on mute/reconnect/access loss',async t=>{
 const browser=await launch();t.after(()=>browser.close());const page=await browser.newPage();page.setDefaultTimeout(5000);
 await page.addInitScript(()=>{
  window.played=[];window.audioCreated=0;
  window.AudioContext=class {state='running';currentTime=0;destination={};constructor(){window.audioCreated++;}async resume(){}async close(){}
   createOscillator(){const note={frequency:{value:0},connect(){},disconnect(){},stop(){},start(){window.played.push(this.frequency.value);}};return note;}
   createGain(){return {gain:{setValueAtTime(){},linearRampToValueAtTime(){},exponentialRampToValueAtTime(){}},connect(){},disconnect(){}};}
  };
 });
 let total=0,reads=0,deny=false;
 const board={id:'a'.repeat(32),name:'Sound board'},other={id:'b'.repeat(32),name:'Other board'},columns=[{id:'ready',name:'Ready',kind:'Ready',order:{counter:1}}];
 await page.route('**/*',async route=>{
  const url=new URL(route.request().url()),p=url.pathname;let json;
  if(url.origin!=='https://fixture.invalid')return route.abort();
  if(p==='/'||p==='/boards/'+board.id)return route.fulfill({path:'src/Kanban.Web/dist/index.html'});
  if(p.startsWith('/assets/'))return route.fulfill({path:'src/Kanban.Web/dist'+p});
  if(p==='/api/v2/session')json={principalId:'human',csrfToken:'fixture'};
  else if(p==='/api/v2/boards')json={boards:[board,other]};
  else if(p.endsWith('/movements')){reads++;if(deny)return route.fulfill({status:404});const c=url.searchParams.get('cursor');json={outcome:'success',moves:c===null?0:total-Number(c),cursor:String(total)};}
  else if(p.endsWith('/states'))json={board,columns,canOrganize:false};
  else if(p.endsWith('/cards'))json={cards:[]};
  else return route.fulfill({status:404});
  return route.fulfill({json});
 });
 await page.goto('https://fixture.invalid/');const button=name=>page.getByRole('button',{name,exact:true});
 await button('Enable move sounds').waitFor();assert.equal(await page.evaluate(()=>window.audioCreated),0);assert.equal(reads,0);
 total=4;const baseline=page.waitForResponse(r=>r.url().includes('/movements'));await button('Enable move sounds').click();await baseline;await page.waitForTimeout(30);
 assert.deepEqual(await page.evaluate(()=>window.played),[]);
 async function refresh(){const response=page.waitForResponse(r=>r.url().includes('/movements'));await button('Refresh').click();await response;await page.waitForTimeout(30);}
 total+=2;await refresh();assert.equal(await page.evaluate(()=>window.played.length),2);
 await refresh();assert.equal(await page.evaluate(()=>window.played.length),2);
 await page.evaluate(()=>window.dispatchEvent(new Event('offline')));total+=5;await page.evaluate(()=>window.dispatchEvent(new Event('online')));await refresh();assert.equal(await page.evaluate(()=>window.played.length),2);
 total++;await refresh();assert.equal(await page.evaluate(()=>window.played.length),3);
 await page.evaluate(()=>{Object.defineProperty(document,'visibilityState',{configurable:true,value:'hidden'});document.dispatchEvent(new Event('visibilitychange'));});
 total+=3;await page.evaluate(()=>{Object.defineProperty(document,'visibilityState',{configurable:true,value:'visible'});document.dispatchEvent(new Event('visibilitychange'));});await refresh();assert.equal(await page.evaluate(()=>window.played.length),3);
 await button('Board setup').click();const volume=page.getByRole('slider',{name:'Move sound volume'});await volume.press('Home');await volume.press('ArrowRight');assert.equal(await volume.inputValue(),'0.05');
 await button('Preview phrase').click();assert.equal(await page.evaluate(()=>window.played.length),15);await button('Close board setup').click();
 await button('Mute move sounds').click();total++;await button('Refresh').click();assert.equal(await page.evaluate(()=>window.played.length),15);
 await button('Enable move sounds').click();await page.waitForTimeout(50);deny=true;await refresh();await button('Enable move sounds').waitFor();assert.equal(await page.evaluate(()=>window.played.length),15);
 await page.reload();await button('Enable move sounds').waitFor();assert.equal(await page.evaluate(()=>window.audioCreated),0);
 deny=false;await button('Enable move sounds').click();await button('Mute move sounds').waitFor();await page.getByLabel('Board',{exact:true}).selectOption(other.id);await button('Enable move sounds').waitFor();
});
