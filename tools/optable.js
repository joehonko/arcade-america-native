// Checks ../OPERATIONS.md against the game files: every operation and built-in used must have exactly one row with a status.
const L=require('./lib7lb.js'),W=require('./walk.js'),fs=require('fs');const D='../../ARCADE/';
const rows={},bad=[];for(const l of fs.readFileSync('../OPERATIONS.md','utf8').split('\n')){const m=l.match(/^\| (0x[0-9A-F]{2}|call#\d+) \|/);if(!m)continue;const c=l.split('|').map(s=>s.trim());if(rows[m[1]])bad.push('duplicate '+m[1]);rows[m[1]]={name:c[2],status:c[5],evidence:c[6]};if(!/^(Hypothesis|Verified)$/.test(c[5])||!c[6])bad.push('no status or evidence '+m[1])}
const used={};const exprAt={0x4c:4,0x59:4,0x4d:6,0x4f:6,0x4e:10};
// Token sizes: 1,2,4 carry one word; 0xC/0xD two words; 0x25/0x26 one word (short circuit); the rest none.
function calls(b,o,e){let last=null;const lit=[];while(o<e){const t=b[o++];if(!t)break;if(t===1){lit.push(b.readInt16LE(o));o+=2}else if(t===2||t===4){lit.push(null);o+=2}else if(t===12||t===13){const n=b.readUInt16LE(o+2);o+=4;const a=lit.splice(Math.max(0,lit.length-n-1));if(t===12)used['call#'+a[0]]=1+(used['call#'+a[0]]||0);lit.push(null)}else if(t===0x25||t===0x26)o+=2;else if(t===0x27)lit.push(null);else if([3,6,8].includes(t)||t>=0x11&&t<=0x20){lit.pop();lit.pop();lit.push(null)}}}
for(const f of fs.readdirSync(D).filter(f=>/^ARC.*BIN$/.test(f))){const x=L.open(D+f),b=x.b;for(const r of x.res)if(r.type===16){let o=x.script.off+r.off,e=o+r.size;while(o<e){const op=b.readUInt16LE(o),l=W.len(b,o),k='0x'+op.toString(16).toUpperCase().padStart(2,'0');used[k]=1+(used[k]||0);if(exprAt[op])calls(b,o+exprAt[op],o+l);o+=l}}}
for(const k in used)if(!rows[k])bad.push('missing '+k+' used '+used[k]);for(const k in rows)if(!used[k])bad.push('unused row '+k);
console.log('rows',Object.keys(rows).length,'used',Object.keys(used).length,'Verified',Object.values(rows).filter(r=>r.status==='Verified').length);if(bad.length){console.log(bad.join('\n'));process.exit(1)}
module.exports=rows;
