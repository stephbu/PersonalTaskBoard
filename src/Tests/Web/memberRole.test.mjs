import {test} from "node:test";
import assert from "node:assert/strict";
import {roleChange,scopeChange} from "../../Kanban.Web/memberRole.ts";

const grant={boardId:"board",principalId:"person",role:1,columns:["one"],administration:{counter:4},administrationIfMatch:'"grant-v4"'};

test("role changes keep exact state restrictions and use the grant revision",()=>{
 for(const columns of [null,[],["one","two"]]){
   for(const role of [1,2]){
     const change=roleChange("board",{enabled:true,grant:{...grant,columns,role}});
     assert.deepEqual(change,{body:{boardId:"board",principalId:"person",role:role===1?2:1,columns,
       expectedAdministration:grant.administration},ifMatch:grant.administrationIfMatch});
   }
 }
});

test("disabled, wrong-board and incomplete grants cannot be changed",()=>{
 assert.equal(roleChange("board",{enabled:false,grant}),null);
 for(const patch of [{columns:undefined},{columns:[null]},{boardId:"other"},{role:3},{administration:null},{administrationIfMatch:""}])
   assert.equal(roleChange("board",{enabled:true,grant:{...grant,...patch}}),null);
});

test("state access distinguishes all, none and selected without changing role",()=>{
 const member={enabled:true,grant};
 for(const columns of [null,[],["two"]]){
   const change=scopeChange("board",member,columns);
   assert.deepEqual(change.body.columns,columns);
   assert.equal(change.body.role,grant.role);
   assert.equal(change.ifMatch,grant.administrationIfMatch);
 }
 assert.equal(scopeChange("board",member,["one"]),null);
 assert.equal(scopeChange("board",member,undefined),null);
 assert.equal(scopeChange("board",{...member,enabled:false},null),null);
});
