import {useAdminList} from "./useAdminList";
import type {ComponentProps} from "react";
import type {Members} from "./Members";
import {RequestError} from "./api";
import {failureTone} from "./Notice";
import {ActionButton} from "./ActionButton";

type Account={principalId:string;administrator:boolean;enabled:boolean;administration:unknown};
type Props=Pick<ComponentProps<typeof Members>,"locked"|"saving"|"notify"|"mutate">;
const path="/api/v2/admin/accounts";

export function Accounts({locked,saving,notify,mutate}:Props){
 const {page,loading,error,load}=useAdminList<Account>(path,"accounts");
 async function change(account:Account){
   if(locked||loading||account.administrator||!account.administration)return;
   const action=account.enabled?"Disable":"Enable";
   const effect=account.enabled?"This ends access to all boards and revokes delegated access. Memberships are retained.":
     "This restores existing memberships after a fresh sign-in. Delegated access requires new consent.";
   if(!window.confirm(`${action} ${account.principalId} across this installation? ${effect}`))return;
   saving(true);
   try{
     await mutate(path+"/status",{principalId:account.principalId,enabled:!account.enabled,expectedAdministration:account.administration});
     notify(account.enabled?"Account disabled across all boards.":"Account enabled. Sign-in required.");
   }catch(e){
     notify(e instanceof RequestError&&e.status===412?"Account changed. Review its current status.":
       "Account change unconfirmed. Review its status before retrying.",failureTone(e));
   }finally{await load();saving(false);}
 }
 return <section className="editor setup members" aria-label="All accounts">
   <div className="member-heading"><strong>All accounts</strong>
     <ActionButton label="Reload accounts" icon="refresh" disabled={locked||loading} onClick={()=>void load()}/>
   </div>
   <p>Account changes apply to every board. To remove access to this board only, use Authorized Users.</p>
   <div role="status">{loading?"Loading accounts…":error}</div>
   {page?.entries.map(account=><article className="access-record" key={account.principalId}>
     <strong>{account.administrator?"Installation Admin":account.enabled?"Enabled":"Disabled"}</strong>
     <p><code>{account.principalId}</code></p>
     {!account.administrator&&<div className="record-actions"><ActionButton label={account.enabled?"Disable account":"Enable account"} icon={account.enabled?"lock":"unlock"} className={account.enabled?"remove-member":""}
       disabled={locked||loading||!account.administration} onClick={()=>void change(account)}/></div>}
   </article>)}
   {page?.nextCursor&&<ActionButton label="Load more accounts" icon="down" disabled={locked||loading} onClick={()=>void load(page.nextCursor!)}/>}
 </section>;
}
