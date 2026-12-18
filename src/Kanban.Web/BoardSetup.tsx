import {useEffect,useState} from "react";
import {request,RequestError} from "./api";

type State={id:string;name:string;kind:string;administration:unknown;order:unknown};
type Settings={board:{administration:unknown};columns:State[];canOrganize:boolean;canChangeList:boolean};
type Props={boardId:string;disabled:boolean;mutate:(path:string,body:object)=>Promise<unknown>;onChanged:()=>Promise<unknown>;onClose:()=>void};

export function BoardSetup({boardId,disabled,mutate,onChanged,onClose}:Props){
 const [settings,setSettings]=useState<Settings|null>(null);
 const [names,setNames]=useState<Record<string,string>>({});
 const [input,setInput]=useState(""),[status,setStatus]=useState("Loading states…");
 const [saving,setSaving]=useState(false),[reload,setReload]=useState(0);
 const [removing,setRemoving]=useState(""),[destination,setDestination]=useState("");
 const locked=disabled||saving;
 const additions=input.split(",").map(value=>value.trim());
 const dirty=input||settings?.columns.some(c=>names[c.id]!==c.name);
 useEffect(()=>{
   let disposed=false;
   request<Settings>(`/api/v1/boards/${encodeURIComponent(boardId)}/states`).then(result=>{
     if(disposed)return;
     setSettings(result);
     setNames(Object.fromEntries(result.columns.map(c=>[c.id,c.name])));
     setStatus("");
   }).catch(()=>{if(!disposed)setStatus("Unable to load states. Reopen Board setup to retry.");});
   return()=>{disposed=true;};
 },[boardId,reload]);

 async function save(...[action,state]:["add"]|["rename"|"remove",State]){
   if(!settings||locked)return;
   const expectedAdministration=settings.board.administration;
   let body:object;
   if(action==="add")body={boardId,names:additions,expectedAdministration};
   else if(action==="rename")body={columnId:state.id,name:names[state.id],expectedAdministration:state.administration};
   else {
     const target=settings.columns.find(c=>c.id===destination);
     if(!target||!window.confirm(`Remove “${state.name}” and move its cards to “${target.name}”?`))return;
     body={boardId,columnId:state.id,destinationId:destination,expectedAdministration,
       expectedSourceOrder:state.order,expectedDestinationOrder:target.order};
   }
   setSaving(true);
   try{
     const {data}=await mutate("/api/v1/states/"+action,body) as {data:Pick<Settings,"board"|"columns">};
     const columns=settings.columns.filter(c=>action!=="remove"||c.id!==state?.id)
       .map(c=>data.columns.find(updated=>updated.id===c.id)??c);
     if(action==="add")columns.splice(columns.length-1,0,...data.columns);
     setSettings({...settings,board:data.board,columns});
     if(action!=="remove")setNames(old=>({...old,...Object.fromEntries(data.columns.map(c=>[c.id,c.name]))}));
     if(action==="add")setInput("");
     setRemoving("");setDestination("");
     await onChanged();
     setStatus(action==="remove"?"State removed.":action==="rename"?"State renamed.":`Added ${data.columns.map(c=>c.name).join(", ")}.`);
   }catch(error){
     setStatus(error instanceof RequestError && error.status===412?"States or cards changed. Reload states and review before retrying.":
       error instanceof RequestError && error.message==="already_processing"?"Finish or release active claims before removing this state.":
       error instanceof RequestError && error.status===400?"Use unique, nonempty names of up to 200 characters each. The board supports up to 200 states.":
       "Could not confirm the change. Check the board notice before retrying.");
   }finally{setSaving(false);}
 }
 return <section className="editor" aria-label="Board setup">
   <h2>Board setup</h2><p role="status">{status}</p>
   {settings&&!settings.canOrganize&&<p>You need Contributor access to organize states.</p>}
   {settings?.columns.map(state=>state.kind==="Intermediate"&&settings.canOrganize?
     <div key={state.id}>
       <form onSubmit={e=>{e.preventDefault();void save("rename",state);}}>
         <label>State name<input disabled={locked} value={names[state.id]??state.name} onChange={e=>setNames({...names,[state.id]:e.target.value})} maxLength={200} required/></label>
         {names[state.id]!==state.name&&names[state.id]?.includes(",")&&<p>Rename saves one name. To create separate columns, use New states below.</p>}
         <button disabled={locked||!names[state.id]?.trim()||names[state.id]===state.name}>Rename state</button>
         {settings.canChangeList&&<button type="button" disabled={locked} onClick={()=>{setRemoving(state.id);setDestination("");}}>Remove {state.name}</button>}
       </form>
       {removing===state.id&&<form onSubmit={e=>{e.preventDefault();void save("remove",state);}}>
         <label>Move cards to<select required disabled={locked} value={destination} onChange={e=>setDestination(e.target.value)}>
           <option value="">Choose a state</option>{settings.columns.filter(c=>c.id!==state.id).map(c=><option key={c.id} value={c.id}>{c.name}</option>)}
         </select></label>
         <button disabled={locked||!destination}>Confirm removal</button>
         <button type="button" disabled={locked} onClick={()=>setRemoving("")}>Cancel removal</button>
       </form>}
     </div>:<p key={state.id}>{state.name} · {state.kind==="Intermediate"?"State":"Fixed state"}</p>)}
   {settings?.canChangeList&&<form onSubmit={e=>{e.preventDefault();void save("add");}}>
     <label>New states, separated by commas<input disabled={locked} value={input} placeholder="Design, Development, Testing" onChange={e=>setInput(e.target.value)} required/></label>
     {input&&<p>{additions.some(n=>!n)?"Enter a name between each comma.":additions.join(" → ")}</p>}
     <button disabled={locked||additions.some(n=>!n)}>Add states</button>
   </form>}
   <button disabled={locked} onClick={()=>{if(dirty&&!window.confirm("Discard unsaved state names?"))return;setSettings(null);setInput("");setRemoving("");setReload(r=>r+1);}}>Reload states</button>
   <button disabled={locked} onClick={()=>{if(!dirty||window.confirm("Discard unsaved state names?"))onClose();}}>Close board setup</button>
 </section>;
}
