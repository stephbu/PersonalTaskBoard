type Snapshot={id:string;boardId:string;columnId:string;contentState:unknown;metadata:unknown};
type State={id:string;order:unknown};
export const deletePath="/api/v1/admin/cards/delete";
export const restorePath="/api/v1/admin/cards/restore";

export function lifecycleInput(boardId:string,card:Snapshot,state:State,action:"delete"|"restore",formerStateRemoved=false){
 if(card.boardId!==boardId||!state.id||state.order==null||card.contentState==null||card.metadata==null)return null;
 if(card.columnId!==state.id&&(action==="delete"||!formerStateRemoved))return null;
 return {cardId:card.id,expectedContent:card.contentState,expectedMetadata:card.metadata,expectedOrder:state.order,
   ...(action==="restore"?{destinationColumnId:state.id}:{})};
}
