// Readers for the sprite tables (types 0xC, 0xF, 0x11, 0x12), see FORMAT.md. Words are returned raw.
const words=(b,o,n)=>{const w=[];for(let i=0;i<n;i++)w.push(b.readUInt16LE(o+2*i));return w};
const LEN={1:5,2:8,4:1,5:15,6:4,7:5,8:1,9:12,10:4,11:3,12:4,13:2,14:2,15:2,16:4,17:3,18:2};
function path(b,o,size){const w=words(b,o,size/2),steps=[];for(let p=0;p<w.length;){const s=w[p],l=s===0x15?w[p+1]/2:s===0x16?w[p+2]+3:LEN[s];if(!l||p+l>w.length)throw new Error('bad path step '+s);steps.push(w.slice(p,p+l));p+=l}return steps}
function sprite(b,o,size){const n=b.readUInt16LE(o+2);if(b.readUInt16LE(o+4)!==n||size!==28+2*n)throw new Error('bad sprite');return{depth:b.readUInt16LE(o+12),members:words(b,o+20,n)}}
module.exports={words,path,sprite,LEN};
