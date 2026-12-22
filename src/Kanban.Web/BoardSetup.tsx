import {StateHandle} from "./StateHandle";
import {People} from "./People";
import {ColorButton,type useColumnColors} from "./ColumnColors";
import {refreshOptions,refreshSeconds,saveRefresh,type RefreshSeconds} from "./refresh";
import {QRCodeSVG} from "qrcode.react";
import {AgentSetup,copyField,type Registration,type PendingRegistration} from "./AgentSetup";
import {useEffect,useRef,useState} from "react";
import {Notice,useNotice,failureTone} from "./Notice";
import {Icon} from "./Icon";
import {request,RequestError} from "./api";

type State={id:string;name:string;kind:string;administrationIfMatch:string;administration:unknown;order:unknown};
type Board={id:string;name:string;administrationIfMatch:string;administration:unknown};
type Settings={boardUrl:string;codexCallback:string;codexClients?:Registration[]|null;disabledCodexClients?:Registration[]|null;mcpServerUrl:string;board:Board;canRenameBoard:boolean;canViewMembers:boolean;columns:State[];canOrganize:boolean;canChangeList:boolean};
type Props={colors:ReturnType<typeof useColumnColors>;intervalSeconds:RefreshSeconds;onIntervalChange:(value:RefreshSeconds)=>void;pendingRegistration?:PendingRegistration;onBoard:(board:Board)=>void;toolbarLabels:boolean;onToolbarLabels:(show:boolean)=>void;boardId:string;disabled:boolean;mutate:(path:string,body:object,ifMatch?:string)=>Promise<unknown>;onChanged:()=>Promise<unknown>;onClose:()=>void};

function NameField({label,original,value,onChange,disabled,action}:{
 label:string;original:string;value:string;onChange:(value:string)=>void;disabled:boolean;action:string
}){
 const changed=value.trim()!==original&&value.trim().length>0;
 return <div className="name-field">
   <label>{label!=="State name"&&label}<input aria-label={label==="State name"?`State name for ${original}`:label}
     disabled={disabled} value={value} onChange={e=>onChange(e.target.value)} maxLength={200} required/></label>
   {changed&&<button type="submit" className="primary" title={action} aria-label={action} disabled={disabled}><Icon name="check"/></button>}
 </div>;
}

