import {Accounts} from "./Accounts";
import {roleName} from "./memberRole";
import {useEffect,useRef,useState,type ComponentProps} from "react";
import {Members} from "./Members";
import {copyField} from "./copyField";
import {Icon} from "./Icon";
import {ActionButton} from "./ActionButton";
import {request,RequestError} from "./api";
import {failureTone} from "./Notice";

type Props=ComponentProps<typeof Members>;
type Pending={email:string;role:1|2;expiresAt:string;administration:unknown};
type Link={url:string;expiresAt:string};
const views=["Authorized Users","Invites","Pending Responses","All Accounts"] as const;

export function People(props:Props){
 const {boardId,boardName,locked,saving,notify,mutate}=props;
 const [view,select]=useState<typeof views[number]>("Authorized Users");
 const [email,setEmail]=useState(""),[role,setRole]=useState<1|2>(1);
 const [link,setLink]=useState<Link|null>(null);
 const [pending,setPending]=useState<Pending[]|null>(null);
 const [error,setError]=useState(false),[version,reload]=useState(0);
 const field=useRef<HTMLInputElement>(null);
 useEffect(()=>{
   if(view!=="Pending Responses")return;
   const controller=new AbortController();
   setPending(null);setError(false);
   request<{entries:Pending[]}>("/api/v2/admin/boards/"+encodeURIComponent(boardId)+"/invitations",{signal:controller.signal})
    .then(page=>{if(!controller.signal.aborted)setPending(page.entries);})
    .catch(()=>{if(!controller.signal.aborted)setError(true);});
   return ()=>controller.abort();
 },[view,boardId,version]);

 async function issue(recipient:string,access:1|2,expectedAdministration?:unknown){
   if(locked||!recipient.trim())return;
   saving(true);setLink(null);
   try{
     const {data}=await mutate("/api/v2/admin/invitations",{boardId,email:recipient.trim(),role:access,expectedAdministration}) as {data:{invitation:Link}};
     setEmail(recipient.trim());setRole(access);setLink(data.invitation);select("Invites");
   }catch(e){
     notify(e instanceof RequestError&&e.status===409?"A different role is pending. Cancel that invitation first.":
       "Could not confirm the invitation. Check Pending Responses before retrying.",failureTone(e));
   }finally{saving(false);}
 }
 async function cancel(item:Pending){
   if(locked||!window.confirm(`Cancel the invitation for ${item.email} on “${boardName}”? All copies of the link will stop working.`))return;
   saving(true);
   try{
     await mutate("/api/v2/admin/invitations/cancel",{boardId,expectedAdministration:item.administration});
     notify("Invitation canceled.");
   }catch(e){notify("Could not confirm cancellation. Review the updated list.",failureTone(e));}
   finally{saving(false);reload(n=>n+1);}
 }
 return <section className="people" aria-label="People">
   <div className="people-nav" role="group" aria-label="People views">
     {views.map((label,index)=><ActionButton key={label} label={label} icon={(["users","userPlus","pending","user"] as const)[index]} disabled={locked} aria-pressed={view===label}
       onClick={()=>{setLink(null);select(label);}}/>)}
   </div>
   {view==="All Accounts"&&<Accounts {...props}/>}
   {view==="Authorized Users"&&<Members {...props}/>}
   {view==="Invites"&&<form className="editor setup" onSubmit={e=>{e.preventDefault();void issue(email,role);}}>
     <h3>Invite a person</h3>
     <label>Google account email<input type="email" required maxLength={320} value={email} disabled={locked}
       onChange={e=>{setEmail(e.target.value);setLink(null);}}/></label>
     <label>Board access<select value={role} disabled={locked} onChange={e=>{setRole(e.target.value==="2"?2:1);setLink(null);}}>
       <option value={1}>Reader</option><option value={2}>Contributor</option>
     </select></label>
     <p>{roleName(role)} access to all states on <strong>{boardName}</strong>. Share the link privately. No email is sent.</p>
     {!link?<ActionButton type="submit" label="Create invitation link" icon="mail" className="primary" disabled={locked||!email.trim()}/>:<>
       <div className="name-field"><label>Invitation link<input ref={field} readOnly value={link.url} onFocus={e=>e.target.select()}/></label>
       <button type="button" aria-label="Copy invitation link" onClick={()=>void copyField(field.current,"Invitation link",notify)}><Icon name="copy"/></button></div>
       <p>Single use · Expires {new Date(link.expiresAt).toLocaleString()}</p>
       <ActionButton label="Invite another person" icon="userPlus" onClick={()=>{setLink(null);setEmail("");setRole(1);}}/>
     </>}
   </form>}
   {view==="Pending Responses"&&<div className="editor setup members">
     <div className="member-heading"><strong>Awaiting acceptance</strong>
       <ActionButton label="Refresh invitations" icon="refresh" disabled={locked} onClick={()=>reload(n=>n+1)}/></div>
     <div role="status">{error?"Could not load invitations.":!pending?"Loading invitations…":pending.length?"":"No pending invitations."}</div>
     {pending?.map(item=><article key={item.email}>
       <strong>{item.email}</strong>
       <p>{roleName(item.role)} · Expires {new Date(item.expiresAt).toLocaleString()}</p>
       <div className="record-actions" role="group" aria-label={`Invitation actions for ${item.email}`}>
         <ActionButton label="Show link" icon="copy" disabled={locked||!(item.role===1||item.role===2)} onClick={()=>void issue(item.email,item.role,item.administration)}/>
         <ActionButton label="Cancel invitation" icon="close" className="remove-member" disabled={locked} onClick={()=>void cancel(item)}/>
       </div>
     </article>)}
   </div>}
 </section>;
}
