import {useEffect,useRef,useState} from "react";
import {createPortal} from "react-dom";
import {Icon} from "./Icon";
import {request,RequestError} from "./api";
import type {Card} from "./main";
type SearchPage={cards:Card[];nextCursor:string|null};
type Props={rail:HTMLDivElement|null;boardId:string;columns:{id:string;name:string}[];disabled:boolean;onOpen:(card:Card,trigger:HTMLButtonElement)=>void;onActive:(active:boolean)=>void};
export function SearchPanel({rail,boardId,columns,disabled,onOpen,onActive}:Props){
 const [input,setInput]=useState(""),[query,setQuery]=useState(""),[includeDone,setIncludeDone]=useState(false);
 const [page,setPage]=useState<SearchPage|null>(null),[status,setStatus]=useState(""),[loading,setLoading]=useState(false),[refreshKey,setRefreshKey]=useState(0);
 const sequence=useRef(0),lastKey=useRef(""),loadedCount=useRef(0);const active=input.trim().length>0;
 useEffect(()=>{loadedCount.current=page?.cards.length??0;},[page]);
 useEffect(()=>{onActive(active);},[active,onActive]);
 useEffect(()=>{const timer=window.setTimeout(()=>setQuery(input),300);return()=>window.clearTimeout(timer);},[input]);
 function url(text:string,cursor?:string){const params=new URLSearchParams({q:text,includeDone:String(includeDone),limit:"50"});if(cursor)params.set("cursor",cursor);return `/api/v1/boards/${encodeURIComponent(boardId)}/search?${params}`;}
 useEffect(()=>{
 const current=++sequence.current;const abort=new AbortController();const key=JSON.stringify([boardId,query,includeDone]);const changed=lastKey.current!==key;lastKey.current=key;const target=changed?50:Math.max(50,loadedCount.current);if(changed)setPage(null);
 if(!query.trim()){setLoading(false);setStatus("");return;}
 setLoading(true);setStatus("Searching the board…");
 void (async()=>{let result=await request<SearchPage>(url(query),{signal:abort.signal});while(result.nextCursor&&result.cards.length<target){const next=await request<SearchPage>(url(query,result.nextCursor),{signal:abort.signal});result={...next,cards:[...result.cards,...next.cards]};}return result;})().then(result=>{if(current!==sequence.current)return;setPage(result);setStatus(result.cards.length?`${result.cards.length} matches shown${result.nextCursor?"; more available":""}.`:"No matching cards.");})
 .catch(error=>{if(current!==sequence.current||abort.signal.aborted)return;setStatus(error instanceof RequestError&&error.status===400?"Check the search values and close any quotes. Try tag:bug, state:Doing or assignedto:\"Codex CLI\".":"Search could not refresh. Try again; these results may be stale.");})
 .finally(()=>{if(current===sequence.current)setLoading(false);});
 return()=>abort.abort();
 },[query,includeDone,boardId,refreshKey]);
 useEffect(()=>{if(!active||loading||input!==query)return;const timer=window.setInterval(()=>{if(document.visibilityState==="visible"&&navigator.onLine)setRefreshKey(value=>value+1);},5000);return()=>window.clearInterval(timer);},[active,loading,input,query]);
 async function more(){if(!page?.nextCursor||loading)return;const current=sequence.current;setLoading(true);
 try{const next=await request<SearchPage>(url(query,page.nextCursor));if(current!==sequence.current)return;
 const cards=[...page.cards,...next.cards];setPage({...next,cards});setStatus(`${cards.length} matches shown${next.nextCursor?"; more available":""}.`);}
 catch(error){if(current!==sequence.current)return;setStatus(error instanceof RequestError&&error.status===409?"The board changed. Refresh search to reconcile these results.":"Could not load more matches. Try refreshing search.");}
 finally{if(current===sequence.current)setLoading(false);}}
 return <>{rail&&createPortal(<div className="search-line"><label><Icon name="search"/><input aria-label="Search and filter" type="search" value={input} onChange={event=>{setInput(event.target.value);setStatus("Updating search…");}} placeholder={'Search, tag:bug, state:Doing, assignedto:"Codex CLI"'} maxLength={1000}/></label></div>,rail)}
 {active&&<section className="search" aria-label="Board search"><p className="search-hint">Search card text, tags and state names. Use tag:, state: or assignedto: to narrow it; quote values containing spaces.</p>
 <div className="search-options"><label><input type="checkbox" checked={includeDone} onChange={event=>setIncludeDone(event.target.checked)}/>Include inactive Done</label><button title="Refresh search" aria-label="Refresh search" disabled={loading||query!==input} onClick={()=>setRefreshKey(value=>value+1)}><Icon name="refresh"/>Refresh search</button><button title="Clear search" aria-label="Clear search" onClick={()=>{setInput("");setQuery("");rail?.querySelector("input")?.focus();}}><Icon name="close"/>Clear search</button></div>
 <p role="status" aria-live="polite">{input!==query?"Updating search…":status}</p>
 <div className="search-results" aria-label="Matching cards">{page?.cards.map(card=><button className="card" disabled={disabled||input!==query} key={card.id} onClick={event=>onOpen(card,event.currentTarget)}><span className="result-state">{columns.find(column=>column.id===card.columnId)?.name??"State"}</span><strong>{card.title}</strong>{card.description&&<p>{card.description.slice(0,160)}</p>}<div className="tags">{card.tags.map(tag=><span key={tag}>{tag}</span>)}</div></button>)}</div>
 {page?.nextCursor&&<button disabled={loading||input!==query} onClick={()=>void more()}>Load more matches</button>}
 </section>}</>;
}
