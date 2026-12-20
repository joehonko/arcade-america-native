# Arcade America: format notes

Tools are read-only on the game folder (`../../ARCADE`), except `patch-relaxed.js`, which writes a separate `../../ARCADE-relaxed`.
Run from this folder: `node survey.js ../../ARCADE`, `check.js`, `check2.js`, `audio.js`, `walk.js`, `decomp.js FILE`, `optable.js`.

Disassembly, all into the ignored `out/dis`: `ne.js` + `dis.sh` split and disassemble the game's programs (walk.js needs `out/dis/exe/seg2.bin`), `annot.js` adds the names of called routines, `fn.js exe/seg2 3f30` prints one routine compactly.

Labels: **V** = verified by every instance in all 17 files parsing exactly, or as stated. **H** = read from the disassembly or inferred, not yet tested.

## Container (V)
- `7LB` magic. {u32 offset, u32 size} pairs at 0xE2 (index), 0xFA (initial variables), 0x102 (strings), 0x10A (scripts), 0x112 (palette).
- Index entry, 10 bytes: u16 type, u32 offset, u32 size. Types 1/4/9 are file offsets; the rest are relative to the script section.
- Initial variables: pairs of u16 variable number, i16 value. Strings: NUL-terminated, numbered from 0.

## Value operands (V, scripts give the original's variables, M2)
Operands in scripts and resource tables are one 16-bit word `w` (unsigned):
- above 0x159E: a literal, value = `w + 0x7531` (30001), as a signed 16-bit number. So resource 5 is stored as 35540.
- 0x13FE to 0x159E: local variable `w - 0x13FE` of the running script.
- below 0x13FE: global variable `w`.

