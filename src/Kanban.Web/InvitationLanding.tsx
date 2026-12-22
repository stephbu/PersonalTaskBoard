import {roleName} from "./memberRole";
import {useEffect,useRef,useState} from "react";
import {request,RequestError} from "./api";

const storageKey="ptb.pendingInvitation";
export function readInvitation(){
 const token=new URLSearchParams(location.hash.slice(1)).get("invite");
 const returning=location.search==="?invitation";
 if(!token&&!returning)return null;
 history.replaceState(null,"","/");
 try{
   const saved=sessionStorage.getItem(storageKey);
   sessionStorage.removeItem(storageKey);
   return token||saved;
 }catch{return token;}
}

type Preview={boardName:string;role:1|2;expiresAt:string};
export function InvitationLanding({token}:{token:string}){
 const [preview,setPreview]=useState<Preview|null>(null);
 const [signIn,setSignIn]=useState(false),[busy,setBusy]=useState(false);
 const [message,show]=useState("Checking your invitation…");
 const csrf=useRef("");
 const pending=useRef<string|null>(null);
 function post<T>(path:string,body:string){
   return request<T>("/api/v1/"+path,{method:"POST",headers:{"Content-Type":"application/json","X-CSRF-TOKEN":csrf.current},body});
 }
 function failed(e:unknown){
   if(e instanceof RequestError&&e.status===401){
     setSignIn(true);setPreview(null);show("Sign in with the Google account that received the invitation.");
   }else if(e instanceof RequestError&&[403,404,409,410].includes(e.status)){
     setPreview(null);show("Invitation unavailable. Check your account and current boards, or ask for a new link.");
   }else show("Could not confirm access. Check your connection and try again.");
 }
 useEffect(()=>{
   let active=true;
   async function check(){
     const session=await request<{csrfToken:string}>("/api/v1/session");
     if(!active)return;
     csrf.current=session.csrfToken;
     const result=await post<Preview>("invitations/preview",JSON.stringify({token}));
     if(active){setPreview(result);show("");}
   }
   void check().catch(e=>{if(active)failed(e);});
   return()=>{active=false;};
 },[token]);
 function login(){
   try{sessionStorage.setItem(storageKey,token);}
   catch{show("Allow tab storage or sign in separately and reopen the invitation link.");return;}
   location.assign("/auth/login?returnUrl="+encodeURIComponent("/?invitation"));
 }
 async function accept(){
   if(busy||!preview)return;
   if(!navigator.onLine){show("Reconnect before accepting.");return;}
   setBusy(true);
   try{
     if(!pending.current){
       const context=await post<{operationContext:string}>("operation-contexts","{}");
       pending.current=JSON.stringify({...context,operationNonce:crypto.randomUUID().replaceAll("-",""),token});
     }
     const result=await post<{data:{grant:{boardId:string}}}>("invitations/accept",pending.current);
     location.replace("/boards/"+encodeURIComponent(result.data.grant.boardId));
   }catch(e){failed(e);setBusy(false);}
 }
 return <main><section className="welcome">
   <h1>Board invitation</h1>
   {preview&&<>
     <h2>{preview.boardName}</h2>
     <p>{roleName(preview.role)} access · Expires {new Date(preview.expiresAt).toLocaleString()}</p>
     <button className="primary" disabled={busy||!(preview.role===1||preview.role===2)} onClick={()=>void accept()}>Accept invitation</button>
   </>}
   <p role="status">{message}</p>
   {signIn&&<button onClick={login}>Sign in with Google</button>}
   <a href="/">My boards</a>
 </section></main>;
}
