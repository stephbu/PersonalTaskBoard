import {test} from "node:test";
import assert from "node:assert/strict";
import {ownership} from "../../Kanban.Web/ownership.ts";

test("only an explicit unclaimed response unlocks protected content",()=>{
 const free={principalId:null,principalName:null,workerName:null,claimExpiresAt:null};
 assert.equal(ownership(free).locked,false);
 for(const state of [undefined,null,{}, {...free,principalName:"Agent"},{...free,principalName:undefined}, {...free,principalId:"agent"},{...free,workerName:"worker"},
   {...free,claimExpiresAt:"invalid"}])assert.equal(ownership(state).locked,true);
});

test("a missing display name or elapsed local deadline never releases a claim",()=>{
 const result=ownership({principalId:"agent",workerName:null,principalName:null,claimExpiresAt:"2020-01-01T01:00:00Z"});
 assert.equal(result.locked,true);
 assert.match(result.message,/Processing: agent/);
});