## Resource types
- **1** bitmap (V). 20-byte header: width @2, stride @4, height @6, flags @8, i16 hotspot x/y @10/@12, own id @14. Flag 0x80 = row RLE, otherwise block LZW (`lzw.js`) with rows bottom-up.
- **4** music (V that all 135 read sensibly, H for how the original plays them; aud 1B38): u32 size of the rest, u16 id, then u32 entries. Any of the top four bits set: a pause of `value & 0x7FFFFFFF` ms, at least 3 ms. Otherwise a MIDI message, status byte first, sent to the Windows synthesizer as it is. The menu piece lasts 12.5 s, the others 51 s to 5 min. In ARCMIA1.BIN piece 1991 has one damaged entry (byte 28642 reads as a pause of 13 days; the same piece in ARCMIA.BIN is whole): M5 must deal with it.
- **9** sound: 28-byte header, IMA ADPCM, mono 22050 Hz. Read the **low nibble first** (V, by listening on 2026-12-13, M1a). Evidence: the decoder in ARCADA02.DLL (segment 1, 0x3FB0) takes bits 0-3, then bits 4-7, with a delta table equal to standard IMA in all 712 entries; low-first also hits the volume limit 200 times less often. The earlier "high first is smoother" measure was misleading. The header from @12 is a WAVEFORMATEX describing the decoded sound: PCM, 1 channel, 22050 Hz, 16 bit, the same in all 1,753 clips. @5 = plays together with others, @8 = priority (V by a recording of the original for the first, H for the second; ARCADA02 3A42, 3BD6): starting a clip without the @5 mark ends every other clip without it, also one that repeats for ever, and the done scripts of those do not run. A clip is not started while one with a higher priority plays, except a mixed one with priority 0. V by recording (2026-12-13): a shot (priority 1) is silent while a speech (100) plays. A loudness number per clip in sixteenths is set to 16, unchanged, for every clip, and cannot go above (aud 276A, 3F48); the sum is cut off at the limits (11E4). H: in the original the priority of a clip that was cut off may count a little longer.
- **0xB** block of script operations (H): the same operations as scripts, used as a numbered list (`callFromBlock`, `randomCall`, `rotateCall` pick entry N).
- **0xC** image with its own hotspot (H), 6 bytes: value image id (a type 1), i16 x, i16 y. Same pixels, different hotspot.
- **0xE** palette: 236 entries of 4 bytes (R, G, B, unused), loaded into colours 10 to 245 (V for ARCALC by screenshot). The file's own palette always equals one of these; in most location files 530 is a different, shared one, probably for menus (H). Script 21 loads the palette whose number is in g14 and shows the background in g4603 (H).
- **0xF** sprite path (H): a list of steps, see below.
- **0x10** script.
- **0x11** sprite (layout V, flags H). The list also holds the sprite's paths and sounds; frame numbers count only pictures and texts. u16 @2 = u16 @4 = frame count n; value depth @12 (low = drawn first, behind); bytes @15 and @19 change hit-testing; byte @16 loads all images at once; byte @18 marks a sprite with extra colours. From @20: n value ids of frames (types 1, 0xC, 0x12; 4, 9 and 0xA are also accepted). Then 8 zero bytes or extra colours.
- **0x12** text item (H), 20 bytes: u16 colour @0, string number @4 (value @2 = font string, @4 = text string), value point size @6, i16 x/y offset @8/@10, greatest width/height @12/@14 (both set: lines are broken and cut), flags @16 (DrawText's). The size is a Windows font height. Flag 1 puts the sprite's position at the left edge, 2 at the middle, none at the right half; 4, 8 and none do the same from top to bottom (exe DA60, V for the menu by screenshot). `&` underlines the next letter. The fonts are ArcadeAmerica (ARA_____.TTF) and "Courier New Bold", which Windows replaces.

## Placing a sprite (V for one screen, M1c)
The sprite's position is the hotspot's anchor. For a frame of width w, height h and hotspot (hx, hy), with division rounding toward zero:
`left = x + hx + (1 - w) / 2`, `top = y + hy - (h - 1) / 2`. The scripts' (0, 0) is pixel ((W-1)/2, (H-1)/2), so (399, 299) at 800x600. Colour 0 is transparent in sprites. Mirrored placement is H.

Sprites are drawn in order of depth, low first. A depth, position or time of raw 0 means 0.

## Sprite path steps (lengths V; meaning V where the intro uses them, M2)
u16 step number, then fixed words (`v` = value operand). The same numbers are the *action* of call#90 / call#91.
1 animate (v first, v last, work, v frame ms) | 2 show frames together (4 frame values, v time, work, count) | 4 stamp into background | 5 move between two points (v speed, relative, v x0, y0, x1, y1, work) | 6 loop (count, count copy, distance back) | 7 mirror (v horizontal, v vertical, v dx, v dy) | 8 hide | 9 move to a point | 0xA move by a step (animate, v dx, v dy) | 0xB wait (v ms, work) | 0xC set position (v x, v y, relative) | 0xD timing mode | 0xE hold updates | 0xF frame time (v ms) | 0x10 frame range (v start, v first, v last) | 0x11 step time (v ms, v frame ms) | 0x12 show one frame (raw) | 0x15 run one script operation (byte length, then the operation) | 0x16 call a script (v script, count, v args; 2 * count + 6 bytes).
Fades are not steps: operations 0x0A and 0x0B hold all scripts. With a 256-colour screen a fade takes speed x 14 ms; under otvdm, which has no palette, a box closes over the picture instead (about 0.2 s).

## Collision
- No separate collision map was found. `collisionPair` (0x21) watches two sprites and runs a script when their visible pixels overlap (H; exe 37FE, spr 9B6 and 234B).
- Platforms and ladders (V on the first Alcatraz screen): script 1745 registers them by number: kind g3483, position g3611/g3643, sprite g4189. Script 1760 stores each sprite's rectangle in g3867 (left), g3899 (top), g3931 (right) and g3963 (bottom), right and bottom being one past the last pixel. Script 1761 then stretches ladders (kind 5) from the top of the upper platform to the bottom of the lower one.

## Program layout (disassembly findings, H)
- ARCADE.EXE segment 2: operation dispatch 0xCF88 with its jump table at 0xCFCC (entry op-1), lengths 0xCAD2, expressions 0x1F74, built-ins 0x0FA6 with table 0x0FC6 (entry N-27).
- Data segment (segment 5): global variable n is the word at `0x1556 + 2n`. DS:10E0 is the base for locals. Anchor text: `Mode640` at 0x1D9, `7THLEVEL.INI` at 0x1CC.
- Sprite DLL: the sprite list is sorted by depth and drawn from the front of the list; step dispatch 0x4A3E, jump table 0x4A62.

## Events and their scripts (exe 2CFA, 2E22, 3054, 3466, 2A9A; H unless a test is named in OPERATIONS.md)
- DS:1518 is asked about every key, DS:1516 about every mouse event: the answer 0 swallows it. DS:151E is asked when Pause is pressed, anything but 0 refuses; the menu and the intro always refuse. DS:151C gets 1 or 0 when the window gains or loses the focus; in the intro and the menu that script also skips the running scene. DS:151A runs when the window becomes active.
- Mouse: the topmost sprite under the mouse gets the click; without a script of its own the click goes to the last matching rectangle.
- Scripts posted by clicks, hotspots and sounds wait for the main loop; scripts of keys run at once.
- One round of the main loop: one message, the sprites, the timers, finished sounds, posted scripts, the run-once script.

## Script variables (meaning inferred from the scripts)
g5101 location countdown, seconds (600) | g5105 lives (max 99) | g5108 ammo (max 999) | g5031 difficulty 0-2
g5091/5092/5093 clock h/m/s | g5104 location | g5028 scene | g5003/g5004 screen size
`sys#N` calls script N; `call#N` is an engine built-in. Both are listed with the operations in `../OPERATIONS.md`.

## Reading the running original (Verified 2026-12-13, M1b)
`aaprobe run` has `listen <file.wav>`: it records what the game plays (Windows 10 2004 or later). `node tools/find-sounds.js <file.wav> ARCADE.BIN 609 967` tells when each clip was heard. `aaprobe play` prints the engine's sounds after `sounds on`. The gains are only good for comparing: plain Windows playback of a clip at full loudness measures about 2.15 on this computer, not 1. The engine's own window can be recorded too: `aaprobe run <arcadeamerica.exe> <any path> <output folder> "--start ARCALC.BIN --settings <file>"`.

`src/Probe` (`aaprobe`) runs the original under otvdm on a separate desktop, so nothing appears on the user's screen. Sound still plays.
- `node probe-setup.js <otvdm folder>` makes private copies in `out/probe`. Then: `aaprobe run out/probe/vdm/otvdmw.exe out/probe/game/ARCADE.EXE <output folder> ARCALC.BIN` with full paths, and commands on standard input (listed at the top of `Program.cs`).
- The first argument of ARCADE.EXE replaces ARCADE.BIN as the file to open.
- The game stands still until it gets WM_ACTIVATEAPP (command `activate`). The flag is at DS:5A9F. Posted keys work for the script keys and for walking.
- **The segment moves** shortly after play starts, and stale copies stay in memory. The live one is the one with a valid g5003 x g5004 screen size.
- `activate` also skips a running scene (DS:151C, in ARCALC script 30 calling script 10). To see the opening of Alcatraz in the original, change the private copy once more: in script 30 at +166 `sys#10` to `sys#19` (does nothing). In script 5668 at +158 `g5094 = 1` to `= 2` gives the music of the files instead of the CD.
- Example: `wait 8000`, `activate`, `wait 500`, `key 32` (skip the title), `wait 9000`, `vars 5105 5108 5101`, `shot name`, `down 39`, `fulltrace file 3000`, `up 39`, `quit`.
- `trace-compare.js` groups a recording into steps and compares several recordings.
- Changes in play are 41 to 43 ms apart because a script timer of 42 ms drives them, not because the game has a step.
- `record file` writes every changed word of the data segment from the moment the program starts (`src/Probe/Recorder.cs`); `trace-values.js` reads it. `film` takes screenshots at a steady pace, `sheet` puts them on one page, `font` loads a font for this Windows session and removes it at the end (the menu text needs both TTFs).

## Step rate (Verified 2026-12-13, M2)

Recorded from the start of the program through the intro to the menu (359 s, 1.3 million changes, 70,000 readings a second).

- There is no fixed step. The sprite pass changes a counter in DS:6060 on every round of the main loop; rounds were seen 2,400 times a second with one sprite, 400 to 600 in the busy intro scenes, 5,900 in the menu. These are lower limits: a round between two readings is missed. The numbers belong to this machine, the game depends only on the clock (`timeGetTime`).
- Intro without a key press: logo until 5.4 s (cut short by the probe's `activate`; left alone it stays for 12.7 s), scenes change at 56, 61, 87, 105 and 119 s, the intro file closes at 140.9 s, the menu is up at 152.1 s. The menu starts the demo after 60 s without input.
- The whole-game variables hardly change during the intro: it runs on sprite paths.
- g5105 lives (the panel shows one less, script 2081 in ARCALC), g5108 ammo and g5101 countdown seconds: **Verified** against the panel. In the recordings g4391/g4392 follow the player's x/y and g4389/g4388 the ghost's x/y (H).
- `aaprobe compare <folder of the original's pictures> <folder of the engine's> 'room1-?.png'` compares several pictures of one place and leaves out what moves.
- Script 1764 starts the game's main timer (number 7) at 42 ms, which agrees with the measured steps.
- `reference.js` writes the checksums in `../tests/reference.json` that the C# tests compare with.

## The engine next to the original (2026-12-13, M2)
`aaprobe play <ARCADE folder> <output folder> ARCSETUP.BIN < commands` runs the engine without a window and takes the same command file as a run of the original; `aaprobe match original.png engine.png` counts equal pixels; `aaprobe follow <film folder> <ARCADE folder> <output folder> ARCADE.BIN 143000 5000` finds the engine's moment for every picture of a film (6 minutes of work for the computer); `trace-diff.js` compares variables.

Verified:
- **Menu, Options, help, restore, password postcards, choosing keys, high scores, credits:** after the same keys all script variables are equal (107 that are not zero; only clock, screen size, mouse position and the idle time differ), and so are the seven Options settings written. The credits (three pages) are identical in every pixel. Where there is text, every letter has the same pixels; only its colour differs, see below. The "restore a game" window unfolds in 1,706 ms in the original and 1,708 ms here. Choosing Exit shows the credits and ends both. Not compared: anything done with the mouse, a complete password, a filled high-score table.
- **Intro:** the same 62 sprite events in the same order. Of 266 pictures of the original, 156 have an identical moment in the engine and 236 one that is at least 99 % equal; the rest catches two animations in a different phase, or the middle of a fade.

Differences:
1. **Text colours.** Under otvdm the original shows texts in wrong colours that change from screen to screen, some of them invisible (help page, menu title). The engine uses the palette colour the resource names: yellow, white and red. That this is what a 256-colour Windows showed is a Hypothesis; otvdm cannot show it.
2. **Fades:** palette fades of up to 1.4 s instead of otvdm's box, see above.
3. **Speed:** the engine's intro is about 5 % shorter (day scene 75.3 s instead of 79.3 s). Each animation step of the original starts counting when the main loop gets round to it, so a busy scene runs a few milliseconds late at every step. How much depends on the computer. The engine loses no time. To be decided with the feel of the game in M3.
4. **Demonstration and levels:** the menu plays Alcatraz after 60 s without input. Locations that cannot be played yet go back to the menu.

## Alcatraz (2026-12-13, M3)
- **Built-ins 90 and 91:** 90 does a path step at once, 91 adds it to the sprite's path. M2 had them the wrong way round.
- **Keys (standard settings):** the keyboard acts as the scripts' joysticks. Arrows walk, climb and look up; Z shoots; C jumps, with Left or Right a long jump; Shift pulls ropes and handles, and otherwise bumps with the belly; X is a second action (script 1854).
- **Loading a picture or sound** lets the sprites go on: one round before, and one for each full 8 KB read while more is to come. Platforms are measured by scripts in that time.
- **Rooms** (g5028): 0, 1, 2, 3, then 7, the finale. Pull the rope under the EXIT sign, facing it, about 20 pixels to its left. The room with the mallet (6): in room 2 pull the handle on the toilet several times until a hole opens for about 5 s, walk into it, pull at the mallet on top, and leave through the hole at the bottom right. g5103 is then 1.
- **Player** (variables of figure 0): g4391/g4392 place, g595 what it does (7 stands, 4 walks, 9 climbs, 2 jumps, 8 shoots, 15 pulls), g643 platform, g747 looks right. Platforms: g999 how many, g3483 kind (5 is a ladder), g3867, g3899, g3931, g3963 rectangle.
- **Commands for both** `aaprobe run` and `aaprobe play`: `hold key variable > value ms` keeps a key down until a variable passes a value; `pilot ms [talks] [shots]` plays the level. In the engine also `mallet`, `peaceful` (never shoots, as in the original), `watch`, `set`, `call`, `sprite`, `cursor`, `rules Countdown=Off Lives=Unlimited Ammunition=Generous Health=Normal VillainsOff=1` (the easier rules of M6, any of them; `rules` alone gives the original's) and `goto N` (location N, 1 Alcatraz to 11 Woodstock, as the menu's "Go to a location"), and `AA_SEED` for other random numbers; take numbers far apart. Where each file keeps the player's state and place is `src/Engine/Layout.cs` (moved from the probe in M6, which uses it for gentler jumping).
- `trace-path.js` compares the way a figure takes in two recordings. Results: `../ROADMAP.md`, M3.

## Saves and passwords of the original (2026-12-13, M4)
- `[Arcade America]` in `7THLEVEL.INI`: `SaveGame1` to `SaveGame20`, each with `Name` and `Info`. A free place is called "Empty Game Slot". A name left empty leaves the place free.
- `Info` is 19 characters, each a number plus 35: g5031 difficulty, g5093, g5092 and g5091 the show clock (seconds, minutes, hours; the hours in two characters), g5100 (2), g5104 location (plus 36), g5108 ammo (2), g5106, g5105 lives (2), g5098, g5029 points (3), g5030 (2). Values that do not fit in their characters come back smaller: the original's own limit.
- Scripts: 528 loads, 529 saves, 376 writes a password, 377 reads one (10 characters, g140 to g149). After loading, the map counts the location on by one.
- **Verified:** round trips of the engine's scripts (`tests/OriginalSavesTests.cs`), and a save written by the engine and loaded by the original in a private copy.

## Checking the real program (M4)
- `arcadeamerica --input <file>` takes the player's place, one command a line: `wait ms`, `play` (until the figure can move), `key`, `down`, `up`, `text`, `pad`, `stick x y`, `mouse x y`, `click`, `window w h`, `active 0|1`, `shot file.png`, `measure ms` (writes into `settings.log` how fast the pictures come; only true while the screen is on, Windows slows everything down to 30 a second when it is off), `option name value` (a line of `[Engine]`), `quit`. `plug`, `unplug`, `button n 0|1` and `axis n value` drive a virtual gamepad of SDL, the whole way a real one takes. Run it on the probe's hidden desktop with `--settings` and a file of its own.
- `aaprobe play` also knows `choices` (what can be pressed or clicked now), `texts`, `items`, and `look size outline Original|Plain hover` for pictures with the text options.
- Two recordings of the engine with the same keys are equal except for the wall clock (g61 to g64, g66, g67) and g5522/g5523, which also differ between two runs of one build.

## Playing whole locations automatically (M5)
All of this runs the engine, not the original, with no window and the same result every time.
- `aaprobe play ARCADE-folder outdir FILE.BIN < commands`: one command a line. `replay keys` plays a keys file at full speed and `tour keys` does the same while printing every room change and pull. `wait ms`, `key k ms` (held for that long), `down k`, `up k`, `reach x y ms` (walks there), `vars n n` (globals gN), `sprite id`, `sprites` (every loaded sprite with its path), `platforms` (with the player's place and STATE), `pairs` (collision pairs and the scripts they queue), `shot name` (picture into outdir), `quit`.
- `aaprobe explore ARCADE-folder outdir x seconds start=keys out=keys goal=cond,cond [keep=n] [luck=n] [rooms=n,n] [vars=n,n] [difficulty=n]` searches for key presses that reach the goal. The conditions are `room:n`, `piece:n`, `file:NAME`, `health:n`, `lives:n`, `ammo:n`, `end:1`, `gN:value` and `bN:bits`, and all must hold. `keep` is how many lives may not be lost; `luck` gives another search. It stops at screens with other rules (Oklahoma's scene 10). The new keys follow those of `start`, so every keys file starts from "Start new game".
- `aaprobe guide ARCADE-folder start-keys out-keys < commands` adds keys by hand. It takes the play commands `key`, `down`, `up` and `wait`, plus `go x y ms` and `pull x y var value ms`. `now` as the first line starts at once, without waiting until the player can move.
- `aaprobe travel ARCADE-folder start-keys out-keys NEXT.BIN` drives over the map from the end of one location into the next.
- Comparing with the original from a direct start: the original starts inactive and paused and needs `activate`; in `aaprobe play` leave `activate` out, because there it counts as a return to the game and skips the running scene (each file's focus script, 30 in ARCVEG). Align the two by the opening talk instead (about 8.0 s after `activate` in the original, 1.4 s after the start in the engine).
- Script reading traps: in the decompiler, `if (cond) {to X}` jumps when cond is false. The room variable is g1115 in ARCALC, ARCMAR, ARCMIA and ARCNEW, and g1114 in the other files. Label numbers in a file can be off by one from the shared ones.

## Palettes of a file (2026-12-14, M4b)
- Script 21 of every file loads the palette whose number is in a variable: g14 in ARCALC, ARCMAR, ARCMIA and ARCNEW, g13 in the others. Another script sets it first: one number in each file, two (606 and 744) in ARCSETUP. **Verified** with the running engine for ARCADE, ARCSETUP, ARCMAP and ARCALC (`tests/HdArtTests.cs`); read from the scripts only for the rest.

## HD pictures (our own format, M4b)
- One file for each game file: `NAME-xxxxxxxx.hdpack`, with the first digits of the game file's checksum. Head: `AAHDPACK`, int32 version (1), the recipe's name, the game file's name, its checksum (three texts as .NET's BinaryWriter writes them), int32 how many pictures there will be. Then for each picture: `PICT`, 16 bytes key, int32 length, uint32 CRC-32, a PNG file. New ones are added at the end; an unfinished or damaged one is ignored and made again.
- Key: the first 16 bytes of SHA-256 over the recipe, the kind (background or sprite), the size, the colours used and the pixels (`src/Hd/Recipe.cs`).
- Backgrounds have three channels, sprites four. The PNG lines use no filter, which makes unpacking three times as fast for a tenth more space.
- `aaprobe play` knows `hd folder`, `option HdArt 1`, `option SmoothMovement 1` (pictures are then 1600 x 1200) and `measure n`. `stamps` lists what is drawn (stamped into the background, then the sprites, with place and size), `hdmissing` only those without an HD picture, and `hdpic sprite file.png` saves a sprite's HD picture and counts its partly see-through pixels.
