export type Recovery={claimId:string;ifMatch:string};
export type Activity={contentIfMatch?:string;adminRecovery?:Recovery;adminLease?:unknown;card?:{id:string;contentState:unknown};workerName:string|null;principalName:string|null;principalId:string|null;claimExpiresAt:string|null};

function liveOwner(activity:Activity){
 if(!activity.principalId||!activity.claimExpiresAt||!Number.isFinite(Date.parse(activity.claimExpiresAt)))return null;
 return {
   name:[activity.workerName,activity.principalName||activity.principalId].filter(Boolean).join(" · "),
   until:new Date(activity.claimExpiresAt).toLocaleTimeString()
 };
}

export function ownership(activity:Activity|null|undefined){
 if(activity===undefined)return {locked:true,message:"Checking processing ownership…"};
 if(activity?.adminLease==null&&activity?.principalId===null&&activity.principalName===null&&activity.workerName===null&&activity.claimExpiresAt===null)
   return {locked:false,message:"Not currently claimed"};
 const owner=activity&&liveOwner(activity);
 if(!owner)return {locked:true,message:"Ownership unavailable. Retrying automatically."};
 return {locked:true,message:`Processing: ${owner.name} · until ${owner.until}. Content and moves are locked.`};
}

export function reviewableClaim(activity:Activity|null|undefined,cardId:string){
 if(!activity?.adminLease||activity.card?.id!==cardId||!activity.card.contentState)return null;
 const owner=liveOwner(activity);
 if(!owner)return null;
 const recovery=activity.adminRecovery;
 return {lease:activity.adminLease,content:activity.card.contentState,owner:owner.name,
   recovery:recovery?.claimId&&recovery.ifMatch?recovery:undefined};
}

export function sameRevision(a:unknown,b:unknown){
 return a!=null&&b!=null&&JSON.stringify(a)===JSON.stringify(b);
}

export function sameRecovery(reviewed:Recovery,current?:Recovery){
 return !!current&&reviewed.claimId===current.claimId&&reviewed.ifMatch===current.ifMatch;
}
