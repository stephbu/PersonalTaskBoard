import {useRef,useState,type DragEvent,type PointerEvent} from "react";
import {priorityChange,stateMove,type StateMove,type PriorityChange} from "./priority";
import type {Card} from "./main";

const dragType="application/x-ptb-priority";
type Target={id:string;edge:"before"|"after"|"move"};
type Pages=Record<string,{orderRevision:unknown}>;
type Drag={card:Card;pages:Pages;key:string};

function before(event:DragEvent<HTMLButtonElement>){
 const bounds=event.currentTarget.getBoundingClientRect();
 return event.clientY<bounds.top+bounds.height/2;
}

export function usePriorityDrag(enabled:boolean,boardId:string,pages:Pages,
 save:(change:PriorityChange,ifMatch?:string)=>Promise<void>,move:(change:StateMove,ifMatch?:string)=>Promise<void>){
 const source=useRef<Drag|null>(null);
 const touch=useRef(false);
 const [target,setTarget]=useState<Target|null>(null);
 function clear(){source.current=null;setTarget(null);}

 function takeLocalDrop(event:DragEvent){
   const drag=source.current;
   clear();
   if(!drag||drag.key!==event.dataTransfer.getData(dragType))return null;
   event.preventDefault();
   return drag;
 }
 function columnProps(id:string){
   function change(event:DragEvent){
     const drag=source.current;
     if(!enabled||!drag||!event.dataTransfer.types.includes(dragType))return null;
     return stateMove(drag.card,boardId,id,drag.pages[drag.card.columnId]?.orderRevision,drag.pages[id]?.orderRevision);
   }
   return {
     "data-move-target":enabled&&target?.edge==="move"&&target.id===id?true:undefined,
     onDragOver(event:DragEvent){
       if(!change(event))return;
       event.preventDefault();
       event.dataTransfer.dropEffect="move";
       if(target?.id!==id||target.edge!=="move")setTarget({id,edge:"move"});
     },
     onDragLeave(event:DragEvent){
       if(event.relatedTarget instanceof Node&&event.currentTarget.contains(event.relatedTarget))return;
       setTarget(old=>old?.edge==="move"&&old.id===id?null:old);
     },
     onDrop(event:DragEvent){
       const next=change(event);
       if(!next)return;
       const drag=takeLocalDrop(event);
       if(drag)void move(next,drag.card.contentIfMatch);
     }
   };
 }

 function cardProps(card:Card){
   const order=pages[card.columnId]?.orderRevision;
   const draggable=enabled&&order!=null&&card.metadata!=null;
   function change(event:DragEvent<HTMLButtonElement>){
     const drag=source.current;
     if(!draggable||!drag||!event.dataTransfer.types.includes(dragType))return null;
     // Keep the revisions seen when dragging began, even if a poll finishes mid-drag.
     return priorityChange(drag.card,card,before(event),drag.pages[drag.card.columnId]?.orderRevision);
   }
   return {
     draggable,
     "data-drop":enabled&&target?.id===card.id&&target.edge!=="move"?target.edge:undefined,
     onPointerDown(event:PointerEvent){touch.current=event.pointerType==="touch";},
     onDragStart(event:DragEvent<HTMLButtonElement>){
       if(!draggable||touch.current){event.preventDefault();return;}
       const key=crypto.randomUUID();
       source.current={card,pages,key};
       event.dataTransfer.effectAllowed="move";
       event.dataTransfer.setData(dragType,key);
     },
     onDragOver(event:DragEvent<HTMLButtonElement>){
       const next=change(event);
       if(!next)return;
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
       if(!next)return; // A different state handles the bubbling drop.
       event.stopPropagation();
       const drag=takeLocalDrop(event);
       if(drag)void save(next,drag.card.metadataIfMatch);
     },
     onDragEnd:clear
   };
 };
 return {cardProps,columnProps};
}
