/// <reference types="vite/client" />
import {useEffect, useRef, useState} from "react";
import {createRoot} from "react-dom/client";
import "./style.css";
import {request,RequestError} from "./api";
import {BoardSetup} from "./BoardSetup";
import {SearchPanel} from "./SearchPanel";
type Board={id:string;name:string};
type Column={id:string;name:string;kind:string;order:unknown};
export type Card={id:string;boardId:string;columnId:string;title:string;description:string|null;tags:string[];contentState:unknown;metadata:unknown};
type Activity={workerName:string|null;principalName:string|null;principalId:string|null;claimExpiresAt:string|null};
type Page={cards:Card[];nextCursor:string|null;orderRevision:unknown;hiddenCount:number};
function App(){
 const [authenticated,setAuthenticated]=useState<boolean|null>(null),[boards,setBoards]=useState<Board[]>([]),[boardId,setBoardId]=useState("");
 const [boardCursor,setBoardCursor]=useState<string|null>(null),[columns,setColumns]=useState<Column[]>([]),[pages,setPages]=useState<Record<string,Page>>({});
 const [setupOpen,setSetupOpen]=useState(false);
 const [searchActive,setSearchActive]=useState(false),[includeInactiveDone,setIncludeInactiveDone]=useState(false);
 const includeInactiveRef=useRef(false);includeInactiveRef.current=includeInactiveDone;
 const [notice,setNotice]=useState(""),[busy,setBusy]=useState(false),[selected,setSelected]=useState<Card|null>(null);
 const [title,setTitle]=useState(""),[description,setDescription]=useState(""),[creating,setCreating]=useState(false);
 const [tags,setTags]=useState(""),[destination,setDestination]=useState(""),[activity,setActivity]=useState<Activity|null>(null);
 const [createDescription,setCreateDescription]=useState(""),[createTags,setCreateTags]=useState("");
 const [createColumn,setCreateColumn]=useState(""),[createTitle,setCreateTitle]=useState("");
 const generation=useRef(0),csrf=useRef("");
 const loadedCounts=useRef<Record<string,number>>({}),readSequence=useRef(0),loadingMore=useRef(false),readsInFlight=useRef(0);
 const editingDraft=Boolean(selected&&(title!==selected.title||description!==(selected.description??"")||tags!==selected.tags.join("\n")));
 const hasDraft=editingDraft||Boolean(creating&&(createTitle||createDescription||createTags));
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
 let page=await request<Page>(`/api/v1/columns/${encodeURIComponent(c.id)}/cards?includeHidden=${includeInactiveRef.current}`);
 const target=loadedCounts.current[c.id]??50;
 while(page.nextCursor&&page.cards.length<target){const next=await request<Page>(`/api/v1/columns/${encodeURIComponent(c.id)}/cards?includeHidden=${includeInactiveRef.current}&cursor=${encodeURIComponent(page.nextCursor)}`);page={...next,cards:[...page.cards,...next.cards]};}
 return [c.id,page] as const;}));
 if(epoch!==generation.current||sequence!==readSequence.current)return;setColumns([...result.columns].sort((a,b)=>(a.kind==="Ready"?0:a.kind==="Done"?2:1)-(b.kind==="Ready"?0:b.kind==="Done"?2:1)));setPages(Object.fromEntries(loaded));setCreateColumn(old=>result.columns.some(c=>c.id===old)?old:"");setDestination(old=>result.columns.some(c=>c.id===old)?old:"");if(!quiet)setNotice("");return true;
 }catch(e){if(epoch===generation.current)error(e);}finally{--readsInFlight.current;}}
 useEffect(()=>{const epoch=++generation.current;loadedCounts.current={};setColumns([]);setPages({});setSelected(null);resetCreate();setSearchActive(false);setSetupOpen(false);if(!boardId)return;
 void refresh(boardId,epoch);const timer=window.setInterval(()=>{if(document.visibilityState==="visible"&&navigator.onLine)void refresh(boardId,epoch,true);},5000);
 return()=>window.clearInterval(timer);},[boardId]);
 useEffect(()=>{if(boardId)void refresh(boardId,generation.current);},[includeInactiveDone]);
 async function loadMore(column:Column){const page=pages[column.id];if(!page?.nextCursor||busy)return;const epoch=generation.current;loadingMore.current=true;++readSequence.current;setBusy(true);
 try{const next=await request<Page>(`/api/v1/columns/${encodeURIComponent(column.id)}/cards?includeHidden=${includeInactiveRef.current}&cursor=${encodeURIComponent(page.nextCursor)}`);if(epoch!==generation.current)return;
 setPages(p=>({...p,[column.id]:{...next,cards:[...page.cards,...next.cards.filter(c=>!page.cards.some(old=>old.id===c.id))]}}));}
 catch(e){error(e);if(e instanceof RequestError&&e.status===409)setNotice("Card order changed. Refresh the board before continuing.");}finally{loadingMore.current=false;setBusy(false);}}
 function open(card:Card){if(hasDraft&&!window.confirm("Discard your unsaved changes?"))return;resetCreate();showCard(card);}
 function resetCreate(){setCreating(false);setCreateTitle("");setCreateDescription("");setCreateTags("");}
 function showCard(card:Card){setSelected(card);setTitle(card.title);setDescription(card.description??"");setTags(card.tags.join("\n"));setDestination("");setCreating(false);}
 async function mutate(path:string,body:object){if(!navigator.onLine)throw new Error("You are offline. Your draft is kept; reconnect before saving.");
 const input=JSON.stringify(body);
 if(pending.current&&(pending.current.path!==path||pending.current.input!==input))throw new Error("A previous save has an unknown result. Retry its unchanged draft or check the saved board before making another change.");
 if(!pending.current){const context=await request<{operationContext:string}>("/api/v1/operation-contexts",{method:"POST",headers:{"Content-Type":"application/json","X-CSRF-TOKEN":csrf.current},body:"{}"});
 pending.current={path,input,body:JSON.stringify({...body,...context,operationNonce:crypto.randomUUID().replaceAll("-","")})};}
 try{const result=await request<{outcome:string;data:{card:Card}}>(path,{method:"POST",headers:{"Content-Type":"application/json","X-CSRF-TOKEN":csrf.current},body:pending.current.body});pending.current=null;return result;}
 catch(e){if(e instanceof RequestError&&e.status===410){if(pending.current)pending.current.expired=true;throw new Error("The retry window expired. Refresh and check the saved cards before discarding this unresolved retry.");}
 if(e instanceof RequestError&&e.status<500)pending.current=null;
 if(!(e instanceof RequestError))throw new Error("Connection interrupted. Your draft is kept. Retry it unchanged to check the same save safely.");throw e;}}
 useEffect(()=>{let stopped=false;setActivity(null);if(!selected)return;const id=selected.id;
 const read=async()=>{try{const current=await request<Activity>(`/api/v1/cards/${encodeURIComponent(id)}/activity`);if(!stopped)setActivity(current);}catch{if(!stopped)setActivity(null);}};
 void read();const timer=window.setInterval(()=>{if(document.visibilityState==="visible")void read();},5000);return()=>{stopped=true;window.clearInterval(timer);};},[selected?.id]);
 async function saveTags(){if(!selected||busy)return;setBusy(true);try{const result=await mutate("/api/v1/cards/tags",{cardId:selected.id,tags:tags.split(/\r?\n/).map(t=>t.trim()).filter(Boolean),expectedMetadata:selected.metadata});
 setSelected(old=>old?{...old,tags:result.data.card.tags,metadata:result.data.card.metadata}:old);setTags(result.data.card.tags.join("\n"));await refresh(boardId,generation.current);setNotice("Routing tags saved. Processing ownership is unchanged.");}catch(e){error(e);}finally{setBusy(false);}}
 async function rank(before:boolean){if(!selected||busy)return;const page=pages[selected.columnId],index=page?.cards.findIndex(card=>card.id===selected.id)??-1;const anchor=page?.cards[index+(before?-1:1)];
 if(index<0||!anchor){setNotice("Load the neighboring card before changing priority.");return;}
 setBusy(true);try{const result=await mutate("/api/v1/cards/rank",{cardId:selected.id,anchorId:anchor.id,before,expectedMetadata:selected.metadata,expectedOrder:page.orderRevision});setSelected(old=>old?{...old,metadata:result.data.card.metadata}:old);await refresh(boardId,generation.current);setNotice("Card priority updated.");}catch(e){error(e);}finally{setBusy(false);}}
 async function move(){if(!selected||!destination||busy)return;
 if(title!==selected.title||description!==(selected.description??"")||tags!==selected.tags.join("\n")){setNotice("Save or reconcile your draft before moving this card.");return;}
 setBusy(true);try{const [source,target]=await Promise.all([request<Column>(`/api/v1/columns/${encodeURIComponent(selected.columnId)}`),request<Column>(`/api/v1/columns/${encodeURIComponent(destination)}`)]);
 const result=await mutate("/api/v1/cards/move",{cardId:selected.id,destinationColumnId:destination,expectedContent:selected.contentState,expectedSourceOrder:source.order,expectedDestinationOrder:target.order});setSelected(result.data.card);setTags(result.data.card.tags.join("\n"));setDestination("");setActivity(null);await refresh(boardId,generation.current);setNotice("Card moved.");}catch(e){error(e);}finally{setBusy(false);}}
 async function retryPending(){const original=pending.current;if(!original||busy)return;setBusy(true);try{const confirmed=await request<{data:{card:Card}}>(original.path,{method:"POST",headers:{"Content-Type":"application/json","X-CSRF-TOKEN":csrf.current},body:original.body});pending.current=null;const sameCreate=original.path==="/api/v1/cards"&&creating&&original.input===JSON.stringify(createInput());
 if(sameCreate)finishCreate(confirmed.data.card);
 await refresh(boardId,generation.current);
 setNotice(sameCreate?"Card created.":"The original save is confirmed. Your current draft is kept; load the current card before editing further.");}catch(e){if(e instanceof RequestError&&e.status===410){original.expired=true;setNotice("The retry window expired. Refresh and check the saved cards before discarding this retry.");}else{if(e instanceof RequestError&&e.status<500)pending.current=null;error(e);}}finally{setBusy(false);}}
 async function save(){if(!selected||busy)return;const original=selected,dirtyTags=tags!==selected.tags.join("\n");setBusy(true);try{const result=await mutate("/api/v1/cards/edit",{cardId:selected.id,title,description,expectedContent:selected.contentState});setSelected(dirtyTags?{...result.data.card,tags:original.tags,metadata:original.metadata}:result.data.card);if(!dirtyTags)setTags(result.data.card.tags.join("\n"));setTitle(result.data.card.title);setDescription(result.data.card.description??"");await refresh(boardId,generation.current);setNotice("Card saved.");}catch(e){error(e);if(e instanceof RequestError&&e.status===412)setNotice("This card changed. Your draft is kept. Review the current card before trying again.");}finally{setBusy(false);}}
 function finishCreate(card:Card){
   resetCreate();
   if(!editingDraft)showCard(card);
 }
 function createInput(){
   return {boardId,columnId:createColumn,title:createTitle,description:createDescription||null,
     tags:createTags.split(/\r?\n/).map(t=>t.trim()).filter(Boolean)};
 }
 async function create(){
   if(busy)return;
   const input=createInput();
   if(input.tags.length>50||input.tags.some(t=>t.length>80)){
     setNotice("Use up to 50 tags, each up to 80 characters.");return;
   }
   setBusy(true);
   try{
     const result=await mutate("/api/v1/cards",input);
     finishCreate(result.data.card);
     await refresh(boardId,generation.current);
     setNotice(editingDraft?"Card created. Your other card draft is still open.":"Card created.");
   }catch(e){error(e);}finally{setBusy(false);}
 }
 return <main><header><div><p className="eyebrow">YOUR WORK, IN VIEW</p><h1>PersonalTaskBoard</h1></div>{authenticated&&<button disabled={busy} onClick={()=>void refresh(boardId,generation.current)}>Refresh</button>}</header>
 <p role="status" aria-live="polite" className="notice">{notice}</p>
 {authenticated===null?<p>Loading your boards…</p>:!authenticated?<section className="welcome"><h2>Your board starts here</h2><p>Sign in to see the boards shared with you.</p><a className="button" href="/auth/login?returnUrl=/">Sign in with Google</a></section>:<>
 {pending.current&&!pending.current.expired&&<button disabled={busy} onClick={()=>void retryPending()}>Retry original save</button>}
 {pending.current?.expired&&<section className="editor"><h2>Check unresolved save</h2><p>The previous save may have committed. Check the saved cards before starting another operation.</p><button disabled={busy} onClick={async()=>{setBusy(true);try{if(await refresh(boardId,generation.current)){if(pending.current)pending.current.reviewed=true;setNotice("Board refreshed. Check the saved cards, then discard the expired retry only after reconciling its result.");}}finally{setBusy(false);}}}>Refresh saved cards</button>{pending.current.reviewed&&<button disabled={busy} onClick={()=>{if(window.confirm("Have you checked whether the previous save committed? Discard this expired retry only after reconciling the saved cards.")){pending.current=null;setNotice("Expired retry discarded after reconciliation. Your draft is kept.");}}}>Discard expired retry after checking</button>}</section>}
 <nav aria-label="Board navigation"><label>Board <select disabled={busy||pending.current!==null} value={boardId} onChange={e=>{if(hasDraft&&!window.confirm("Discard your unsaved changes?"))return;setBoardId(e.target.value);}}>{boards.map(b=><option key={b.id} value={b.id}>{b.name}</option>)}</select></label>
 {boardCursor&&<button onClick={async()=>{try{const next=await request<{boards:Board[];nextCursor:string|null}>(`/api/v1/boards?cursor=${encodeURIComponent(boardCursor)}`);setBoards(b=>[...b,...next.boards]);setBoardCursor(next.nextCursor);}catch(e){error(e);}}}>More boards</button>}
 {boardId&&<button disabled={busy} onClick={()=>{if(creating)return;setCreating(true);setCreateColumn(columns.find(c=>c.kind==="Ready")?.id??columns[0]?.id??"");}}>New card</button>}<label className="visibility-toggle"><input type="checkbox" disabled={busy} checked={includeInactiveDone} onChange={event=>setIncludeInactiveDone(event.target.checked)}/>Include inactive Done</label>{boardId?<button disabled={busy} onClick={()=>setSetupOpen(true)}>Board setup</button>:<a href="/setup">Create initial board</a>}</nav>
 {setupOpen&&boardId&&<BoardSetup key={`setup:${boardId}`} boardId={boardId} disabled={busy} mutate={async(path,body)=>{setBusy(true);try{return await mutate(path,body);}catch(e){error(e);throw e;}finally{setBusy(false);}}} onChanged={()=>refresh(boardId,generation.current)} onClose={()=>setSetupOpen(false)}/>}
 {!boards.length&&<p>No boards are shared with you yet.</p>}
 {creating&&<form className="editor" onSubmit={e=>{e.preventDefault();void create();}}><h2>New card</h2><label>Title<input disabled={busy} value={createTitle} onChange={e=>setCreateTitle(e.target.value)} required maxLength={200}/></label><label>Description<textarea disabled={busy} value={createDescription} onChange={e=>setCreateDescription(e.target.value)} rows={4} maxLength={10000}/></label>
 <label>Routing tags (one per line)<textarea disabled={busy} value={createTags} onChange={e=>setCreateTags(e.target.value)} rows={3}/></label>
 <label>State<select disabled={busy} value={createColumn} onChange={e=>setCreateColumn(e.target.value)}><option value="">Choose a state</option>{columns.map(c=><option key={c.id} value={c.id}>{c.name}</option>)}</select></label><button disabled={busy||!createColumn||!createTitle.trim()}>Create card</button><button type="button" disabled={busy} onClick={resetCreate}>Cancel</button></form>}
 {boardId&&<SearchPanel key={`search:${boardId}`} boardId={boardId} columns={columns} disabled={busy} onOpen={open} onActive={setSearchActive}/>}
 <div className="board" hidden={searchActive} aria-label="Board columns">{columns.map(column=><section className="column" key={column.id} aria-label={column.name}><h2>{column.name}<span>{pages[column.id]?.cards.length??0}</span></h2>{Boolean(pages[column.id]?.hiddenCount)&&<p className="search-hint">{pages[column.id].hiddenCount} inactive Done cards{includeInactiveDone?" included":" hidden"}</p>}<div className="cards">{(pages[column.id]?.cards??[]).map(card=><button disabled={busy} className="card" key={card.id} onClick={()=>open(card)} aria-pressed={selected?.id===card.id}><strong>{card.title}</strong>{card.description&&<p>{card.description.slice(0,160)}</p>}<div className="tags">{card.tags.map(t=><span key={t}>{t}</span>)}</div></button>)}{pages[column.id]?.nextCursor&&<button disabled={busy} onClick={()=>void loadMore(column)}>Load more</button>}{pages[column.id]?.cards.length===0&&<p className="empty">No cards here.</p>}</div></section>)}</div>
 {selected&&<section className="editor" aria-label="Card details"><h2>Card details</h2><p className="ownership" role="status">{activity?activity.workerName?`Processing: ${activity.workerName} · ${activity.principalName??activity.principalId} · until ${new Date(activity.claimExpiresAt!).toLocaleTimeString()}`:"Not currently claimed":"Checking processing ownership…"}</p><form onSubmit={e=>{e.preventDefault();void save();}}><label>Title<input disabled={busy} value={title} onChange={e=>setTitle(e.target.value)} required maxLength={200}/></label><label>Description<textarea disabled={busy} value={description} onChange={e=>setDescription(e.target.value)} rows={5}/></label><button disabled={busy}>Save changes</button><button type="button" disabled={busy||pending.current!==null} onClick={async()=>{setBusy(true);const epoch=generation.current;try{const current=await request<Card>(`/api/v1/cards/${encodeURIComponent(selected.id)}`);if(epoch!==generation.current)return;if(window.confirm("Replace your draft with the current saved card?")){setSelected(current);setTitle(current.title);setDescription(current.description??"");setTags(current.tags.join("\n"));setNotice("Current card loaded.");}}catch(e){error(e);}finally{setBusy(false);}}}>Load current card</button></form><form onSubmit={e=>{e.preventDefault();void saveTags();}}><label>Routing tags (one per line)<textarea disabled={busy} value={tags} onChange={e=>setTags(e.target.value)} rows={3}/></label><p>Tags route work; they do not identify who owns a claim.</p><button disabled={busy}>Save tags</button></form><div className="priority" aria-label="Card priority"><button disabled={busy||(pages[selected.columnId]?.cards.findIndex(c=>c.id===selected.id)??0)<=0} onClick={()=>void rank(true)}>Move up in priority</button><button disabled={busy||(pages[selected.columnId]?.cards.findIndex(c=>c.id===selected.id)??-1)<0||!pages[selected.columnId]?.cards[(pages[selected.columnId]?.cards.findIndex(c=>c.id===selected.id)??-1)+1]} onClick={()=>void rank(false)}>Move down in priority</button></div><form onSubmit={e=>{e.preventDefault();void move();}}><label>Move to state<select disabled={busy} value={destination} onChange={e=>setDestination(e.target.value)}><option value="">Choose a destination</option>{columns.filter(c=>c.id!==selected.columnId).map(c=><option key={c.id} value={c.id}>{c.name}</option>)}</select></label><button disabled={busy||!destination||Boolean(activity?.workerName)}>Move card</button></form></section>}
 </>}
 </main>;
}
createRoot(document.getElementById("root")!).render(<App/>);
