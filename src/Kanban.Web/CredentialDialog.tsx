import {useEffect,useLayoutEffect,useRef,useState} from "react";
import {CardDialog} from "./CardDialog";

export const rotatePath="/api/v1/admin/credentials/rotate";
export const registerClientPath="/api/v1/admin/oauth-clients";
type Receipt={clientId:string;id:string;replayed:boolean;rotation:boolean};
type Result={replayed?:boolean;data?:{security?:{issuedCredential?:{
 credential?:{clientId:string;id:string};secret?:string
}}}};

export function useIssuedCredential(authenticated:boolean){
 const secret=useRef("");
 const [receipt,setReceipt]=useState<Receipt|null>(null);
 function clear(){
   secret.current="";
   setReceipt(null);
 }
 useLayoutEffect(()=>{if(!authenticated&&receipt)clear();},[authenticated,receipt]);
 useEffect(()=>{
   window.addEventListener("pagehide",clear);
   return ()=>{window.removeEventListener("pagehide",clear);secret.current="";};
 },[]);
 function present(clientId:string,response:unknown,rotation=true){
   const result=response as Result;
   const issued=result?.data?.security?.issuedCredential;
   if(!clientId||issued?.credential?.clientId!==clientId||!issued.credential.id||
     typeof issued.secret!=="string"||!issued.secret)throw new Error("Unable to confirm credential issuance.");
   secret.current=issued.secret;
   setReceipt({clientId,id:issued.credential.id,replayed:result.replayed===true,rotation});
 }
 return {present,dialog:authenticated&&receipt&&<CredentialDialog receipt={receipt} read={()=>secret.current} clear={clear}/>};
}

function CredentialDialog({receipt,read,clear}:{receipt:Receipt;read:()=>string;clear:()=>void}){
 const [visible,reveal]=useState(false);
 const [status,report]=useState("");
 const field=useRef<HTMLTextAreaElement>(null);
 const [manual,selectManual]=useState(0);
 useLayoutEffect(()=>{
   if(manual){field.current?.focus();field.current?.select();}
 },[manual]);
 useEffect(()=>{
   function conceal(){if(document.hidden)reveal(false);}
   document.addEventListener("visibilitychange",conceal);
   return ()=>document.removeEventListener("visibilitychange",conceal);
 },[]);
 async function copy(){
   try{
     await navigator.clipboard.writeText(read());
     report("Secret copied. Clear your clipboard after saving it securely.");
   }catch{
     if(document.hidden||!read())return;
     reveal(true);
     selectManual(n=>n+1);
     report("Clipboard unavailable. Copy the selected secret manually.");
   }
 }
 function dismiss(){
   if(window.confirm("Close and discard this secret? You cannot view it again."))clear();
 }
 return <CardDialog label="New client secret" busy={false} onClose={dismiss}>
   <section className="editor credential-receipt">
     <div className="detail-head"><h2>New client secret</h2></div>
     <p>Client <code>{receipt.clientId}</code><br/>Credential <code>{receipt.id}</code></p>
     {receipt.replayed&&<p role="status">Recovered the original response. Check this credential’s current status before using it.</p>}
     <p>{receipt.rotation?"Save the secret in your secret store before closing. Switch workers to this credential and verify access before revoking the old one.":"Save the secret in your secret store before closing. The client uses its agent's existing board grants."}</p>
     {visible&&<label>Client secret<textarea ref={field} readOnly autoComplete="off" spellCheck={false} rows={3} value={read()}/></label>}
     <div className="credential-actions">
       <button type="button" data-initial-focus aria-pressed={visible} onClick={()=>reveal(!visible)}>{visible?"Hide secret":"Show secret"}</button>
       <button type="button" onClick={()=>void copy()}>Copy secret</button>
     </div>
     <div role="status">{status}</div>
     <button type="button" className="primary" onClick={dismiss}>Close and discard secret</button>
   </section>
 </CardDialog>;
}
