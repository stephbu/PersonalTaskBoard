import {ConfidentialClients} from "./ConfidentialClients";
import {AgentDirectory} from "./AgentDirectory";
import {request} from "./api";
import {useRef,useState} from "react";
import {failureTone,useNotice} from "./Notice";
import {Icon} from "./Icon";

export type Registration={id:string;principalId:string;name:string;role:1|2;administration:unknown};
export type PendingRegistration={clientId:string;name:string;role:1|2};
type Props={
 callback:string;pending?:PendingRegistration;
 board:{id:string;name:string}; url:string; initial:Registration[];disabledClients:Registration[];
 locked:boolean; saving:(busy:boolean)=>void; notify:ReturnType<typeof useNotice>[1];
 mutate:(path:string,body:object)=>Promise<unknown>
};
export async function copyField(field:HTMLInputElement|HTMLTextAreaElement|null,label:string,notify:Props["notify"]){
 if(!field)return;
 try{await navigator.clipboard.writeText(field.value);notify(label+" copied.");}
 catch{field.focus();field.select();notify("Copy unavailable. Copy the selected text manually.","warning");}
}
const newRegistration=Symbol("new registration");
const newId=()=>"codex-"+crypto.randomUUID().replaceAll("-","");
const roleName=(role:number)=>role===1?"Reader":"Contributor";

function CopyText({label,value,notify}:{label:string;value:string;notify:Props["notify"]}){
 const field=useRef<HTMLTextAreaElement>(null);
 return <div className="agent-copy">
   <label>{label}<textarea ref={field} rows={value.split("\n").length+1} readOnly value={value} onFocus={e=>e.target.select()}/></label>
   <button type="button" aria-label={"Copy "+label} title={"Copy "+label} onClick={()=>void copyField(field.current,label,notify)}><Icon name="copy"/></button>
 </div>;
}

