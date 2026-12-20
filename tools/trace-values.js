// Lists what a recording made by the probe's "record" contains. usage:
//   node trace-values.js file.bin scenes            file and scene changes, with times
//   node trace-values.js file.bin values 5109 5112  every change of these variables: time in ms, variable, value
//   node trace-values.js file.bin word 5A83 1512    the same for words of the data segment (hexadecimal)
//   node trace-values.js file.bin rhythm 10000 30000   times between changes of script variables in that stretch, as a histogram
const fs=require('fs');const[,,f,what,...a]=process.argv;const b=fs.readFileSync(f),VARS=0x1556,END=0x3C8E;
function*rec(){for(let i=0;i+8<=b.length;i+=8)yield[b.readInt32LE(i)/1000,b.readUInt16LE(i+4),b.readInt16LE(i+6)]}
if(what==='values'||what==='word'){const w=new Map(a.map(x=>what==='word'?[parseInt(x,16),x]:[VARS+2*x,'g'+x]));for(const[t,o,v]of rec())if(o===0xFFFE||w.has(o))console.log(t.toFixed(1),w.get(o)||'segment found',v)}
else if(what==='rhythm'){const[from,to]=a.map(Number),h=new Map();let last=-1,n=0;for(const[t,o]of rec()){if(t<from||t>to||o<VARS||o>=END)continue;if(last>=0&&t-last>2){const k=Math.round(t-last);h.set(k,(h.get(k)||0)+1);n++}last=t}console.log(n,'gaps');console.log([...h].sort((x,y)=>x[0]-y[0]).map(([k,c])=>k+' ms: '+c).join('\n'))}
else if(what==='scenes'){let t0=-99,n=0,first=null;for(const[t,o]of rec()){if(o<VARS&&o!==0xFFFE)continue;if(t-t0>1000||o===0xFFFE){if(first)console.log(first);first=null;n=0}t0=t;n++;first=`${t.toFixed(0)} ms: ${n} changes in this stretch, last offset ${o.toString(16)}`}console.log(first)}
else console.log('usage: scenes | values | word | rhythm');
