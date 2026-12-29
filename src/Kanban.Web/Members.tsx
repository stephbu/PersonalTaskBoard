import {RequestError} from "./api";

import {useAdminList} from "./useAdminList";
import {roleChange,type Member} from "./memberRole";
import {ActionWarning,failureTone,type useNotice} from "./Notice";
import {ActionButton} from "./ActionButton";

type Props={
 boardId:string;boardName:string;columns:{id:string;name:string}[];
 locked:boolean;saving:(busy:boolean)=>void;notify:ReturnType<typeof useNotice>[1];
 mutate:(path:string,body:object,ifMatch?:string)=>Promise<unknown>
};


export function Members({boardId,boardName,locked,saving,notify,mutate}:Props){
 const {page,loading,error,load}=useAdminList<Member>(`/api/v2/admin/boards/${encodeURIComponent(boardId)}/members`,"members");
 async function update(member:Member){
   const change=roleChange(boardId,member);
   if(!change||locked||loading)return;
   const role=change.body.role===2?"Contributor":"Reader";
   const effect=change.body.role===2?"Allow editing across the board":"Remove Contributor editing access";
   if(!window.confirm(effect+" for "+change.body.principalId+" on “"+boardName+"”?"))return;
   await submit("/api/v2/grants",change,`Role changed to ${role}.`);
 }
 async function remove(member:Member){
   const {principalId,administration,administrationIfMatch}=member.grant;
   if(locked||loading||!canRemove(member))return;
   if(!window.confirm(`Remove ${principalId} from “${boardName}”? They lose access immediately. Pending invitations remain valid.`))return;
   await submit("/api/v2/admin/members/remove",{body:{boardId,principalId,expectedAdministration:administration},
     ifMatch:administrationIfMatch},"Board membership removed.");
 }
 function canRemove({grant}:Member){
   return grant.boardId===boardId&&!!grant.principalId&&!!grant.administration&&!!grant.administrationIfMatch;
 }
 async function submit(path:string,change:{body:object;ifMatch:string},message:string){
   saving(true);
   try{
     await mutate(path,change.body,change.ifMatch);
     notify(message);
     await load();
   }catch(e){
     if(e instanceof ActionWarning){
       notify(e.message,"warning");
     }else if(e instanceof RequestError&&e.status<500&&e.status!==410){
       notify(e.status===412?"Membership changed. Review the updated list before trying again.":"Access change rejected. Review current access.",failureTone(e));
       await load();
     }else{
       notify("Access change unconfirmed. Close setup and check the original save before trying again.",failureTone(e));
     }
   }finally{saving(false);}
 }
 return <section className="editor setup members" aria-label="Members">
   <div className="member-heading">
     <strong>Board members</strong>
     <ActionButton label="Reload members" icon="refresh" disabled={loading||locked} onClick={()=>void load()}/>
   </div>
   <p>Explicit human grants only. Installation Admins have access automatically.</p>
   <div role="status">{loading?"Loading members…":error||(page?.entries.length===0?"No explicit human grants.":"")}</div>
   {page?.entries.map(member=>{
     const {grant,enabled}=member;
     return <article className="access-record" key={grant.principalId} aria-label={grant.principalId}>
     <strong>{grant.role===2?"Contributor":"Reader"}{!enabled&&" · Account disabled"}</strong>
     <code>{grant.principalId}</code>
     <div className="record-actions" role="group" aria-label={`Member actions for ${grant.principalId}`}>
       <ActionButton label={grant.role===1?"Make Contributor":"Make Reader"} icon={grant.role===1?"edit":"eye"} disabled={locked||loading||!roleChange(boardId,member)} onClick={()=>void update(member)}/>
       <ActionButton label="Remove member" icon="userMinus" className="remove-member" disabled={locked||loading||!canRemove(member)} onClick={()=>void remove(member)}/>
     </div>
   </article>})}
   {page?.nextCursor&&<ActionButton label="Load more members" icon="down" disabled={loading||locked} onClick={()=>void load(page.nextCursor!)}/>}
 </section>;
}
