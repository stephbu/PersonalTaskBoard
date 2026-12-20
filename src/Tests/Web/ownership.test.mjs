import {test} from "node:test";
import assert from "node:assert/strict";
import {ownership,reviewableClaim,sameRecovery,sameRevision} from "../../Kanban.Web/ownership.ts";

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

test("override review needs an active owner and both revisions for this exact card",()=>{
 const activity={principalId:"p",workerName:"Worker",principalName:"Team",
   claimExpiresAt:"2030-03-01T10:00:00Z",adminLease:{resourceId:"lease1",counter:1},
   card:{id:"a",contentState:{counter:3}}};
 const review=reviewableClaim(activity,"a");
 assert.equal(review.owner,"Worker · Team");
 assert.ok(sameRevision(review.content,{counter:3}));
 assert.ok(!sameRevision(review.lease,{resourceId:"lease2",counter:1}));
 assert.ok(!sameRevision(review.lease,{resourceId:"lease1",counter:2}));
 assert.equal(reviewableClaim(activity,"b"),null);
 for(const missing of ["principalId","adminLease","card","claimExpiresAt"])
   assert.equal(reviewableClaim({...activity,[missing]:null},"a"),null);
 assert.equal(reviewableClaim({...activity,card:{id:"a"}},"a"),null);
 assert.ok(ownership({...activity,principalId:null,workerName:null,principalName:null,claimExpiresAt:null}).locked);
});

test("recovery requires the same claim and lease validator",()=>{
 const reviewed={claimId:"one",ifMatch:'"v1"'};
 assert.ok(sameRecovery(reviewed,{...reviewed}));
 for(const current of [undefined,{...reviewed,claimId:"two"},{...reviewed,ifMatch:'"v2"'}])
   assert.equal(sameRecovery(reviewed,current),false);
});
