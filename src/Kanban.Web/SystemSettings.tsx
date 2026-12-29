import {useEffect,useRef,useState} from "react";
import {copyField} from "./copyField";
import {People} from "./People";
import {ConfidentialClients} from "./ConfidentialClients";
import {Icon,type IconName} from "./Icon";
import {ActionButton} from "./ActionButton";
import {Notice,useNotice,failureTone} from "./Notice";
import {request,RequestError} from "./api";
import {BehaviorSettings} from "./BehaviorSettings";
import {allSelection,type Limits,type Selection} from "./AgentPermissions";

type Board={id:string;name:string;role:1|2};
type Redirect={uri:string;dynamicLoopbackPort?:boolean};
type Choice={boardId:string;role:1|2}&Limits;
type Client={id:string;name:string;principalId:string;enabled:boolean;administration:unknown;redirects:Redirect[]};
type Entry={client:Client;boards:Choice[]};
type Page<T>={entries:T[];nextCursor:string|null};
type Pending={clientId:string;name:string;boardId:string;role:1|2;confidential:false;redirects:Redirect[];additionalBoards:Choice[];preauthorized:true}&Limits;
export type AccessPending={clientId:string;boards:Choice[];expectedAdministration:unknown};
type BoardSettings={board:{id:string;name:string};columns:{id:string;name:string}[]};
type Props={admin:boolean;disabled:boolean;currentBoardId?:string;showLabels:boolean;onShowLabels:(show:boolean)=>void;pending?:Pending;accessPending?:AccessPending;mutate:(path:string,body:object,ifMatch?:string)=>Promise<unknown>;onClose:()=>void};
type Profile="codex"|"copilot"|"copilot-cli"|"copilot-vscode"|"unknown";
const provision="/api/v2/admin/oauth-clients/provision";
const vscodeCallback="http://127.0.0.1:33418/";
const vscodeHostedCallback="https://vscode.dev/redirect";
const profileOf=(id:string):Profile=>id.startsWith("codex-")?"codex":id.startsWith("copilot-cli-")?"copilot-cli":id.startsWith("copilot-vscode-")?"copilot-vscode":id.startsWith("copilot-")?"copilot":"unknown";
const profileName=(p:Profile)=>p==="codex"?"Codex CLI":p==="copilot-cli"?"Copilot CLI":p==="copilot-vscode"?"Copilot in VS Code":p==="copilot"?"Copilot CLI and VS Code":"Other client";
const defaultName=(p:Profile)=>`Personal Task Board: ${profileName(p)}`;
const alias=(name:string)=>name.toLowerCase().replace(/[^a-z0-9_-]+/g,"-").replace(/^-+|-+$/g,"")||"personal-task-board";
const idFor=(profile:Profile)=>profile+"-"+crypto.randomUUID().replaceAll("-","");
const roleName=(role:number)=>role===2?"Contributor":"Reader";
const sameSelection=(a:Selection|undefined,b:Selection|undefined)=>{
 const left=a??allSelection,right=b??allSelection;
 return left.all===right.all&&left.columns.length===right.columns.length&&left.columns.every(id=>right.columns.includes(id));
};
const limitsOf=(choices:Choice[])=>Object.fromEntries(choices.map(({boardId,claimSources,moveDestinations})=>[boardId,{claimSources,moveDestinations}]));
async function pages<T>(path:string):Promise<T[]>{
 let cursor:string|null=null;const entries:T[]=[];const seen=new Set<string>();
 do{
   const page:Page<T>=await request(path+(cursor?"?cursor="+encodeURIComponent(cursor):""));
   entries.push(...page.entries);
   cursor=page.nextCursor;
   if(cursor&&seen.has(cursor))throw new Error("Repeated cursor");
   if(cursor)seen.add(cursor);
 }while(cursor);
 return entries;
}

