import {useEffect,useRef,useState} from "react";
import {request,RequestError} from "./api";

import {roleChange,type Member} from "./memberRole";
import {ActionWarning,failureTone,type useNotice} from "./Notice";

type Props={
 boardId:string;boardName:string;columns:{id:string;name:string}[];
 locked:boolean;saving:(busy:boolean)=>void;notify:ReturnType<typeof useNotice>[1];
 mutate:(path:string,body:object,ifMatch?:string)=>Promise<unknown>
};
type Page={entries:Member[];nextCursor:string|null};

export function Members({boardId,boardName,columns,locked,saving,notify,mutate}:Props){
 const [page,setPage]=useState<Page|null>(null);
 const [error,setError]=useState("");
 const [loading,setLoading]=useState(false);
 const active=useRef<AbortController|null>(null);
 async function load(cursor?:string){
   active.current?.abort();
   const controller=new AbortController();
   active.current=controller;
   setError("");setLoading(true);
   if(!cursor)setPage(null);
   try{
     const suffix=cursor?"?cursor="+encodeURIComponent(cursor):"";
     const next=await request<Page>(`/api/v1/admin/boards/${encodeURIComponent(boardId)}/members${suffix}`,{signal:controller.signal});
     if(!controller.signal.aborted)setPage(old=>cursor&&old?{...next,entries:[...old.entries,...next.entries]}:next);
   }catch(e){
     if(controller.signal.aborted)return;
     setPage(null);
     setError(e instanceof RequestError&&e.status===409?"Membership changed. Reload the list.":"Unable to load members.");
   }finally{if(!controller.signal.aborted)setLoading(false);}
 }
 useEffect(()=>{
   void load();
   return()=>active.current?.abort();
 },[boardId]);
 const names=new Map(columns.map(c=>[c.id,c.name]));
 async function changeRole(member:Member){
   const change=roleChange(boardId,member);
   if(!change||locked||loading)return;
   const role=change.body.role===2?"Contributor":"Reader";
   const effect=change.body.role===2?"They will be able to edit cards in allowed states.":"They will lose Contributor editing access.";
   if(!window.confirm(`Make ${change.body.principalId} a ${role} on “${boardName}”? ${effect} The state selection stays unchanged.`))return;
   saving(true);
   try{
     await mutate("/api/v1/grants",change.body,change.ifMatch);
     notify(`Role changed to ${role}.`);
     await load();
   }catch(e){
     if(e instanceof ActionWarning){
       notify(e.message,"warning");
     }else if(e instanceof RequestError&&e.status<500&&e.status!==410){
       notify(e.status===412?"Membership changed. Review the updated list before trying again.":"Role change rejected. Review current access.",failureTone(e));
       await load();
     }else{
       notify("Role change unconfirmed. Close setup and check the original save before trying again.",failureTone(e));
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
     <button type="button" disabled={locked||loading||!roleChange(boardId,member)} onClick={()=>void changeRole(member)}>
       {grant.role===1?"Make Contributor":"Make Reader"}
     </button>
   </article>})}
   {page?.nextCursor&&<button type="button" disabled={loading||locked} onClick={()=>void load(page.nextCursor!)}>Load more members</button>}
 </section>;
}
