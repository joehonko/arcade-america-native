// Writes ../tests/reference.json: counts and checksums of everything these tools decode, for the C# tests to compare with.
// Only checksums and counts, no game content. Needs the disassembly (walk.js).
const fs=require('fs'),{createHash}=require('crypto'),L=require('./lib7lb.js'),Z=require('./lzw.js'),A=require('./audio.js'),W=require('./walk.js'),T=require('./tables.js');
const D=__dirname+'/../../ARCADE/',out={};
for(const f of fs.readdirSync(D).filter(f=>/^ARC.*BIN$/.test(f)).sort()){
  const x=L.open(D+f),b=x.b,h={},n={};const put=(k,d)=>{(h[k]??=createHash('sha256')).update(d)};
  const i32=(...v)=>{const q=Buffer.alloc(4*v.length);v.forEach((e,i)=>q.writeInt32LE(e,4*i));return q};
  for(const r of x.res){n[r.type]=(n[r.type]||0)+1;const o=r.type===1||r.type===4||r.type===9?r.off:x.script.off+r.off;
    if(r.type===1){let i;const w=b.readUInt16LE(o+2),st=b.readUInt16LE(o+4),t=b.readUInt16LE(o+6);
      if(b.readUInt16LE(o+8)&0x80||r.size===20+st*t)i=L.bitmap(x,r);
      else{const q=Z(b,o+20,o+r.size,st*t);if(!q.ok)throw new Error('lzw');const px=new Uint8Array(w*t);for(let y=0;y<t;y++)px.set(q.out.subarray((t-1-y)*st,(t-1-y)*st+w),y*w);i={w,h:t,ox:b.readInt16LE(o+10),oy:b.readInt16LE(o+12),px}}
      put('bitmaps',i32(i.w,i.h,i.ox,i.oy));put('bitmaps',i.px)}
    else if(r.type===9){const e=b.subarray(o+28,o+r.size);for(const[k,hi]of[['soundLowFirst',0],['soundHighFirst',1]]){const s=A(e,hi).o;put(k,Buffer.from(s.buffer,s.byteOffset,s.byteLength))}}
    else if(r.type===0xe)put('palettes',b.subarray(o,o+r.size));
    else if(r.type===0x10||r.type===0xb)for(let p=o,e=o+r.size;p<e;){const l=W.len(b,p);if(!l||p+l>e)throw new Error(f+' '+r.id);put(r.type===0xb?'operationLists':'scripts',i32(r.id,p-o,b.readUInt16LE(p),l));p+=l}
    else if(r.type===0xc)put('placedImages',b.subarray(o,o+6));
    else if(r.type===0xf)for(const s of T.path(b,o,r.size))put('paths',i32(r.id,...s));
    else if(r.type===0x11){const s=T.sprite(b,o,r.size);put('sprites',i32(r.id,s.depth,...s.members))}
    else if(r.type===0x12)put('texts',i32(r.id,...T.words(b,o,10)))}
  out[f]={counts:n,hashes:Object.fromEntries(Object.entries(h).map(([k,v])=>[k,v.digest('hex')]))};console.log(f,JSON.stringify(n))}
fs.writeFileSync(__dirname+'/../tests/reference.json',JSON.stringify(out,null,1)+'\n');
