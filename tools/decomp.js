// Prints every script of a .BIN as readable pseudo-code. usage: node decomp.js FILE > out
const L=require('./lib7lb.js'),W=require('./walk.js');
const V=v=>v>=0x1400-2&&v<0x1600?'L'+(v-0x13fe):'g'+v;
const BIN={0x11:'+',0x12:'-',0x13:'*',0x14:'/',0x15:'%',0x16:'==',0x17:'<=',0x18:'<',0x19:'>=',0x1a:'>',0x1b:'!=',0x1c:'&&',0x1d:'||',0x1e:'&',0x1f:'|',0x20:'^'};
function expr(b,o,e){const s=[];const pop=()=>s.pop()??'?';while(o<e){const t=b[o++];if(!t)break;
 if(t===1){s.push(''+b.readInt16LE(o));o+=2}else if(t===2){s.push(V(b.readUInt16LE(o)));o+=2}else if(t===4){s.push('&'+V(b.readUInt16LE(o)));o+=2}
 else if(t===3){const i=pop(),a=pop();s.push(a.replace(/^&/,'')+'['+i+']')}else if(t===6){const i=pop(),a=pop();s.push('&'+a.replace(/^&/,'')+'['+i+']')}
 else if(t===5){const a=pop();s.push(a[0]==='&'?a.slice(1):'*'+a)}else if(t===8){const v=pop(),a=pop();s.push((a[0]==='&'?a.slice(1):'*'+a)+' = '+v)}
 else if(t===0xc||t===0xd){const id=b.readUInt16LE(o),n=b.readUInt16LE(o+2);o+=4;const a=s.splice(Math.max(0,s.length-n-1));const f=a.shift();s.push((t===0xc?'call':'sys')+'#'+f+'('+a.join(', ')+')')}
 else if(t===0xe)s.push('-'+pop());else if(t===0xf)s.push('!'+pop());else if(t===0x10)s.push('~'+pop());else if(BIN[t]){const y=pop(),x=pop();s.push('('+x+' '+BIN[t]+' '+y+')')}
 else if(t>=0x21&&t<=0x24){const a=pop().replace(/^&/,'');s.push(['++'+a,a+'++','--'+a,a+'--'][t-0x21])}else if(t===0x25||t===0x26)o+=2;else if(t===0x27)s.push(s[s.length-1]);else s.push('tok'+t.toString(16))}
 return s.join(' ; ')}
// '#n' = literal n (or a raw word above 0x159E), bare number = raw word or global variable, Ln = local
const NAME={};for(const l of require('fs').readFileSync(__dirname+'/../OPERATIONS.md','utf8').split('\n')){const m=l.match(/^\| 0x([0-9A-F]{2}) \| (\w+)/);if(m)NAME[parseInt(m[1],16)]=m[2]}
// string operand: bit 15 set = byte offset into the string table, else a writable string slot. Shown only where the offset starts a string.
function str(x,v){if(!(v&0x8000))return'';const o=x.strs.off+(v&0x7fff);if(o>=x.strs.off+x.strs.size||(v&0x7fff)&&x.b[o-1])return'';const e=x.b.indexOf(0,o),s=x.b.toString('latin1',o,e);return s?'('+JSON.stringify(s)+')':''}
function strs(x){return x.b.toString('latin1',x.strs.off,x.strs.off+x.strs.size).split('\0')}
function dump(x,r){const b=x.b,out=[];const S=x.script.off+r.off,E=S+r.size;let o=S;while(o<E){const op=b.readUInt16LE(o),l=W.len(b,o),at=(o-S).toString().padStart(5);let t;const u=i=>b.readUInt16LE(o+i);
 if(op===0x4c)t=expr(b,o+4,o+l);else if(op===0x4d)t='if '+expr(b,o+6,o+l)+'  {to '+(o-S+u(2))+'}';else if(op===0x4f)t='while '+expr(b,o+6,o+l)+'  {to '+(o-S+u(2))+'}';else if(op===0x59)t='return '+expr(b,o+4,o+l);
 else if(op===0x4e)t='switch '+expr(b,o+10,o+l)+' {table '+(o-S+u(4))+'}';else if(op===0x2b)t='select '+V(u(2));else if(op===0x71)t='  case '+b.readInt16LE(o+2)+' -> '+u(4);else if(op===0x25)t='goto '+(o-S+b.readInt16LE(o+2));
 else if(op===0x26){const q=v=>v>0x159e?''+((v+0x7531)<<16>>16):V(v),k=b[o+8];t='if '+(k&0x80?'not ':'')+q(u(4))+' '+(k&1?'==':k&2?'> (b<a)':k&4?'< (b>a)':k&8?'|':k&16?'&':k&32?'%':'?')+' '+q(u(6))+'  {to '+(o-S+b.readInt16LE(o+2))+'}'}
 else{const a=[];for(let i=2;i<l;i+=2){const v=u(i);a.push(v>=0x13fe&&v<=0x159e?V(v):v>0x159e?'#'+((v+0x7531)<<16>>16)+str(x,v):''+v)}t='op_'+op.toString(16)+' '+(NAME[op]||'?')+' '+a.join(' ')}
 out.push(at+' '+t);o+=l}return out}
module.exports={dump,strs,expr};
if(require.main===module){const x=L.open(process.argv[2]);console.log('STRINGS');strs(x).forEach((s,i)=>console.log(i,JSON.stringify(s)));console.log('INIT');for(let o=0;o<x.vars.size;o+=4)console.log('g'+x.b.readUInt16LE(x.vars.off+o),'=',x.b.readInt16LE(x.vars.off+o+2));for(const r of x.res)if(r.type===0x10){console.log('\n## script '+r.id+' size '+r.size);console.log(dump(x,r).join('\n'))}}
