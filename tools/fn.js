// Prints routines from the annotated disassembly compactly. usage: node fn.js exe/seg2 3f30 93f8 ...
// Folds the repeated "operand -> value" code (see FORMAT.md, operand encoding) into VAL(x)->reg.
const fs=require('fs');const[,,seg,...want]=process.argv;const T=fs.readFileSync('out/dis/'+seg+'.lst','utf8').split('\n');
const I=[];let cur=null;for(const l of T){if(l.startsWith('FUNC ')){cur=l.slice(5);continue}const m=l.match(/^([0-9a-f]+): (.*)$/);if(m)I.push({a:parseInt(m[1],16),t:m[2],f:cur===m[1]})}
for(const w of want){let i=I.findIndex(x=>x.a===parseInt(w,16));if(i<0){console.log('?',w);continue}
 const body=[];let far=0;for(let j=i;j<I.length;j++){if(j>i&&I[j].f)break;const x=I[j];body.push(x);const m=x.t.match(/^j\w+ 0x([0-9a-f]+)$/);if(m)far=Math.max(far,parseInt(m[1],16));if(/^ret/.test(x.t)&&far<=x.a)break}
 const tg=new Set();const out=[];
 for(let k=0;k<body.length;k++){const x=body[k];const m=x.t.match(/^cmp (\w+),0x159e$/);
  if(m){const j=body.slice(k,k+12).find(y=>/^jmp 0x/.test(y.t)),e=j&&body.findIndex(y=>y.a===parseInt(j.t.slice(6),16));if(e>k&&e-k<40){const ld=body[e-1].t;out.push({a:x.a,t:'VAL('+m[1]+')->'+(ld.match(/^mov (\w+),/)||[,ld])[1]});k=e-1;continue}}
  out.push(x);const q=x.t.match(/^j\w+ 0x([0-9a-f]+)$/);if(q)tg.add(parseInt(q[1],16))}
 let s='';console.log('\n### '+seg+':'+w+' ('+body.length+')');for(const x of out){if(x.t==='nop')continue;if(tg.has(x.a)){if(s)console.log(s);s=x.a.toString(16)+': '+x.t}else s+=(s?' | ':'')+x.t;if(s.length>170||/^(j|ret|call)/.test(x.t)){console.log(s);s='  '}}if(s.trim())console.log(s)}
