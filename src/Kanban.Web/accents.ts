export const palette=[
 ['Graphite','46545B'],['Slate','607280'],['Pewter','697472'],['Stone','776D65'],['Umber','715547'],
 ['Navy','355377'],['Denim','496FA0'],['Lake','357892'],['Petrol','286A77'],['Teal','21796F'],
 ['Pine','295C48'],['Jade','357857'],['Sage','58795D'],['Moss','677747'],['Olive','72713B'],
 ['Indigo','535E99'],['Iris','7065A0'],['Heather','82659A'],['Plum','81547B'],['Mulberry','824C66'],
 ['Rosewood','905465'],['Clay','9B5950'],['Copper','985D39'],['Ochre','88662C'],['Bronze','776137']
] as const;

export type Accents=Map<string,string>;
export function accentKey(principal:string,board:string){
 return principal&&board?"ptb.accents.v1:"+JSON.stringify([principal,board]):"";
}
export function readAccents(raw:string|null):Accents{
 const result:Accents=new Map();
 try{
   for(const [id,name] of Object.entries(JSON.parse(raw??"{}"))){
     const match=palette.find(([label])=>label===name);
     if(match)result.set(id,match[0]);
   }
 }catch{/* Ignore malformed browser preferences. */}
 return result;
}
export function ink(name?:string){
 const match=palette.find(([label])=>label===name);
 return match?"#"+match[1]:undefined;
}
