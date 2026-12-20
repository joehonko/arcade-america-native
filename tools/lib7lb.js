// Read-only parser for 7th Level "7LB" resource files (Arcade America).
const fs=require('fs');
function open(p){
  const b=fs.readFileSync(p); if(b.toString('latin1',0,3)!=='7LB')throw Error('not 7LB');
  const sec=[]; // trailing tables: {u32 off,u32 size} chain, starts at 0xe2 then each 8 bytes from 0xfa
  for(const o of [0xe2,0xfa,0x102,0x10a,0x112]) sec.push({off:b.readUInt32LE(o),size:b.readUInt32LE(o+4)});
  const [ix,vars,strs,script,pal]=sec, res=[];
  for(let o=ix.off;o+10<=ix.off+ix.size;o+=10) res.push({id:res.length,type:b.readUInt16LE(o),off:b.readUInt32LE(o+2),size:b.readUInt32LE(o+6)});
  return {b,ix,vars,strs,script,pal,res,blocks:b.readUInt16LE(0xc2)};
}
module.exports={open};
const zlib=require('zlib');
// Type 1 bitmap: 20-byte header, u16 row offsets (bottom-up), per-row RLE.
// n=0 end | 1..127 run of next byte | 0xff,c: c literals | 0x80..0xfe: (256-n-1) literals
function bitmap(x,r){
  const b=x.b,o=r.off,w=b.readUInt16LE(o+2),stride=b.readUInt16LE(o+4),h=b.readUInt16LE(o+6),flag=b.readUInt16LE(o+8);
  const ox=b.readInt16LE(o+10),oy=b.readInt16LE(o+12),t=o+20,end=o+r.size,px=new Uint8Array(w*h);let bad=0;
  if(!(flag&0x80)){ if(r.size!==20+stride*h)bad=h; else for(let y=0;y<h;y++)px.set(b.subarray(t+(h-1-y)*stride,t+(h-1-y)*stride+w),y*w); return{w,h,ox,oy,px,bad,flag}}
  for(let y=0;y<h;y++){let p=t+b.readUInt16LE(t+2*y),X=0;
    for(;;){ if(p>=end){bad++;break} const n=b[p++]; if(!n)break;
      if(n<128){const c=b[p++];for(let i=0;i<n;i++,X++)if(X<w)px[y*w+X]=c}
      else{const c=n===255?b[p++]:255-n;for(let i=0;i<c;i++,X++){if(X<w)px[y*w+X]=b[p];p++}}}
    if(X!==w)bad++}
  return{w,h,ox,oy,px,bad,flag};
}
function palette(x){const p=[];for(let i=0;i<256;i++)p.push([0,0,0]);const n=x.pal.size/4;for(let i=0;i<n;i++){const o=x.pal.off+4*i;p[i+10>255?255:i+10]=[x.b[o],x.b[o+1],x.b[o+2]]}return p}
const crcT=[...Array(256)].map((_,n)=>{for(let k=0;k<8;k++)n=n&1?0xedb88320^(n>>>1):n>>>1;return n>>>0});
const crc=b=>{let c=~0;for(const v of b)c=crcT[(c^v)&255]^(c>>>8);return~c>>>0};
function png(w,h,rgb){const ch=(t,d)=>{const q=Buffer.alloc(12+d.length);q.writeUInt32BE(d.length,0);q.write(t,4,'latin1');d.copy(q,8);q.writeUInt32BE(crc(q.subarray(4,8+d.length)),8+d.length);return q};
  const hd=Buffer.alloc(13);hd.writeUInt32BE(w,0);hd.writeUInt32BE(h,4);hd[8]=8;hd[9]=2;const raw=Buffer.alloc(h*(1+w*3));for(let y=0;y<h;y++)Buffer.from(rgb.buffer,rgb.byteOffset+y*w*3,w*3).copy(raw,y*(1+w*3)+1);
  return Buffer.concat([Buffer.from('89504e470d0a1a0a','hex'),ch('IHDR',hd),ch('IDAT',zlib.deflateSync(raw)),ch('IEND',Buffer.alloc(0))])}
Object.assign(module.exports,{bitmap,palette,png});
