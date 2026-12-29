import {rotatePath} from "./CredentialDialog";
import {useState,type ComponentProps} from "react";
import type {AgentDirectory} from "./AgentDirectory";
import {RequestError} from "./api";
import {failureTone} from "./Notice";
import {useAdminList} from "./useAdminList";
import {Icon} from "./Icon";
import {ActionButton} from "./ActionButton";

type Props=Omit<ComponentProps<typeof AgentDirectory>,"refreshClients">;
type Client={id:string;name:string;principalId:string;enabled:boolean;agentEnabled:boolean;administration:unknown};
type Credential={id:string;clientId:string;revoked:boolean;administration:unknown};
const admin="/api/v2/admin/";

function Credentials({clientId,locked,revoke}:{
 clientId:string;locked:boolean;revoke:(credential:Credential)=>void
}){
 const {page,error,loading,load}=useAdminList<Credential>(admin+"credentials?clientId="+encodeURIComponent(clientId),"credentials");
 return <section aria-label="Credentials">
   <div className="member-heading"><strong>Credentials</strong>
     <ActionButton label="Reload credentials" icon="refresh" disabled={locked||loading} onClick={()=>void load()}/>
   </div>
   <div role="status">{loading?"Loading credentials…":error||(page?.entries.length===0?"No credentials.":"")}</div>
   {page?.entries.map(item=><div key={item.id}>
     <p><code>{item.id}</code> · {item.revoked?"Revoked":"Not revoked"}</p>
     {!item.revoked&&<ActionButton label={`Revoke credential ${item.id}`} icon="lock" className="remove-member"
       disabled={locked||loading||item.clientId!==clientId||!item.administration} onClick={()=>revoke(item)}/>}
   </div>)}
   {page?.nextCursor&&<ActionButton label="Load more credentials" icon="down" disabled={locked||loading} onClick={()=>void load(page.nextCursor!)}/>}
 </section>;
}

export function ConfidentialClients({locked,saving,notify,mutate}:Props){
 const {page,error,loading,load}=useAdminList<Client>(admin+"confidential-clients","clients");
 const [selected,select]=useState<string|null>(null);
 async function rotate(client:Client){
   if(locked||loading||!client.enabled||!client.agentEnabled||!client.administration)return;
   if(!window.confirm(`Issue a replacement credential for “${client.name}” (${client.id})? Existing credentials remain valid until you revoke them. Save the new secret before closing.`))return;
   saving(true);
   try{
     await mutate(rotatePath,{clientId:client.id,expectedAdministration:client.administration});
   }catch(e){
     notify(e instanceof RequestError&&e.status<500?"Rotation rejected. Review the current client and credentials.":
       "Rotation unconfirmed. Close setup and use Retry original save if available before issuing another credential.",failureTone(e));
   }finally{await load();saving(false);}
 }
 function revoke(client:Client,credential:Credential){
   if(credential.clientId!==client.id||!credential.administration||credential.revoked)return;
   return submit("credentials/revoke",{credentialId:credential.id,expectedAdministration:credential.administration},
     `Permanently revoke credential ${credential.id} for “${client.name}” (${client.id})? Workers using it or its access tokens will lose access across all boards. Other credentials remain unchanged.`,
     "Credential revoked.");
 }
 function changeStatus(client:Client){
   if(!client.administration)return;
   const label=`“${client.name}” (${client.id})`;
   return submit("oauth-clients/status",{clientId:client.id,enabled:!client.enabled,expectedAdministration:client.administration},
     client.enabled?`Disable ${label} across all boards? This revokes existing connections and tokens. Credentials are retained.`
       :`Enable ${label} across all boards? Valid credentials can be used again when the agent is enabled. Revoked connections stay revoked.`,
     client.enabled?"Client disabled.":"Client enabled.");
 }
 function remove(client:Client){
   if(!client.administration)return;
   return submit("oauth-clients/delete",{clientId:client.id,expectedAdministration:client.administration},
     `Permanently delete “${client.name}” (${client.id})? Its credentials and tokens will stop working. The agent, other clients, existing claims and activity history remain.`,
     "Client deleted.");
 }
 async function submit(path:string,body:object,message:string,success:string){
   if(locked||loading||!window.confirm(message))return;
   saving(true);
   try{
     await mutate(admin+path,body);
     notify(success);
   }catch(e){
     notify(e instanceof RequestError&&e.status===412?"Access changed. Review the latest status.":
       "Change unconfirmed. Check the original save before retrying.",failureTone(e));
   }finally{await load();saving(false);}
 }
 return <section className="members" aria-label="Confidential clients">
   <div className="member-heading"><strong>Confidential clients</strong>
     <ActionButton label="Reload clients" icon="refresh" disabled={locked||loading} onClick={()=>void load()}/>
   </div>
   <p>Changes apply across all boards. Secrets are available only when issued.</p>
   <div role="status">{loading?"Loading clients…":error||(page?.entries.length===0?"No confidential clients.":"")}</div>
   {page?.entries.map(client=><article key={client.id}>
     <button type="button" className="agent-row" aria-expanded={selected===client.id} disabled={locked||loading}
       onClick={()=>select(selected===client.id?null:client.id)}>
       <Icon name="key"/>
       <span>{client.name}<small>{client.id} · {client.enabled?"Enabled":"Disabled"}{!client.agentEnabled&&" · Agent disabled"}</small></span>
       <Icon name={selected===client.id?"down":"right"}/>
     </button>
     {selected===client.id&&<>
       <p>Agent ID <code>{client.principalId}</code></p>
       <div className="agent-actions" role="group" aria-label="Client actions">
         <ActionButton label={client.enabled?"Disable client":"Enable client"} icon={client.enabled?"lock":"unlock"} disabled={locked||loading||!client.administration} onClick={()=>void changeStatus(client)}/>
         <ActionButton label="Rotate credential" icon="refresh" disabled={locked||loading||!client.enabled||!client.agentEnabled||!client.administration} onClick={()=>void rotate(client)}/>
         <ActionButton label="Delete client" icon="trash" className="remove-member" disabled={locked||loading||!client.administration} onClick={()=>void remove(client)}/>
       </div>
       <Credentials clientId={client.id} locked={locked||loading} revoke={item=>void revoke(client,item)}/>
     </>}
   </article>)}
   {page?.nextCursor&&<ActionButton label="Load more clients" icon="down" disabled={locked||loading} onClick={()=>void load(page.nextCursor!)}/>}
 </section>;
}
