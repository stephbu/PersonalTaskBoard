import {useRef,useState,type PointerEvent} from "react";
import {Icon} from "./Icon";

type Props={name:string;disabled:boolean;earlier?:string;later?:string;move:(anchor:string,before:boolean)=>void};
export function StateHandle({name,disabled,earlier,later,move}:Props){
 const [expanded,setExpanded]=useState(false);
 const drag=useRef<{id:number;y:number;target?:HTMLElement}|null>(null);
 const dragged=useRef(false);
 function reset(){
   drag.current?.target?.removeAttribute("data-drop");
   drag.current=null;
 }
 function update(e:PointerEvent<HTMLButtonElement>){
   const current=drag.current;
   if(!current||current.id!==e.pointerId)return;
   current.target?.removeAttribute("data-drop");
   current.target=undefined;
   if(Math.abs(e.clientY-current.y)<5)return;
   dragged.current=true;
   const row=document.elementFromPoint(e.clientX,e.clientY)?.closest<HTMLElement>("[data-movable]");
   const source=e.currentTarget.closest("[data-movable]");
   if(!row||!source||row===source||row.parentElement!==source.parentElement)return;
   row.dataset.drop=source.compareDocumentPosition(row)&Node.DOCUMENT_POSITION_FOLLOWING?"after":"before";
   current.target=row;
 }
 function shift(anchor:string|undefined,before:boolean){
   setExpanded(false);
   if(anchor&&!disabled)move(anchor,before);
 }
 return <>
   <button type="button" className="state-handle" aria-label={`Reorder ${name}`} title="Drag or choose a direction"
     aria-expanded={expanded} disabled={disabled||(!earlier&&!later)}
     onPointerDown={e=>{
       if(!e.isPrimary||e.button!==0)return;
       dragged.current=false;
       e.currentTarget.setPointerCapture(e.pointerId);
       drag.current={id:e.pointerId,y:e.clientY};
     }}
     onPointerMove={update}
     onPointerUp={e=>{
       if(drag.current?.id!==e.pointerId)return;
       update(e);
       const target=drag.current?.target;
       const before=target?.dataset.drop==="before";
       reset();
       if(target?.dataset.movable)shift(target.dataset.movable,before);
     }}
     onLostPointerCapture={reset} onPointerCancel={reset}
     onKeyDown={e=>{
       if(e.key==="Escape"&&(drag.current||expanded)){e.preventDefault();reset();setExpanded(false);}
       if(e.key==="ArrowUp"||e.key==="ArrowDown"){
         e.preventDefault();
         if(!e.repeat)shift(e.key==="ArrowUp"?earlier:later,e.key==="ArrowUp");
       }
     }}
     onClick={e=>{if(!dragged.current||!e.detail)setExpanded(!expanded);}}>
     <Icon name="grip"/>
   </button>
   {expanded&&<div className="state-directions">
     <button type="button" disabled={disabled||!earlier} onClick={()=>shift(earlier,true)}>Move up</button>
     <button type="button" disabled={disabled||!later} onClick={()=>shift(later,false)}>Move down</button>
   </div>}
 </>;
}
