const {open}=require('./lib7lb.js'),fs=require('fs');const dir=process.argv[2];
for(const f of fs.readdirSync(dir).filter(f=>/^ARC.*\.BIN$/.test(f))){const x=open(dir+'/'+f);
 const ok=x.pal.off+x.pal.size===x.b.length;const h={};
 for(const r of x.res){const k=r.type.toString(16);(h[k]??={n:0,bytes:0,min:1e12,max:0});h[k].n++;h[k].bytes+=r.size;h[k].min=Math.min(h[k].min,r.off);h[k].max=Math.max(h[k].max,r.off+r.size)}
 console.log(f,'len ok',ok,'idx rem',x.ix.size%10,'script',x.script.size,'vars',x.vars.size/4,'strings',x.strs.size);
 console.log('  ',Object.entries(h).map(([k,v])=>`${k}:${v.n}/${v.bytes}[${v.min.toString(16)}-${v.max.toString(16)}]`).join(' '));}
const x=open(dir+'/ARCALA.BIN');const seen={};
for(const r of x.res){seen[r.type]??=0;if(seen[r.type]++<4&&r.size){const base=r.type===0x10?x.script.off:0;const o=base+r.off;console.log('type',r.type.toString(16),'id',r.id,'off',r.off.toString(16),'size',r.size,x.b.subarray(o,o+48).toString('hex'))}}
