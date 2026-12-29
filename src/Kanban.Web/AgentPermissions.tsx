import {useEffect,useState} from "react";
import {request} from "./api";

export type Selection={all:boolean;columns:string[]};
export type Limits={claimSources?:Selection;moveDestinations?:Selection};
export const allSelection:Selection={all:true,columns:[]};

export function AgentPermissions({boardId,boardName,value,onChange}:{boardId:string;boardName:string;value:Limits;onChange:(value:Limits)=>void}){
 const [columns,setColumns]=useState<{id:string;name:string}[]|null>(null);
 const [failed,setFailed]=useState(false);
 useEffect(()=>{
   let cancelled=false;setColumns(null);setFailed(false);
   request<{columns:{id:string;name:string}[]}>(`/api/v1/boards/${encodeURIComponent(boardId)}/states`)
     .then(result=>{if(!cancelled)setColumns(result.columns);})
     .catch(()=>{if(!cancelled)setFailed(true);});
   return()=>{cancelled=true;};
 },[boardId]);
 return <fieldset><legend>{boardName} contributor permissions</legend>
   {failed&&<p>States could not be loaded. Existing selections are preserved unless changed.</p>}
   {(["claimSources","moveDestinations"] as const).map(key=>{
     const title=key==="claimSources"?"Claim sources":"Move destinations";
     const selection=value[key]??allSelection;
     const unavailable=columns&&selection.columns.some(id=>!columns.some(column=>column.id===id));
     return <div key={key}>
       <label>{title}<select aria-label={`${title} for ${boardName}`} value={selection.all?"all":"selected"}
         onChange={event=>onChange({...value,[key]:event.target.value==="all"?allSelection:{all:false,columns:[]}})}>
         <option value="all">All authorized states</option><option value="selected" disabled={!columns}>Selected states</option>
       </select></label>
       {!selection.all&&columns?.map(column=><label key={column.id}>
         <input type="checkbox" aria-label={`${title}: ${column.name} for ${boardName}`} checked={selection.columns.includes(column.id)}
           onChange={event=>onChange({...value,[key]:{all:false,columns:event.target.checked?
             [...selection.columns,column.id]:selection.columns.filter(id=>id!==column.id)}})}/>{column.name}
       </label>)}
       {unavailable&&<p>Some previously selected states are unavailable. They remain selected unless you reset this selection.</p>}
     </div>;
   })}
 </fieldset>;
}