export function SystemSettings({admin,disabled,currentBoardId,showLabels,onShowLabels,pending,accessPending,mutate,onClose}:Props){
 const dialog=useRef<HTMLDialogElement>(null),heading=useRef<HTMLHeadingElement>(null);
 const [view,setView]=useState<"My agents"|"Users"|"Service accounts"|"Behavior">("My agents");
 const [busy,setBusy]=useState(false),[notice,notify]=useNotice("Loading system settings…");
 const [boards,setBoards]=useState<Board[]|null>(null),[clients,setClients]=useState<Entry[]|null>(null);
 const [resource,setResource]=useState("");
 const [refreshSupported,setRefreshSupported]=useState(false);
 const [selected,setSelected]=useState<string|null>(accessPending?.clientId??null),[creating,setCreating]=useState(!!pending);
 const [editing,setEditing]=useState<string|null>(accessPending?.clientId??null);
 const [accessChoices,setAccessChoices]=useState<Record<string,1|2>>(()=>Object.fromEntries((accessPending?.boards??[]).map(b=>[b.boardId,b.role])));
 const [accessLimits,setAccessLimits]=useState<Record<string,Limits>>(()=>limitsOf(accessPending?.boards??[]));
 const [profile,setProfile]=useState<Profile>(pending?profileOf(pending.clientId):"codex");
 const [name,setName]=useState(pending?.name??defaultName("codex"));
 const [clientId,setClientId]=useState(()=>pending?.clientId??idFor("codex"));
 const [callback,setCallback]=useState(pending?.redirects[0]?.uri??"");
 const [dynamic,setDynamic]=useState(pending?.redirects[0]?.dynamicLoopbackPort??false);
 const [choices,setChoices]=useState<Record<string,1|2>>(()=>pending?Object.fromEntries(
   [{boardId:pending.boardId,role:pending.role},...pending.additionalBoards].map(b=>[b.boardId,b.role])):{});
 const [limits,setLimits]=useState<Record<string,Limits>>(()=>pending?limitsOf([{boardId:pending.boardId,role:pending.role,claimSources:pending.claimSources,moveDestinations:pending.moveDestinations},...pending.additionalBoards]):{});
 const [adminBoard,setAdminBoard]=useState(currentBoardId??""),[boardSettings,setBoardSettings]=useState<BoardSettings|null>(null);
 const locked=disabled||busy;
 useEffect(()=>{const node=dialog.current!;node.showModal();heading.current?.focus();return()=>node.close();},[]);
 async function load(){
   try{
     const [available,owned,metadata,authorization]=await Promise.all([pages<Board>("/api/v2/agent-boards"),pages<Entry>("/api/v2/agents"),
       request<{resource:string}>("/.well-known/oauth-protected-resource/mcp/v3"),
       request<{grant_types_supported:string[]}>("/.well-known/oauth-authorization-server")]);
     if(!metadata.resource)throw new Error("Missing MCP resource");
     setBoards(available);setClients(owned);setResource(metadata.resource);setRefreshSupported(authorization.grant_types_supported.includes("refresh_token"));setAdminBoard(old=>available.some(board=>board.id===old)?old:available[0]?.id||"");notify("");
   }catch{setBoards(null);setClients(null);notify("Unable to load system settings. Retry.","error");}
 }
 useEffect(()=>{void load();},[]);
 useEffect(()=>{
   if(!admin||!adminBoard||view!=="Users"){setBoardSettings(null);return;}
   let cancelled=false;setBoardSettings(null);
   request<BoardSettings>(`/api/v2/boards/${encodeURIComponent(adminBoard)}/states`)
    .then(value=>{if(!cancelled)setBoardSettings(value);})
    .catch(()=>{if(!cancelled)notify("Unable to load board administration.","error");});
   return()=>{cancelled=true;};
 },[admin,adminBoard,view]);
 function close(){if(!locked){dialog.current?.close();onClose();}}
 async function create(){
   const chosen=Object.entries(choices).map(([boardId,role])=>({boardId,role,...limits[boardId]})).sort((a,b)=>a.boardId.localeCompare(b.boardId));
   if(locked||!name.trim()||!chosen.length||(profile==="copilot"||profile==="copilot-vscode")&&!callback.trim())return;
   const redirect=profile==="codex"?{uri:"http://127.0.0.1:7444/callback"}:
     profile==="copilot-cli"?{uri:"http://127.0.0.1:7777/",dynamicLoopbackPort:true}:{uri:callback.trim(),dynamicLoopbackPort:dynamic};
   const redirects=(profile==="copilot"||profile==="copilot-vscode")&&redirect.uri!==vscodeHostedCallback?[redirect,{uri:vscodeHostedCallback}]:[redirect];
   const body:Pending=pending??{clientId,name:name.trim(),boardId:chosen[0].boardId,role:chosen[0].role,claimSources:chosen[0].claimSources,moveDestinations:chosen[0].moveDestinations,confidential:false,
     redirects,additionalBoards:chosen.slice(1),preauthorized:true};
   setBusy(true);
   try{
     await mutate(provision,body);
     setCreating(false);setSelected(body.clientId);setChoices({});setLimits({});setProfile("codex");setName(defaultName("codex"));setClientId(idFor("codex"));setCallback("");setDynamic(false);
     await load();notify("Agent authorized. Sign in to connect.");
   }catch(e){notify(e instanceof RequestError&&e.status<500?"Registration rejected. Check your board access and callback.":
     "Registration unconfirmed. Retry unchanged or check your agents.",failureTone(e));}
   finally{setBusy(false);}
 }
 async function status(entry:Entry,enabled:boolean){
   if(locked||pending||accessPending||editing||!entry.client.administration||!window.confirm(`${enabled?"Enable":"Disable"} ${entry.client.name}? ${enabled?"Sign in again.":"Its connections will be revoked."}`))return;
   setBusy(true);
   try{
     const result=await mutate("/api/v2/admin/oauth-clients/status",{clientId:entry.client.id,enabled,expectedAdministration:entry.client.administration}) as
       {data:{security:{client:{id:string;enabled:boolean;administration:unknown}}}};
     if(result.data.security.client.id!==entry.client.id||result.data.security.client.enabled!==enabled||!result.data.security.client.administration)throw new Error("Unconfirmed status");
     await load();notify(enabled?"Agent enabled. Sign in again.":"Agent disabled and connections revoked.");
   }catch(e){notify("Agent status unconfirmed. Reload the list.",failureTone(e));}
   finally{setBusy(false);}
 }
 async function remove(entry:Entry){
   if(locked||pending||accessPending||editing||!entry.client.administration||
     !window.confirm(`Permanently delete ${entry.client.name}? Its connections and board access will be removed. Existing claims remain until they expire or an administrator recovers them; activity history is retained.`))return;
   setBusy(true);
   try{
     await mutate("/api/v2/admin/oauth-clients/delete",{clientId:entry.client.id,expectedAdministration:entry.client.administration});
     setSelected(null);await load();notify("Agent client deleted. Existing claims and history are retained.");
   }catch(e){notify(e instanceof RequestError&&e.status===412?"Agent changed. Reload and review its status.":
     "Deletion unconfirmed. Close settings and use Retry original save before trying again.",failureTone(e));}
   finally{setBusy(false);}
 }
 function edit(entry:Entry){
   setEditing(entry.client.id);
   setAccessLimits(limitsOf(entry.boards));
   setAccessChoices(Object.fromEntries(entry.boards.filter(choice=>boards?.some(board=>board.id===choice.boardId&&board.role>=choice.role))
     .map(choice=>[choice.boardId,choice.role])));
 }
 async function saveAccess(entry:Entry){
   if(locked)return;
   const chosen=Object.entries(accessChoices).map(([boardId,role])=>{
     const value=accessLimits[boardId],previous=entry.boards.find(board=>board.boardId===boardId);
     return {boardId,role,
       ...(!sameSelection(value?.claimSources,previous?.claimSources)?{claimSources:value?.claimSources}:{}),
       ...(!sameSelection(value?.moveDestinations,previous?.moveDestinations)?{moveDestinations:value?.moveDestinations}:{})};
   }).sort((a,b)=>a.boardId.localeCompare(b.boardId));
   const body:AccessPending=accessPending??{clientId:entry.client.id,boards:chosen,expectedAdministration:entry.client.administration};
   if(!accessPending&&!window.confirm("Save these permissions? Changed access revokes existing connections and requires sign-in again."))return;
   setBusy(true);
   try{
     await mutate("/api/v2/agents/access",body);
     setEditing(null);setAccessChoices({});setAccessLimits({});await load();notify("Access saved. If changed, sign in again.");
   }catch(e){notify(e instanceof RequestError&&e.status<500?"Access change rejected. Reload and review your permissions.":
     "Access change unconfirmed. Retry unchanged.",failureTone(e));}
   finally{setBusy(false);}
 }
 const sectionIcons:Record<string,IconName>={"My agents":"agent",Users:"users","Service accounts":"key",Behavior:"settings"};
 return <dialog ref={dialog} id="system-settings" data-action-labels={showLabels} aria-labelledby="system-settings-heading" onCancel={event=>{event.preventDefault();close();}}>
   <header><h2 id="system-settings-heading" ref={heading} tabIndex={-1}>System settings</h2>
     <div className="settings-header-actions">
       <ActionButton label={showLabels?"Hide action labels":"Show action labels"} icon="labels" aria-pressed={showLabels} onClick={()=>onShowLabels(!showLabels)}/>
       <ActionButton label="Close system settings" icon="close" disabled={locked} onClick={close}/>
     </div></header>
   <div className="setup-layout"><div className="setup-menu" role="group" aria-label="System settings sections">
     {(["My agents",...(admin?["Users","Service accounts","Behavior"] as const:[])] as const).map(item=><ActionButton key={item} label={item} icon={sectionIcons[item]} disabled={locked||!!pending||!!accessPending||!!editing} aria-pressed={view===item} onClick={()=>setView(item)}/>)}
   </div><section className="editor setup" aria-label={view}>
   {view==="My agents"?<>
     <p>Your private agents act on your behalf. They cannot exceed your current access; changes to your access apply immediately.</p>
     {!boards||!clients?<ActionButton label="Retry loading settings" icon="refresh" disabled={locked} onClick={()=>void load()}/>:<>
       <div className="member-heading"><h3>My agents</h3><ActionButton label={creating?"Cancel agent setup":"Connect AI Agent"} icon={creating?"close":"plus"} disabled={locked||!!pending||!!accessPending||!!editing||!boards.length} onClick={()=>setCreating(!creating)}/></div>
       {creating&&<form className="system-agent-form" onSubmit={event=>{event.preventDefault();void create();}}>
         <label>Agent type<select disabled={locked||!!pending} value={profile} onChange={event=>{
           const next=event.target.value as Profile;setProfile(next);setName(defaultName(next));setClientId(idFor(next));
           setCallback(next==="copilot"||next==="copilot-vscode"?vscodeCallback:"");setDynamic(next==="copilot"||next==="copilot-vscode");
         }}><option value="codex">Codex CLI</option><option value="copilot">Copilot CLI and VS Code</option>
           {pending&&profile==="copilot-cli"&&<option value="copilot-cli">Copilot CLI</option>}
           {pending&&profile==="copilot-vscode"&&<option value="copilot-vscode">Copilot in VS Code</option>}
           {pending&&profile==="unknown"&&<option value="unknown">Other client</option>}</select></label>
         <label>Agent name<input required maxLength={200} disabled={locked||!!pending} value={name} onChange={event=>setName(event.target.value)}/></label>
         <fieldset disabled={locked||!!pending}><legend>Board access</legend>
           {boards.map(board=><label key={board.id}>{board.name}<select aria-label={`Access to ${board.name}`} value={choices[board.id]??0} onChange={event=>{
             const next={...choices},value=Number(event.target.value);if(value===0)delete next[board.id];else next[board.id]=value as 1|2;setChoices(next);
           }}><option value={0}>No access</option><option value={1}>Reader</option>{board.role===2&&<option value={2}>Contributor</option>}</select></label>)}
         </fieldset>
         {(profile==="copilot"||profile==="copilot-vscode")&&<><p>Copilot CLI and VS Code use the loopback callback below; VS Code also uses the exact Microsoft-hosted callback https://vscode.dev/redirect. Changing the loopback host, path or varying-port setting can prevent either client from connecting.</p>
           <label>OAuth callback URI<input type="url" required disabled={locked||!!pending} maxLength={2048} value={callback} onChange={event=>setCallback(event.target.value)}/></label>
           <label><input type="checkbox" disabled={locked||!!pending} checked={dynamic} onChange={event=>setDynamic(event.target.checked)}/>Allow varying loopback port</label></>}
         <p>Creating this agent authorizes the selected boards and roles for your account. After sign-in it connects without another approval screen. {refreshSupported?"Access may renew until revoked or expired.":"This connection receives short-lived access only."}</p>
         <ActionButton type="submit" label={pending?"Retry authorization":"Authorize and create agent"} icon={pending?"refresh":"check"} className="primary" disabled={locked||!name.trim()||!Object.keys(choices).length}/>
       </form>}
       {!clients.length&&<p>No private agents configured.</p>}
       {clients.map(entry=><article key={entry.client.id} className="agent-config">
         <button type="button" className="agent-row" disabled={locked||!!pending||!!accessPending||!!editing||creating} aria-expanded={selected===entry.client.id} onClick={()=>setSelected(selected===entry.client.id?null:entry.client.id)}>
           <Icon name="agent"/>
           <span>{entry.client.name}<small>{profileName(profileOf(entry.client.id))} · {entry.client.enabled?"Enabled":"Disabled"}</small></span>
           <Icon name={selected===entry.client.id?"down":"right"}/>
         </button>
         {selected===entry.client.id&&<>
           <p>{entry.boards.map(b=>`${boards.find(board=>board.id===b.boardId)?.name??"Unavailable board"}: ${roleName(b.role)}`).join(", ")||"No currently accessible boards."}</p>
           {entry.client.enabled&&<Configuration client={entry.client} url={resource} notify={notify}/>}
           {editing===entry.client.id?<form className="system-agent-form" onSubmit={event=>{event.preventDefault();void saveAccess(entry);}}>
             <fieldset disabled={locked||!!accessPending}><legend>Board access</legend>
               {boards.map(board=><label key={board.id}>{board.name}<select aria-label={`Access to ${board.name}`} value={accessChoices[board.id]??0} onChange={event=>{
                 const next={...accessChoices},value=Number(event.target.value);if(value===0)delete next[board.id];else next[board.id]=value as 1|2;setAccessChoices(next);
               }}><option value={0}>No access</option><option value={1}>Reader</option>{board.role===2&&<option value={2}>Contributor</option>}</select></label>)}
             </fieldset>
             <p>Saving changed access revokes existing connections. Sign in again to connect. Boards or roles you no longer have access to will be removed.</p>
             <div className="record-actions"><ActionButton type="submit" label={accessPending?"Retry access change":"Save access"} icon={accessPending?"refresh":"check"} disabled={locked}/>
             {!accessPending&&<ActionButton label="Cancel access changes" icon="close" disabled={locked} onClick={()=>setEditing(null)}/>}</div>
           </form>:null}
           <div className="agent-actions" role="group" aria-label="Client actions">
             {!editing&&<ActionButton label="Edit board access" icon="edit" disabled={locked||!!pending||!!accessPending||creating} onClick={()=>edit(entry)}/>}
             <ActionButton label={entry.client.enabled?"Revoke client access":"Enable client"} icon={entry.client.enabled?"lock":"unlock"} disabled={locked||!!pending||!!accessPending||!!editing||creating} onClick={()=>void status(entry,!entry.client.enabled)}/>
             <ActionButton label="Delete client" icon="trash" className="remove-member" disabled={locked||!!pending||!!accessPending||!!editing||creating} onClick={()=>void remove(entry)}/>
           </div>
         </>}
       </article>)}
     </>}
   </>:admin&&view==="Users"?<>
     <label className="system-board-scope"><span><Icon name="board"/>Board</span><select disabled={locked} value={adminBoard} onChange={event=>setAdminBoard(event.target.value)}>
       {boards?.map(board=><option key={board.id} value={board.id}>{board.name}</option>)}</select></label>
     {boardSettings&&boardSettings.board.id===adminBoard&&<People key={adminBoard} boardId={boardSettings.board.id} boardName={boardSettings.board.name} columns={boardSettings.columns}
       locked={locked} saving={setBusy} notify={notify} mutate={mutate}/>}
   </>:admin&&view==="Service accounts"?<ConfidentialClients locked={locked} saving={setBusy} notify={notify} mutate={mutate}/>:
     admin&&view==="Behavior"?<BehaviorSettings disabled={locked} mutate={mutate}/>:null}
   </section></div><Notice {...notice} progress={busy?"Saving…":undefined} onDismiss={()=>notify("")}/>
 </dialog>;
}

