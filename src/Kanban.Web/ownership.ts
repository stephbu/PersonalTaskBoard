export type Activity={workerName:string|null;principalName:string|null;principalId:string|null;claimExpiresAt:string|null};

export function ownership(activity:Activity|null|undefined){
 if(activity===undefined)return {locked:true,message:"Checking processing ownership…"};
 if(activity?.principalId===null&&activity.principalName===null&&activity.workerName===null&&activity.claimExpiresAt===null)
   return {locked:false,message:"Not currently claimed"};
 if(!activity?.principalId||!activity.claimExpiresAt||!Number.isFinite(Date.parse(activity.claimExpiresAt)))
   return {locked:true,message:"Ownership unavailable. Retrying automatically."};
 const owner=[activity.workerName,activity.principalName||activity.principalId].filter(Boolean).join(" · ");
 const until=new Date(activity.claimExpiresAt).toLocaleTimeString();
 return {locked:true,message:`Processing: ${owner} · until ${until}. Content and moves are locked.`};
}
