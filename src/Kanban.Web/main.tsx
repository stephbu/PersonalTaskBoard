/// <reference types="vite/client" />
import {useEffect, useRef, useState} from "react";
import {createRoot} from "react-dom/client";
import "./style.css";
type Board={id:string;name:string};
type Column={id:string;name:string;kind:string};
type Card={id:string;boardId:string;columnId:string;title:string;description:string|null;tags:string[];contentState:unknown};
type Page={cards:Card[];nextCursor:string|null};
class RequestError extends Error {constructor(public status:number,message:string){super(message);}}
async function request<T>(path:string,init?:RequestInit):Promise<T>{
 const response=await fetch(path,{credentials:"same-origin",...init});
 if(!response.ok){let outcome="";try{outcome=(await response.json()).outcome??"";}catch{}
 throw new RequestError(response.status,outcome||`Request failed (${response.status}).`);}
 return response.json();
}
function App(){
 const [authenticated,setAuthenticated]=useState<boolean|null>(null),[boards,setBoards]=useState<Board[]>([]),[boardId,setBoardId]=useState("");
 const [boardCursor,setBoardCursor]=useState<string|null>(null),[columns,setColumns]=useState<Column[]>([]),[pages,setPages]=useState<Record<string,Page>>({});
 const [notice,setNotice]=useState(""),[busy,setBusy]=useState(false),[selected,setSelected]=useState<Card|null>(null);
 const [title,setTitle]=useState(""),[description,setDescription]=useState(""),[creating,setCreating]=useState(false);
 const [createColumn,setCreateColumn]=useState(""),[createTitle,setCreateTitle]=useState("");
 const generation=useRef(0),csrf=useRef("");
 const loadedCounts=useRef<Record<string,number>>({}),readSequence=useRef(0),loadingMore=useRef(false),readsInFlight=useRef(0);
 const hasDraft=Boolean(selected&&(title!==selected.title||description!==(selected.description??"")))||(creating&&createTitle.length>0);
 useEffect(()=>{const protect=(event:BeforeUnloadEvent)=>{if(hasDraft||pending.current){event.preventDefault();event.returnValue="";}};window.addEventListener("beforeunload",protect);return()=>window.removeEventListener("beforeunload",protect);},[hasDraft]);
 useEffect(()=>{loadedCounts.current=Object.fromEntries(Object.entries(pages).map(([id,page])=>[id,page.cards.length]));},[pages]);
 const pending=useRef<{path:string;input:string;body:string;expired?:boolean;reviewed?:boolean}|null>(null);
 function error(e:unknown){if(e instanceof RequestError&&e.status===401)setAuthenticated(false);setNotice(e instanceof Error?e.message:"Unable to connect. Try again.");}
 useEffect(()=>{let disposed=false;(async()=>{try{const session=await request<{csrfToken:string}>("/api/v1/session");if(disposed)return;csrf.current=session.csrfToken;setAuthenticated(true);
 const result=await request<{boards:Board[];nextCursor:string|null}>("/api/v1/boards");if(disposed)return;setBoards(result.boards);setBoardCursor(result.nextCursor);setBoardId(result.boards[0]?.id??"");}catch(e){if(!disposed){setAuthenticated(false);error(e);}}})();return()=>{disposed=true;};},[]);
 async function refresh(id:string,epoch:number,quiet=false){
 if(loadingMore.current||(quiet&&readsInFlight.current>0))return;const sequence=++readSequence.current;++readsInFlight.current;
 try{const result=await request<{columns:Column[]}>(`/api/v1/boards/${encodeURIComponent(id)}/columns`);
 const loaded=await Promise.all(result.columns.map(async c=>{
 let page=await request<Page>(`/api/v1/columns/${encodeURIComponent(c.id)}/cards`);
 const target=loadedCounts.current[c.id]??50;
 while(page.nextCursor&&page.cards.length<target){const next=await request<Page>(`/api/v1/columns/${encodeURIComponent(c.id)}/cards?cursor=${encodeURIComponent(page.nextCursor)}`);page={...next,cards:[...page.cards,...next.cards]};}
 return [c.id,page] as const;}));
 if(epoch!==generation.current||sequence!==readSequence.current)return;setColumns([...result.columns].sort((a,b)=>(a.kind==="Ready"?0:a.kind==="Done"?2:1)-(b.kind==="Ready"?0:b.kind==="Done"?2:1)));setPages(Object.fromEntries(loaded));if(!quiet)setNotice("");return true;
 }catch(e){if(epoch===generation.current)error(e);}finally{--readsInFlight.current;}}
 useEffect(()=>{const epoch=++generation.current;loadedCounts.current={};setColumns([]);setPages({});setSelected(null);setCreating(false);if(!boardId)return;
 void refresh(boardId,epoch);const timer=window.setInterval(()=>{if(document.visibilityState==="visible"&&navigator.onLine)void refresh(boardId,epoch,true);},5000);
 return()=>window.clearInterval(timer);},[boardId]);
 async function loadMore(column:Column){const page=pages[column.id];if(!page?.nextCursor||busy)return;const epoch=generation.current;loadingMore.current=true;++readSequence.current;setBusy(true);
 try{const next=await request<Page>(`/api/v1/columns/${encodeURIComponent(column.id)}/cards?cursor=${encodeURIComponent(page.nextCursor)}`);if(epoch!==generation.current)return;
 setPages(p=>({...p,[column.id]:{...next,cards:[...page.cards,...next.cards.filter(c=>!page.cards.some(old=>old.id===c.id))]}}));}
 catch(e){error(e);if(e instanceof RequestError&&e.status===409)setNotice("Card order changed. Refresh the board before continuing.");}finally{loadingMore.current=false;setBusy(false);}}
 function open(card:Card){if(hasDraft&&!window.confirm("Discard your unsaved changes?"))return;setSelected(card);setTitle(card.title);setDescription(card.description??"");setCreating(false);}
 async function mutate(path:string,body:object){if(!navigator.onLine)throw new Error("You are offline. Your draft is kept; reconnect before saving.");
 const input=JSON.stringify(body);
 if(pending.current&&(pending.current.path!==path||pending.current.input!==input))throw new Error("A previous save has an unknown result. Retry its unchanged draft or check the saved board before making another change.");
 if(!pending.current){const context=await request<{operationContext:string}>("/api/v1/operation-contexts",{method:"POST",headers:{"Content-Type":"application/json","X-CSRF-TOKEN":csrf.current},body:"{}"});
 pending.current={path,input,body:JSON.stringify({...body,...context,operationNonce:crypto.randomUUID().replaceAll("-","")})};}
 try{const result=await request<{outcome:string;data:{card:Card}}>(path,{method:"POST",headers:{"Content-Type":"application/json","X-CSRF-TOKEN":csrf.current},body:pending.current.body});pending.current=null;return result;}
 catch(e){if(e instanceof RequestError&&e.status===410){if(pending.current)pending.current.expired=true;throw new Error("The retry window expired. Refresh and check the saved cards before discarding this unresolved retry.");}
 if(e instanceof RequestError&&e.status<500)pending.current=null;
 if(!(e instanceof RequestError))throw new Error("Connection interrupted. Your draft is kept. Retry it unchanged to check the same save safely.");throw e;}}
 async function retryPending(){const original=pending.current;if(!original||busy)return;setBusy(true);try{await request(original.path,{method:"POST",headers:{"Content-Type":"application/json","X-CSRF-TOKEN":csrf.current},body:original.body});pending.current=null;await refresh(boardId,generation.current);setNotice("The original save is confirmed. Your current draft is kept; load the current card before editing further.");}catch(e){if(e instanceof RequestError&&e.status===410){original.expired=true;setNotice("The retry window expired. Refresh and check the saved cards before discarding this retry.");}else{if(e instanceof RequestError&&e.status<500)pending.current=null;error(e);}}finally{setBusy(false);}}
 async function save(){if(!selected||busy)return;setBusy(true);try{const result=await mutate("/api/v1/cards/edit",{cardId:selected.id,title,description,expectedContent:selected.contentState});setSelected(result.data.card);setTitle(result.data.card.title);setDescription(result.data.card.description??"");await refresh(boardId,generation.current);setNotice("Card saved.");}catch(e){error(e);if(e instanceof RequestError&&e.status===412)setNotice("This card changed. Your draft is kept. Review the current card before trying again.");}finally{setBusy(false);}}
 async function create(){if(busy)return;setBusy(true);try{const result=await mutate("/api/v1/cards",{boardId,columnId:createColumn,title:createTitle});setCreating(false);setCreateTitle("");open(result.data.card);await refresh(boardId,generation.current);setNotice("Card created.");}catch(e){error(e);}finally{setBusy(false);}}
 return <main><header><div><p className="eyebrow">YOUR WORK, IN VIEW</p><h1>PersonalTaskBoard</h1></div>{authenticated&&<button disabled={busy} onClick={()=>void refresh(boardId,generation.current)}>Refresh</button>}</header>
 <p role="status" aria-live="polite" className="notice">{notice}</p>
 {authenticated===null?<p>Loading your boards…</p>:!authenticated?<section className="welcome"><h2>Your board starts here</h2><p>Sign in to see the boards shared with you.</p><a className="button" href="/auth/login?returnUrl=/">Sign in with Google</a></section>:<>
 {pending.current&&!pending.current.expired&&<button disabled={busy} onClick={()=>void retryPending()}>Retry original save</button>}
 {pending.current?.expired&&<section className="editor"><h2>Check unresolved save</h2><p>The previous save may have committed. Check the saved cards before starting another operation.</p><button disabled={busy} onClick={async()=>{setBusy(true);try{if(await refresh(boardId,generation.current)){if(pending.current)pending.current.reviewed=true;setNotice("Board refreshed. Check the saved cards, then discard the expired retry only after reconciling its result.");}}finally{setBusy(false);}}}>Refresh saved cards</button>{pending.current.reviewed&&<button disabled={busy} onClick={()=>{if(window.confirm("Have you checked whether the previous save committed? Discard this expired retry only after reconciling the saved cards.")){pending.current=null;setNotice("Expired retry discarded after reconciliation. Your draft is kept.");}}}>Discard expired retry after checking</button>}</section>}
 <nav aria-label="Board navigation"><label>Board <select disabled={busy||pending.current!==null} value={boardId} onChange={e=>{if(hasDraft&&!window.confirm("Discard your unsaved changes?"))return;setBoardId(e.target.value);}}>{boards.map(b=><option key={b.id} value={b.id}>{b.name}</option>)}</select></label>
 {boardCursor&&<button onClick={async()=>{try{const next=await request<{boards:Board[];nextCursor:string|null}>(`/api/v1/boards?cursor=${encodeURIComponent(boardCursor)}`);setBoards(b=>[...b,...next.boards]);setBoardCursor(next.nextCursor);}catch(e){error(e);}}}>More boards</button>}
 {boardId&&<button disabled={busy} onClick={()=>{setCreating(true);setCreateColumn(columns.find(c=>c.kind==="Ready")?.id??columns[0]?.id??"");}}>New card</button>}<a href="/setup">Board setup</a></nav>
 {!boards.length&&<p>No boards are shared with you yet.</p>}
 {creating&&<form className="editor" onSubmit={e=>{e.preventDefault();void create();}}><h2>New card</h2><label>Title<input disabled={busy} value={createTitle} onChange={e=>setCreateTitle(e.target.value)} required maxLength={200}/></label><label>Column<select disabled={busy} value={createColumn} onChange={e=>setCreateColumn(e.target.value)}>{columns.map(c=><option key={c.id} value={c.id}>{c.name}</option>)}</select></label><button disabled={busy||!createColumn}>Create card</button><button type="button" onClick={()=>setCreating(false)}>Cancel</button></form>}
 <div className="board" aria-label="Board columns">{columns.map(column=><section className="column" key={column.id} aria-label={column.name}><h2>{column.name}<span>{pages[column.id]?.cards.length??0}</span></h2><div className="cards">{(pages[column.id]?.cards??[]).map(card=><button disabled={busy} className="card" key={card.id} onClick={()=>open(card)} aria-pressed={selected?.id===card.id}><strong>{card.title}</strong>{card.description&&<p>{card.description.slice(0,160)}</p>}<div className="tags">{card.tags.map(t=><span key={t}>{t}</span>)}</div></button>)}{pages[column.id]?.nextCursor&&<button disabled={busy} onClick={()=>void loadMore(column)}>Load more</button>}{pages[column.id]?.cards.length===0&&<p className="empty">No cards here.</p>}</div></section>)}</div>
 {selected&&<section className="editor" aria-label="Card details"><h2>Card details</h2><form onSubmit={e=>{e.preventDefault();void save();}}><label>Title<input disabled={busy} value={title} onChange={e=>setTitle(e.target.value)} required maxLength={200}/></label><label>Description<textarea disabled={busy} value={description} onChange={e=>setDescription(e.target.value)} rows={5}/></label><button disabled={busy}>Save changes</button><button type="button" disabled={busy||pending.current!==null} onClick={async()=>{setBusy(true);const epoch=generation.current;try{const current=await request<Card>(`/api/v1/cards/${encodeURIComponent(selected.id)}`);if(epoch!==generation.current)return;if(window.confirm("Replace your draft with the current saved card?")){setSelected(current);setTitle(current.title);setDescription(current.description??"");setNotice("Current card loaded.");}}catch(e){error(e);}finally{setBusy(false);}}}>Load current card</button></form></section>}
 </>}
 </main>;
}
createRoot(document.getElementById("root")!).render(<App/>);
