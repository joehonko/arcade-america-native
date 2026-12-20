// Compares how a figure moves in two recordings: the places it passes, in order, and how long it needs for them.
// node trace-path.js ORIGINAL ENGINE X Y START-VALUE-OF-Y [tolerance]
// X and Y are variable numbers; both recordings count from the moment Y first has the start value.
// For Alcatraz: node trace-path.js orig.bin engine.bin 4391 4392 114
const fs = require('fs');
const [fileA, fileB, x, y, first, tolerance = 1] = process.argv.slice(2).map((a, i) => i < 2 ? a : Number(a));
const address = g => 0x1556 + 2 * g;

function places(file) {
  const b = fs.readFileSync(file), list = [];
  let t0 = null, px = 0, py = 0;
  for (let i = 0; i + 8 <= b.length; i += 8) {
    const ms = b.readInt32LE(i) / 1000, at = b.readUInt16LE(i + 4), v = b.readInt16LE(i + 6);
    if (at === address(x)) px = v; else if (at === address(y)) py = v; else continue;
    if (t0 === null) { if (at !== address(y) || v !== first) continue; t0 = ms; }
    // x and y are written one after the other: changes within 5 ms are one move
    const last = list[list.length - 1];
    if (last && ms - t0 - last.ms < 5) { last.x = px; last.y = py; } else list.push({ ms: ms - t0, x: px, y: py });
  }
  return list.filter((p, i) => i === 0 || p.x !== list[i - 1].x || p.y !== list[i - 1].y);
}
const a = places(fileA), b = places(fileB);
const near = (p, q) => Math.abs(p.x - q.x) <= tolerance && Math.abs(p.y - q.y) <= tolerance;
// Longest common series of places
const n = a.length, m = b.length, best = Array.from({ length: n + 1 }, () => new Uint16Array(m + 1));
for (let i = n - 1; i >= 0; i--) for (let j = m - 1; j >= 0; j--) best[i][j] = near(a[i], b[j]) ? best[i + 1][j + 1] + 1 : Math.max(best[i + 1][j], best[i][j + 1]);
let i = 0, j = 0, sumA = 0, sumB = 0, steps = 0, last = null;
const only = [];
while (i < n && j < m) {
  if (near(a[i], b[j]) && best[i][j] === best[i + 1][j + 1] + 1) {
    if (last && last.i === i - 1 && last.j === j - 1) {
      const da = a[i].ms - a[i - 1].ms, db = b[j].ms - b[j - 1].ms;
      if (da < 150 && db < 150) { sumA += da; sumB += db; steps++; } // longer ones are waits for a key
    }
    last = { i, j }; i++; j++;
  } else if (best[i + 1][j] >= best[i][j + 1]) only.push(['original', a[i++]]); else only.push(['engine', b[j++]]);
}
while (i < n) only.push(['original', a[i++]]);
while (j < m) only.push(['engine', b[j++]]);
console.log(`places: original ${n}, engine ${m}, the same in the same order (within ${tolerance}): ${best[0][0]}`);
console.log(`${steps} moves that follow each other in both: ${(sumA / steps).toFixed(1)} ms in the original, ${(sumB / steps).toFixed(1)} ms in the engine`);
for (const [who, p] of only.slice(0, 40)) console.log(`only in the ${who}: ${p.x},${p.y} at ${(p.ms / 1000).toFixed(2)} s`);
