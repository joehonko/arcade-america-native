// Compares recordings made by "fulltrace" in src/Probe. Groups changes of script variables into game steps
// (changes less than 12 ms apart), then checks that each variable takes the same values in the same order.
// Usage: node trace-compare.js a.bin b.bin [c.bin ...] [-v 4391 4392]
const fs=require('fs');const A=process.argv.slice(2),k=A.indexOf('-v'),files=k<0?A:A.slice(0,k),show=k<0?[]:A.slice(k+1).map(Number);
const VARS=0x1556,LOCALS=0x13fe;
function load(f){const b=fs.readFileSync(f),steps=[];for(let i=0;i+8<=b.length;i+=8){const o=b.readUInt16LE(i+4);if(o<VARS||o>=VARS+2*LOCALS)continue;const t=b.readInt32LE(i)/1000,v=(o-VARS)/2,s=steps.at(-1);if(!s||t-s.end>12)steps.push({t,end:t,m:new Map([[v,b.readInt16LE(i+6)]])});else{s.end=t;s.m.set(v,b.readInt16LE(i+6))}}return steps}
const R=files.map(load),seq=(r,v)=>r.filter(s=>s.m.has(v)).map(s=>s.m.get(v));
R.forEach((r,i)=>{const g=r.slice(1).map((s,i)=>s.t-r[i].t).sort((a,b)=>a-b);console.log(files[i],'steps with changes',r.length,'middle gap ms',g[g.length>>1]?.toFixed(1),'longest burst ms',Math.max(...r.map(s=>s.end-s.t)).toFixed(1))});
let same=0,prefix=0;const diff=[];for(const v of new Set(R.flatMap(r=>r.flatMap(s=>[...s.m.keys()])))){const q=R.map(r=>seq(r,v)),n=Math.min(...q.map(x=>x.length));let j=0;while(j<n&&q.every(x=>x[j]===q[0][j]))j++;if(j<n)diff.push(`g${v}@${j}`);else if(q.every(x=>x.length===n))same++;else prefix++}
console.log('same values in all',same,'| same until the shortest ends',prefix,'| different',diff.length,diff.join(' '));
for(const v of show)R.forEach((r,i)=>console.log('g'+v,files[i],seq(r,v).join(' ')));
