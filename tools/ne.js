// Split a 16-bit NE executable into segments + print entry names, relocations.
const fs=require('fs');const [,,f,outp]=process.argv;const b=fs.readFileSync(f),n=b.readUInt32LE(60);
const nseg=b.readUInt16LE(n+0x1c),st=n+b.readUInt16LE(n+0x22),sh=b.readUInt16LE(n+0x32)||9;const et=n+b.readUInt16LE(n+4);
const mr=n+b.readUInt16LE(n+0x28),it=n+b.readUInt16LE(n+0x2a),mods=[];for(let i=0;i<b.readUInt16LE(n+0x1e);i++){const o=it+b.readUInt16LE(mr+2*i);mods.push(b.toString('latin1',o+1,o+1+b[o]))}
const ent={};let o=et,ord=1;while(b[o]){const c=b[o],t=b[o+1];o+=2;for(let i=0;i<c;i++){if(t===0){}else if(t===255){ent[ord]=[b[o+3],b.readUInt16LE(o+4)];o+=6}else{ent[ord]=[t,b.readUInt16LE(o+1)];o+=3}ord++}}
const names={};for(let p of [n+b.readUInt16LE(n+0x26),b.readUInt32LE(n+0x2c)]){while(b[p]){const s=b.toString('latin1',p+1,p+1+b[p]);names[b.readUInt16LE(p+1+b[p])]??=s;p+=b[p]+3}}
fs.mkdirSync(outp,{recursive:true});const rel=[];
for(let i=0;i<nseg;i++){const q=st+8*i,off=b.readUInt16LE(q)<<sh,len=b.readUInt16LE(q+2)||65536,fl=b.readUInt16LE(q+4);const d=b.subarray(off,off+len);fs.writeFileSync(`${outp}/seg${i+1}.bin`,d);console.log(`seg${i+1} len ${len.toString(16)} ${fl&1?'DATA':'CODE'}`);
 if(fl&0x100){let r=off+len;const c=b.readUInt16LE(r);r+=2;for(let k=0;k<c;k++,r+=8){const t=b[r],g=b[r+1],so=b.readUInt16LE(r+2),a=b.readUInt16LE(r+4),c2=b.readUInt16LE(r+6);let tg;if((g&3)===0)tg=(a&255)===255?`ent${c2}:${ent[c2]?.map(v=>v.toString(16)).join(':')}`:`seg${a&255}:${c2.toString(16)}`;else if((g&3)===1)tg=`${mods[a-1]}.${c2}`;else if((g&3)===2){const z=it+c2;tg=mods[a-1]+'.'+b.toString('latin1',z+1,z+1+b[z])}else tg='osfix';
  let s=so,guard=0;while(s!==0xffff&&guard++<9999){rel.push([i+1,s,t,tg]);if(g&4)break;s=d.readUInt16LE(s)}}}}
fs.writeFileSync(outp+'/rel.txt',rel.sort((a,b)=>a[0]-b[0]||a[1]-b[1]).map(r=>`seg${r[0]}:${r[1].toString(16)} t${r[2]} ${r[3]}`).join('\n'));
fs.writeFileSync(outp+'/names.txt',Object.entries(ent).map(([k,v])=>`${k} ${names[k]||'?'} seg${v[0]}:${v[1].toString(16)}`).join('\n'));
