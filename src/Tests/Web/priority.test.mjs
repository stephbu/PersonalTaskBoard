import {test} from "node:test";
import assert from "node:assert/strict";
import {priorityChange,stateMove} from "../../Kanban.Web/priority.ts";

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

test("cross-state drop uses the displayed content and both order revisions, without a rank anchor",()=>{
 const card={...source,contentState:"content"};
 assert.deepEqual(stateMove(card,"board","doing","ready-order","doing-order"),{
   cardId:"a",destinationColumnId:"doing",expectedContent:"content",
   expectedSourceOrder:"ready-order",expectedDestinationOrder:"doing-order"
 });
 for(const args of [[card,"board","ready",1,2],[card,"other","doing",1,2],[card,"board","",1,2],
    [card,"board","doing",null,2],[card,"board","doing",1,null],[source,"board","doing",1,2]])
   assert.equal(stateMove(...args),null);
});
