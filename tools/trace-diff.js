// Compares two recordings of script variables, for instance the original (aaprobe record) and the engine (aagame --trace).
// node trace-diff.js order ORIGINAL ENGINE VARIABLE FROM1 TO1 FROM2 TO2   the values one variable takes in a stretch of time (ms), side by side
// node trace-diff.js state ORIGINAL ENGINE MS1 MS2                        all variables g0 to g5200 that differ at two moments
const fs = require('fs');
const [mode, fileA, fileB, ...n] = process.argv.slice(2);
const address = g => 0x1556 + 2 * g;

function* changes(file) {
  const b = fs.readFileSync(file);
  for (let i = 0; i + 8 <= b.length; i += 8) yield { ms: b.readInt32LE(i) / 1000, at: b.readUInt16LE(i + 4), value: b.readInt16LE(i + 6) };
}
if (mode === 'order') {
  const [g, a0, a1, b0, b1] = n.map(Number);
  const list = (f, from, to) => [...changes(f)].filter(c => c.at === address(g) && c.ms >= from && c.ms < to);
  const a = list(fileA, a0, a1), b = list(fileB, b0, b1);
  for (let i = 0; i < Math.max(a.length, b.length); i++) {
    const show = (c, from) => c ? `${String(c.value).padStart(6)} at ${((c.ms - from) / 1000).toFixed(3).padStart(8)} s` : ''.padEnd(20);
    console.log(show(a[i], a0), ' | ', show(b[i], b0), a[i] && b[i] && a[i].value === b[i].value ? '' : ' <- differs');
  }
} else if (mode === 'state') {
  const state = (f, ms) => { const m = new Map(); for (const c of changes(f)) { if (c.ms > ms) break; m.set(c.at, c.value); } return m; };
  const a = state(fileA, +n[0]), b = state(fileB, +n[1]);
  let same = 0;
  for (let g = 0; g <= 5200; g++) {
    const x = a.get(address(g)) ?? 0, y = b.get(address(g)) ?? 0;
    if (x === y) { if (x) same++; } else console.log(`g${g}: original ${x}, engine ${y}`);
  }
  console.log(`${same} variables that are not zero are equal`);
} else console.log(fs.readFileSync(__filename, 'utf8').split('\n').slice(0, 4).join('\n'));
