import {RequestError} from "./api";
import {failureTone,type useNotice} from "./Notice";
import {useAdminList} from "./useAdminList";

type Agent={id:string;name:string;enabled:boolean;administration:unknown};
type Props={
 locked:boolean;saving:(busy:boolean)=>void;notify:ReturnType<typeof useNotice>[1];
 mutate:(path:string,body:object)=>Promise<unknown>;refreshClients:()=>Promise<void>
};
const path="/api/v1/admin/agents";

export function AgentDirectory({locked,saving,notify,mutate,refreshClients}:Props){
 const {page,loading,error,load}=useAdminList<Agent>(path,"agents");
 async function change(agent:Agent){
   if(locked||loading||!agent.administration)return;
   const action=agent.enabled?"Disable":"Enable";
   const effect=agent.enabled?"This revokes all delegated connections and tokens for this identity. Board grants and client credentials are retained.":
     "Existing grants and valid client credentials can be used again. Delegated connections require new consent.";
   if(!window.confirm(`${action} “${agent.name}” (${agent.id}) across all boards? ${effect}`))return;
   saving(true);
   try{
     await mutate(path+"/status",{principalId:agent.id,enabled:!agent.enabled,expectedAdministration:agent.administration});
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
   <div role="status">{loading?"Loading agents…":error||(page?.entries.length===0?"No agents registered.":"")}</div>
   {page?.entries.map(agent=><article key={agent.id}>
     <strong>{agent.name} · {agent.enabled?"Enabled":"Disabled"}</strong>
     <p><code>{agent.id}</code></p>
     <button type="button" className={agent.enabled?"remove-member":""}
       disabled={locked||loading||!agent.administration} onClick={()=>void change(agent)}>
       {agent.enabled?"Disable agent":"Enable agent"}
     </button>
   </article>)}
   {page?.nextCursor&&<button disabled={locked||loading} onClick={()=>void load(page.nextCursor!)}>Load more agents</button>}
 </section>;
}
