// Makes the private copies the probe runs: the game and otvdm, under out/probe (ignored by git). Never writes to ARCADE.
// usage: node probe-setup.js <otvdm folder>      both copies, then the changes below
//        node probe-setup.js patch [g5105=20 ..] the changes only, made again from ARCADE, with other start values
// In each copied location a few numbers are changed, so that the file can be opened directly instead of returning to ARCADE.BIN:
// "if (3 == 3)" becomes "if (3 == 4)", the start values that follow it become those of Machine.NewGame, and script 30 calls script 19
// (does nothing) instead of 10, so that the probe's "activate" does not skip the opening scene.
const fs=require('fs'),L=require('./lib7lb.js'),O=__dirname+'/out/probe/',G=__dirname+'/../../ARCADE/',arg=process.argv[2];
const values={5108:10,5106:4,5105:5,5031:1,5094:2};
if(arg!=='patch'){if(!arg||!fs.existsSync(arg+'/otvdmw.exe')){console.error('usage: node probe-setup.js <otvdm folder> | patch');process.exit(2)}
 if(fs.existsSync(O+'game')){console.error('out/probe already exists, stopping');process.exit(1)}
 fs.cpSync(G,O+'game',{recursive:true});fs.cpSync(arg,O+'vdm',{recursive:true})}
else for(const a of process.argv.slice(3)){const [g,v]=a.replace('g','').split('=').map(Number);values[g]=v}
const word=v=>[v&255,v>>8&255];
for(const name of fs.readdirSync(G).filter(f=>/^ARC(ALC|VEG|CAN|RUS|OKL1?|ALA|MAR|MIA1?|WAS|NEW1?|WOO)\.BIN$/.test(f))){
 const x=L.open(G+name),b=x.b,at=(id)=>{const r=x.res.find(r=>r.type===0x10&&r.id===id);return [x.script.off+r.off,r.size]};let done=[];
 for(const r of x.res.filter(r=>r.type===0x10)){const o=x.script.off+r.off,s=b.subarray(o,o+r.size);
  const h=s.indexOf(Buffer.from([1,3,0,1,3,0,0x16])),loc=s.indexOf(Buffer.from([0x02,...word(5104),1,0,0,0x16]));
  if(h<0||loc<0||loc>h||r.size<100||r.size>2000)continue; // the start script: asks for the location first
  s[h+4]=4;done.push('script '+r.id);
  for(const g in values)for(let i=h;(i=s.indexOf(Buffer.from([4,...word(+g),1]),i))>=0;i++)if(i<h+200&&s[i+6]===8){s.set(word(values[g]),i+4);done.push('g'+g)}}
 // The developers' keys: 0 1 2 M N P 6 7 8 open the rooms 0 to 8. (The lines for 3, 4 and 5 do nothing in the original, cause unknown; M, N and P take their place.) "if 0" becomes "if 1" in front of them, and they no longer need Ctrl, which a posted key cannot hold.
 for(const r of x.res.filter(r=>r.type===0x10)){const o=x.script.off+r.off,i=b.subarray(o,o+r.size).indexOf(Buffer.from([0x4d,0,0x9a,0,0x0a,0,1,0,0,0,0x0c,0,0x4d,0]));if(i>=0){b[o+i+7]=1;for(let d=0;d<12;d++)b[o+i+16+12*d]=0;for(let d=0;d<3;d++)b.copy(b,o+i+14+12*d,o+i+14+12*(6+d),o+i+16+12*(6+d));done.push('room keys')}}
 const [o,n]=at(30);const i=b.subarray(o,o+n).indexOf(Buffer.from([1,10,0,0x0d]));if(i>=0){b[o+i+1]=19;done.push('opening')}
 else{const j=b.subarray(o,o+n).findIndex((_,k)=>k>160&&b.readUInt16LE(o+k)===0x4c&&b[o+k+5]===10);if(j>=0){b[o+j+5]=19;done.push('opening')}}
 const f=O+'game/'+name;fs.chmodSync(f,0o666);fs.writeFileSync(f,b);console.log(name,done.join(' '))}
