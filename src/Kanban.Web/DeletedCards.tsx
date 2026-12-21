import {useEffect,useRef,useState} from "react";
import {request,RequestError} from "./api";
import {CardHistory} from "./CardHistory";
import type {Card} from "./main";

type Entry={card:Card;contentIfMatch:string;formerStateRemoved:boolean};
type Page={entries:Entry[];nextCursor:string|null};
type Props={children:React.ReactNode;busy:boolean;onClose:()=>void;boardId:string;principalId:string;columns:{id:string;name:string}[];locked:boolean;version:number;
 restore:(entry:Entry,stateId:string)=>Promise<void>};

export function DeletedCards({children,busy,onClose,boardId,principalId,columns,locked,version,restore}:Props){
 const [page,setPage]=useState<Page|null>(null);
 const [loading,setLoading]=useState(false),[error,setError]=useState("");
 const [selected,select]=useState(""),[replacement,choose]=useState("");
 const active=useRef<AbortController|null>(null);
 const heading=useRef<HTMLHeadingElement>(null);
 const dialog=useRef<HTMLDialogElement>(null);
 useEffect(()=>{
   const node=dialog.current!;
   node.showModal();
   return()=>node.close();
 },[]);
 function close(){if(!busy){dialog.current?.close();onClose();}}
 async function load(cursor?:string){
   active.current?.abort();
   const controller=new AbortController();
   active.current=controller;
   setLoading(true);setError("");
   if(!cursor){setPage(null);select("");choose("");}
   try{
     const query=cursor?"?cursor="+encodeURIComponent(cursor):"";
     const next=await request<Page>(`/api/v1/admin/boards/${encodeURIComponent(boardId)}/deleted-cards${query}`,{signal:controller.signal});
     if(!controller.signal.aborted)setPage(old=>cursor&&old?{...next,entries:[...old.entries,...next.entries]}:next);
   }catch(e){
     if(controller.signal.aborted)return;
     setPage(null);select("");choose("");
     setError(e instanceof RequestError&&e.status===409?"Deleted cards changed. Reload the list.":"Could not load deleted cards.");
   }finally{if(!controller.signal.aborted)setLoading(false);}
 }
 useEffect(()=>{
   heading.current?.focus();void load();
   return()=>active.current?.abort();
 },[boardId,version]);
 const entry=page?.entries.find(item=>item.card.id===selected);
 const destination=columns.find(c=>c.id===(entry?.formerStateRemoved?replacement:entry?.card.columnId));
 return <dialog ref={dialog} id="deleted-cards" aria-labelledby="deleted-heading"
   onCancel={event=>{event.preventDefault();close();}}>
   <header>
     <h2 ref={heading} id="deleted-heading" tabIndex={-1}>Deleted cards</h2>
     <button aria-label="Close deleted cards" disabled={busy} onClick={close}>Close</button>
   </header>
   <section className="editor setup deleted-cards">
     <div role="status">{loading?"Loading deleted cards…":error||(page?.entries.length===0?"No deleted cards.":"")}</div>
     <button type="button" disabled={locked||loading} onClick={()=>void load()}>Reload deleted cards</button>
     {page?.entries.map(item=><div className="deleted-row" key={item.card.id}>
       <button className="deleted-title" type="button" aria-expanded={entry===item} disabled={locked}
         onClick={()=>{select(entry===item?"":item.card.id);choose("");}}>{item.card.title}</button>
       {entry===item&&<>
         {item.card.description&&<p dir="auto">{item.card.description}</p>}
         {item.card.tags.length>0&&<p>Tags · {item.card.tags.join(", ")}</p>}
         {item.formerStateRemoved?<label>Former state removed. Restore to
           <select value={replacement} disabled={locked} onChange={e=>choose(e.target.value)}>
             <option value="">Choose a state</option>
             {columns.map(c=><option value={c.id} key={c.id}>{c.name}</option>)}
           </select></label>:<p>{destination?`Restore to ${destination.name} at lowest priority.`:"Reload deleted cards to check the former state."}</p>}
         <div className="deleted-actions">
           <CardHistory cardId={item.card.id} title={item.card.title} principalId={principalId}/>
           <button type="button" className="primary" disabled={!entry.contentIfMatch||!destination||locked||loading}
             onClick={()=>destination&&void restore(item,destination.id)}>Restore card</button>
         </div>
       </>}
     </div>)}
     {page?.nextCursor&&<button type="button" disabled={locked||loading} onClick={()=>void load(page.nextCursor!)}>Load more deleted cards</button>}
   </section>
   {children}
 </dialog>;
}
