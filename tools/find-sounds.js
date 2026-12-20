// Finds the game's clips in a recording of the running game (aaprobe: listen). node find-sounds.js rec.wav ARCADE.BIN 609 967 ...
// Each clip is cut in pieces of half a second; a piece is found where it fits the recording with a steady loudness (gain) although others play too.
const L=require('./lib7lb.js'),dec=require('./audio.js'),fs=require('fs');
const [,,file,bin,...ids]=process.argv,R=22050,P=R/2;
const raw=fs.readFileSync(file).subarray(44),n=raw.length>>1,x=new Float64Array(n);for(let i=0;i<n;i++)x[i]=raw.readInt16LE(2*i);
let N=1;while(N<n+P)N*=2;
function fft(re,im,inv){for(let i=1,j=0;i<N;i++){let b=N>>1;for(;j&b;b>>=1)j^=b;j^=b;if(i<j){[re[i],re[j]]=[re[j],re[i]];[im[i],im[j]]=[im[j],im[i]]}}
 for(let l=2;l<=N;l*=2){const a=(inv?2:-2)*Math.PI/l,h=l/2,c=new Float64Array(h),s=new Float64Array(h);for(let k=0;k<h;k++){c[k]=Math.cos(a*k);s[k]=Math.sin(a*k)}
  for(let i=0;i<N;i+=l)for(let k=0;k<h;k++){const p=i+k,q=p+h,r=re[q]*c[k]-im[q]*s[k],m=re[q]*s[k]+im[q]*c[k];re[q]=re[p]-r;im[q]=im[p]-m;re[p]+=r;im[p]+=m}}}
const Xr=new Float64Array(N),Xi=new Float64Array(N);Xr.set(x);fft(Xr,Xi);
const sum=new Float64Array(n+1);for(let i=0;i<n;i++)sum[i+1]=sum[i]+x[i]*x[i];
const lib=L.open('../../ARCADE/'+bin);
for(const id of ids){const r=lib.res.find(r=>r.id==id&&r.type===9),o=dec(lib.b.subarray(r.off+28,r.off+r.size),0).o;
 console.log(`\nsound ${id}, ${(o.length/R).toFixed(2)} s`);const runs=[];
 for(let s=0;s+P<=o.length;s+=P){const re=new Float64Array(N),im=new Float64Array(N);let e=0;for(let i=0;i<P;i++){re[i]=o[s+i];e+=re[i]**2}if(e/P<2500)continue;
  fft(re,im);for(let i=0;i<N;i++){const a=re[i],b=im[i];re[i]=Xr[i]*a+Xi[i]*b;im[i]=Xi[i]*a-Xr[i]*b}fft(re,im,1);
  const hits=[];for(let i=0;i+P<=n;i++){const c=re[i]/N,g=c/e,q=c/Math.sqrt(e*(sum[i+P]-sum[i])+1);if(g>.08&&q>.25)hits.push({t:i,g,q})}
  hits.sort((a,b)=>b.q-a.q);const kept=[];for(const h of hits)if(!kept.some(k=>Math.abs(k.t-h.t)<P/2))kept.push(h);
  for(const h of kept)runs.push({start:(h.t-s)/R,at:h.t/R,s:s/R,...h})}
 // pieces that agree on when the clip started belong together
 runs.sort((a,b)=>a.start-b.start);const groups=[];for(const r of runs){const g=groups.at(-1);if(g&&r.start-g.at(-1).start<.02)g.push(r);else groups.push([r])}
 for(const g of groups.filter(g=>g.length>=Math.min(3,Math.floor(o.length/P)))){g.sort((a,b)=>a.s-b.s);console.log(`  started ${g[0].start.toFixed(2)}: ${g.length} pieces heard from ${g[0].at.toFixed(1)} to ${(g.at(-1).at+.5).toFixed(1)}, gain ${(g.reduce((a,b)=>a+b.g,0)/g.length).toFixed(2)}, fit ${(g.reduce((a,b)=>a+b.q,0)/g.length).toFixed(2)}`)}}
