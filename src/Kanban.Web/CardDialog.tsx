import {useLayoutEffect,useRef,type ReactNode} from "react";

export function CardDialog({children,label,busy,onClose}:{
 children:ReactNode;label:string;busy:boolean;onClose:()=>void
}){
 const ref=useRef<HTMLDialogElement>(null);
 useLayoutEffect(()=>{
   const dialog=ref.current!;
   dialog.showModal();
   dialog.querySelector<HTMLElement>("[data-initial-focus]")?.focus();
   function revealFocus(){
     const field=document.activeElement;
     if(field instanceof HTMLElement&&field.closest("dialog")===dialog&&field!==dialog)
       field.scrollIntoView({block:"nearest",inline:"nearest"});
   }
   const resize=new ResizeObserver(revealFocus);
   resize.observe(dialog);
   dialog.addEventListener("focusin",revealFocus);
   return()=>{
     resize.disconnect();
     dialog.removeEventListener("focusin",revealFocus);
     dialog.close();
   };
 },[]);
 return <dialog className="card-dialog" ref={ref} aria-label={label}
   onCancel={e=>{e.preventDefault();if(!busy)onClose();}}>{children}</dialog>;
}
