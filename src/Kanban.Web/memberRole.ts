export type MemberGrant={
 boardId:string;principalId:string;role:1|2;columns:string[]|null;
 administration:unknown;administrationIfMatch:string
};
export type Member={enabled:boolean;grant:MemberGrant};

function grantUpdate(boardId:string,{enabled,grant}:Member){
 if(!enabled||!boardId||grant.boardId!==boardId||!grant.principalId||
    (grant.role!==1&&grant.role!==2)||!grant.administration||!grant.administrationIfMatch||
    grant.columns!==null)
   return null;
 return {
   body:{boardId,principalId:grant.principalId,role:grant.role,
     columns:grant.columns,expectedAdministration:grant.administration},
   ifMatch:grant.administrationIfMatch
 };
}
export function roleName(role:number){
 return role===1?"Reader":role===2?"Contributor":"Unknown role";
}

export function roleChange(boardId:string,member:Member){
 const change=grantUpdate(boardId,member);
 if(change)change.body.role=member.grant.role===1?2:1;
 return change;
}
