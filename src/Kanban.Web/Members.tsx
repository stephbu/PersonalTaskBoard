import {useState} from "react";
import {RequestError} from "./api";

import {useAdminList} from "./useAdminList";
import {roleChange,scopeChange,type Member} from "./memberRole";
import {ActionWarning,failureTone,type useNotice} from "./Notice";

type Props={
 boardId:string;boardName:string;columns:{id:string;name:string}[];
 locked:boolean;saving:(busy:boolean)=>void;notify:ReturnType<typeof useNotice>[1];
 mutate:(path:string,body:object,ifMatch?:string)=>Promise<unknown>
};


export function Members({boardId,boardName,columns,locked,saving,notify,mutate}:Props){
 const {page,loading,error,load}=useAdminList<Member>(`/api/v1/admin/boards/${encodeURIComponent(boardId)}/members`,"members");
 const names=new Map(columns.map(c=>[c.id,c.name]));
 async function update(member:Member,scope?:string[]|null){
   const change=scope===undefined?roleChange(boardId,member):scopeChange(boardId,member,scope);
   if(!change||locked||loading)return;
   const role=change.body.role===2?"Contributor":"Reader";
   const effect=scope===undefined
     ? (change.body.role===2?"Allow editing in permitted states":"Remove Contributor editing access")
     : scope===null?"Allow all current and future states":scope.length?"Allow only "+scope.map(id=>names.get(id)).join(", "):"Hide all states while retaining board membership";
   if(!window.confirm(effect+" for "+change.body.principalId+" on “"+boardName+"”?"))return;
   await submit("/api/v1/grants",change,scope===undefined?`Role changed to ${role}.`:"State access updated.");
 }
 async function remove(member:Member){
   const {principalId,administration,administrationIfMatch}=member.grant;
   if(locked||loading||!canRemove(member))return;
   if(!window.confirm(`Remove ${principalId} from “${boardName}”? They lose access immediately. Pending invitations remain valid.`))return;
   await submit("/api/v1/admin/members/remove",{body:{boardId,principalId,expectedAdministration:administration},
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
     <button type="button" disabled={loading||locked} onClick={()=>void load()}>Reload members</button>
   </div>
   <p>Explicit human grants only. Installation Admins have access automatically.</p>
   <div role="status">{loading?"Loading members…":error||(page?.entries.length===0?"No explicit human grants.":"")}</div>
   {page?.entries.map(member=>{
     const {grant,enabled}=member;
     return <article key={grant.principalId} aria-label={grant.principalId}>
     <strong>{grant.role===2?"Contributor":"Reader"}{!enabled&&" · Account disabled"}</strong>
     <p>{grant.columns===null?"All states":grant.columns.length===0?"No states":grant.columns.map(id=>names.get(id)??"Unknown state").join(", ")}</p>
     <code>{grant.principalId}</code>
     <button type="button" disabled={locked||loading||!roleChange(boardId,member)} onClick={()=>void update(member)}>
       {grant.role===1?"Make Contributor":"Make Reader"}
     </button>
     <StateAccess key={grant.administrationIfMatch} current={grant.columns} columns={columns}
       disabled={locked||loading||!roleChange(boardId,member)}
       changed={scope=>!!scopeChange(boardId,member,scope)} save={scope=>void update(member,scope)}/>
     <button type="button" className="remove-member" disabled={locked||loading||!canRemove(member)}
       onClick={()=>void remove(member)}>Remove member</button>
   </article>})}
   {page?.nextCursor&&<button type="button" disabled={loading||locked} onClick={()=>void load(page.nextCursor!)}>Load more members</button>}
 </section>;
}

function StateAccess({current,columns,disabled,changed,save}:{
 current:string[]|null;columns:Props["columns"];disabled:boolean;
 changed:(scope:string[]|null)=>boolean;save:(scope:string[]|null)=>void
}){
 const [scope,setScope]=useState(current);
 return <details className="member-scope" onToggle={e=>{if(!e.currentTarget.open)setScope(current);}}>
   <summary>Edit state access</summary>
   <fieldset disabled={disabled}>
     <legend>Visible states</legend>
     <label><input type="checkbox" checked={scope===null}
       onChange={e=>setScope(e.target.checked?null:current??columns.map(c=>c.id))}/>All current and future states</label>
     {scope!==null&&columns.map(c=><label key={c.id}>
       <input type="checkbox" checked={scope.includes(c.id)}
         onChange={e=>setScope(e.target.checked?[...scope,c.id]:scope.filter(id=>id!==c.id))}/>{c.name}
     </label>)}
     {scope?.length===0&&<p>No states visible. Board membership remains.</p>}
     <button type="button" disabled={!changed(scope)} onClick={()=>save(scope)}>Save state access</button>
   </fieldset>
 </details>;
}
