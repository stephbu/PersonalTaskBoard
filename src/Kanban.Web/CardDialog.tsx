import {useLayoutEffect,useRef,type ReactNode} from "react";

export function CardDialog({children,label,busy,onClose}:{
 children:ReactNode;label:string;busy:boolean;onClose:()=>void
}){
 const ref=useRef<HTMLDialogElement>(null);
 useLayoutEffect(()=>{
   const dialog=ref.current!;
   dialog.showModal();
   dialog.querySelector<HTMLElement>("[data-initial-focus]")?.focus();
   return()=>dialog.close();
 },[]);
 return <dialog className="card-dialog" ref={ref} aria-label={label}
   onCancel={e=>{e.preventDefault();if(!busy)onClose();}}>{children}</dialog>;
}
