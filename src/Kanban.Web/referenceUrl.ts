// Parse again at the browser boundary. Display the same canonical URL that will open.
export function referenceUrl(value:string):string|null{
 if(typeof value!=="string"||value.length>2048||!/^https?:\/\/[^/]/i.test(value)||/[\s\\\u0000-\u001f\u007f]/.test(value))return null;
 try{
   const url=new URL(value);
   return url.username||url.password?null:url.href;
 }catch{return null;}
}
