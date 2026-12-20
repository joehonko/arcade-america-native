const L=require('./lib7lb.js'),fs=require('fs');const D='../../ARCADE/';let N=0,B=0;
for(const f of fs.readdirSync(D).filter(f=>/^ARC.*BIN$/.test(f))){const x=L.open(D+f);let n=0,bad=[],big=0;for(const r of x.res)if(r.type===1&&r.size){n++;const m=L.bitmap(x,r);if(m.bad)bad.push([r.id,m.w,m.h,m.flag,m.bad].join('/'));if(m.w>=640)big++}
N+=n;B+=bad.length;console.log(f,'bitmaps',n,'bad',bad.length,'>=640 wide',big,bad.slice(0,4).join(' '))}console.log('TOTAL',N,'bad',B);
// contact sheet
const x=L.open(D+'ARCALA.BIN'),pal=L.palette(x);const W=1600,H=1200,rgb=new Uint8Array(W*H*3).fill(90);let X=0,Y=0,rh=0;
const put=(m,X,Y,s)=>{for(let y=0;y*s<m.h;y++)for(let i=0;i*s<m.w;i++){const c=m.px[y*s*m.w+i*s];if(!c||Y+y>=H||X+i>=W)continue;rgb.set(pal[c],((Y+y)*W+X+i)*3)}};
for(const r of x.res.filter(r=>r.type===1&&r.size)){const m=L.bitmap(x,r);if(m.w*m.h<1500)continue;const s=m.w>300?3:1,w=Math.ceil(m.w/s),h=Math.ceil(m.h/s);if(X+w>W){X=0;Y+=rh+2;rh=0}if(Y>H)break;put(m,X,Y,s);X+=w+2;rh=Math.max(rh,h)}
fs.mkdirSync('out',{recursive:true});fs.writeFileSync('out/sheet.png',L.png(W,H,rgb));
// audio/music headers
for(const t of [9,4]){const hh={};for(const f of fs.readdirSync(D).filter(f=>/^ARC.*BIN$/.test(f))){const x=L.open(D+f);for(const r of x.res)if(r.type===t){const o=r.off,k=t===9?[4,6,8,12,14,16,24,26].map(i=>x.b.readUInt16LE(o+i)).join()+' lenok='+(x.b.readUInt32LE(o)+28===r.size):'len-size='+(r.size-x.b.readUInt32LE(o));hh[k]=(hh[k]||0)+1}}console.log('type',t,hh)}
