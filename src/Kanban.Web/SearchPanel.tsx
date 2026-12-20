import {useEffect,useMemo,useRef,useState} from "react";
import {useNotice,failureTone} from "./Notice";
import {Icon} from "./Icon";
import {request,RequestError} from "./api";
import {readSearchPages,type SearchPage} from "./searchPages";
import type {Card} from "./main";


export function useBoardFilter(boardId:string,includeDone:boolean,boardPages:object){
 const [input,setInput]=useState(""),[query,setQuery]=useState("");
 const [page,setPage]=useState<SearchPage<Card>|null>(null);
 const [notice,show]=useNotice();
 const field=useRef<HTMLInputElement>(null);
 const [focused,setFocused]=useState(false);
 const failed=useRef(false);
 function dismiss(keyboard:boolean){
   setFocused(false);
   show("");
   if(keyboard)field.current?.focus();
 }
 useEffect(()=>{
   if(focused||!notice.message||notice.tone!=="info")return;
   const timer=window.setTimeout(()=>show(""),5000);
   return()=>window.clearTimeout(timer);
 },[notice,focused]);
 const [loading,setLoading]=useState(false);
 const [target,setTarget]=useState(50);
 const refreshSearch=useRef<(()=>void)|null>(null);
 const active=Boolean(input.trim());
 const settled=query===input.trim();
 useEffect(()=>{
   show("");
   if(!active){setQuery("");setPage(null);return;}
   const timer=window.setTimeout(()=>setQuery(input.trim()),300);
   return()=>window.clearTimeout(timer);
 },[input,active]);
 useEffect(()=>{setTarget(50);setPage(null);show("");},[boardId,includeDone,query]);
 useEffect(()=>{
   if(!boardId||!query||!settled)return;
   const abort=new AbortController();
   const params=new URLSearchParams({q:query,includeDone:String(includeDone),limit:"50"});
   const url="/api/v1/boards/"+encodeURIComponent(boardId)+"/search?";
   let reading=false;
   failed.current=false;
   async function read(background=false){
     if(reading)return;
     reading=true;
     setLoading(true);
     try{
       const result=await readSearchPages<Card>(target,cursor=>{
         if(cursor)params.set("cursor",cursor);
         else params.delete("cursor");
         return request<SearchPage<Card>>(url+params,{signal:abort.signal});
       });
       if(abort.signal.aborted)return;
       setPage(result);
       if(!background||failed.current){
         const n=result.cards.length;
         const count=n?`${n} match${n===1?"":"es"}${result.nextCursor?" shown":""}`:"No matching cards";
         show((result.restarted?"Matches refreshed. ":"")+count,"info");
       }
       failed.current=false;
     }catch(e){
       if(abort.signal.aborted)return;
       setPage(null);
       if(!failed.current)show(e instanceof RequestError&&e.status===409?"Matches changed. Refresh to retry.":
         e instanceof RequestError&&e.status===400?"Check your filters and close any quotes.":"Could not filter this board. Refresh to retry.",failureTone(e));
       failed.current=true;
     }finally{reading=false;if(!abort.signal.aborted)setLoading(false);}
   }
   refreshSearch.current=()=>void read(true);
   void read();
   return()=>{refreshSearch.current=null;abort.abort();};
 },[boardId,query,settled,includeDone,target]);
 // Polls must not repeatedly cancel a search that takes longer than the poll interval.
 useEffect(()=>{refreshSearch.current?.();},[boardPages]);
 const groups=useMemo(()=>{
   const result=new Map<string,Card[]>();
   for(const card of page?.cards??[]){
     if(!result.has(card.columnId))result.set(card.columnId,[]);
     result.get(card.columnId)!.push(card);
   }
   return result;
 },[page]);
 return {active,input,setInput,groups,notice,field,dismiss,setFocused,allowFailureNotice:()=>{failed.current=false;},loading,settled,more:page?.nextCursor?()=>setTarget(n=>n+50):null};
}

export function SearchPanel({filter}:{filter:ReturnType<typeof useBoardFilter>}){
 const input=filter.field;
 return <div className="rail-search">
 <div className="search-line">
   <label><Icon name="search"/><input ref={input} aria-label="Search and filter" type="search" aria-busy={filter.loading&&filter.active}
     value={filter.input} onChange={e=>filter.setInput(e.target.value)}
     placeholder={'Filter cards, tag:bug, state:Doing, assignedto:"Codex CLI"'} maxLength={1000}/></label>
   {filter.input&&<button title="Clear search" aria-label="Clear search"
     onClick={()=>{filter.setInput("");input.current?.focus();}}><Icon name="close"/></button>}
 </div>
 {filter.active&&filter.more&&<button aria-label="Load more matches" title="Load more matches"
   disabled={filter.loading||!filter.settled} onClick={filter.more}>More</button>}
 </div>;
}
