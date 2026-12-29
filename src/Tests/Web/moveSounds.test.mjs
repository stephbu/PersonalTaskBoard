import {test} from 'node:test';
import assert from 'node:assert/strict';
import {MoveSounds,phrase} from '../../Kanban.Web/moveSounds.ts';
function fixture(){
 const notes=[],levels=[];let creates=0;
 const ctx={state:'running',currentTime:0,destination:{},async resume(){},async close(){},
 createOscillator(){const n={frequency:{value:0},connect(){},disconnect(){},start(t){this.at=t;},stop(){this.stops=(this.stops??0)+1;}};notes.push(n);return n;},
 createGain(){return {gain:{setValueAtTime(){},linearRampToValueAtTime(v){levels.push(v);},exponentialRampToValueAtTime(){}},connect(){},disconnect(){}};}};
 return {notes,levels,ctx,engine:new MoveSounds(()=>{creates++;return ctx;}),creates:()=>creates};
}
test('move audio requires opt-in, advances through notes, wraps and cancels on mute',async()=>{
 const {engine,notes,ctx,creates}=fixture();engine.advance(2);assert.equal(creates(),0);
 await engine.enable();engine.advance(2);assert.equal(notes.length,2);
 assert.equal(notes[0].frequency.value,440*2**((phrase[0]-69)/12));
 engine.silence();ctx.currentTime=4;engine.advance(phrase.length-2);engine.silence();ctx.currentTime=8;engine.advance(1);
 assert.equal(notes.at(-1).frequency.value,notes[0].frequency.value);
 engine.stop();const count=notes.length;engine.advance(2);assert.equal(notes.length,count);assert(notes.every(n=>n.stops>=2));
});
test('bursts have bounded queues, skip the surplus phrase positions and clamp volume',async()=>{
 const {engine,notes,levels,ctx}=fixture();await engine.enable();engine.setVolume(10);engine.advance(1000);assert(notes.length<=8);assert(levels.every(v=>v<=.16));
 engine.advance(1000);assert(notes.length<=9);engine.silence();ctx.currentTime=5;engine.advance(1);
 assert.equal(notes.at(-1).frequency.value,440*2**((phrase[2000%phrase.length]-69)/12));
 engine.setVolume(NaN);assert.equal(engine.volume,0);engine.advance(-1);engine.advance(Infinity);
});
test('preview preserves movement position and suspended audio stays silent',async()=>{
 const {engine,ctx,notes}=fixture();await engine.enable();engine.preview();assert.equal(notes.length,phrase.length);engine.silence();ctx.currentTime=4;engine.advance(1);assert.equal(notes.at(-1).frequency.value,notes[0].frequency.value);
 ctx.state='suspended';const count=notes.length;engine.advance(1);assert.equal(notes.length,count);
 const blocked=new MoveSounds(()=>({...ctx,async resume(){throw Error('blocked');}}));await assert.rejects(blocked.enable());
});
