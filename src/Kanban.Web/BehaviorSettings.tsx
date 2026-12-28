import {useEffect,useState} from "react";
import {request,RequestError} from "./api";

type Settings={setting:{mode:string;hours:number|null;revision:unknown};effectiveHours:number|null;source:string;canEdit:boolean};
type Props={boardId?:string;disabled:boolean;mutate:(path:string,body:object,ifMatch?:string)=>Promise<unknown>;onChanged?:()=>Promise<unknown>};

export function BehaviorSettings({boardId,disabled,mutate,onChanged}:Props){
 const [settings,setSettings]=useState<Settings|null>(null);
 const [mode,setMode]=useState("inherit"),[hours,setHours]=useState("24"),[busy,setBusy]=useState(false);
 const [uncertain,setUncertain]=useState(false),[message,setMessage]=useState("");
 const path=boardId?`/api/v1/boards/${encodeURIComponent(boardId)}/behavior`:"/api/v1/admin/behavior";
 async function load(){
   try{
     const value=await request<Settings>(path);
     setSettings(value);setMode(value.setting.mode==="unset"?"inherit":value.setting.mode);
     setHours(String(value.setting.hours??value.effectiveHours??24));setMessage("");return true;
   }catch{setMessage("Unable to load behavior settings.");return false;}
 }
 useEffect(()=>{void load();},[path]);
 async function save(){
   if(!settings||disabled||busy)return;
   const value=mode==="value"?Number(hours):null;
   if(value!==null&&(!Number.isFinite(value)||value<=0||value>87600)){setMessage("Enter a number greater than 0 and no more than 87600 hours.");return;}
   setBusy(true);
   try{
     await mutate("/api/v1/behavior",{boardId:boardId??null,mode,hours:value,expectedAdministration:settings.setting.revision});
     setUncertain(false);
     const loaded=await load();
     try{await onChanged?.();}catch{setMessage("Behavior saved, but the board could not be refreshed.");return;}
     setMessage(loaded?"Behavior saved.":"Behavior saved, but settings could not be reloaded.");
   }catch(error){
     const known=error instanceof RequestError&&error.status<500&&error.status!==410;
     setUncertain(!known);
     setMessage(known?"Change rejected. Reload settings before trying again.":"Save unconfirmed. Retry unchanged or use Retry original save on the board.");
   }finally{setBusy(false);}
 }
 return <div>
   <h3>Done card inactivity</h3>
   {!settings?<button type="button" disabled={disabled||busy} onClick={()=>void load()}>Retry loading behavior</button>:<>
     <p>Effective: {settings.effectiveHours===null?"disabled":`${settings.effectiveHours} hours`} ({settings.source}).</p>
     {!settings.canEdit?<p>Contributor access is required to change this setting.</p>:
       <form onSubmit={event=>{event.preventDefault();void save();}}>
         <label>Inactivity policy<select value={mode} disabled={disabled||busy||uncertain} onChange={event=>setMode(event.target.value)}>
           <option value="inherit">{boardId?"Inherit global default":"Use operator default"}</option>
           <option value="disabled">Disable hiding</option><option value="value">Hide after interval</option>
         </select></label>
         {mode==="value"&&<label>Hours<input type="number" min="0.000001" max="87600" step="any" required value={hours}
           disabled={disabled||busy||uncertain} onChange={event=>setHours(event.target.value)}/></label>}
         <button type="submit" disabled={disabled||busy}>{uncertain?"Retry unchanged":"Save behavior"}</button>
         {!uncertain&&<button type="button" disabled={disabled||busy} onClick={()=>void load()}>Reload behavior</button>}
       </form>}
   </>}
   {message&&<p role="status">{message}</p>}
 </div>;
}
