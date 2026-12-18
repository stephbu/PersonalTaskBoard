import {useEffect,useMemo,useRef,useState} from "react";
import {Icon} from "./Icon";
import {request,RequestError} from "./api";
import type {Card} from "./main";

type SearchPage={cards:Card[];nextCursor:string|null};
export function useBoardFilter(boardId:string,includeDone:boolean,boardPages:object){
 const [input,setInput]=useState(""),[query,setQuery]=useState("");
 const [page,setPage]=useState<SearchPage|null>(null),[error,setError]=useState("");
 const [loading,setLoading]=useState(false);
 const [target,setTarget]=useState(50);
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
   async function read(){
     setLoading(true);
     try{
       const cards:Card[]=[];
       let nextCursor:string|null=null;
       do{
         if(nextCursor)params.set("cursor",nextCursor);
         const part:SearchPage=await request<SearchPage>(url+params,{signal:abort.signal});
         cards.push(...part.cards);
         nextCursor=part.nextCursor;
       }while(nextCursor&&cards.length<target);
       if(!abort.signal.aborted){setPage({cards,nextCursor});setError("");}
     }catch(e){
       if(abort.signal.aborted)return;
       setPage(null);
       setError(e instanceof RequestError&&e.status===400?"Check your filters and close any quotes.":"Could not filter this board. Refresh to retry.");
     }finally{if(!abort.signal.aborted)setLoading(false);}
   }
   void read();
   return()=>abort.abort();
 },[boardId,query,settled,includeDone,target,boardPages]);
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
 return {active,input,setInput,groups,status,loading,settled,more:page?.nextCursor?()=>setTarget(n=>n+50):null};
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
