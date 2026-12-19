type RankedCard={id:string;columnId:string;boardId:string;metadata:unknown};

export function priorityChange(card:RankedCard,anchor:RankedCard,before:boolean,order:unknown){
 if(card.id===anchor.id||card.boardId!==anchor.boardId||card.columnId!==anchor.columnId||
    order==null||card.metadata==null)return null;
 return {cardId:card.id,anchorId:anchor.id,before,expectedMetadata:card.metadata,expectedOrder:order};
}
export type PriorityChange=NonNullable<ReturnType<typeof priorityChange>>;