function Configuration({client,url,notify}:{client:Client;url:string;notify:ReturnType<typeof useNotice>[1]}){
 const field=useRef<HTMLTextAreaElement>(null),key=alias(client.name),profile=profileOf(client.id);
 if(profile==="unknown"||profile==="codex"&&!client.redirects.some(r=>r.uri==="http://127.0.0.1:7444/callback"&&!r.dynamicLoopbackPort))
   return <p>Configuration is unavailable for this client. Use the configuration supplied when it was registered.</p>;
 const value=profile==="codex"?`[mcp_servers."${key}"]
url = "${url}"

[mcp_servers."${key}".oauth]
client_id = "${client.id}"
callback_url = "http://127.0.0.1:7444/callback"
callback_port = 7444`:JSON.stringify({mcpServers:{[key]:{type:"http",url,tools:["*"],oauthClientId:client.id}}},null,2);
 return <><p>Merge this configuration with existing entries. If the server name already exists, choose another name.</p>
   <label>Agent configuration<textarea ref={field} readOnly rows={value.split("\n").length+1} value={value} onFocus={event=>event.target.select()}/></label>
   <ActionButton label="Copy agent configuration" icon="copy" onClick={()=>void copyField(field.current,"Agent configuration",notify)}/>
   {profile==="codex"&&<p>Sign in with <code>codex mcp login {key} --scopes kanban.read</code>. Contributor access also requires the client to request <code>kanban.write</code>.</p>}
 </>;
}
