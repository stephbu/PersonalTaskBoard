export class RequestError extends Error {constructor(public status:number,message:string){super(message);}}
export async function request<T>(path:string,init?:RequestInit):Promise<T>{
 const response=await fetch(path,{credentials:"same-origin",...init});
 if(!response.ok){let outcome="";try{outcome=(await response.json()).outcome??"";}catch{}
 throw new RequestError(response.status,outcome||`Request failed (${response.status}).`);}
 return response.json();
}
