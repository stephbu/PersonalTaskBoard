// Dukas, 1897 autograph, score page 9, bassoons: see docs/move-sounds.md.
export const phrase=[53,60,48,50,52,53,56,53,56,55,53,52] as const;
export class MoveSounds {
 private context:AudioContext|null=null;
 private notes=new Set<OscillatorNode>();
 private position=0;
 private until=0;
 private active=false;
 volume=.2;
 private create:()=>AudioContext;
 constructor(create:()=>AudioContext=()=>new AudioContext()){this.create=create;}
 async enable(){
  this.context??=this.create();
  await this.context.resume();
  if(this.context.state!=="running")throw new Error("Sound is blocked. Try enabling it again.");
  this.active=true;
 }
 stop(){
  this.active=false;this.until=0;
  for(const note of this.notes){try{note.stop();}catch{}note.disconnect();}
  this.notes.clear();
 }
 close(){this.stop();void this.context?.close();this.context=null;}
 setVolume(value:number){this.volume=Number.isFinite(value)?Math.min(1,Math.max(0,value)):0;this.silence();}
 silence(){const active=this.active;this.stop();this.active=active;}
 advance(count:number){
  if(!this.active||!this.context||this.context.state!=="running"||!Number.isSafeInteger(count)||count<=0)return;
  const start=this.position;this.position=(start+count%phrase.length)%phrase.length;
  // At most eight notes and two seconds queued, even after a large agent burst.
  const now=this.context.currentTime;
  const available=Math.max(0,Math.min(8,Math.floor((now+2-Math.max(now,this.until))/.22)));
  for(let i=0;i<Math.min(count,available);i++)this.note(phrase[(start+i)%phrase.length],Math.max(now+.01,this.until));
 }
 preview(){if(!this.active||!this.context)return;this.silence();for(const pitch of phrase)this.note(pitch,Math.max(this.context.currentTime+.01,this.until));}
 private note(pitch:number,at:number){
  const ctx=this.context!;const oscillator=ctx.createOscillator(),gain=ctx.createGain();
  oscillator.type="triangle";oscillator.frequency.value=440*2**((pitch-69)/12);
  gain.gain.setValueAtTime(0,at);gain.gain.linearRampToValueAtTime(this.volume*.16,at+.012);
  gain.gain.exponentialRampToValueAtTime(.0001,at+.18);
  oscillator.connect(gain);gain.connect(ctx.destination);this.notes.add(oscillator);
  oscillator.onended=()=>{this.notes.delete(oscillator);oscillator.disconnect();gain.disconnect();};
  oscillator.start(at);oscillator.stop(at+.2);this.until=at+.22;
 }
}