export function AgentSetup({callback,pending,board,url,initial,disabledClients,locked,saving,notify,mutate}:Props){
 const [selected,select]=useState<string|typeof newRegistration|null>(pending?newRegistration:null);
 const [unavailable,setUnavailable]=useState(false);
 const [view,setView]=useState("Board clients");
 const [registrations,setRegistrations]=useState(()=>[
   ...initial.map(c=>({...c,enabled:true})),...disabledClients.map(c=>({...c,enabled:false}))
 ]);
 const clients=registrations.filter(c=>c.enabled),inactive=registrations.filter(c=>!c.enabled);
 function update(client:Registration,enabled:boolean){
   setRegistrations(previous=>[{...client,enabled},...previous.filter(c=>c.id!==client.id)]);
   select(enabled?client.id:null);
 }
 const isRegistering=selected===newRegistration;
 const [name,setName]=useState(pending?.name??"Codex CLI"),[role,setRole]=useState<1|2>(pending?.role??1);
 const [id,setId]=useState(()=>pending?.clientId??newId());
 const firstRow=useRef<HTMLButtonElement>(null);
 const connect=useRef<HTMLButtonElement>(null);
 async function refreshClients(){
   select(null);
   try{
     const settings=await request<{codexClients:Registration[];disabledCodexClients:Registration[]}>(
       "/api/v1/boards/"+encodeURIComponent(board.id)+"/states?includeClients=true");
     setRegistrations([...settings.codexClients.map(c=>({...c,enabled:true})),
       ...settings.disabledCodexClients.map(c=>({...c,enabled:false}))]);
     setUnavailable(false);
   }catch{
     setUnavailable(true);
     notify("Unable to verify client registrations. Reload setup.","warning");
   }
 }
 async function register(){
   if(locked||!name.trim())return;
   saving(true);
   try{
     const {data}=await mutate("/api/v1/admin/oauth-clients/provision",{
       clientId:id,name:name.trim(),boardId:board.id,role,confidential:false,redirects:[{uri:callback}]
     }) as {data:{security:{client:Omit<Registration,"role">}}};
     const client=data.security.client;
     update({...client,role},true);
     requestAnimationFrame(()=>firstRow.current?.focus());
     setId(newId());setRole(1);setName("Codex CLI");
     notify("Agent registered. Sign in with Codex to authorize access.");
   }catch(e){notify("Registration unconfirmed. Retry unchanged or reload setup to check.",failureTone(e));}
   finally{saving(false);}
 }
 async function setStatus(client:Registration,enabled:boolean){
   if(locked||pending||!client.administration)return;
   const label=`“${client.name}” (ID ending in ${client.id.slice(-8)})`;
   if(!window.confirm(enabled
     ?`Enable ${label} across all boards? A new login and consent are required. Revoked connections stay revoked.`
     :`Disable ${label} and revoke its connections across all boards?`))return;
   saving(true);
   try{
     const {data}=await mutate("/api/v1/admin/oauth-clients/status",{clientId:client.id,enabled,expectedAdministration:client.administration}) as
       {data:{security:{client:{id:string;enabled:boolean;administration:unknown}}}};
     const saved=data.security.client;
     if(saved.id!==client.id||saved.enabled!==enabled||!saved.administration)throw new Error("Unconfirmed status");
     update({...client,administration:saved.administration},enabled);
     requestAnimationFrame(()=> (enabled?firstRow:connect).current?.focus());
     notify(enabled?"Client enabled. Sign in again with Codex.":"Codex client disabled and access revoked.");
   }catch(e){notify("Client status unconfirmed. Reload setup to check.",failureTone(e));}
   finally{saving(false);}
 }
 return <div className="agent-setup">
   <div className="people-nav" role="group" aria-label="Agent views">
     {["Board clients","All agents","Confidential clients"].map(label=><button key={label} type="button"
       disabled={locked||!!pending||isRegistering} aria-pressed={view===label} onClick={()=>setView(label)}>{label}</button>)}
   </div>
   {view==="Confidential clients"?<ConfidentialClients locked={locked} saving={saving} notify={notify} mutate={mutate}/>:
    view==="All agents"?<AgentDirectory locked={locked} saving={saving} notify={notify} mutate={mutate} refreshClients={refreshClients}/>:unavailable?<>
     <p role="status">Client registrations are unavailable.</p>
     <button type="button" disabled={locked} onClick={async()=>{
       saving(true);try{await refreshClients();}finally{saving(false);}
     }}>Retry loading clients</button>
   </>:<>
   <button type="button" ref={connect} disabled={locked||!!pending} aria-expanded={isRegistering}
     onClick={()=>select(isRegistering?null:newRegistration)}><Icon name={isRegistering?"close":"plus"}/>Connect AI Agent</button>
   {isRegistering&&<form onSubmit={e=>{e.preventDefault();void register();}}>
     <label>Agent name<input disabled={locked||!!pending} required maxLength={200} value={name} onChange={e=>setName(e.target.value)}/></label>
     <label>Board access<select disabled={locked||!!pending} value={role} onChange={e=>setRole(e.target.value==="2"?2:1)}>
       <option value={1}>Reader</option><option value={2}>Contributor</option>
     </select></label>
     <p>Grant {roleName(role)} access to <strong>{board.name}</strong> for a new Codex CLI agent. OAuth callback <code>{callback}</code></p>
     <button className="primary" disabled={locked||!name.trim()}>{pending?"Retry registration":"Register agent"}</button>
   </form>}
   <strong>Codex registrations ({clients.length})</strong>
   {clients.map((current,index)=><div key={current.id}>
     <button type="button" ref={index===0?firstRow:undefined} className="agent-row" disabled={locked||!!pending} aria-expanded={selected===current.id}
       onClick={()=>select(selected===current.id?null:current.id)}>
       <Icon name={selected===current.id?"down":"right"}/>
       <span>{current.name}<small>{roleName(current.role)} · {current.id.slice(-8)}</small></span>
     </button>
     {selected===current.id&&<div className="agent-config">
     <p>Agent ID <code>{current.principalId}</code></p>
     <p>Add this block to ~/.codex/config.toml, then run the login command and review the requested access.</p>
     <CopyText notify={notify} label="Codex configuration" value={`[mcp_servers."${current.id}"]
url = "${url}"

[mcp_servers."${current.id}".oauth]
client_id = "${current.id}"
callback_url = "${callback}"
callback_port = ${new URL(callback).port}`}/>
     <CopyText notify={notify} label="Login command" value={`codex mcp login ${current.id} --scopes kanban.read${current.role===2?",kanban.write":""}`}/>
     <button disabled={locked||!!pending||!current.administration} type="button" onClick={()=>void setStatus(current,false)}>Revoke client access</button>
   </div>}
   </div>)}
   {inactive.length>0&&<details className="disabled-clients">
     <summary>Disabled clients ({inactive.length})</summary>
     {inactive.map(client=><div key={client.id} className="agent-config">
       <strong>{client.name} · {roleName(client.role)}</strong>
       <code>{client.id}</code>
       <p>Agent ID <code>{client.principalId}</code></p>
       <button type="button" disabled={locked||!!pending||!client.administration}
         onClick={()=>void setStatus(client,true)}>Enable client</button>
     </div>)}
   </details>}
   </>}
 </div>;
}
