// Builds ARCADE-relaxed from untouched originals: stops the location countdown. Never writes to ARCADE.
const fs=require('fs'),L=require('./lib7lb.js'),W=require('./walk.js');const A='../../ARCADE/',B='../../ARCADE-relaxed/';
if(fs.existsSync(B)){console.error('ARCADE-relaxed already exists, stopping');process.exit(1)}
fs.cpSync(A,B,{recursive:true});let n=0;
for(const f of fs.readdirSync(A).filter(f=>/^ARC.*BIN$/.test(f))){const x=L.open(A+f),b=x.b;let hit=0;
 // g5101 = g5101 - 1   ->   g5101 = g5101 - 0
 const pat=Buffer.from([0x04,0xed,0x13,0x02,0xed,0x13,0x01,0x01,0x00,0x12,0x08]);
 for(const r of x.res)if(r.type===0x10){let o=x.script.off+r.off,e=o+r.size;while(o<e){const l=W.len(b,o);if(b.readUInt16LE(o)===0x4c&&b.subarray(o+4,o+l).includes(pat)){b[o+4+b.subarray(o+4,o+l).indexOf(pat)+7]=0;hit++}o+=l}}
 if(f==='ARCSETUP.BIN'){const i=b.indexOf('F1 = Help\0',x.strs.off,'latin1');b.write('No timer!',i,'latin1');hit++}
 if(hit){fs.writeFileSync(B+f,b);console.log(f,'edits',hit);n+=hit}}
console.log('total',n);
