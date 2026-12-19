import {test} from "node:test";
import assert from "node:assert/strict";
import {priorityChange} from "../../Kanban.Web/priority.ts";

const source={id:"a",boardId:"board",columnId:"ready",metadata:{value:"m1"}};
const anchor={...source,id:"b",metadata:{value:"m2"}};
const order={value:"o1"};

test("before and after use the source metadata and stable anchor, never a page index",()=>{
 for(const before of [true,false]){
   assert.deepEqual(priorityChange(source,anchor,before,order),{
     cardId:"a",anchorId:"b",before,expectedMetadata:source.metadata,expectedOrder:order
   });
 }
});

test("reject self, cross-column, cross-board and unversioned ranking",()=>{
 for(const target of [source,{...anchor,columnId:"done"},{...anchor,boardId:"other"}])
   assert.equal(priorityChange(source,target,true,order),null);
 assert.equal(priorityChange(source,anchor,false,undefined),null);
 assert.equal(priorityChange({...source,metadata:null},anchor,false,order),null);
});
