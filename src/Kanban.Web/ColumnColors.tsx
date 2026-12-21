import {useEffect,useRef,useState} from "react";
import {accentKey,ink,palette,readAccents,type Accents} from "./accents";

export function useColumnColors(principal:string,board:string){
 const key=accentKey(principal,board);
 const [saved,setSaved]=useState({key:"",values:new Map<string,string>()});
 useEffect(()=>{
   if(!key)return;
   function load(){
     try{setSaved({key,values:readAccents(localStorage.getItem(key))});}
     catch{setSaved({key,values:new Map()});}
   }
   function sync(event:StorageEvent){if(event.key===key||event.key===null)load();}
   load();
   window.addEventListener("storage",sync);
   return()=>window.removeEventListener("storage",sync);
 },[key]);
 const values:Accents=saved.key===key?saved.values:new Map();
 function choose(id:string,name?:string){
   const next=new Map(values);
   if(name)next.set(id,name);else next.delete(id);
   setSaved({key,values:next});
   if(!key)return false;
   try{
     if(next.size)localStorage.setItem(key,JSON.stringify(Object.fromEntries(next)));
     else localStorage.removeItem(key);
     return true;
   }catch{return false;}
 }
 return {values,choose};
}

export function Accent({name}:{name?:string}){
 return <i className="accent" aria-hidden="true" style={{backgroundColor:ink(name)}}/>;
}

type Props={stateName:string;value?:string;disabled:boolean;onChange:(name?:string)=>void};
export function ColorButton({stateName,value,disabled,onChange}:Props){
 const dialog=useRef<HTMLDialogElement>(null);
 const [open,setOpen]=useState(false);
 useEffect(()=>{
   if(!open)return;
   const node=dialog.current!;
   node.showModal();
   node.querySelector<HTMLButtonElement>('[aria-pressed="true"]')?.focus();
 },[open]);
 const label=`Color for ${stateName}: ${value??"No color"}`;
 function pick(name?:string){
   dialog.current?.close();
   onChange(name);
 }
 return <>
   <button type="button" className="color-button" disabled={disabled} title={label} aria-label={label}
     aria-haspopup="dialog" onClick={()=>setOpen(true)}><Accent name={value}/></button>
   {open&&<dialog onCancel={event=>event.stopPropagation()} onClose={()=>setOpen(false)} ref={dialog} className="color-picker" aria-label={`Color for ${stateName}`}>
     <h2>{stateName} <button type="button" aria-label="Close colors" onClick={()=>dialog.current?.close()}>×</button></h2>
     <p>Column color on this device</p>
     <div className="swatches">
       {palette.map(([name])=><button key={name} type="button" aria-label={name} title={name}
         aria-pressed={value===name} onClick={()=>pick(name)}>
         <Accent name={name}/>
       </button>)}
     </div>
     <button type="button" aria-pressed={!value} onClick={()=>pick()}>No color</button>
   </dialog>}
 </>;
}
