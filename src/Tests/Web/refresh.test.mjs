import {test} from "node:test";
import assert from "node:assert/strict";
import {refreshSeconds,scheduleRefresh} from "../../Kanban.Web/refresh.ts";

test("only supported refresh preferences override the five-second default",()=>{
 for(const input of [null,"","-1","0","1","5000","NaN","5s"])assert.equal(refreshSeconds(input),5);
 for(const seconds of [5,10,30,60])assert.equal(refreshSeconds(String(seconds)),seconds);
});

test("polling skips overlapping, hidden and offline reads and removes its listeners",async t=>{
 let tick,cleared=false,reads=0;
 const browser=Object.assign(new EventTarget(),{
   setInterval(callback,delay){tick=callback;assert.equal(delay,30000);return 42;},
   clearInterval(id){assert.equal(id,42);cleared=true;}
 });
 const page=Object.assign(new EventTarget(),{visibilityState:"visible"});
 const network={onLine:true};
 for(const [key,value] of Object.entries({window:browser,document:page,navigator:network})){
   const previous=Object.getOwnPropertyDescriptor(globalThis,key);
   Object.defineProperty(globalThis,key,{value,configurable:true});
   t.after(()=>previous?Object.defineProperty(globalThis,key,previous):Reflect.deleteProperty(globalThis,key));
 }
 const first=Promise.withResolvers();
 const stop=scheduleRefresh(30,async()=>{if(++reads===1)await first.promise;},{immediate:true});
 assert.equal(reads,1);
 browser.dispatchEvent(new Event("online"));
 await tick();
 assert.equal(reads,1);
 first.resolve();
 await first.promise;
 await Promise.resolve();
 page.visibilityState="hidden";
 await tick();
 assert.equal(reads,1);
 page.visibilityState="visible";
 network.onLine=false;
 page.dispatchEvent(new Event("visibilitychange"));
 await tick();
 assert.equal(reads,1);
 network.onLine=true;
 browser.dispatchEvent(new Event("online"));
 await Promise.resolve();
 assert.equal(reads,2);
 page.dispatchEvent(new Event("visibilitychange"));
 await Promise.resolve();
 assert.equal(reads,3);
 stop();
 assert.ok(cleared);
 browser.dispatchEvent(new Event("online"));
 page.dispatchEvent(new Event("visibilitychange"));
 assert.equal(reads,3);
});
