import {Icon} from "./Icon";

type Props={message:string;progress?:string;onDismiss:()=>void};

export function Notice({message,progress,onDismiss}:Props){
 const text=progress||message;
 return <>
   <div className="sr-only" role="status" aria-atomic="true">{text}</div>
   {text&&<div className="notice">
     {progress?<span aria-hidden="true">{progress}</span>:
       <button type="button" aria-label={`Dismiss notification: ${message}`} onClick={onDismiss}>
         <span>{message}</span><Icon name="close"/>
       </button>}
   </div>}
 </>;
}
