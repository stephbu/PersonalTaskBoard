import {useState} from "react";
import {Icon} from "./Icon";
import {RequestError} from "./api";

type Tone="success"|"warning"|"error"|"info";
export class ActionWarning extends Error {}
export function failureTone(error:unknown){
 return error instanceof ActionWarning || (error instanceof RequestError && error.status>=400 && error.status<500)
   ? "warning":"error";
}
export function useNotice(initial=""){
 const [notice,update]=useState<{message:string;tone:Tone}>({message:initial,tone:"info"});
 function show(message:string,tone:Tone="success"){update({message,tone});}
 return [notice,show] as const;
}

type Props={message:string;tone:Tone;progress?:string;onDismiss:(keyboard:boolean)=>void;onFocusChange?:(focused:boolean)=>void};
export function Notice({message,tone,progress,onDismiss,onFocusChange}:Props){
 const kind=progress?"info":tone;
 const prefix=kind==="warning"?"Warning: ":kind==="error"?"Error: ":"";
 const text=prefix+(progress||message);
 return <>
   <div className="sr-only" role="status" aria-atomic="true">{kind!=="error"&&text}</div>
   <div className="sr-only" role="alert" aria-atomic="true">{kind==="error"&&text}</div>
   {text&&<div className={`notice ${kind}`}>
     {progress?<span aria-hidden="true">{progress}</span>:
       <button type="button" aria-label={`Dismiss notification: ${text}`} onFocus={()=>onFocusChange?.(true)}
         onBlur={()=>onFocusChange?.(false)} onClick={event=>onDismiss(event.detail===0)}>
         <Icon name={kind==="warning"?"warning":kind==="error"?"error":kind==="success"?"check":"info"}/>
         <span><strong>{prefix}</strong>{message}</span><Icon name="close"/>
       </button>}
   </div>}
 </>;
}
