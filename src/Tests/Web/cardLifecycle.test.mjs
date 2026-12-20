import {test} from "node:test";
import assert from "node:assert/strict";
import {lifecycleInput} from "../../Kanban.Web/cardLifecycle.ts";

const card={boardId:"board",id:"card",columnId:"old",contentState:"c1",metadata:"m1"};
const old={id:"old",order:"o1"},other={id:"next",order:"o2"};
const expected={cardId:"card",expectedContent:"c1",expectedMetadata:"m1",expectedOrder:"o1"};

test("delete binds the displayed card to its board and source order",()=>{
 assert.deepEqual(lifecycleInput("board",card,old,"delete"),expected);
 assert.equal(lifecycleInput("board",card,other,"delete",true),null);
 assert.equal(lifecycleInput("elsewhere",card,old,"delete"),null);
 for(const field of ["metadata","contentState"])assert.equal(lifecycleInput("board",{...card,[field]:null},old,"delete"),null);
});

test("restore uses the selected order and only allows a replacement after state removal",()=>{
 assert.deepEqual(lifecycleInput("board",card,old,"restore"),{...expected,destinationColumnId:"old"});
 assert.equal(lifecycleInput("board",card,other,"restore"),null);
 assert.equal(lifecycleInput("board",card,{id:"",order:"o1"},"restore",true),null);
 assert.equal(lifecycleInput("board",card,{id:"next",order:null},"restore",true),null);
 assert.deepEqual(lifecycleInput("board",card,other,"restore",true),{...expected,expectedOrder:"o2",destinationColumnId:"next"});
});
