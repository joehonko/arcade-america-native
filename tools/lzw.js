// Background codec (from RESEXPANDBITMAP): blocks of u16 {mode:3,len:13}; mode 0 stored, 2/3/4 = 10/11/12-bit LZW, 7 end.
module.exports=function(b,p,end,outLen){const out=Buffer.alloc(outLen);let o=0;
 for(;;){if(p+2>end)return{out,ok:false,o};const h=b.readUInt16LE(p);p+=2;const m=h>>13,n=h&0x1fff;if(m===7)return{out,ok:o===outLen&&p<=end,o};
  if(m===0){b.copy(out,o,p,p+n);o+=n;p+=n;continue}const w={2:10,3:11,4:12}[m];if(!w)return{out,ok:false,o};
  let q=p;const pe=p+n;while(q<pe){const len=b.readUInt16LE(q);q+=2;let bp=q*8;const be=(q+len)*8;q+=len;const eoc=(1<<w)-1,max=eoc-1;
   const get=()=>{let v=0;for(let i=0;i<w;i++,bp++)v=v<<1|(b[bp>>3]>>(7-(bp&7))&1);return v};
   const pre=new Uint16Array(4096),ch=new Uint8Array(4096);let next=256,old=-1,fin=0;const st=[];
   while(bp+w<=be+16){let c=get();if(c===eoc)break;if(old<0){fin=c;old=c;out[o++]=c;continue}
    let k=c;if(c>=next){st.push(fin);k=old}while(k>255){st.push(ch[k]);k=pre[k]}fin=k;st.push(k);while(st.length)out[o++]=st.pop();
    if(next<=max){pre[next]=old;ch[next]=fin;next++}old=c}}
  p+=n}};
