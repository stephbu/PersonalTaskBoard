import {useEffect,useRef,useState} from "react";
import {request,RequestError} from "./api";
import {MoveSounds} from "./moveSounds";
export function useMoveSounds(boardId:string,authenticated:boolean){
 const engine=useRef<MoveSounds|null>(null);
 const [enabled,setEnabled]=useState(false),[volume,setVolume]=useState(.2),[status,setStatus]=useState("");
 const state=useRef({boardId,enabled:false,cursor:null as string|null,epoch:0,running:false});
 function reset(){state.current.cursor=null;state.current.epoch++;engine.current?.silence();}
 function stop(){reset();engine.current?.stop();state.current.enabled=false;setEnabled(false);}
 useEffect(()=>{state.current.boardId=boardId;stop();setStatus("");},[boardId,authenticated]);
 useEffect(()=>{
  function interrupted(){reset();}
  window.addEventListener("offline",interrupted);document.addEventListener("visibilitychange",interrupted);
  return()=>{window.removeEventListener("offline",interrupted);document.removeEventListener("visibilitychange",interrupted);};
 },[]);
 useEffect(()=>()=>engine.current?.close(),[]);
 async function observe(){
  const s=state.current;
  if(!s.enabled||s.running||!s.boardId||!navigator.onLine||document.visibilityState!=="visible")return;
  const epoch=s.epoch,board=s.boardId,cursor=s.cursor;s.running=true;
  try{
   const page=await request<{moves:number;cursor:string}>(`/api/v2/boards/${encodeURIComponent(board)}/movements${cursor?`?cursor=${encodeURIComponent(cursor)}`:""}`);
   if(epoch!==s.epoch||!s.enabled)return;
   if(typeof page.cursor!=="string"||!Number.isSafeInteger(page.moves)||page.moves<0)throw new Error("Invalid movement response");
   s.cursor=page.cursor;setStatus("");if(cursor)engine.current?.advance(page.moves);
  }catch(error){
   if(epoch!==s.epoch)return;
   s.cursor=null;engine.current?.silence();
   if(error instanceof RequestError&&[401,403,404].includes(error.status)){stop();setStatus("Sound stopped because board access changed.");}
   else setStatus(error instanceof RequestError&&[400,409].includes(error.status)?"Sound is resetting quietly after a board change.":"Sound paused. Enable again to resume.");
   if(!(error instanceof RequestError&&[400,409].includes(error.status)))stop();
  }finally{s.running=false;}
 }
 async function toggle(){
  if(state.current.enabled){stop();setStatus("");return;}
  const epoch=state.current.epoch;
  try{
   engine.current??=new MoveSounds();engine.current.setVolume(volume);
   await engine.current.enable();
   if(epoch!==state.current.epoch){engine.current.stop();return;}
   state.current.enabled=true;setEnabled(true);setStatus("");void observe();
  }catch{stop();setStatus("Sound could not start. Try enabling it again.");}
 }
 return {enabled,volume,status,toggle,observe,changeVolume(value:number){setVolume(value);engine.current?.setVolume(value);},preview(){engine.current?.preview();}};
}
export type SoundControls=ReturnType<typeof useMoveSounds>;
export function MoveSoundSettings({sound}:{sound:SoundControls}){
 return <fieldset><legend>Task move sounds (prototype)</legend>
  <label className="visibility-toggle"><input type="checkbox" checked={sound.enabled} onChange={()=>void sound.toggle()}/>Play a note for each state move in this tab</label>
  <label>Move sound volume<input aria-label="Move sound volume" type="range" min="0" max="1" step=".05" value={sound.volume} onChange={e=>sound.changeVolume(Number(e.target.value))}/></label>
  <button disabled={!sound.enabled} onClick={()=>sound.preview()}>Preview phrase</button>
  <p>Off on every page load. Agent moves sound after a refresh. Hidden or offline changes stay quiet.</p>
  {sound.status&&<p role="status">{sound.status}</p>}
 </fieldset>;
}
