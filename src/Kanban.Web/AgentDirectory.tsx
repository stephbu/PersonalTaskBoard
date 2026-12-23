import {RequestError} from "./api";
import {registerClientPath} from "./CredentialDialog";
import {failureTone,type useNotice} from "./Notice";
import {useState} from "react";
import {useAdminList} from "./useAdminList";

type Agent={id:string;name:string;enabled:boolean;administration:unknown};
type Props={
 locked:boolean;saving:(busy:boolean)=>void;notify:ReturnType<typeof useNotice>[1];
 mutate:(path:string,body:object)=>Promise<unknown>;refreshClients:()=>Promise<void>
};
const path="/api/v1/admin/agents";

export function AgentDirectory({locked,saving,notify,mutate,refreshClients}:Props){
 const {page,loading,error,load}=useAdminList<Agent>(path,"agents");
 const [registering,setRegistering]=useState(false);
 const [name,setName]=useState("");
 const [clientFor,setClientFor]=useState<string|null>(null);
 const [clientName,setClientName]=useState("");
 const [clientId,setClientId]=useState("");
 const [confidential,setConfidential]=useState(true);
 const [callback,setCallback]=useState("");
 function openClient(agent:Agent){
   setClientFor(agent.id);setClientName("");setClientId("client-"+crypto.randomUUID().replaceAll("-",""));
   setConfidential(true);setCallback("");
 }
 async function registerClient(agent:Agent){
   const label=clientName.trim(),redirect=callback.trim();
   if(locked||loading||!agent.enabled||clientFor!==agent.id||!label||!clientId||(!confidential&&!redirect))return;
   const kind=confidential?"confidential workload":"public OAuth";
   const detail=confidential?"Save the issued secret before closing.":`Exact callback: ${redirect}`;
   if(!window.confirm(`Register ${kind} client “${label}” (${clientId}) for agent ${agent.id}? No board grant is added; the client uses the agent's existing access. ${detail}`))return;
   saving(true);
   try{
     await mutate(registerClientPath,{clientId,name:label,principalId:agent.id,confidential,redirects:confidential?[]:[{uri:redirect,dynamicLoopbackPort:false}]});
     setClientFor(null);
     notify(`Client registered: ${clientId}. No board grant was added.`);
   }catch(e){
     notify(e instanceof RequestError&&e.status<500?"Client registration rejected. Review the agent and callback.":
       "Client registration unconfirmed. Close setup and use Retry original save before registering another client.",failureTone(e));
   }finally{saving(false);}
 }
 async function register(){
   if(locked||loading||!name.trim())return;
   if(!window.confirm(`Register agent “${name.trim()}” without board access or a client?`))return;
   saving(true);
   try{
     const result=await mutate(path,{name:name.trim()}) as {data:{security:{principalId:string;agent:Agent}}};
     const agent=result.data.security.agent;
     if(!agent?.id||agent.id!==result.data.security.principalId)throw new Error("Unconfirmed agent");
     setName("");setRegistering(false);
     notify(`Agent registered: ${agent.id}. Register a client and grant board access separately.`);
   }catch(e){
     notify(e instanceof RequestError&&e.status<500?"Agent registration rejected. Review the name.":
       "Registration unconfirmed. Close setup and use Retry original save before registering another agent.",failureTone(e));
   }finally{await load();saving(false);}
 }
 async function change(agent:Agent){
   if(locked||loading||!agent.administration)return;
   const action=agent.enabled?"Disable":"Enable";
   const effect=agent.enabled?"This revokes all delegated connections and tokens for this identity. Board grants and client credentials are retained.":
     "Existing grants and valid client credentials can be used again. Delegated connections require new consent.";
   if(!window.confirm(`${action} “${agent.name}” (${agent.id}) across all boards? ${effect}`))return;
   saving(true);
   try{
     await mutate(path+"/status",{principalId:agent.id,enabled:!agent.enabled,expectedAdministration:agent.administration});
     if(agent.enabled&&clientFor===agent.id)setClientFor(null);
     notify(agent.enabled?"Agent disabled across all boards.":"Agent enabled. Revoked connections remain revoked.");
   }catch(e){
     notify(e instanceof RequestError&&e.status===412?"Agent changed. Review its current status.":
       "Agent status unconfirmed. Review the list before retrying.",failureTone(e));
   }finally{
     try{await Promise.all([load(),refreshClients()]);}
     finally{saving(false);}
   }
 }
 return <section className="members" aria-label="All agent identities">
   <div className="member-heading"><strong>All agent identities</strong>
     <button disabled={loading||locked} onClick={()=>void load()}>Reload agents</button>
   </div>
   <p>Changes affect all clients and boards for this identity. Match the agent ID to the one on the registration.</p>
   <button type="button" disabled={locked||loading} aria-expanded={registering}
     onClick={()=>setRegistering(!registering)}>{registering?"Cancel agent registration":"Register standalone agent"}</button>
   {registering&&<form onSubmit={e=>{e.preventDefault();void register();}}>
     <label>Standalone agent name<input required maxLength={200} disabled={locked||loading} value={name} onChange={e=>setName(e.target.value)}/></label>
     <p>This creates an identity only. It has no client or board access until separately configured.</p>
     <button className="primary" disabled={locked||loading||!name.trim()}>Create standalone agent</button>
   </form>}
   <div role="status">{loading?"Loading agents…":error||(page?.entries.length===0?"No agents registered.":"")}</div>
   {page?.entries.map(agent=><article key={agent.id}>
     <strong>{agent.name} · {agent.enabled?"Enabled":"Disabled"}</strong>
     <p><code>{agent.id}</code></p>
     <button type="button" className={agent.enabled?"remove-member":""}
       disabled={locked||loading||!agent.administration} onClick={()=>void change(agent)}>
       {agent.enabled?"Disable agent":"Enable agent"}
     </button>
     <button type="button" disabled={locked||loading||!agent.enabled} aria-expanded={clientFor===agent.id}
       onClick={()=>clientFor===agent.id?setClientFor(null):openClient(agent)}>
       {clientFor===agent.id?"Cancel client registration":"Register client for "+agent.id}
     </button>
     {clientFor===agent.id&&<form onSubmit={e=>{e.preventDefault();void registerClient(agent);}}>
       <p>Agent <code>{agent.id}</code><br/>Client ID <code>{clientId}</code></p>
       <label>Client name<input required maxLength={200} disabled={locked||loading} value={clientName} onChange={e=>setClientName(e.target.value)}/></label>
       <label>Client type<select disabled={locked||loading} value={confidential?"confidential":"public"} onChange={e=>setConfidential(e.target.value==="confidential")}>
         <option value="confidential">Confidential workload</option><option value="public">Public OAuth</option>
       </select></label>
       {!confidential&&<label>Exact OAuth callback URL<input required maxLength={2048} disabled={locked||loading} value={callback} onChange={e=>setCallback(e.target.value)}/></label>}
       <p>No board grant is added. This client uses the agent's existing access. {confidential?"A secret is shown once at issuance.":"The callback must match exactly."}</p>
       <button className="primary" disabled={locked||loading||!clientName.trim()||(!confidential&&!callback.trim())}>Create client</button>
     </form>}
   </article>)}
   {page?.nextCursor&&<button disabled={locked||loading} onClick={()=>void load(page.nextCursor!)}>Load more agents</button>}
 </section>;
}
