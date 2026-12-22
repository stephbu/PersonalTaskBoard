export type MemberGrant={
 boardId:string;principalId:string;role:1|2;columns:string[]|null;
 administration:unknown;administrationIfMatch:string
};
export type Member={enabled:boolean;grant:MemberGrant};

export function roleChange(boardId:string,{enabled,grant}:Member){
 // An omitted scope is interpreted as all columns by the API. Never infer it.
 if(!enabled||!boardId||grant.boardId!==boardId||!grant.principalId||
    (grant.role!==1&&grant.role!==2)||!grant.administration||!grant.administrationIfMatch||
    !(grant.columns===null||Array.isArray(grant.columns)&&grant.columns.every(id=>typeof id==="string"&&id.length>0)))
   return null;
 return {
   body:{boardId,principalId:grant.principalId,role:grant.role===1?2:1,
     columns:grant.columns,expectedAdministration:grant.administration},
   ifMatch:grant.administrationIfMatch
 };
}

export function roleName(role:number){
 return role===1?"Reader":role===2?"Contributor":"Unknown role";
}
