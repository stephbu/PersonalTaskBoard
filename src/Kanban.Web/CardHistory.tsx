import {useEffect,useRef,useState} from "react";
import {Icon} from "./Icon";
import {request,RequestError} from "./api";

import {referenceUrl} from "./referenceUrl";

type Entry={
 completion?:{summary:string|null;links:string[]}|null;
 generation:string;change:number;eventIndex:number;eventType:string;at:string;
 actorId:string;workerName:string|null;reason:string|null;
};
type Page={entries:Entry[];nextCursor:string|null};
const labels:Record<string,string>={
 "card.deleted":"Card deleted","card.restored":"Card restored",
 "card.created":"Card created","card.moved":"State changed","card.reranked":"Priority changed",
 "card.tags_changed":"Tags changed","card.content_changed":"Card edited","card.finished":"Work finished",
 "claim.acquired":"Claimed","claim.released":"Claim released","claim.finished":"Claim finished",
 "claim.expired":"Claim expired","claim.renewed":"Claim renewed","claim.recovered":"Claim recovered",
 "claim.overridden":"Claim overridden","card.deleted_state_removed":"Former state removed"
};
const localTime=new Intl.DateTimeFormat(undefined,{dateStyle:"medium",timeStyle:"short"});

export function CardHistory({cardId,title,principalId}:{cardId:string;title:string;principalId:string}){
 const dialog=useRef<HTMLDialogElement>(null);
 const active=useRef<AbortController|null>(null);
 const [page,setPage]=useState<Page|null>(null);
 const [loading,setLoading]=useState(false);
 const [error,setError]=useState("");
 useEffect(()=>()=>active.current?.abort(),[]);
 async function load(cursor?:string){
   active.current?.abort();
   const controller=new AbortController();
   active.current=controller;
   setError("");setLoading(true);
   try{
     const query=cursor?"?cursor="+encodeURIComponent(cursor):"";
     const next=await request<Page>("/api/v1/cards/"+encodeURIComponent(cardId)+"/history"+query,{signal:controller.signal});
     if(controller.signal.aborted)return;
     setPage(old=>cursor&&old?{...next,entries:[...old.entries,...next.entries]}:next);
   }catch(e){
     if(controller.signal.aborted)return;
     if(e instanceof RequestError&&[401,403,404].includes(e.status)){
       setPage(null);setError("Card history is unavailable.");
     }else if(e instanceof RequestError&&[400,409].includes(e.status)){
       setPage(null);setError("History changed. Reload to start from the latest entry.");
     }else setError("Could not load history. Try again.");
   }finally{if(!controller.signal.aborted)setLoading(false);}
 }
 return <>
   <button type="button" aria-haspopup="dialog" onClick={()=>{dialog.current?.showModal();void load();}}>
     <Icon name="history"/>History
   </button>
   <dialog ref={dialog} className="card-history" aria-labelledby="history-title"
     onClose={()=>{active.current?.abort();setPage(null);setError("");}}>
     <header><h2 id="history-title">Card history</h2>
       <button aria-label="Close history" onClick={()=>dialog.current?.close()}><Icon name="close"/>Close</button>
     </header>
     <strong>{title}</strong>
     <ol>{page?.entries.map(entry=><li key={entry.generation+":"+entry.change+":"+entry.eventIndex}>
       <strong>{labels[entry.eventType]??entry.eventType}</strong>
       <time dateTime={entry.at}>{localTime.format(new Date(entry.at))}</time>
       <div>{entry.actorId===principalId?"You":entry.actorId}{entry.workerName&&" · "+entry.workerName}</div>
       {entry.reason&&<p>{entry.reason}</p>}
       {entry.completion?.summary&&<p dir="auto">{entry.completion.summary}</p>}
       {entry.completion?.links.map((link,index)=>{
         const href=referenceUrl(link);
         return href?<a key={index} href={href} dir="ltr" target="_blank" rel="noopener noreferrer">
           {href}<span className="sr-only"> (opens in a new tab)</span>
         </a>:null;
       })}
     </li>)}</ol>
     <p role="status">{loading?"Loading history…":error||(page?.entries.length===0?"No history yet.":"")}</p>
     {(page?.nextCursor||error)&&<button disabled={loading} onClick={()=>void load(page?.nextCursor??undefined)}>
       {error?"Retry": "Load older"}
     </button>}
   </dialog>
 </>;
}
