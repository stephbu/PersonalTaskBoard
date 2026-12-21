import {useEffect,useRef,useState} from "react";
import {request,RequestError} from "./api";

type Member={enabled:boolean;grant:{principalId:string;role:1|2;columns:string[]|null}};
type Page={entries:Member[];nextCursor:string|null};

export function Members({boardId,columns}:{boardId:string;columns:{id:string;name:string}[]}){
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
 return <section className="editor setup members" aria-label="Members">
   <div className="member-heading">
     <strong>Board members</strong>
     <button type="button" disabled={loading} onClick={()=>void load()}>Reload members</button>
   </div>
   <p>Explicit human grants only. Installation Admins have access automatically.</p>
   <div role="status">{loading?"Loading members…":error||(page?.entries.length===0?"No explicit human grants.":"")}</div>
   {page?.entries.map(({grant,enabled})=><article key={grant.principalId}>
     <strong>{grant.role===2?"Contributor":"Reader"}{!enabled&&" · Account disabled"}</strong>
     <p>{grant.columns===null?"All states":grant.columns.length===0?"No states":grant.columns.map(id=>names.get(id)??"Unknown state").join(", ")}</p>
     <code>{grant.principalId}</code>
   </article>)}
   {page?.nextCursor&&<button type="button" disabled={loading} onClick={()=>void load(page.nextCursor!)}>Load more members</button>}
 </section>;
}
