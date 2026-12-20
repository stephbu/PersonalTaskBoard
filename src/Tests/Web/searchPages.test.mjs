import {test} from "node:test";
import assert from "node:assert/strict";
import {readSearchPages} from "../../Kanban.Web/searchPages.ts";

const stale=()=>Object.assign(new Error("stale"),{status:409});

test("a stale search discards partial matches and restores the requested depth once",async()=>{
 const calls=[];
 const result=await readSearchPages(2,async cursor=>{
   calls.push(cursor);
   if(cursor==="old")throw stale();
   if(!cursor&&calls.length===1)return {cards:["removed"],nextCursor:"old"};
   return cursor?{cards:["second"],nextCursor:"third"}:{cards:["first"],nextCursor:"new"};
 });
 assert.deepEqual(calls,[null,"old",null,"new"]);
 assert.deepEqual(result,{cards:["first","second"],nextCursor:"third",restarted:true});
});

test("search recovery stops after a second stale continuation",async()=>{
 let reads=0;
 await assert.rejects(readSearchPages(2,async cursor=>{
   reads++;
   if(cursor)throw stale();
   return {cards:["a"],nextCursor:"next"};
 }),{status:409});
 assert.equal(reads,4);
});

test("search does not replay a failed first page, denial, cancellation or outage",async()=>{
 for(const failure of [stale(),Object.assign(new Error(),{status:403}),new DOMException("stop","AbortError"),Object.assign(new Error(),{status:503})]){
   let reads=0;
   await assert.rejects(readSearchPages(2,async cursor=>{
     reads++;
     if(failure.status===409||cursor)throw failure;
     return {cards:["a"],nextCursor:"next"};
   }),error=>error===failure);
   assert.equal(reads,failure.status===409?1:2);
 }
});
