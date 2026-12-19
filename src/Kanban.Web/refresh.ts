export const refreshOptions=[5,10,30,60] as const;
export type RefreshSeconds=typeof refreshOptions[number];
const preference="ptb.refreshSeconds";

export function refreshSeconds(value:string|null):RefreshSeconds{
 return refreshOptions.find(seconds=>String(seconds)===value)??5;
}

export function initialRefresh():RefreshSeconds{
 try{return refreshSeconds(localStorage.getItem(preference));}
 catch{return 5;}
}

export function saveRefresh(seconds:RefreshSeconds){
 localStorage.setItem(preference,String(seconds));
}

// Timer changes must never reset the selected board or any editor.
export function scheduleRefresh(seconds:RefreshSeconds,read:()=>Promise<unknown>,{immediate=false}={}){
 let running=false;
 async function tick(){
   if(running||document.visibilityState!=="visible"||!navigator.onLine)return;
   running=true;
   try{await read();}finally{running=false;}
 }
 if(immediate)void tick();
 const timer=window.setInterval(tick,seconds*1000);
 window.addEventListener("online",tick);
 document.addEventListener("visibilitychange",tick);
 return ()=>{
   window.clearInterval(timer);
   window.removeEventListener("online",tick);
   document.removeEventListener("visibilitychange",tick);
 };
}
