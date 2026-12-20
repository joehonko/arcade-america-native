// Merges relocations into the raw disassembly: out/dis/*/segN.asm -> segN.lst (ignored output, never commit).
const fs=require('fs');const R='out/dis/',mod={exe:'ARCADE',spr:'ARCADS02',res:'ARCADR02',aud:'ARCADA02',utl:'ARCADU02'};
const names={};for(const d in mod)for(const l of fs.readFileSync(R+d+'/names.txt','latin1').split('\n')){const[o,n,a]=l.trim().split(' ');names[mod[d]+'.'+o]=n+'@'+d+':'+(a||'').split(':')[1]}
for(const d in mod){const rel={};for(const l of fs.readFileSync(R+d+'/rel.txt','latin1').split('\n')){const[a,,t]=l.trim().split(' ');if(a)rel[a]=names[t]||t}
 for(const f of fs.readdirSync(R+d).filter(f=>/^seg\d+\.asm$/.test(f))){const s=f.slice(0,-4),calls=new Set(),L=fs.readFileSync(R+d+'/'+f,'latin1').split('\n');
  for(const l of L){const m=l.match(/\tcall\s+0x([0-9a-f]+)\s*$/);if(m)calls.add(m[1])}
  for(const k in rel){const m=(rel[k]||'').match(new RegExp('^'+s+':([0-9a-f]+)$'));if(m)calls.add(m[1])}
  const out=[];for(const l of L){const m=l.match(/^\s*([0-9a-f]+):\t([0-9a-f ]+?)\s*\t(.*)$/);if(!m){const c=l.match(/^\s*([0-9a-f]+):\t([0-9a-f ]+)$/);if(c)out.push(c[1]+': | '+c[2]);continue}
   const a=parseInt(m[1],16),n=m[2].split(' ').length;let note='';for(let i=0;i<n;i++){const r=rel[s+':'+(a+i).toString(16)];if(r)note+=' ; '+r}
   if(calls.has(m[1]))out.push('','FUNC '+m[1]);out.push(m[1]+': '+(/; seg\d+:0$/.test(note)?m[3].replace(/^call\s+0x[0-9a-f]+:0x([0-9a-f]+).*/,(_,t)=>'call '+note.slice(3,-1)+t):m[3]).replace(/\s+/g,' ').replace(/WORD PTR /g,'w').replace(/BYTE PTR /g,'b')+note)}
  fs.writeFileSync(R+d+'/'+s+'.lst',out.join('\n'))}}
