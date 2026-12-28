import {useNotice} from "./Notice";

export async function copyField(field:HTMLInputElement|HTMLTextAreaElement|null,label:string,notify:ReturnType<typeof useNotice>[1]){
 if(!field)return;
 try{await navigator.clipboard.writeText(field.value);notify(label+" copied.");}
 catch{field.focus();field.select();notify("Copy unavailable. Copy the selected text manually.","warning");}
}
