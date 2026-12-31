/// <reference types="vite/client" />
import {registerClientPath,rotatePath,useIssuedCredential} from "./CredentialDialog";
import {Accent,useColumnColors} from "./ColumnColors";
import {useEffect, useRef, useState} from "react";
import {createRoot} from "react-dom/client";
import "./style.css";
import {Notice,useNotice,ActionWarning,failureTone} from "./Notice";
import {Icon} from "./Icon";
import {request,RequestError} from "./api";
import {CardHistory} from "./CardHistory";
import {initialRefresh,scheduleRefresh} from "./refresh";
import {priorityChange,stateMove,type PriorityChange,type StateMove} from "./priority";
import {usePriorityDrag} from "./usePriorityDrag";
import {InvitationLanding,readInvitation} from "./InvitationLanding";
import {useMoveSounds} from "./useMoveSounds";
import {BoardSetup} from "./BoardSetup";
import {SystemSettings} from "./SystemSettings";
import {DeletedCards} from "./DeletedCards";
import {deletePath,restorePath,lifecycleInput} from "./cardLifecycle";
import {CardDialog} from "./CardDialog";
import {SearchPanel,useBoardFilter} from "./SearchPanel";
import {ownership,reviewableClaim,sameRecovery,sameRevision,type Recovery,type Activity} from "./ownership";
import type {Limits,Selection} from "./AgentPermissions";
type Board={id:string;name:string};
type Column={id:string;name:string;kind:string;order:unknown};
export type Card={id:string;boardId:string;columnId:string;title:string;description:string|null;tags:string[];contentState:unknown;contentIfMatch?:string;metadata:unknown;metadataIfMatch?:string};
type Page={cards:Card[];nextCursor:string|null;orderRevision:unknown;hiddenCount:number};
type AgentGrant={principalId:string;boardId:string;role:number;claimSources:string[]|null;moveDestinations:string[]|null};
function confirmsSelection(saved:string[]|null|undefined,selection:Selection|undefined,defaultAll:boolean){
 if(!selection&&!defaultAll)return true;
 if(!selection||selection.all)return saved===null;
 return Array.isArray(saved)&&saved.length===new Set(selection.columns).size&&selection.columns.every(id=>saved.includes(id));
}
function confirmsLimits(saved:AgentGrant,expected:Limits,defaultAll:boolean){
 return saved.claimSources===null&&saved.moveDestinations===null&&
   confirmsSelection(saved.claimSources,expected.claimSources,defaultAll)&&confirmsSelection(saved.moveDestinations,expected.moveDestinations,defaultAll);
}
function linkedBoard(){
 return /^\/boards\/([a-f0-9]{32})\/?$/i.exec(location.pathname)?.[1];
}
function canonicalBoardReturnUrl(){
 const id=linkedBoard();
 return id?`/boards/${id.toLowerCase()}`:"/";
}