export function BoardSetup({colors,intervalSeconds,onIntervalChange,pendingRegistration,onBoard,toolbarLabels,onToolbarLabels,boardId,disabled,mutate,onChanged,onClose}:Props){
 const [section,select]=useState(pendingRegistration?"AI Agents":"General");
 const boardUrl=useRef<HTMLInputElement>(null);
 const serverUrl=useRef<HTMLInputElement>(null);
 const [settings,setSettings]=useState<Settings|null>(null);
 const [nameConflict,setNameConflict]=useState(false);
 const [boardName,setBoardName]=useState("");
 const [names,setNames]=useState<Record<string,string>>({});
 const [input,setInput]=useState(""),[status,setStatus]=useNotice("Loading states…");
 const [saving,setSaving]=useState(false),[reload,setReload]=useState(0);
 const [removing,setRemoving]=useState(""),[destination,setDestination]=useState("");
 const heading=useRef<HTMLHeadingElement>(null);
 const dialog=useRef<HTMLDialogElement>(null);
 useEffect(()=>{
   const node=dialog.current!;
   node.showModal();
   heading.current?.focus();
   return()=>node.close();
 },[]);
 const locked=disabled||saving;
 const additions=input.split(",").map(value=>value.trim());
 const dirty=input||Boolean(settings&&boardName!==settings.board.name)||settings?.columns.some(c=>names[c.id]!==c.name);
 useEffect(()=>{
   if(!dirty)return;
   const warn=(e:BeforeUnloadEvent)=>{e.preventDefault();e.returnValue="";};
   window.addEventListener("beforeunload",warn);
   return()=>window.removeEventListener("beforeunload",warn);
 },[dirty]);
 useEffect(()=>{
   let disposed=false;
   request<Settings>(`/api/v1/boards/${encodeURIComponent(boardId)}/states?includeClients=true`).then(result=>{
     if(disposed)return;
     setNameConflict(false);setSettings(result);setBoardName(result.board.name);onBoard(result.board);
     setNames(Object.fromEntries(result.columns.map(c=>[c.id,c.name])));
     setStatus("");
   }).catch(()=>{if(!disposed)setStatus("Unable to load states. Reopen Board setup to retry.","error");});
   return()=>{disposed=true;};
 },[boardId,reload]);

 async function renameBoard(){
   const name=boardName.trim();
   if(!settings||locked||nameConflict||!name||name===settings.board.name)return;
   setSaving(true);
   try{
     const {data}=await mutate("/api/v1/boards/rename",{boardId,name,expectedAdministration:settings.board.administration},settings.board.administrationIfMatch) as {data:{board:Board}};
     setSettings({...settings,board:data.board});setBoardName(data.board.name);onBoard(data.board);
     setStatus("Board renamed.");
   }catch(error){
     setStatus(error instanceof RequestError&&error.status===412?"Board changed. Reload setup to review the current name.":"Could not confirm the rename. Your draft is kept.",failureTone(error));
   }finally{setSaving(false);}
 }
 async function save(...[action,state,anchorId,before]:["add"]|["rename"|"remove",State]|["reorder",State,string,boolean]){
   if(!settings||locked)return;
   if(action==="rename"&&(!names[state.id]?.trim()||names[state.id].trim()===state.name))return;
   const expectedAdministration=settings.board.administration;
   let body:object;
   if(action==="add")body={boardId,names:additions,expectedAdministration};
   else if(action==="reorder")body={boardId,columnId:state.id,anchorId,before,expectedAdministration};
   else if(action==="rename")body={columnId:state.id,name:names[state.id],expectedAdministration:state.administration};
   else {
     const target=settings.columns.find(c=>c.id===destination);
     if(!target||!window.confirm(`Remove “${state.name}” and move its cards to “${target.name}”?`))return;
     body={boardId,columnId:state.id,destinationId:destination,expectedAdministration,
       expectedSourceOrder:state.order,expectedDestinationOrder:target.order};
   }
   setSaving(true);
   try{
     const {data}=await mutate("/api/v1/states/"+action,body,
       action==="rename"?state.administrationIfMatch:settings.board.administrationIfMatch) as {data:Pick<Settings,"board"|"columns">};
     const columns=action==="reorder"?data.columns:settings.columns.filter(c=>action!=="remove"||c.id!==state?.id)
       .map(c=>data.columns.find(updated=>updated.id===c.id)??c);
     if(action==="add")columns.splice(columns.length-1,0,...data.columns);
     if(boardName===settings.board.name)setBoardName(data.board.name);
     else if(data.board.name!==settings.board.name)setNameConflict(true);
     onBoard(data.board);
     setSettings({...settings,board:data.board,columns});
     if(action==="rename"||action==="add")setNames(old=>({...old,...Object.fromEntries(data.columns.map(c=>[c.id,c.name]))}));
     if(action==="add")setInput("");
     setRemoving("");setDestination("");
     await onChanged();
     if(action==="reorder"){
       setStatus(`${state.name} moved to position ${columns.findIndex(c=>c.id===state.id)+1}.`);
       requestAnimationFrame(()=>dialog.current?.querySelector<HTMLButtonElement>(`[data-movable="${CSS.escape(state.id)}"] .state-handle`)?.focus());
       return;
     }
     setStatus(action==="remove"?"State removed.":action==="rename"?"State renamed.":`Added ${data.columns.map(c=>c.name).join(", ")}.`);
   }catch(error){
     setStatus(error instanceof RequestError && error.status===412?"States or cards changed. Reload setup and review before retrying.":
       error instanceof RequestError && error.message==="already_processing"?"Finish or release active claims before removing this state.":
       error instanceof RequestError && error.status===400?"Use unique, nonempty names of up to 200 characters each. The board supports up to 200 states.":
       "Could not confirm the change. Check the board notice before retrying.",failureTone(error));
   }finally{setSaving(false);}
 }
 function close(){
   if(locked || (dirty&&!window.confirm("Discard unsaved names?")))return;
   dialog.current?.close();
   onClose();
 }
 const sections=["General","States",...(settings?.canViewMembers?["People"]:[]),...(settings?.mcpServerUrl||settings?.codexClients?["AI Agents"]:[])];
 const current=sections.includes(section)?section:"General";
 return <dialog ref={dialog} id="board-setup" aria-labelledby="setup-heading"
   onCancel={event=>{event.preventDefault();close();}}>
   <header>
     <h2 id="setup-heading" ref={heading} tabIndex={-1}>Board setup</h2>
     <button title="Reload setup" aria-label="Reload setup" disabled={locked} onClick={()=>{if(dirty&&!window.confirm("Discard unsaved names?"))return;setSettings(null);setInput("");setRemoving("");setReload(r=>r+1);}}><Icon name="refresh"/></button>
     <button aria-label="Close board setup" title="Close board setup" disabled={locked} onClick={close}><Icon name="close"/>Close</button>
   </header>
   <div className="setup-layout">
   <div className="setup-menu" role="group" aria-label="Setup sections">
     {sections.map(item=><button key={item} disabled={locked} aria-pressed={item===current} onClick={()=>select(item)}>{item}</button>)}
   </div>
   <section aria-label="General" hidden={current!=="General"} className="editor setup">
   <label className="visibility-toggle"><input type="checkbox" checked={toolbarLabels}
     onChange={event=>onToolbarLabels(event.target.checked)}/>Show toolbar labels on this device</label>

   <label className="refresh-setting">Auto-refresh on this device
     <select value={intervalSeconds} onChange={event=>{
       const seconds=refreshSeconds(event.target.value);
       onIntervalChange(seconds);
       try{saveRefresh(seconds);}
       catch{setStatus("Refresh interval applies only to this tab.","warning");}
     }}>
       {refreshOptions.map(seconds=><option key={seconds} value={seconds}>{seconds} seconds</option>)}
     </select>
   </label>
   {settings?.canRenameBoard&&<form className="rename" onSubmit={e=>{e.preventDefault();void renameBoard();}}>
     <NameField label="Board name" action="Rename board" original={settings.board.name} value={boardName} onChange={setBoardName} disabled={locked||nameConflict}/>
   </form>}
   {settings?.boardUrl&&<details className="board-link">
     <summary>Board link and QR code</summary>
     <div className="name-field">
       <label>Board URL<input ref={boardUrl} readOnly value={settings.boardUrl} onFocus={e=>e.currentTarget.select()}/></label>
       <button type="button" title="Copy board URL" aria-label="Copy board URL" onClick={()=>void copyField(boardUrl.current,"Board URL",setStatus)}><Icon name="copy"/></button>
     </div>
     <QRCodeSVG value={settings.boardUrl} size={196} marginSize={4} level="M" role="img" aria-label="QR code for the board URL"/>
     <p>Opening this link requires board access. {new URL(settings.boardUrl).hostname==="localhost"&&"This localhost link works only on the machine running the demo."}</p>
   </details>}
   {nameConflict&&<p role="alert">The board was renamed elsewhere. Copy your draft and reload setup to review the current name.</p>}
   </section>
   <section aria-label="States" hidden={current!=="States"} className="editor setup state-list">
   {settings&&!settings.canOrganize&&<p>You need Contributor access to organize states.</p>}
   {settings?.columns.map((state,index)=>{
     const intermediate=state.kind==="Intermediate";
     const movable=intermediate&&settings.canChangeList;
     const neighbor=(i:number)=>settings.columns[i]?.kind==="Intermediate"?settings.columns[i].id:undefined;
     return <div className="state-row" key={state.id} data-movable={movable?state.id:undefined}>
       {movable&&<StateHandle name={state.name} disabled={locked} earlier={neighbor(index-1)} later={neighbor(index+1)}
         move={(anchor,before)=>void save("reorder",state,anchor,before)}/>}
       {intermediate&&settings.canOrganize?
       <form className="rename" onSubmit={e=>{e.preventDefault();void save("rename",state);}}>
         <NameField label="State name" action={`Rename state ${state.name}`} original={state.name} value={names[state.id]??state.name}
           onChange={value=>setNames({...names,[state.id]:value})} disabled={locked}/>
         {names[state.id]!==state.name&&names[state.id]?.includes(",")&&<p>Rename saves one name. To create separate columns, use New states below.</p>}
       </form>:<strong>{state.name}</strong>}
     <ColorButton stateName={state.name} value={colors.values.get(state.id)} disabled={locked}
       onChange={name=>{
         if(!colors.choose(state.id,name))setStatus("Color changed for this view only. Browser storage is unavailable.","warning");
       }}/>
         {movable&&<button type="button" aria-expanded={removing===state.id} disabled={locked} onClick={()=>{setRemoving(removing===state.id?"":state.id);setDestination("");}} title={`Remove ${state.name}`} aria-label={`Remove ${state.name}`}><Icon name="trash"/></button>}
       {removing===state.id&&<form className="state-confirm" onSubmit={e=>{e.preventDefault();void save("remove",state);}}>
         <label>Move cards to<select required disabled={locked} value={destination} onChange={e=>setDestination(e.target.value)}>
           <option value="">Choose a state</option>{settings.columns.filter(c=>c.id!==state.id).map(c=><option key={c.id} value={c.id}>{c.name}</option>)}
         </select></label>
         <button disabled={locked||!destination}>Confirm removal</button>
         <button type="button" disabled={locked} onClick={()=>setRemoving("")}>Cancel removal</button>
       </form>}
     </div>;
   })}
   {settings?.canChangeList&&<form onSubmit={e=>{e.preventDefault();void save("add");}}>
     <input aria-label="New states, separated by commas" disabled={locked} value={input} placeholder="Add states (comma list)" onChange={e=>setInput(e.target.value)} required/>
     <button aria-label="Add states" title="Add states" disabled={locked||additions.some(n=>!n)}><Icon name="plus"/></button>
     {input&&additions.some(n=>!n)&&<p>Enter a name between each comma.</p>}
   </form>}
   </section>
   {current==="People"&&settings?.canViewMembers&&<People boardId={boardId} boardName={settings.board.name}
     columns={settings.columns} locked={locked} saving={setSaving} notify={setStatus} mutate={mutate}/>}
   <section aria-label="AI Agents" hidden={current!=="AI Agents"} className="editor setup">
   {settings?.mcpServerUrl&&<div>
     <div className="name-field">
       <label>MCP server URL<input ref={serverUrl} readOnly value={settings.mcpServerUrl} onFocus={e=>e.currentTarget.select()}/></label>
       <button type="button" title="Copy MCP server URL" aria-label="Copy MCP server URL" onClick={()=>void copyField(serverUrl.current,"MCP server URL",setStatus)}><Icon name="copy"/></button>
     </div>
     <p>All boards share this URL. Each agent needs OAuth authorization and access to this board.</p>
   </div>}
   {settings?.codexClients&&<AgentSetup board={settings.board} url={settings.mcpServerUrl} initial={settings.codexClients} disabledClients={settings.disabledCodexClients??[]} callback={settings.codexCallback} pending={pendingRegistration}
     locked={locked} saving={setSaving} notify={setStatus} mutate={mutate}/>}
   </section>
   </div>
   <Notice {...status} progress={saving?"Saving…":undefined} onDismiss={()=>setStatus("")}/>
 </dialog>;
}
