import {useEffect,useRef,useState} from "react";
import {request,RequestError} from "./api";

export function useAdminList<T>(path:string,label:string){
 type Page={entries:T[];nextCursor:string|null};
 const [page,setPage]=useState<Page|null>(null);
 const [error,setError]=useState("");
 const [loading,setLoading]=useState(true);
 const active=useRef<AbortController|null>(null);
 async function load(cursor?:string){
   active.current?.abort();
   const controller=new AbortController();
   active.current=controller;
   setError("");setLoading(true);
   if(!cursor)setPage(null);
   try{
     const suffix=cursor?(path.includes("?")?"&cursor=":"?cursor=")+encodeURIComponent(cursor):"";
     const next=await request<Page>(path+suffix,{signal:controller.signal});
     if(!controller.signal.aborted)setPage(old=>cursor&&old?{...next,entries:[...old.entries,...next.entries]}:next);
   }catch(e){
     if(controller.signal.aborted)return;
     setPage(null);
     setError(e instanceof RequestError&&e.status===409?`The list changed. Reload ${label}.`:`Unable to load ${label}.`);
   }finally{if(!controller.signal.aborted)setLoading(false);}
 }
 useEffect(()=>{
   void load();
   return()=>active.current?.abort();
 },[path]);
 return {page,loading,error,load};
}
