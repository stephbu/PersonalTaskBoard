import {useEffect,useMemo,useRef,useState} from "react";
import {Icon} from "./Icon";
import {request,RequestError} from "./api";
import {readSearchPages,type SearchPage} from "./searchPages";
import type {Card} from "./main";


export function useBoardFilter(boardId:string,includeDone:boolean,boardPages:object){
 const [input,setInput]=useState(""),[query,setQuery]=useState("");
 const [page,setPage]=useState<(SearchPage<Card>&{restarted:boolean})|null>(null),[error,setError]=useState("");
 const [loading,setLoading]=useState(false);
 const [target,setTarget]=useState(50);
 const refreshSearch=useRef<(()=>void)|null>(null);
 const active=Boolean(input.trim());
 const settled=query===input.trim();
 useEffect(()=>{
   if(!active){setQuery("");setPage(null);setError("");return;}
   const timer=window.setTimeout(()=>setQuery(input.trim()),300);
   return()=>window.clearTimeout(timer);
 },[input,active]);
 useEffect(()=>{setTarget(50);setPage(null);setError("");},[boardId,includeDone,query]);
 useEffect(()=>{
   if(!boardId||!query||!settled)return;
   const abort=new AbortController();
   const params=new URLSearchParams({q:query,includeDone:String(includeDone),limit:"50"});
   const url="/api/v1/boards/"+encodeURIComponent(boardId)+"/search?";
   let reading=false;
   async function read(){
     if(reading)return;
     reading=true;
     setLoading(true);
     try{
       const result=await readSearchPages<Card>(target,cursor=>{
         if(cursor)params.set("cursor",cursor);
         else params.delete("cursor");
         return request<SearchPage<Card>>(url+params,{signal:abort.signal});
       });
       if(!abort.signal.aborted){setPage(result);setError("");}
     }catch(e){
       if(abort.signal.aborted)return;
       setPage(null);
       setError(e instanceof RequestError&&e.status===409?"Matches changed. Refresh to retry.":
         e instanceof RequestError&&e.status===400?"Check your filters and close any quotes.":"Could not filter this board. Refresh to retry.");
     }finally{reading=false;if(!abort.signal.aborted)setLoading(false);}
   }
   refreshSearch.current=read;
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
 const status=!settled?"Filtering…":error||(!page?"Filtering…":page.cards.length?
   `${page.cards.length} match${page.cards.length===1?"":"es"}${page.nextCursor?" shown":""}`:"No matching cards");
 return {active,input,setInput,groups,status:settled&&page?.restarted?"Matches refreshed. "+status:status,loading,settled,more:page?.nextCursor?()=>setTarget(n=>n+50):null};
}

export function SearchPanel({filter}:{filter:ReturnType<typeof useBoardFilter>}){
 const input=useRef<HTMLInputElement>(null);
 return <div className="rail-search search-line">
   <label><Icon name="search"/><input ref={input} aria-label="Search and filter" type="search"
     value={filter.input} onChange={e=>filter.setInput(e.target.value)}
     placeholder={'Filter cards, tag:bug, state:Doing, assignedto:"Codex CLI"'} maxLength={1000}/></label>
   {filter.input&&<button title="Clear search" aria-label="Clear search"
     onClick={()=>{filter.setInput("");input.current?.focus();}}><Icon name="close"/></button>}
 </div>;
}
