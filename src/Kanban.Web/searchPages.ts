export type SearchPage<T>={cards:T[];nextCursor:string|null};

// A continuation belongs to one search snapshot. Never merge pages across snapshots.
export async function readSearchPages<T>(target:number,load:(cursor:string|null)=>Promise<SearchPage<T>>){
 for(let attempt=0;;attempt++){
   const cards:T[]=[];
   let cursor:string|null=null;
   try{
     do{
       const part=await load(cursor);
       cards.push(...part.cards);
       cursor=part.nextCursor;
     }while(cursor&&cards.length<target);
     return {cards,nextCursor:cursor,restarted:attempt>0};
   }catch(error){
     if(attempt>0||!cursor||!(error instanceof Error&&"status" in error&&error.status===409))throw error;
   }
 }
}
