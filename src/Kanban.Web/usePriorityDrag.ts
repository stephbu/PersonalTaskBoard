import {useRef,useState,type DragEvent,type PointerEvent} from "react";
import {priorityChange,type PriorityChange} from "./priority";
import type {Card} from "./main";

const dragType="application/x-ptb-priority";
type Target={id:string;edge:"before"|"after"};
type Drag={card:Card;order:unknown;key:string};

function before(event:DragEvent<HTMLButtonElement>){
 const bounds=event.currentTarget.getBoundingClientRect();
 return event.clientY<bounds.top+bounds.height/2;
}

export function usePriorityDrag(enabled:boolean,save:(change:PriorityChange)=>Promise<void>){
 const source=useRef<Drag|null>(null);
 const touch=useRef(false);
 const [target,setTarget]=useState<Target|null>(null);
 function clear(){source.current=null;setTarget(null);}

 return function dragProps(card:Card,order:unknown){
   const draggable=enabled&&order!=null&&card.metadata!=null;
   function change(event:DragEvent<HTMLButtonElement>){
     const drag=source.current;
     if(!draggable||!drag||!event.dataTransfer.types.includes(dragType))return null;
     // Keep the revisions seen when dragging began, even if a poll finishes mid-drag.
     return priorityChange(drag.card,card,before(event),drag.order);
   }
   return {
     draggable,
     "data-drop":enabled&&target?.id===card.id?target.edge:undefined,
     onPointerDown(event:PointerEvent){touch.current=event.pointerType==="touch";},
     onDragStart(event:DragEvent<HTMLButtonElement>){
       if(!draggable||touch.current){event.preventDefault();return;}
       const key=crypto.randomUUID();
       source.current={card,order,key};
       event.dataTransfer.effectAllowed="move";
       event.dataTransfer.setData(dragType,key);
     },
     onDragOver(event:DragEvent<HTMLButtonElement>){
       const next=change(event);
       if(!next){setTarget(null);return;}
       event.preventDefault();
       event.dataTransfer.dropEffect="move";
       const edge=next.before?"before":"after";
       if(target?.id!==card.id||target.edge!==edge)setTarget({id:card.id,edge});
     },
     onDragLeave(event:DragEvent<HTMLButtonElement>){
       if(event.relatedTarget instanceof Node&&event.currentTarget.contains(event.relatedTarget))return;
       setTarget(old=>old?.id===card.id?null:old);
     },
     onDrop(event:DragEvent<HTMLButtonElement>){
       const next=change(event);
       const local=source.current?.key===event.dataTransfer.getData(dragType);
       clear();
       if(!next||!local)return;
       event.preventDefault();
       void save(next);
     },
     onDragEnd:clear
   };
 };
}
