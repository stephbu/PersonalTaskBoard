type RankedCard={id:string;columnId:string;boardId:string;metadata:unknown};

export function priorityChange(card:RankedCard,anchor:RankedCard,before:boolean,order:unknown){
 if(card.id===anchor.id||card.boardId!==anchor.boardId||card.columnId!==anchor.columnId||
    order==null||card.metadata==null)return null;
 return {cardId:card.id,anchorId:anchor.id,before,expectedMetadata:card.metadata,expectedOrder:order};
}
export type PriorityChange=NonNullable<ReturnType<typeof priorityChange>>;

type MoveSource=Pick<RankedCard,"id"|"columnId"|"boardId">&{contentState:unknown};
export function stateMove(card:MoveSource,boardId:string,destinationColumnId:string,sourceOrder:unknown,destinationOrder:unknown){
 if(!destinationColumnId||card.boardId!==boardId||card.columnId===destinationColumnId||
    card.contentState==null||sourceOrder==null||destinationOrder==null)return null;
 return {cardId:card.id,destinationColumnId,expectedContent:card.contentState,
   expectedSourceOrder:sourceOrder,expectedDestinationOrder:destinationOrder};
}
export type StateMove=NonNullable<ReturnType<typeof stateMove>>;