function App(){
 const principalId=useRef("");
 const [authenticated,setAuthenticated]=useState<boolean|null>(null),[boards,setBoards]=useState<Board[]>([]),[boardId,setBoardId]=useState("");
 const [entryState,setEntryState]=useState<"loading"|"signed-out"|"signed-in"|"access-needed"|"service-failure">("loading");
 const [accountLabel,setAccountLabel]=useState("");
 const sound=useMoveSounds(boardId,authenticated===true);
 const colors=useColumnColors(principalId.current,boardId);
 const [canManageDeleted,setCanManageDeleted]=useState(false);
 const [deletedVersion,refreshDeleted]=useState(0);
 const [restoreNotice,notifyRestore]=useNotice();
 const [canCreateBoard,setCanCreateBoard]=useState(false);
 const newBoard=useRef<HTMLDialogElement>(null);
 const [boardName,setBoardName]=useState(""),[boardError,setBoardError]=useNotice();
 function rememberBoard(board:Board){
   setBoards(old=>old.some(b=>b.id===board.id)?old.map(b=>b.id===board.id?board:b):[...old,board]);
 }
 function createdBoard(board:Board){
   rememberBoard(board);
   newBoard.current?.close();
   setBoardName("");setBoardError("");setNotice("");
   if(!hasDraft)setBoardId(board.id);
   else setNotice("Board created. Your draft is still open. Switch boards when ready.");
 }
 async function createBoard(){
   const name=boardName.trim();
   if(!name||busy)return;
   setBusy(true);setBoardError("");
   try{
     const {data}=await mutate<{board:Board}>("/api/v2/boards",{name});
     createdBoard(data.board);
   }catch(e){
     setBoardError(e instanceof Error?e.message:"Could not create the board.",failureTone(e));
   }finally{setBusy(false);}
 }
 const [canEditCards,setCanEditCards]=useState(false);
 const [boardCursor,setBoardCursor]=useState<string|null>(null),[columns,setColumns]=useState<Column[]>([]),[pages,setPages]=useState<Record<string,Page>>({});
 const [intervalSeconds,setIntervalSeconds]=useState(initialRefresh);
 const [toolbarLabels,setToolbarLabels]=useState(()=>{
   try{return localStorage.getItem("ptb.toolbarLabels")==="true";}catch{return false;}
 });
 function changeToolbarLabels(show:boolean){
   setToolbarLabels(show);
   try{localStorage.setItem("ptb.toolbarLabels",String(show));}
   catch{setNotice("Toolbar preference applies only to this tab.","warning");}
 }
 const [deletedOpen,setDeletedOpen]=useState(false);
 const issuance=useIssuedCredential(authenticated===true);
 const [setupOpen,setSetupOpen]=useState(false);
 const [systemOpen,setSystemOpen]=useState(false);
 const [includeInactiveDone,setIncludeInactiveDone]=useState(false);
 const includeInactiveRef=useRef(false);includeInactiveRef.current=includeInactiveDone;
 const [notice,setNotice]=useNotice(),[busy,setBusy]=useState(false),[selected,setSelected]=useState<Card|null>(null);
 const [title,setTitle]=useState(""),[description,setDescription]=useState(""),[creating,setCreating]=useState(false);
 const [tags,setTags]=useState(""),[destination,setDestination]=useState(""),[activity,setActivity]=useState<Activity|null|undefined>(undefined);
 const [createDescription,setCreateDescription]=useState(""),[createTags,setCreateTags]=useState("");
 const [createColumn,setCreateColumn]=useState(""),[createTitle,setCreateTitle]=useState("");
 const filter=useBoardFilter(boardId,includeInactiveDone,pages);
 const createField=useRef<HTMLInputElement>(null);
 const createLane=columns.find(c=>c.kind==="Ready")??columns[0];
 const lanes=useRef<HTMLDivElement>(null);
 const plus=useRef<HTMLButtonElement>(null),cog=useRef<HTMLButtonElement>(null);
 const details=useRef<HTMLHeadingElement>(null),lastCard=useRef<HTMLButtonElement|null>(null);
 const disconnects=useRef(0);
 const [offline,setOffline]=useState(!navigator.onLine);
 useEffect(()=>{
   function disconnected(){
     disconnects.current++;
     setOffline(true);
     setOfflineWarning(true);
   }
   function connected(){setOffline(false);}
   window.addEventListener("offline",disconnected);
   window.addEventListener("online",connected);
   return()=>{
     window.removeEventListener("offline",disconnected);
     window.removeEventListener("online",connected);
   };
 },[]);
 const [offlineWarning,setOfflineWarning]=useState(!navigator.onLine);
 const [refreshing,setRefreshing]=useState(false);
 const [edges,setEdges]=useState({left:false,right:false});
 useEffect(()=>{
   const el=lanes.current;if(!el)return;
   function measure(){
     if(!el)return;
     const left=el.scrollLeft>1,right=el.scrollLeft+el.clientWidth<el.scrollWidth-1;
     setEdges(old=>old.left===left&&old.right===right?old:{left,right});
   }
   const observer=new ResizeObserver(measure);
   observer.observe(el);el.addEventListener("scroll",measure);
   return()=>{observer.disconnect();el.removeEventListener("scroll",measure);};
 },[authenticated,columns.length]);
 async function manualRefresh(){
   filter.allowFailureNotice();
   setRefreshing(true);
   try{if(await refresh(boardId,generation.current))setNotice("Board refreshed.");}
   finally{setRefreshing(false);}
 }
 function cancelCreate(){
   if((createTitle||createDescription||createTags)&&!window.confirm("Discard this new card draft?"))return;
   resetCreate();plus.current?.focus();
 }
 function closeDetails(){
   if(editingDraft&&!window.confirm("Discard your unsaved changes?"))return;
   setSelected(null);setOverride(null);
   const trigger=lastCard.current;
   (trigger?.isConnected&&trigger.offsetWidth?trigger:cog.current)?.focus();
 }
 const generation=useRef(0),csrf=useRef("");
 const loadedCounts=useRef<Record<string,number>>({}),readSequence=useRef(0),loadingMore=useRef(false),readsInFlight=useRef(0);
 const loadedBoardId=useRef("");
 const contentDirty=Boolean(selected&&(title!==selected.title||description!==(selected.description??"")));
 const tagsDirty=Boolean(selected&&tags!==selected.tags.join("\n"));
 const [override,setOverride]=useState<{lease:unknown;reason:string;recovery?:Recovery}|null>(null);
 const [activityVersion,refreshActivity]=useState(0);
 const claimStatus=ownership(activity);
 const review=selected&&canEditCards?reviewableClaim(activity,selected.id):null;
 const currentClaim=review&&sameRevision(review.content,selected?.contentState)?review:null;
 const recovery=override?.recovery;
 const overrideReady=Boolean(override&&currentClaim&&sameRevision(override.lease,currentClaim.lease)&&
   (!recovery||sameRecovery(recovery,currentClaim.recovery)));
 const contentReadOnly=!canEditCards||claimStatus.locked;
 const editingDraft=contentDirty||tagsDirty||Boolean(override?.reason);
 const hasDraft=editingDraft||Boolean(creating&&(createTitle||createDescription||createTags));
 useEffect(()=>{const protect=(event:BeforeUnloadEvent)=>{if(hasDraft||boardName||pending.current){event.preventDefault();event.returnValue="";}};window.addEventListener("beforeunload",protect);return()=>window.removeEventListener("beforeunload",protect);},[hasDraft,boardName]);
 useEffect(()=>{loadedCounts.current=Object.fromEntries(Object.entries(pages).map(([id,page])=>[id,page.cards.length]));},[pages]);
 useEffect(()=>{
   if(boardId)history.replaceState(null,"","/boards/"+encodeURIComponent(boardId));
 },[boardId]);
 const pending=useRef<{path:string;input:string;body:string;ifMatch?:string;recovery?:Recovery;expired?:boolean;reviewed?:boolean}|null>(null);
 function error(e:unknown){
   if(e instanceof RequestError&&e.status===401){
     setAuthenticated(false);setEntryState("signed-out");setNotice("");return;
   }
   setNotice(e instanceof Error?e.message:"Unable to connect. Try again.",failureTone(e));
 }
 useEffect(()=>{
   let disposed=false;
   async function openBoard(){
     let session;
     try{
       session=await request<{csrfToken:string;principalId:string;principalName?:string|null}>("/api/v2/session");
     }catch(e){
       if(disposed)return;
       if(e instanceof RequestError&&e.status===401){setAuthenticated(false);setEntryState("signed-out");return;}
       setAuthenticated(false);setEntryState("service-failure");return;
     }
     if(disposed)return;
     principalId.current=session.principalId;
     csrf.current=session.csrfToken;
     setAccountLabel(session.principalName?.trim()||"");
     setAuthenticated(true);setEntryState("signed-in");
     let result;
     try{
       result=await request<{boards:Board[];nextCursor:string|null;canCreateBoard:boolean}>("/api/v2/boards");
     }catch(e){
       if(disposed)return;
       if(e instanceof RequestError&&e.status===401){setAuthenticated(false);setEntryState("signed-out");return;}
       setEntryState("service-failure");return;
     }
     if(disposed)return;
     setCanCreateBoard(result.canCreateBoard);
     setBoards(result.boards);
     setBoardCursor(result.nextCursor);
     const target=linkedBoard();
     // A shared link may point beyond the first page of the picker.
     if(target&&!result.boards.some(board=>board.id===target)){
       try{
         const linked=await request<{board:Board}>(`/api/v2/boards/${target}/states`);
         if(disposed)return;
         rememberBoard(linked.board);
       }catch(e){
         if(disposed)return;
         if(e instanceof RequestError&&e.status===401){setAuthenticated(false);setEntryState("signed-out");return;}
         if(e instanceof RequestError&&e.status===404){setEntryState("access-needed");return;}
         setEntryState("service-failure");return;
       }
     }
     setBoardId(target??result.boards[0]?.id??"");
   }
   void openBoard();
   return()=>{disposed=true;};
 },[]);
 async function refresh(id:string,epoch:number,quiet=false){
 if(loadingMore.current||(quiet&&readsInFlight.current>0))return;const sequence=++readSequence.current;++readsInFlight.current;
 let boardReadComplete=false;
 try{const result=await request<{board:Board;columns:Column[];canOrganize:boolean;canManageDeletedCards:boolean}>(`/api/v2/boards/${encodeURIComponent(id)}/states`);
 if(epoch!==generation.current||sequence!==readSequence.current)return;
 boardReadComplete=true;
 setCanManageDeleted(result.canManageDeletedCards===true);
 if(!result.canManageDeletedCards)setDeletedOpen(false);
 if(!result.canOrganize)setCanEditCards(false);
 const loaded=await Promise.all(result.columns.map(async c=>{
 let page=await request<Page>(`/api/v2/columns/${encodeURIComponent(c.id)}/cards?includeHidden=${includeInactiveRef.current}`);
 const target=loadedCounts.current[c.id]??50;
 while(page.nextCursor&&page.cards.length<target){const next=await request<Page>(`/api/v2/columns/${encodeURIComponent(c.id)}/cards?includeHidden=${includeInactiveRef.current}&cursor=${encodeURIComponent(page.nextCursor)}`);page={...next,cards:[...page.cards,...next.cards]};}
 return [c.id,page] as const;}));
 if(epoch!==generation.current||sequence!==readSequence.current)return;loadedBoardId.current=id;setOfflineWarning(!navigator.onLine);setCanEditCards(result.canOrganize);rememberBoard(result.board);setColumns([...result.columns].sort((a,b)=>(a.kind==="Ready"?0:a.kind==="Done"?2:1)-(b.kind==="Ready"?0:b.kind==="Done"?2:1)));setPages(Object.fromEntries(loaded));void sound.observe();setCreateColumn(old=>result.columns.some(c=>c.id===old)?old:"");setDestination(old=>result.columns.some(c=>c.id===old)?old:"");if(!quiet)setNotice("");return true;
 }catch(e){
   if(epoch===generation.current&&sequence===readSequence.current){
     if(e instanceof RequestError&&e.status===401){setAuthenticated(false);setEntryState("signed-out");setNotice("");}
     else if(!boardReadComplete&&loadedBoardId.current!==id&&e instanceof RequestError&&e.status===404){setEntryState("access-needed");}
     else if(!boardReadComplete&&loadedBoardId.current!==id&&(!(e instanceof RequestError)||e.status>=500)){setEntryState("service-failure");}
     else error(e);
   }
 }finally{--readsInFlight.current;}}
 useEffect(()=>{const epoch=++generation.current;loadedCounts.current={};setDeletedOpen(false);setCanEditCards(false);setCanManageDeleted(false);setColumns([]);setPages({});setSelected(null);setOverride(null);resetCreate();filter.setInput("");setSetupOpen(false);if(!boardId)return;
 void refresh(boardId,epoch);
 },[boardId]);
 useEffect(()=>{
   if(!boardId)return;
   const epoch=generation.current;
   return scheduleRefresh(intervalSeconds,()=>refresh(boardId,epoch,true));
 },[boardId,intervalSeconds]);
 useEffect(()=>{if(boardId)void refresh(boardId,generation.current);},[includeInactiveDone]);
 async function loadMore(column:Column){
   const page=pages[column.id];
   if(!page?.nextCursor||busy||loadingMore.current)return;
   const epoch=generation.current;
   loadingMore.current=true;
   ++readSequence.current;
   setBusy(true);
   try{
     const next=await request<Page>(`/api/v2/columns/${encodeURIComponent(column.id)}/cards?includeHidden=${includeInactiveRef.current}&cursor=${encodeURIComponent(page.nextCursor)}`);
     if(epoch!==generation.current)return;
     const seen=new Set(page.cards.map(card=>card.id));
     setPages(p=>({...p,[column.id]:{...next,cards:[...page.cards,...next.cards.filter(card=>!seen.has(card.id))]}}));
   }catch(e){
     if(epoch!==generation.current)return;
     if(e instanceof RequestError&&e.status===409){
       // Discard the expired cursor. Rebuild the loaded range once, without replaying Load more.
       setPages(current=>({...current,[column.id]:{...page,nextCursor:null}}));
       loadingMore.current=false;
       if(await refresh(boardId,epoch))
         setNotice("Card order changed. Board refreshed. Review the order before loading more.","warning");
     }else error(e);
   }finally{loadingMore.current=false;setBusy(false);}
 }
 function open(card:Card,trigger:HTMLButtonElement){if(hasDraft&&!window.confirm("Discard your unsaved changes?"))return;lastCard.current=trigger;resetCreate();showCard(card);}
 function resetCreate(){setCreating(false);setCreateTitle("");setCreateDescription("");setCreateTags("");}
 function showCard(card:Card){setOverride(null);setActivity(undefined);requestAnimationFrame(()=>details.current?.focus());setSelected(card);setTitle(card.title);setDescription(card.description??"");setTags(card.tags.join("\n"));setDestination("");setCreating(false);}
 function jsonPost(body:string,ifMatch?:string):RequestInit{
   return {method:"POST",headers:{"Content-Type":"application/json","X-CSRF-TOKEN":csrf.current,...(ifMatch?{"If-Match":ifMatch}:{})},body};
 }
 function requireConnection(start:number){
   if(!navigator.onLine||start!==disconnects.current)
     throw new ActionWarning("Connection interrupted. This change was not sent. Check your draft before trying again.");
 }
 async function sendPending<T>(operation:NonNullable<typeof pending.current>){
   const result=await request<{outcome:string;data:T}>(operation.path,jsonPost(operation.body,operation.ifMatch));
   if(operation.path===rotatePath)issuance.present(JSON.parse(operation.input).clientId,result);
   if(operation.path===registerClientPath){
     const sent=JSON.parse(operation.input);
     const client=(result.data as {security?:{client?:{id:string;principalId:string;confidential:boolean}}}).security?.client;
     if(!client||client.id!==sent.clientId||client.principalId!==sent.principalId||client.confidential!==sent.confidential)
       throw new Error("Unable to confirm client registration.");
     if(sent.confidential)issuance.present(sent.clientId,result,false);
   }
   if(operation.path==="/api/v2/admin/oauth-clients/provision"){
     const sent=JSON.parse(operation.input);
     const data=result.data as {grant?:AgentGrant;grants?:AgentGrant[];security?:{
       principalId?:string;agent?:{id:string};issuedCredential?:unknown;
       client?:{id:string;principalId:string;confidential:boolean;preauthorized?:boolean;ownerId?:string;redirects?:{uri:string;dynamicLoopbackPort?:boolean}[];administration:unknown}
     }};
     const client=data?.security?.client,grant=data?.grant;
     const expected=sent.redirects as {uri:string;dynamicLoopbackPort?:boolean}[];
     if(result.outcome!=="success"||!client||client.id!==sent.clientId||client.confidential!==false||!client.administration||
       !client.principalId||data.security?.principalId!==client.principalId||data.security.agent?.id!==client.principalId||
       data.security.issuedCredential!=null||grant?.principalId!==client.principalId||grant.boardId!==sent.boardId||grant.role!==sent.role||
       !expected?.length||client.redirects?.length!==expected.length||expected.some((redirect,index)=>
         client.redirects![index].uri!==redirect.uri||
         (client.redirects![index].dynamicLoopbackPort??false)!==(redirect.dynamicLoopbackPort??false)))
       throw new Error("Unable to confirm agent registration.");
     if(sent.preauthorized){
       const expectedBoards=[{boardId:sent.boardId,role:sent.role,claimSources:sent.claimSources,moveDestinations:sent.moveDestinations},...(sent.additionalBoards??[])];
       if(!client.preauthorized||client.ownerId!==principalId.current||data.grants?.length!==expectedBoards.length||
         expectedBoards.some(board=>!data.grants?.some(saved=>saved.principalId===client.principalId&&saved.boardId===board.boardId&&saved.role===board.role&&confirmsLimits(saved,board,true))))
         throw new Error("Unable to confirm agent authorization.");
     }
   }
   if(operation.path==="/api/v2/admin/oauth-clients/delete"){
     const sent=JSON.parse(operation.input) as {clientId:string};
     const data=result.data as {security?:{deletedClientId?:string}};
     if(result.outcome!=="success"||data.security?.deletedClientId!==sent.clientId)
       throw new Error("Unable to confirm client deletion.");
   }
   if(operation.path==="/api/v2/behavior"){
     const sent=JSON.parse(operation.input) as {mode:string;hours:number|null};
     const behavior=(result.data as {behavior?:{mode:string;hours:number|null;revision:unknown}})?.behavior;
     if(result.outcome!=="success"||!behavior?.revision||behavior.mode!==sent.mode||behavior.hours!==sent.hours)
       throw new Error("Unable to confirm behavior change.");
   }
     if(operation.path==="/api/v2/agents/access"){
       const sent=JSON.parse(operation.input) as {clientId:string;boards:({boardId:string;role:number}&Limits)[]};
       const data=result.data as {security?:{client?:{id:string;principalId:string;ownerId:string;preauthorized:boolean;administration:unknown}};
         grants?:AgentGrant[]};
       const client=data.security?.client;
       if(result.outcome!=="success"||!client||client.id!==sent.clientId||client.ownerId!==principalId.current||!client.preauthorized||
         !client.principalId||!client.administration||data.grants?.length!==sent.boards.length||
         sent.boards.some(board=>!data.grants?.some(saved=>saved.principalId===client.principalId&&saved.boardId===board.boardId&&saved.role===board.role&&confirmsLimits(saved,board,false))))
         throw new Error("Unable to confirm agent access.");
     }
   pending.current=null;
   return result;
 }
 async function mutate<T={card:Card}>(path:string,body:object,start=disconnects.current,recoveryRequest?:Recovery,ifMatch=recoveryRequest?.ifMatch){
 requireConnection(start);
 const input=JSON.stringify(body);
 if(pending.current&&(pending.current.path!==path||pending.current.input!==input||pending.current.ifMatch!==ifMatch))throw new ActionWarning("A previous save has an unknown result. Retry its unchanged draft or check the saved board before making another change.");
 if(!pending.current){
 let context:{operationContext:string};
 try{context=await request<{operationContext:string}>("/api/v2/operation-contexts",jsonPost("{}"));}
 catch(e){
   if(e instanceof RequestError&&e.status<500)throw e;
   throw new ActionWarning("Could not prepare the save. This change was not sent. Please try again.");
 }
 requireConnection(start);
 pending.current={path,input,ifMatch,recovery:recoveryRequest,body:JSON.stringify({...body,...context,operationNonce:crypto.randomUUID().replaceAll("-","")})};}
 try{return await sendPending<T>(pending.current);}
 catch(e){if(e instanceof RequestError&&e.status===410){if(pending.current)pending.current.expired=true;throw new ActionWarning("The retry window expired. Check the saved result before discarding this retry.");}
 if(e instanceof RequestError&&e.status<500)pending.current=null;
 if(!(e instanceof RequestError))throw new Error("Connection interrupted. Your draft is kept. Retry it unchanged to check the same save safely.");throw e;}}
 useEffect(()=>{
   setActivity(undefined);
   if(!selected)return;
   const url=`/api/v2/cards/${encodeURIComponent(selected.id)}/activity`;
   let pendingRead:AbortController|undefined;
   async function read(){
     const controller=new AbortController();
     pendingRead=controller;
     try{
       const current=await request<Activity>(url,{signal:controller.signal});
       if(!controller.signal.aborted&&navigator.onLine)setActivity(current);
     }catch{
       if(!controller.signal.aborted)setActivity(null);
     }
   }
   let stop=scheduleRefresh(intervalSeconds,read,{immediate:true});
   function disconnect(){
     stop();
     pendingRead?.abort();
     setActivity(null);
     // The new scheduler can read on reconnect even if the old request hasn't settled.
     stop=scheduleRefresh(intervalSeconds,read);
   }
   window.addEventListener("offline",disconnect);
   return()=>{
     window.removeEventListener("offline",disconnect);
     stop();
     pendingRead?.abort();
   };
 },[selected?.id,selected?.columnId,intervalSeconds,activityVersion]);
 function acceptEdit(saved:Card,original:Card){
   setSelected(tagsDirty?{...saved,tags:original.tags,metadata:original.metadata,metadataIfMatch:original.metadataIfMatch}:saved);
   if(!tagsDirty)setTags(saved.tags.join("\n"));
 }
 function exceedsTagLimits(values:string[]){return values.length>50||values.some(t=>t.length>80);}
 function parseTags(value:string){return value.split(/\r?\n/).map(t=>t.trim()).filter(Boolean);}
 function acceptMetadata(saved:Card,sentTags?:string[]){
   setSelected(old=>old?.id===saved.id?{...old,metadata:saved.metadata,metadataIfMatch:saved.metadataIfMatch,
     tags:sentTags?saved.tags:old.tags}:old);
   if(sentTags)setTags(draft=>JSON.stringify(parseTags(draft))===JSON.stringify(sentTags)?saved.tags.join("\n"):draft);
 }
 const {cardProps,columnProps}=usePriorityDrag(canEditCards&&!busy&&!offline&&!filter.active&&!pending.current,boardId,pages,savePriority,moveByDrop);
 async function moveByDrop(change:StateMove,ifMatch?:string){
   if(busy||!canEditCards||filter.active||pending.current||offline)return;
   setBusy(true);
   try{
     await mutate("/api/v2/cards/move",change,disconnects.current,undefined,ifMatch);
     const name=columns.find(c=>c.id===change.destinationColumnId)?.name;
     if(await refresh(boardId,generation.current))setNotice(`Moved to the bottom of ${name??"the destination state"}.`);
   }catch(e){
     if(e instanceof RequestError&&[404,409,412].includes(e.status)){
       await refresh(boardId,generation.current);
       setNotice(e.message==="ownership_lost"?"A worker has claimed this card. It wasn’t moved.":
         "The card or order changed. Review the board before moving again.","warning");
     }else error(e);
   }finally{setBusy(false);}
 }
 async function savePriority(change:PriorityChange,ifMatch?:string){
   if(busy||!canEditCards)return;
   setBusy(true);
   try{
     const result=await mutate("/api/v2/cards/rank",change,disconnects.current,undefined,ifMatch);
     acceptMetadata(result.data.card);
     if(await refresh(boardId,generation.current))setNotice("Card priority updated.");
   }catch(e){
     if(e instanceof RequestError&&e.status===412){
       if(await refresh(boardId,generation.current))
         setNotice(selected
           ?"Card or priority changed elsewhere. Copy any drafts, then use Reload before retrying."
           :"Priority changed elsewhere. Review the current order before retrying.","warning");
     }else error(e);
   }finally{setBusy(false);}
 }
 const page=selected?pages[selected.columnId]:undefined;
 const index=page?.cards.findIndex(card=>card.id===selected?.id)??-1;
 const previousCard=page?.cards[index-1];
 const nextCard=index<0?undefined:page?.cards[index+1];
 async function rank(before:boolean){
   const anchor=before?previousCard:nextCard;
   if(!selected||busy||offline||!canEditCards||!page||!anchor)return;
   const change=priorityChange(selected,anchor,before,page.orderRevision);
   if(change)await savePriority(change,selected.metadataIfMatch);
 }
 async function move(){if(!selected||!destination||busy||contentReadOnly)return;
 if(title!==selected.title||description!==(selected.description??"")||tags!==selected.tags.join("\n")){setNotice("Save or reconcile your draft before moving this card.","warning");return;}
 const start=disconnects.current;
 setBusy(true);try{requireConnection(start);const [source,target]=await Promise.all([request<Column>(`/api/v2/columns/${encodeURIComponent(selected.columnId)}`),request<Column>(`/api/v2/columns/${encodeURIComponent(destination)}`)]);
 const change=stateMove(selected,boardId,destination,source.order,target.order);
 if(!change)throw new ActionWarning("Reload the card and choose a different state.");
 const result=await mutate("/api/v2/cards/move",change,start,undefined,selected.contentIfMatch);setSelected(result.data.card);setTags(result.data.card.tags.join("\n"));setDestination("");setActivity(undefined);await refresh(boardId,generation.current);setNotice("Card moved.");}catch(e){error(e);}finally{setBusy(false);}}
 const canDelete=!!activity?.contentIfMatch&&canManageDeleted&&canEditCards&&!claimStatus.locked&&!override&&!editingDraft&&!busy&&!offline&&!pending.current;
 async function lifecycleSaved(path:string,card:Card){
   const deleting=path===deletePath;
   if(deleting&&selected?.id===card.id&&!editingDraft){
     setSelected(null);setOverride(null);setActivity(undefined);
     requestAnimationFrame(()=>cog.current?.focus());
   }
   refreshDeleted(v=>v+1);
   const refreshed=await refresh(boardId,generation.current);
   const message=deleting?"Card deleted. Restore it from Deleted cards.":"Card restored at lowest priority.";
   const notify=deletedOpen?notifyRestore:setNotice;
   notify(refreshed?message:message+" Refresh the board to see the change.",refreshed?"success":"warning");
 }
 async function changeDeletion(card:Card,stateId:string,deleting:boolean,ifMatch:string|undefined,formerStateRemoved=false){
   if(!canManageDeleted||!canEditCards||busy||offline||pending.current||(deleting&&(!canDelete||selected?.id!==card.id)))return;
   const notify=deleting?setNotice:notifyRestore;
   const state=columns.find(c=>c.id===stateId);
   const input=state&&lifecycleInput(boardId,card,state,deleting?"delete":"restore",formerStateRemoved);
   if(!state||!input||!ifMatch){notify("Refresh the board and review the card again.","warning");return;}
   const prompt=deleting?`Delete “${card.title}”? You can restore it from Deleted cards.`:
     `Restore “${card.title}” to the bottom of ${state.name} without a claim?`;
   if(!window.confirm(prompt))return;
   const path=deleting?deletePath:restorePath;
   setBusy(true);
   try{
     const result=await mutate(path,input,disconnects.current,undefined,ifMatch);
     await lifecycleSaved(path,result.data.card);
   }catch(e){
     if(e instanceof RequestError&&[404,409,412].includes(e.status)){
       refreshActivity(v=>v+1);refreshDeleted(v=>v+1);
       await refresh(boardId,generation.current);
       notify(deleting?"The card, claim or order changed. Reload the card before deleting.":"The card or destination changed. Review the refreshed list.","warning");
     }else if(pending.current)notify("Change unconfirmed. Retry the original save to check it safely.","warning");
     else notify(e instanceof Error?e.message:"Could not update the card.",failureTone(e));
   }finally{setBusy(false);}
 }
 const lifecyclePending=pending.current?.path===deletePath||pending.current?.path===restorePath;
 const cardRetryBlocked=(lifecyclePending&&(!canEditCards||!canManageDeleted))||!canEditCards&&Boolean(pending.current?.recovery||pending.current?.path.match(/^\/api\/v2\/cards(?:\/|$)/));
 async function retryPending(){const original=pending.current;if(!original||busy||cardRetryBlocked||!navigator.onLine)return;setBusy(true);try{const confirmed=await sendPending<{card:Card;board?:Board}>(original);if(original.path===rotatePath||(original.path===registerClientPath&&JSON.parse(original.input).confidential))return;const sameCreate=original.path==="/api/v2/cards"&&creating&&original.input===JSON.stringify(createInput());
 if(original.path===deletePath||original.path===restorePath){
   await lifecycleSaved(original.path,confirmed.data.card);
   return;
 }
 if(original.recovery){
   await recoverySaved();
   return;
 }
 if(original.path.startsWith("/api/v2/admin/invitations")){
   setNotice("Invitation change confirmed. Open People → Pending Responses to review it.");return;
 }
 if(original.path==="/api/v2/admin/accounts/status"){
   setNotice("Account change confirmed. Reopen All Accounts to review status.");return;
 }
 if(original.path==="/api/v2/grants"||original.path==="/api/v2/admin/members/remove"){
   setNotice("Membership change confirmed. Reopen People to review access.");return;
 }
 if(original.path==="/api/v2/admin/credentials/revoke"){
   setNotice("Credential revocation confirmed. Reopen Confidential clients to review access.");return;
 }
 if(original.path==="/api/v2/agents/access"){
   setNotice("Agent access confirmed. Reopen System settings to review it.");return;
 }
 if(original.path==="/api/v2/behavior"){
   await refresh(boardId,generation.current);
   setNotice("Behavior change confirmed. Reopen settings to review it.");return;
 }
 if(original.path==="/api/v2/admin/oauth-clients/delete"){
   setNotice("Client deletion confirmed. Reopen the client list to review it.");return;
 }
 if(original.path==="/api/v2/admin/agents"||original.path==="/api/v2/admin/agents/status"||original.path===registerClientPath||original.path.startsWith("/api/v2/admin/oauth-clients/")){
   setNotice("Agent change confirmed. Reopen Board setup to review registrations.");return;
 }
 if(confirmed.data.board){
   if(original.path==="/api/v2/boards"){
     if(original.input===JSON.stringify({name:boardName.trim()}))createdBoard(confirmed.data.board);
     else{rememberBoard(confirmed.data.board);setNotice("Board created. Your newer board name is kept.");}
     return;
   }
   rememberBoard(confirmed.data.board);
 }
 if((original.path==="/api/v2/cards/tags"||original.path==="/api/v2/cards/rank")&&selected?.id===confirmed.data.card.id){
   const sent=JSON.parse(original.input);
   if(sameRevision(selected.metadata,sent.expectedMetadata))acceptMetadata(confirmed.data.card,sent.tags);
   if(await refresh(boardId,generation.current))setNotice("Original save confirmed. Any newer edits are still in the editor.");
   return;
 }
 if(original.path==="/api/v2/cards/edit"&&selected?.id===confirmed.data.card.id){
   const saved=confirmed.data.card;
   const sent=JSON.parse(original.input);
   acceptEdit(saved,selected);
   if(title===sent.title)setTitle(saved.title);
   if(description===sent.description)setDescription(saved.description??"");
   if(sent.overrideReason){
     setOverride(null);
     setActivity(undefined);
     refreshActivity(n=>n+1);
   }
   if(await refresh(boardId,generation.current))
     setNotice(tagsDirty?"Original save confirmed. Review your unsaved tags and save again.":"Original save confirmed. Any newer edits are still in the editor.");
   return;
 }
 if(sameCreate)finishCreate(confirmed.data.card);
 await refresh(boardId,generation.current);
 setNotice(sameCreate?"Card created.":"The original save is confirmed. Your current draft is kept; load the current card before editing further.");}catch(e){if(e instanceof RequestError&&e.status===410){original.expired=true;notifyRetry("The retry window expired. Refresh and check the saved cards before discarding this retry.","warning");}else{if(e instanceof RequestError&&e.status<500)pending.current=null;
 if(lifecyclePending&&deletedOpen){refreshDeleted(v=>v+1);notifyRestore("Retry failed. Review the deleted cards and current board.",failureTone(e));}else error(e);}}finally{setBusy(false);}}
 async function recoverySaved(){
   setOverride(null);
   setActivity(undefined);
   refreshActivity(n=>n+1);
   if(await refresh(boardId,generation.current))setNotice("Claim recovered. Card content and priority are unchanged.");
 }
 const tagsOnly=contentDirty&&tagsDirty&&contentReadOnly&&!override;
 const saveContent=!tagsOnly&&(contentDirty||Boolean(override));
 const canSave=canEditCards&&!busy&&!offline&&!pending.current&&!recovery&&(saveContent||tagsDirty)&&
   (!saveContent||Boolean(title.trim())&&(override?overrideReady&&Boolean(override.reason.trim()):!contentReadOnly));
 async function save(){
   if(!selected||busy||offline||!canEditCards||pending.current)return;
   if(recovery?(!overrideReady||!override?.reason.trim()):!canSave)return;
   const original=selected,start=disconnects.current;
   const sent=parseTags(tags);
   if(!recovery&&tagsDirty&&exceedsTagLimits(sent)){
     setNotice("Use up to 50 tags, each up to 80 characters.","warning");return;
   }
   let contentSaved=false;
   setBusy(true);
   try{
     if(saveContent){
       const input={cardId:original.id,title,description,expectedContent:original.contentState};
       if(override){
         requireConnection(start);
         let fresh:Activity;
         try{
           fresh=await request<Activity>(`/api/v2/cards/${encodeURIComponent(original.id)}/activity`);
         }catch(e){
           setActivity(null);
           if(e instanceof RequestError&&e.status===401)throw e;
           throw new ActionWarning("Could not verify ownership. No changes were sent. Your draft is kept.");
         }
         requireConnection(start);
         setActivity(fresh);
         const checked=reviewableClaim(fresh,original.id);
         if(!checked||!sameRevision(checked.lease,override.lease)||!sameRevision(checked.content,original.contentState)){
           setNotice("Ownership or content changed. Review the card again. Your edits are kept.","warning");
           return;
         }
         if(recovery){
           if(!sameRecovery(recovery,checked.recovery))
             throw new ActionWarning("Recovery details changed. Review the claim again.");
           if(!window.confirm(`Release “${original.title}” from ${checked.owner}? Another worker can claim it. No card edits will be saved.`))return;
           await mutate(`/api/v2/admin/claims/${encodeURIComponent(recovery.claimId)}/recover`,
             {reason:override.reason.trim()},start,recovery);
           await recoverySaved();
           return;
         }
         if(!window.confirm(`End the claim held by ${checked.owner} and save changes to “${original.title}”? The reason will appear in card history.`))return;
       }
       const result=await mutate("/api/v2/cards/edit",override?
         {...input,overrideReason:override.reason.trim(),expectedLease:override.lease}:input,start,undefined,original.contentIfMatch);
       const saved=result.data.card;
       acceptEdit(saved,original);
       setTitle(saved.title);
       setDescription(saved.description??"");
       if(override){
         setOverride(null);
         setActivity(undefined);
         refreshActivity(n=>n+1);
       }
       contentSaved=true;
     }
     if(tagsDirty){
       const result=await mutate("/api/v2/cards/tags",{cardId:original.id,tags:sent,expectedMetadata:original.metadata},
         start,undefined,original.metadataIfMatch);
       acceptMetadata(result.data.card,sent);
     }
     if(await refresh(boardId,generation.current))setNotice(tagsOnly?"Tags saved. Your text draft is still unsaved.":override?"Claim ended and card saved.":"Card saved.");
   }catch(e){
     if(contentSaved){
       if(e instanceof RequestError&&e.status===401)setAuthenticated(false);
       const reason=pending.current?"Tag save unconfirmed. Retry the original save.":e instanceof RequestError&&e.status===412?
         "Tags changed elsewhere. Your draft is kept. Review before retrying.":"Tags not saved. Your draft is kept.";
       await refresh(boardId,generation.current,true);
       setNotice((override?"Claim ended and text saved. ":"Text saved. ")+reason,"warning");
     }else if(e instanceof RequestError&&(e.status===412||(recovery&&e.status===409))){
       setActivity(undefined);
       refreshActivity(n=>n+1);
       setNotice("This card or claim changed. Your draft is kept. Review the current card before trying again.","warning");
     }else error(e);
   }finally{setBusy(false);}
 }
 function finishCreate(card:Card){
   resetCreate();
   if(!editingDraft){lastCard.current=plus.current;showCard(card);}
 }
 function createInput(){
   return {boardId,columnId:createColumn,title:createTitle,description:createDescription||null,
     tags:createTags.split(/\r?\n/).map(t=>t.trim()).filter(Boolean)};
 }
 async function create(){
   if(busy||offline||!canEditCards)return;
   const input=createInput();
   if(exceedsTagLimits(input.tags)){
     setNotice("Use up to 50 tags, each up to 80 characters.","warning");return;
   }
   setBusy(true);
   try{
     const result=await mutate("/api/v2/cards",input);
     finishCreate(result.data.card);
     await refresh(boardId,generation.current);
     setNotice(editingDraft?"Card created. Your other card draft is still open.":"Card created.");
   }catch(e){error(e);}finally{setBusy(false);}
 }
 const notifyRetry=deletedOpen&&lifecyclePending?notifyRestore:setNotice;
 const retryControls=<>
 {pending.current&&!pending.current.expired&&!cardRetryBlocked&&<button disabled={busy||offline} onClick={()=>void retryPending()}>Retry original save</button>}
 {pending.current&&(pending.current.expired||cardRetryBlocked)&&<section className="editor">
   <h2>Check unresolved save</h2>
   <p>{cardRetryBlocked?"Read-only access prevents retrying this save. ":""}{pending.current.path===rotatePath||pending.current.path===registerClientPath?"The operation may have succeeded. Review the client and credential IDs before trying again. An expired secret cannot be retrieved.":"The previous save may have committed. Check the saved result before starting another operation."}</p>
   {pending.current.path===registerClientPath&&<p>Client ID <code>{JSON.parse(pending.current.input).clientId}</code>. Check its status at <code>{registerClientPath}/{encodeURIComponent(JSON.parse(pending.current.input).clientId)}</code>.</p>}
   <button disabled={busy} onClick={async()=>{
     setBusy(true);
     try{
       if(pending.current?.path==="/api/v2/behavior"){
         const original=pending.current,scope=JSON.parse(original.input).boardId as string|null;
         const path=scope?`/api/v2/boards/${encodeURIComponent(scope)}/behavior`:"/api/v2/admin/behavior";
         const current=await request<{setting:{mode:string;hours:number|null};effectiveHours:number|null;source:string}>(path);
         if(pending.current===original)original.reviewed=true;
         notifyRetry(`Saved behavior: ${current.setting.mode}${current.setting.hours===null?"":` (${current.setting.hours} hours)`}. Effective: ${current.effectiveHours===null?"disabled":`${current.effectiveHours} hours`} (${current.source}).`,"warning");
         return;
       }
       if(await refresh(boardId,generation.current)){
         if(pending.current)pending.current.reviewed=true;
         if(lifecyclePending)refreshDeleted(v=>v+1);
         notifyRetry("Board refreshed. Check whether the previous save committed before discarding the retry.","warning");
       }
     }catch(e){error(e);}finally{setBusy(false);}
   }}>{pending.current.path==="/api/v2/behavior"?"Refresh saved behavior":pending.current.path===rotatePath||pending.current.path===registerClientPath?"Refresh board":"Refresh saved cards"}</button>
   {pending.current.reviewed&&<button disabled={busy} onClick={()=>{
     if(window.confirm("Have you checked whether the previous save committed? Discard this retry only after checking the saved result.")){
       pending.current=null;
       notifyRetry("Retry discarded after reconciliation. Your draft is kept.");
     }
   }}>{pending.current.expired?"Discard expired retry after checking":"Discard retry after checking"}</button>}
 </section>}
 </>;
 const boardNotice=<Notice {...notice} progress={busy?"Working…":refreshing?"Refreshing board…":undefined} onDismiss={()=>setNotice("")}/>;
 const feedback=<>
   {offlineWarning&&<p className="offline-status" role="status">Connection interrupted. The board may be out of date. Your drafts are kept.</p>}
   {creating||selected?boardNotice:<div className="board-notices">
     {boardNotice}
     <Notice {...filter.notice} onDismiss={filter.dismiss} onFocusChange={filter.setFocused}/>
   </div>}
 </>;
 return <main>{issuance.dialog}
 {!(creating||selected)&&entryState==="signed-in"&&feedback}
 {entryState==="loading"?<section className="entry-state" aria-live="polite"><h1>PersonalTaskBoard</h1><p>Loading…</p></section>:
 entryState==="signed-out"?<section className="welcome entry-state"><h1>PersonalTaskBoard</h1><h2>{linkedBoard()?"Sign in to open this board":"Your board starts here"}</h2><p>{linkedBoard()?"Sign in with Google, then return to this board.":"Sign in to see the boards shared with you."}</p><a className="button" href={`/auth/login?returnUrl=${encodeURIComponent(canonicalBoardReturnUrl())}`}>Sign in with Google</a></section>:
 entryState==="access-needed"?<section className="welcome entry-state"><h1>PersonalTaskBoard</h1><h2>Board access needed</h2>{accountLabel&&<p>Signed in as <strong>{accountLabel}</strong>.</p>}<p>You do not have access to this board, or this board is unavailable.</p><a className="button" href="/">Back to my boards</a></section>:
 entryState==="service-failure"?<section className="welcome entry-state"><h1>PersonalTaskBoard</h1><h2>Board temporarily unavailable</h2><p>A connection or service issue prevented this page from loading.</p><button type="button" className="primary" onClick={()=>location.reload()}>Retry</button></section>:<>
 {!selected&&retryControls}
 <nav aria-label="Board navigation"><h1><Icon name="board"/>PersonalTaskBoard</h1><label className="picker"><select aria-label="Board" disabled={busy||pending.current!==null} value={boardId} onChange={e=>{
   if(e.target.value==="new-board"){setBoardError("");e.target.value=boardId;newBoard.current?.showModal();return;}
   if(hasDraft&&!window.confirm("Discard your unsaved changes?"))return;setBoardId(e.target.value);}}>
 {!boardId&&<option value="">Choose a board</option>}
 {canCreateBoard&&<option value="new-board">＋ New board…</option>}
 {boards.map(b=><option key={b.id} value={b.id}>{b.name}</option>)}</select></label>
 {boardCursor&&<button onClick={async()=>{try{const next=await request<{boards:Board[];nextCursor:string|null}>(`/api/v2/boards?cursor=${encodeURIComponent(boardCursor)}`);setBoards(b=>[...b,...next.boards.filter(item=>!b.some(old=>old.id===item.id))]);setBoardCursor(next.nextCursor);}catch(e){error(e);}}}>More boards</button>}
 {boardId&&<SearchPanel filter={filter}/>}
 {boardId&&<button className="done-toggle" aria-pressed={includeInactiveDone} title="Include inactive Done" aria-label="Include inactive Done" disabled={busy} onClick={()=>setIncludeInactiveDone(!includeInactiveDone)}><Icon name={includeInactiveDone?"eye":"eyeOff"}/>{toolbarLabels&&"Inactive Done"}</button>}
 {(edges.left||edges.right)&&<div className="arrows">{([-1,1] as const).map(dir=>{
     const label=dir<0?"Previous columns":"Next columns";
     return <button disabled={dir<0?!edges.left:!edges.right} key={dir} title={label} aria-label={label} onClick={()=>{
       const el=lanes.current;if(el)el.scrollBy({left:dir*Math.max(1,el.clientWidth-48)});
     }}><Icon name={dir<0?"left":"right"}/></button>;
   })}</div>}
 {boardId&&<button aria-pressed={sound.enabled} title={sound.enabled?"Mute move sounds":"Enable move sounds"} aria-label={sound.enabled?"Mute move sounds":"Enable move sounds"} onClick={()=>void sound.toggle()}><Icon name={sound.enabled?"volume":"volumeOff"}/>{toolbarLabels&&"Move sounds"}</button>}
 {boardId&&<button title="Refresh" aria-label="Refresh" aria-busy={refreshing} disabled={busy||refreshing} onClick={()=>void manualRefresh()}><Icon name="refresh"/>{toolbarLabels&&"Refresh"}</button>}
{boardId&&canManageDeleted&&<button aria-haspopup="dialog" aria-expanded={deletedOpen} title="Deleted cards" aria-label="Deleted cards" disabled={busy} onClick={()=>{notifyRestore("");setDeletedOpen(true);}}><Icon name="trash"/>{toolbarLabels&&"Deleted cards"}</button>}
{boardId?<button ref={cog} aria-haspopup="dialog" aria-expanded={setupOpen} aria-controls={setupOpen?"board-setup":undefined} title="Board setup" aria-label="Board setup" disabled={busy} onClick={()=>{notifyRestore("");setSetupOpen(true);}}><Icon name="boardSetup"/>{toolbarLabels&&"Setup"}</button>:canCreateBoard?<a href="/setup">Create initial board</a>:null}
 <button aria-haspopup="dialog" aria-expanded={systemOpen} title="System settings" aria-label="System settings" disabled={busy} onClick={()=>setSystemOpen(true)}><Icon name="settings"/>{toolbarLabels&&"System"}</button></nav>
 {sound.status&&<p role="status">{sound.status}</p>}
 {canCreateBoard&&<dialog className="new-board" ref={newBoard} aria-labelledby="new-board-heading" onCancel={e=>{if(busy)e.preventDefault();}}>
   <form className="editor" onSubmit={e=>{e.preventDefault();void createBoard();}}>
     <h2 id="new-board-heading">New board</h2>
     <label>Board name<input autoFocus required maxLength={200} value={boardName} disabled={busy} onChange={e=>setBoardName(e.target.value)}/></label>
     <p>Starts with Ready, Doing and Done. Only administrators have access until you share it.</p>
     <Notice {...boardError} onDismiss={()=>setBoardError("")}/>
     <div><button type="button" disabled={busy} onClick={()=>newBoard.current?.close()}>Cancel</button>
     <button className="primary" disabled={busy||!boardName.trim()}><Icon name="plus"/>Create board</button></div>
   </form>
 </dialog>}
 {deletedOpen&&boardId&&canManageDeleted&&
   <DeletedCards key={boardId} busy={busy} onClose={()=>setDeletedOpen(false)} boardId={boardId} principalId={principalId.current} columns={columns} version={deletedVersion}
     locked={busy||offline||!!pending.current||!canEditCards||!canManageDeleted}
     restore={({card,formerStateRemoved,contentIfMatch},id)=>changeDeletion(card,id,false,contentIfMatch,formerStateRemoved)}>
   {lifecyclePending&&retryControls}
   <Notice {...restoreNotice} onDismiss={()=>notifyRestore("")}/>
 </DeletedCards>}
 {setupOpen&&boardId&&<BoardSetup sound={sound} colors={colors} intervalSeconds={intervalSeconds} onIntervalChange={setIntervalSeconds} onBoard={board=>{++readSequence.current;rememberBoard(board);}} toolbarLabels={toolbarLabels} onToolbarLabels={changeToolbarLabels} key={`setup:${boardId}`} boardId={boardId} disabled={busy} mutate={async(path,body,ifMatch)=>{setBusy(true);try{return await mutate(path,body,disconnects.current,undefined,ifMatch);}catch(e){error(e);throw e;}finally{setBusy(false);}}} onChanged={()=>refresh(boardId,generation.current)} onClose={()=>{setSetupOpen(false);if(!creating)cog.current?.focus();}}/>}
 {systemOpen&&<SystemSettings admin={canCreateBoard} disabled={busy} currentBoardId={boardId} showLabels={toolbarLabels} onShowLabels={changeToolbarLabels} pending={pending.current?.path==="/api/v2/admin/oauth-clients/provision"&&JSON.parse(pending.current.input).preauthorized?JSON.parse(pending.current.input):undefined}
   accessPending={pending.current?.path==="/api/v2/agents/access"?JSON.parse(pending.current.input):undefined}
   mutate={async(path,body,ifMatch)=>{setBusy(true);try{return await mutate(path,body,disconnects.current,undefined,ifMatch);}catch(e){error(e);throw e;}finally{setBusy(false);}}} onClose={()=>setSystemOpen(false)}/>}
 {!boards.length&&<p>No boards are shared with you yet.</p>}
 {creating&&<CardDialog label="New card" busy={busy} onClose={cancelCreate}>
 <form id="new-card" aria-label="New card" className="editor composer" onSubmit={e=>{e.preventDefault();void create();}}><div className="detail-head"><h2>New card</h2>
 <button type="button" aria-label="Board setup" title="Board setup" aria-haspopup="dialog" disabled={busy} onClick={()=>{notifyRestore("");setSetupOpen(true);}}><Icon name="boardSetup"/></button></div>{!canEditCards&&<p role="status">Read-only access. Copy your draft before closing.</p>}<label>Title (required)<input aria-label="Title (required)" data-initial-focus ref={createField} disabled={busy} readOnly={!canEditCards} value={createTitle} onChange={e=>setCreateTitle(e.target.value)} required maxLength={200}/></label><label>Description<textarea disabled={busy} readOnly={!canEditCards} value={createDescription} onChange={e=>setCreateDescription(e.target.value)} rows={4} maxLength={10000}/></label>
 <label>Routing tags (one per line)<textarea disabled={busy} readOnly={!canEditCards} value={createTags} onChange={e=>setCreateTags(e.target.value)} rows={3}/></label>
 <label>State<select disabled={busy||!canEditCards} value={createColumn} onChange={e=>setCreateColumn(e.target.value)}><option value="">Choose a state</option>{columns.map(c=><option key={c.id} value={c.id}>{c.name}</option>)}</select></label><div className="create-actions"><button disabled={busy||offline||!canEditCards||!createColumn||!createTitle.trim()} className="primary"><Icon name="check"/>Create card</button><button title="Cancel" aria-label="Cancel" type="button" disabled={busy} onClick={cancelCreate}><Icon name="close"/>Cancel</button></div></form>{feedback}</CardDialog>}
 <div className="workspace"><div ref={lanes} className="board" aria-label="Board columns">{columns.map(column=>{
 const cards=filter.active?(filter.groups.get(column.id)??[]):pages[column.id]?.cards??[];
 return <section {...columnProps(column.id)} className="column" key={column.id} aria-label={column.name}><h2>{colors.values.has(column.id)&&<Accent name={colors.values.get(column.id)}/>}<strong>{column.name}</strong><span>{cards.length}</span>
 {canEditCards&&column.id===createLane?.id&&<button ref={plus} aria-haspopup="dialog" className="add-card" aria-controls={creating?"new-card":undefined} title="New card" aria-label={creating?"New card draft":"New card"} aria-expanded={creating} disabled={busy} onClick={()=>{
   if(creating){createField.current?.focus();return;}
   setCreateColumn(column.id);setCreating(true);
 }}><Icon name={creating?"edit":"plus"}/></button>}</h2>{!filter.active&&Boolean(pages[column.id]?.hiddenCount)&&<p className="search-hint">{pages[column.id].hiddenCount} inactive Done cards{includeInactiveDone?" included":" hidden"}</p>}<div className="cards">{cards.map(card=><button {...cardProps(card)} disabled={busy||(filter.active&&!filter.settled)} aria-haspopup="dialog" className="card" key={card.id} onClick={event=>open(card,event.currentTarget)} aria-pressed={selected?.id===card.id}>{selected?.id===card.id&&<Icon name="check"/>}<strong>{card.title}</strong>{card.description&&<p>{card.description.slice(0,160)}</p>}<div className="tags">{card.tags.map(t=><span key={t}>{t}</span>)}</div></button>)}{!filter.active&&pages[column.id]?.nextCursor&&<button disabled={busy} onClick={()=>void loadMore(column)}>Load more</button>}{cards.length===0&&<p className="empty">{filter.active?"—":"No cards here."}</p>}</div></section>})}</div>
 {selected&&<CardDialog label="Card details" busy={busy} onClose={closeDetails}><section className="editor details" aria-label="Card details"><div className="detail-head"><h2 data-initial-focus tabIndex={-1} ref={details}>Card details</h2><CardHistory key={selected.id} cardId={selected.id} title={selected.title} principalId={principalId.current}/><button aria-label="Close card details" title="Close card details" disabled={busy} onClick={closeDetails}><Icon name="close"/></button></div><p className="ownership" role="status">{overrideReady?`${recovery?"Reviewing claim recovery":"Editing under Admin override"} · ${currentClaim?.owner}`:claimStatus.message}</p>
 {retryControls}
 {review?.recovery&&!override&&<button type="button" disabled={busy||!currentClaim||!!pending.current}
   onClick={()=>setOverride({lease:review.lease,reason:"",recovery:review.recovery})}>Recover claim…</button>}
 {review&&!override&&<button type="button" disabled={busy||!currentClaim||!!pending.current}
   onClick={()=>setOverride({lease:review.lease,reason:""})}>Override claim…</button>}
 {review&&!currentClaim&&<p>The saved content changed. Copy any drafts and reload the card before overriding.</p>}
 {override&&<section className="claim-override" aria-label={recovery?"Claim recovery":"Admin override"}>
   <strong>{recovery?"Claim recovery":"Admin override"}</strong>
   <p>{overrideReady?recovery?"Release the claim in place without editing the card or assigning a new worker. The reason appears in history.":"Saving ends the worker’s claim. Your reason will be visible in card history.":"The reviewed claim is no longer confirmed. Cancel to review current ownership. Your card edits will be kept."}</p>
   <label>{recovery?"Reason for recovery":"Reason for override"}<textarea autoFocus disabled={busy||!overrideReady||!!pending.current} required maxLength={10000} rows={2}
     value={override.reason} onChange={e=>setOverride({...override,reason:e.target.value})}/></label>
   {recovery&&<button type="button" className="end-claim" disabled={busy||!overrideReady||!override.reason.trim()||!!pending.current} onClick={()=>void save()}>Release claim</button>}
   <button type="button" disabled={busy||!!pending.current} onClick={()=>{setOverride(null);details.current?.focus();}}>{recovery?"Cancel recovery":"Cancel override"}</button>
 </section>}{!canEditCards&&<p role="status">{editingDraft?"Read-only access. Copy your edits before closing.":"Read-only access"}</p>}
 <form id="card-fields" onSubmit={e=>{e.preventDefault();void save();}}><label>Title<input disabled={busy} readOnly={override?!!recovery||!overrideReady:contentReadOnly} value={title} onChange={e=>setTitle(e.target.value)} required maxLength={200}/></label><label>Description<textarea disabled={busy} readOnly={override?!!recovery||!overrideReady:contentReadOnly} value={description} onChange={e=>setDescription(e.target.value)} rows={3}/></label>
 <label>Routing tags (one per line)<textarea disabled={busy} readOnly={!canEditCards||!!recovery} value={tags} onChange={e=>setTags(e.target.value)} rows={3}/></label>
 </form>
 {canEditCards&&<><div className="priority" aria-label="Card priority"><strong>Priority</strong><button title="Move up in priority" aria-label="Move up in priority" disabled={busy||offline||!previousCard} onClick={()=>void rank(true)}><Icon name="up"/></button><button title="Move down in priority" aria-label="Move down in priority" disabled={busy||offline||!nextCard} onClick={()=>void rank(false)}><Icon name="down"/></button></div><form onSubmit={e=>{e.preventDefault();void move();}}><label>Move to state<select disabled={busy||!!override||contentReadOnly} value={destination} onChange={e=>setDestination(e.target.value)}><option value="">Choose a destination</option>{columns.filter(c=>c.id!==selected.columnId).map(c=><option key={c.id} value={c.id}>{c.name}</option>)}</select></label><button disabled={busy||!!override||editingDraft||!destination||contentReadOnly}><Icon name="move"/>Move</button></form>{editingDraft&&<p>Save your edits before moving this card.</p>}</>}
 <div className="card-actions">
 {canManageDeleted&&canEditCards&&!override&&<button type="button" className="delete-card" disabled={!canDelete}
   onClick={()=>void changeDeletion(selected,selected.columnId,true,activity?.contentIfMatch)}><Icon name="trash"/>Delete card</button>}
 <button title="Load current card" aria-label="Reload current card" type="button" disabled={busy||offline||!!override||pending.current!==null} onClick={async()=>{setBusy(true);const epoch=generation.current;try{const current=await request<Card>(`/api/v2/cards/${encodeURIComponent(selected.id)}`);if(epoch!==generation.current)return;if(window.confirm("Replace your draft with the current saved card?")){setSelected(current);setTitle(current.title);setDescription(current.description??"");setTags(current.tags.join("\n"));setNotice("Current card loaded.");}}catch(e){error(e);}finally{setBusy(false);}}}><Icon name="refresh"/>Reload</button>
 {canEditCards&&!recovery&&<button form="card-fields" type="submit" className={override?"end-claim":"primary"} disabled={!canSave}>
   {override?"End claim and save":tagsOnly?"Save tags":"Save changes"}
 </button>}
 </div>
 </section>{feedback}</CardDialog>}
 </div></>}
 </main>;
}
const invitation=readInvitation();
createRoot(document.getElementById("root")!).render(invitation?<InvitationLanding token={invitation}/>:<App/>);
