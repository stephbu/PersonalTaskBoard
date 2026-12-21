import {test} from "node:test";
import assert from "node:assert/strict";
import {palette,ink,accentKey,readAccents} from "../../Kanban.Web/accents.ts";

test("column accents use 25 distinct colors with contrast against the header and white selection mark",()=>{
 const luminance=hex=>hex.match(/../g).reduce((sum,pair,i)=>{
   const c=parseInt(pair,16)/255;
   return sum+[.2126,.7152,.0722][i]*(c<=.04045?c/12.92:((c+.055)/1.055)**2.4);
 },0);
 assert.equal(palette.length,25);
 assert.equal(new Set(palette.map(([name])=>ink(name))).size,25);
 for(const [name,hex] of palette){
   assert.equal(ink(name),"#"+hex);
   for(const background of ["e9efeb","ffffff"])
     assert.ok((luminance(background)+.05)/(luminance(hex)+.05)>=3);
 }
});

test("colors are scoped by account and board and ignore unrecognized stored data",()=>{
 assert.notEqual(accentKey("a","b"),accentKey("a","c"));
 assert.notEqual(accentKey("a","b"),accentKey("c","b"));
 assert.equal(accentKey("","b"),"");
 for(const raw of [null,"{","null","{}"])assert.equal(readAccents(raw).size,0);
 assert.deepEqual([...readAccents('{"c1":"Jade","c2":"red","c3":4}')],[["c1","Jade"]]);
 assert.equal(ink("red"),undefined);
});

test("the interactive documentation shows the shipped palette in order",async()=>{
 const {readFile}=await import("node:fs/promises");
 const preview=await readFile(new URL("../../../docs/column-accents.html",import.meta.url),"utf8");
 const entries=[...preview.matchAll(/\['([^']+)','([A-F0-9]{6})'\]/g)].map(([,name,hex])=>[name,hex]);
 assert.deepEqual(entries,palette);
});
