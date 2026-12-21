# Native engine for Arcade America: roadmap

Status: **Proposed**, 2026-12-12, revised after a second review. M1 is done: M1a, M1b and M1c passed. M2 is done: the user looked and listened on 2026-12-13. M4 is done: the user accepted it on 2026-12-14. M4b is done: the user accepted the look and the movement on 2026-12-14. M6 is done: the user accepted it on 2026-12-20. M7 is done: the user accepted it on 2026-12-20; the project is public as `arcade-america-native`.

## Goal

A native Windows program that loads the player's own `ARCADE` folder, runs the original scripts, and plays the whole game without DOSBox or otvdm. Modern display, controls, saves and accessibility come as options on top.

## Rules

1. **Bring your own files.** No original art, audio, text, scripts or disassembly goes into this repository or a release. The engine asks for the `ARCADE` folder.
2. **Original behaviour is the default.** Every gameplay change is an option that can be switched off.
3. **`ARCADE` is never written to.** Changes are applied in memory as files load.
4. **Facts are labelled, and the code enforces it.** Every claim about the original is marked Verified (and how) or Hypothesis.
   - `CLAUDE.md` in this folder states the rule for anyone, or any agent, working on the engine.
   - One table lists every script operation and built-in function with its status and evidence.
   - An operation becomes Verified only with a passing test or a matching trace.
   - An unknown operation fails the tests with a clear error. In normal play it is logged by name, never skipped silently.
5. **Scripts are run, not rewritten.** If a level misbehaves, fix the engine, not the level.

## What we know

| | Size | State |
|---|---|---|
| Files | 17 | All parse |
| Images | 20,208 | All decode |
| Sound clips | 1,753 | Decode as IMA ADPCM; low nibble first, 22050 Hz, mono: Verified by listening (M1a) |
| Scripts | 13,590 | All parse; meaning of most operations still to be confirmed |
| Script operations | 70 (60 of them in the start-up and menu files) | 9 are control flow and expressions, mostly understood |
| Built-in functions | 21 | Those of the intro and the menu work |
| Music | 135 pieces | MIDI messages and pauses; all read |
| Placement and animation tables | 5 types, 27,951 entries | All parse; placement confirmed on one screen (M1c) |

Most location files use 56 to 59 of the 61 non-control operations (Woodstock uses 47), so finishing one level should cover most of the rest.

## Tech

- C#, .NET 10, MonoGame. Projects: `Formats` (file reading), `Vm` (scripts), `Engine` (sprites, collision, timers, audio), `Game` (window, input, options), `Tests`.
- The engine produces a description of each frame, and the renderer decides how to draw it. Scaling and filters therefore cannot affect gameplay.
- The original has no fixed game step (measured in M2): its main loop runs as fast as it can and everything is timed by the clock. The engine does one round per simulated millisecond, independent of the monitor. The bursts 1/24 s apart in play come from a script timer of 42 ms (script 1764).
- This folder is its own git repository (private remote `arcade-america-port`), so the game files next to it stay outside it.

## Checking against the original

The original runs under otvdm, so it is the reference.

- **Screenshots** of the original next to the engine's 800x600 reference mode.
- **Variable traces:** the scripts keep game state (lives, ammo, countdown, positions) in one numbered table. A small tool will read that table from the running original, and the same table is compared in the engine. This is a hypothesis until M1b tests it.
- **Human checks** are only for feel, sound and full play-throughs.

## Milestones

Sizes are relative: S, M, L, XL. Each ends with tests passing, updated notes, a commit and a plain-language summary.

### M1. Quick checks, then draw a level (M), highest uncertainty

**Pre-milestone (done 2026-12-12):** private repository, `CLAUDE.md`, decoding tools moved into `tools/`.

**First:** create the operation table from rule 4.

**M1a. Audio check (S).** Export about 10 clips as WAV, chosen to cover the different header variants, in both nibble orders. 
*Result (2026-12-13):* **passed.** the clips are exported (`tools/audio-check.js`, which also writes a listening page). The decoder in ARCADA02.DLL reads the low nibble first, with standard IMA tables, and the sound header says mono, 22050 Hz, 16 bit in all 1,753 clips. The earlier "high first is smoother" measure was misleading. The user compared both orders and chose low first; high first sounded like someone blowing into a microphone. Order, sample rate and channel layout are Verified.
*Done when:* you have listened, and the order, sample rate and channel layout are marked Verified or corrected.

**M1b. Memory check (S, time-boxed).** Find the variable table inside the running original. The disassembly gives its position in the game's data segment, and that segment holds recognisable text to search for. The address must be found again on every launch. Then check timing: reading from outside can catch the game halfway through a step, so readings must be matched to game steps.
*Done when:* known values (lives, ammo, countdown) are read correctly on three separate launches, and a short recording lines up step by step.
*Result (2026-12-13):* **passed.** `src/Probe` starts the original on a hidden desktop, finds the data segment by its texts and reads the variables without writing to the process.
- Three launches gave the same readings: lives 5 then 4, ammo 1000 then 999, countdown 600, 593, 591, 589. The on-screen panel showed the same numbers (it shows lives minus one).
- Changes come in bursts. In normal play they are about 1/24 s apart, and the probe reads about 4,000 times a second, so readings can be grouped into steps.
- In the 9-second entry recording 640 of 645 changed variables took the same values in the same order in all three launches. In the 3-second recording with a key held, the player's and ghost's positions matched exactly; 12 of 73 variables differed, among them the clock, the countdown and some animation counters.
- *Limits:* the game was started from a private copy with one number changed, so that Alcatraz opens directly. A key press is not yet tied to an exact step, so M3 needs traces compared by step and value, not by time. Random numbers were not controlled.

*If it fails or takes twice the time allowed:* stop, record why, and change M3's finish test to screenshots and video before going further.

**M1c. Draw a level (M).** Work out how images become a scene.

- Port the file readers to C#, tested against the Node tools' results.
- Decode the remaining tables. Results are in `tools/FORMAT.md`: `0xC` placed image, `0x11` sprite, `0x12` line of text, `0xF` sprite path, `0xB` numbered list of operations.
- Find which palette each scene uses, and where collision data lives.
- Build a small viewer for scenes and animations.

**Done when:** M1a and M1b have a recorded result; the first Alcatraz screen is drawn from the files and matches a screenshot of the original, apart from moving objects; and the collision source is identified.

*Result (2026-12-13):* **passed.**
- The C# readers give the same checksums as the Node tools for every picture, sound, palette, script and table in all 17 files.
- The first Alcatraz screen is drawn from the files. Against 24 screenshots of the original, all 350,021 pixels that never changed are identical. Taking each pixel's most common colour, 474,292 of 476,703 are identical; the other 2,411 are the player standing in place and the panel's face and texts.
- The list of objects on that screen (`src/Engine/Scene.cs`) was written by hand from the scripts. Running the scripts is M2.
- *Not drawn yet:* texts (they need the game's fonts, M2), the player, enemies and other moving objects.
- *Collision source:* no separate collision map exists in the files. Platforms and ladders use the rectangles of their sprites (checked against the running original for all 11 on this screen). Other contacts use overlapping visible pixels of two sprites (read from the disassembly, Hypothesis).
- *Palette:* the colours match, but ARCALC's palettes are all the same, so *which* one is selected is still a Hypothesis.

### M2. Boot to the menu (L)
- Script interpreter: expressions, control flow, timers, script calls, switching between files.
- The operations and built-ins used by `ARCADE.BIN` and `ARCSETUP.BIN`.
- Sound effects, first music playback, text with the game's own fonts (loaded, not installed).
- Full variable-trace tool for the original, if M1b succeeded, plus the measured game step rate.

**Done when:** the engine plays the intro, shows a readable menu, and Options changes are remembered.

*Result (2026-12-13):*
- `dotnet run --project src/Game -c Release` plays the intro and the menu by running the original's scripts. Options are kept in `%LOCALAPPDATA%\ArcadeAmericaEngine\settings.ini`, never in `ARCADE`.
- The comparison with the original, and the list of differences, is at the end of `tools/FORMAT.md`.
- The user's check (2026-12-13): **passed.** The ringing in the intro never stopped; it was an engine mistake, confirmed against a recording of the original and fixed. After that the intro's sound was good, and the menu's music, text colours, mouse and remembered Options were fine.
- Choosing "start game", a saved game or a password, or waiting a minute, leads to a level. The engine says so in the window's title and goes back to the menu.
- *Not done:* joysticks (see M4), dragging sprites and the mouse's hover script (no file of the intro or the menu uses them), a picture that stays while a level loads (M3).

### M3. One complete level (XL), go / no-go
- Sprite movement, collision, jumping, shooting, belly bump, pulling, enemies, levers, HUD, countdown, death and game over.
- Keyboard controls as in the original.
- The game's own mouse cursors (asked for by the user). ARCADE.EXE holds seven: arrow, hourglass, crosshair, eye, mouse, hand and an empty one; the scripts use the arrow, the hourglass, the empty one and Windows' standard arrow. They are read from the player's ARCADE.EXE while running, never copied into this repository.

**Done when:** you can play Alcatraz from start to finish; a scripted run gives the same variable trace as the original within an agreed tolerance (or matches by screenshots and video, if M1b failed); and you judge that jumping feels right.
**Decision point:** continue, or fall back to the script mod, which stays possible throughout.

*Result (2026-12-13): **passed, go.** The user has played it and decided: the engine continues. After the repair below they confirmed that the sound works, and that jumping, speed and controls feel right.*
- "Start new game" leads over the driving map and the opening scene into Alcatraz, and from the results card back to the map. Las Vegas and everything after it go back to the menu. The menu's demonstration plays Alcatraz too. No level logic is written by hand; the scripts run all of it.
- An automatic player (`src/Probe/Pilot.cs`, scripted keys only) finishes the level in the engine by both ways: the direct one, and through the hidden room with the mallet, which has another ending. The same player finishes the direct way in the original. Game over, time up, name entry and the high-score table were checked by pictures of the engine.
- **Tolerance used** for runs with the same keys: the player passes the same places in the same order, within 1 pixel; a move takes as long as in the original within 2 %; what hangs on animations, like shots, may be up to 15 % shorter. Whole runs through the level cannot be compared value by value, because the enemies' random numbers start from the time of day.
- **Measured** (`tools/trace-path.js`, three command files): 116 moves one after the other took 69.1 ms each in the original and 69.2 ms in the engine; climbing the longest ladder took 2.00 s in both. Rooms 0 to 3, the finale and the results: at least 99.5 % of the still pixels are equal, and the rest lies in the panel at the top.

| Difference | Size | Cause |
|---|---|---|
| Shots while the key is held | every 168 ms instead of 190 ms | The scripts ask for 2 x 83 ms. The original starts counting each picture when its main loop gets round to it, 12 ms late here; it depends on the computer (Hypothesis) |
| Dying, until the player stands again | original 6.0 and 5.8 s, engine 5.5 and 6.3 s | varies from time to time in both; too few runs to say more |
| First jump from the opening | lands 1 pixel further right | the jump's pictures start one picture earlier; the original's show up late (cause not proven) |
| One climb stood still for 0.6 s in the original | once in three runs | unknown, perhaps the test environment |
| Jumps and falls started from another place | up to a whole step (15 pixels) | scripted keys arrive at slightly different moments; not a difference of the jump itself |
| Colour of the panel's text | see M2 | otvdm shows wrong text colours |

- **Decision on speed:** the few milliseconds the original loses per picture in busy scenes are not imitated. Walking, climbing and jumping run on the scripts' timer and are equally fast without it. If the user finds shooting too fast, a delay per picture can be added as an option.
- *Not compared with the original:* the hidden rooms 4 to 6, the mallet ending, the driving map, game over and the sounds of the map (those are only known to be played). Random keys in rooms 0 to 6 on all three difficulties and on the map met nothing unknown.
- **Sound, after the user missed attacks, jumps and the car's sounds and dialogs (2026-12-13).** Two causes. (1) The options "Foreground audio" and "Special effects" were off in the engine's settings file; then the scripts leave out nearly all clips, as in the original. Started with `--start ARCALC.BIN` the level does not read these options and plays everything. (2) The clips went through MonoGame's sound library, which Windows plays softer here than ordinary program sound: 0.57 against 2.15 for the same clip in the same kind of recording, next to music at full loudness. They now go through `waveOut` like the original's, added up by its rule (`src/Platform/WaveMixer.cs`). Recordings of both programs with the same keys: shot 1.76 in the original and 1.75 in the engine, jump 1.80 and 1.79, opening speech 2.14 to 2.22 and 2.11. The first shot during a speech is silent in both, and the speech ends. Once in the opening 20 ms are missing in the recording; the mixer was not late then, so the cause lies behind it (not found).
- **The ghosts' talk at the start of the level (clip 2526), which the user found too quiet (2026-12-13):** equally loud in both programs, measured in pieces of half a second (gain 2.38 to 2.40 in the clearest ones). The recording itself is quiet: about 4 to 7 dB below the loud effects of the level. Started directly the original takes its music from the CD (g5094 = 1) and was silent behind the talk; the engine plays the music of the files (g5094 = 2) behind it. With the music of the files the original is as loud as the engine (recorded 2026-12-14; -25 to -32 dB in the gaps between the effects in both). Louder speech is an option of ours, see M4. In the engine 20 ms are missing about 4 s into this talk, see above.
- **The opening scene's talk overlaps in the original too (the user asked, 2026-12-14, Verified by recording):** the scene's recording (clip 5463) already has the ghosts' laughter in it, softer, from 6.0 s and parts of it again from 12.3 s; script 4565 then plays the same laughter (clip 5462) on top. Both programs play both clips. The second one starts 9.66 s into the first in the original under otvdm (three runs, equal to 0.01 s) and 8.39 s in the engine. Most of that is the fade-in: the recording waits for it, the sprites do not, and it takes 1.4 s in the engine (a 256-colour screen, Hypothesis) and about 0.2 s under otvdm. So on the computers of its time the difference was probably the engine's. Not changed.
- *Not known:* when the original frees pictures from memory (the engine keeps them); this would only show as short pauses.

### M4. Modern basics (M)
- Full screen and windowed, aspect-correct and integer scaling, optional smoothing.
- Analog sticks and gamepads, remapping for everything.
- Save anywhere, plus compatibility with the game's own save slots.
- Readable text: larger size, outline, plain-font option.
- Menu entries change colour while the mouse is over them (asked for by the user), as an option. An addition of ours: the original's menu has no hover scripts.

**Done when:** the whole of Alcatraz can be played on a gamepad in full screen, and saved and resumed mid-level.

*State (2026-12-14): **done.*** The user played with a Nintendo Switch controller (works) and found full screen correct on their own monitor. Other gamepads are untested.
- **Engine options:** F10, or Menu/Start on the gamepad, at any time. The game, its sounds and its music stand still meanwhile. Separate from the original's Options. Stored in the same settings file, section `[Engine]`.
- **Display:** window or full screen (Alt+Enter), proportions always the original's, as large as possible or whole multiples, three kinds of smoothing. The window counts in real screen pixels. Mouse positions are tested at many sizes and at 125 %.
- **Gamepads** are mapped to keys: the scripts give a joystick and the keyboard the same handlers (ARCALC 1806, 1807; ARCMAP 6271), so nothing is lost, and the original's joystick path is not ported. "Input: JoyStick" in the original's Options now keeps the controls. Every button and key can be changed; an input belongs to one action only. In menus the direction pad goes from entry to entry; names are spelled with up and down. Unplugging the gamepad in use opens the options.
- **Saving anywhere:** quick save F5, quick load F9, and eight places in the options, as files in `saves` next to the settings. A loaded game waits for a press. During a fade (up to a few seconds) the save waits for its end. A save belongs to one version of the engine's state and to the same game files; otherwise the program says so and goes on.
- **The original's saves and passwords** work by the original's rules: they keep the location, score, lives and time, not the place in the level. "Saves of the original" under Load copies them from `7THLEVEL.INI`, which is only read. A save written by the engine was loaded by the original with the same values (Verified in a private copy).
- **Readable text:** up to 130 or 150 %, outline, plain letters (Windows' Tahoma), and menu entries that light up. They change the drawn picture only. Every text grows as far as there is room; `tests/PictureOptionsTests.cs` checks menu, Options, help, lists full of wide names, level panel, results and name entry. Behind a window of the game the panel goes back to the original letters, because the game then keeps the screen as one picture.
- **Sound (asked for by the user, 2026-12-13):** speech "Original", "Louder" or "Loudest", and music and effects in percent of the original. All start at the original, which then sounds as before to the last sample (tests). Louder speech is raised without being cut off, and the other sounds go down while somebody talks (`src/Platform/SoundLevels.cs`, `WaveMixer`). In recordings of the ghosts' talk the quiet parts gain about 3 dB with "Louder" and 5 to 7 dB with "Loudest", the loud parts 1 to 2; the music is back at once afterwards. Which clips are speech is read from their priority (Hypothesis, `SoundClip.IsSpeech`), so single clips may be taken for the wrong kind, and the locations of M5 need a listening check. Long scenes of the intro are one recording with talk and music together: they count as effects. *Not judged by ear yet.*
- **Nothing changed for the original's behaviour:** the last M3 engine and this one, with the same keys, write the same script variables at the same moments (16 MB of changes in one complete run through Alcatraz). Two of 2,029 variables and the wall clock differ between any two runs. Rooms 0 to 3 and the finale still have at least 99.5 % of the still pixels of the original, and walking takes 69.2 ms a step against 69.1 ms.
- **Automatic player through the gamepad's buttons:** finishes Alcatraz with the direction pad, with the stick, and by way of the mallet. Intro, menu, map, results card, the game's own SAVE and name entry have been gone through with gamepad buttons only.
- Tests: 303 passed, 0 failed, 0 skipped.
- *Not checked:* Xbox, PlayStation and other gamepads (a virtual one of SDL and a real Switch controller were used), the physical mouse at other scales, how the dead zone feels.

### M4b. HD art and smooth movement (M)
Asked for by the user on 2026-12-13, after a test on Alcatraz art. Starts when M4 is accepted. Two separate options, both off by default.

**HD art**
- A converter makes 2x pictures from the player's own files, on their computer, into a cache folder outside this repository. They are never committed or shipped.
- Backgrounds: clean the dither first, then waifu2x. Without the cleaning the dither turns into a woven texture. Sprites: waifu2x only, transparency kept.
- The engine draws the HD picture where there is one, otherwise the original. Collision, mouse hits and scripts always use the original pictures.
- To solve: mirrored sprites, pictures stamped into the background, palette changes and fades, seams between a body and its separate mouth or arm pieces, graphics memory.

**Smooth movement**
- Sprites glide between two script positions at the monitor's rate; every original drawing stays. Drawing only: the scripts' positions, timing and collisions do not change.
- To solve: no gliding through teleports, room changes and restored saves; pieces of one figure stay together; how much later the picture may show (measure it); whether feet seem to slide.

*Test results (2026-12-13, 2x, on this laptop's Intel graphics):*
- waifu2x (cunet model, no noise reduction) gave clean outlines on the player, a ghost and three backgrounds. Very fine detail, such as a wire fence, changes slightly. All 20,208 pictures would take an estimated 1.5 to 2 hours there; the user's RX 9070 XT is untested.
- AI in-between drawings (RIFE, the engine of Flowframes; models v4.6 and anime) were rejected: hands, feet and faces become see-through or smeared. Neighbouring drawings in a sprite's list overlap by a median of 34 %, and many figures are built from separate pieces.
- ToonCrafter was not run: 16-frame clips of 512x320, 10 to 24 GB of graphics memory, and it invents new drawings that would need checking by hand.

**Done when:** Alcatraz can be played from start to finish with each option alone and with both; with both off the picture is the same as before, pixel for pixel; with them on the scripts' variables are the same as without; and the user likes the look. The other locations are converted and checked as M5 reaches them.

*State (2026-12-14): **done.*** Built, tested and measured; the user likes both the HD look and the smooth movement.

How it works
- F10, Display: "Smooth movement", "HD art", and the page "HD pictures", which shows what is there and makes what is missing while one plays. Stored in `[Engine]` as `SmoothMovement`, `HdArt`, and by hand `HdFolder` and `Waifu2x` (other places for the pictures and the program). `src/Convert` does the same without the game, also on another computer; the folder `hd` can then be copied next to the settings.
- With one of the options on, the picture is put together in 1600 x 1200 true colours by the processor (`src/Engine/FineComposer.cs`), so the graphics card holds one picture only. With both off the old way is taken.
- waifu2x is not part of this repository. It is `waifu2x-ncnn-vulkan` by nihui, MIT licence, https://github.com/nihui/waifu2x-ncnn-vulkan (tested: release 20250915, model cunet, no noise reduction). It is found in a folder `waifu2x...` next to the game's folder or further up, also inside `art-tools`. Without it, or without pictures, the game is drawn as always and the options say what is missing.
- An HD picture is found by a checksum of its pixels, its colours and the recipe, so one of other game files is never shown.

The points to solve
- *Mirrored sprites, fades, the colour change under the mouse:* done to the HD picture in the same way as to the original one.
- *Palettes:* pictures are made for every palette that a file's scripts load (one per file, two in the menu's). With any other palette the original picture is shown.
- *Stamps:* the engine remembers what was stamped into a background and draws that in HD too. A saved game holds only the result; the background is then recognised among the file's pictures, and what is different is drawn on top as it was. Saves are the same with the options on and off. No stamp was seen in normal play of Alcatraz.
- *Halos:* colours are continued over the edge of a sprite before enlarging, and its shape is enlarged separately.
- *Seams:* soft edges are closed where two pieces touch.
- *Texts* are drawn again at twice the size, also with the larger, outlined and plain letters.
- *Gliding* lasts as long as the sprite's own time between two steps. Steps over 100 pixels, new rooms, loaded games and places set by a script without a movement are shown at once. Pieces that make the same step take the same time, and what appears on a gliding figure joins it. Some steps move only a drawing's anchor and not the figure (the ghosts); they are recognised by the visible pixels. No moving camera was found in the files played so far.

Measured (this laptop: i5-13450HX, RTX 5050, screen 1920 x 1080 at 144 Hz)

| | both off | smooth movement | HD art | both |
|---|---|---|---|---|
| Pictures a second (window 1600 x 1000) | 60.0 | 142.8 | 60.0 | 138.9 |
| Making one, average | 3.2 ms | 3.0 ms | 4.1 ms | 3.3 ms |
| Memory of the program | 106 MB | 156 MB | 164 MB | 168 MB |

- *Memory for HD pictures* grows with what was seen: 15 to 30 MB after a few rooms, 400 MB at most.
- *Loading:* 0.3 s once after the start, 40 to 50 ms for a new room, up to 15 ms when a large drawing is seen for the first time. The sound and the game's clock go on meanwhile.
- *Making the pictures:* Alcatraz (1,960) about 2 min, menu (189) 35 s, map (2,117) 2 min 40 s, intro (1,351) 1 min 26 s; together under 7 min and 244 MB. The RTX 5050 did it. The user's RX 9070 XT is untested. On the Intel graphics waifu2x finished its work but did not end by itself; the converter then ends it.
- *Later by smooth movement:* a movement starts in the same moment as before, and the figure arrives one step later. While walking the player is seen 7.6 pixels behind on average, which is 35 ms; at most 15 pixels and 70 ms.
- *Feet:* they slide a little. In the original the foot on the ground keeps its place from one drawing to the next; with gliding it moves up to 15 pixels with the figure and jumps back with the next drawing. That cannot be avoided without new drawings.

Proof
- Both off: checksums of 4,484 pictures (Alcatraz from start to finish, the intro, menu and map), recorded with commit `bf9531a`, are the same (`tests/SamePictureTests.cs`).
- The automatic player finishes Alcatraz with each option and with both. With a clock that does not depend on the day, every change of every variable and the state at the end are the same as without (`tests/BothOptionsTests.cs`). Recordings with the real HD pictures against `bf9531a`: 999,131 changes, equal except for the wall clock (g61, g63, g66, g67).
- Looked at: rooms 0 to 2, menu, Options with large letters, map and intro, next to the originals. No halos or seams were seen. Left over: in a few rough places of the backgrounds a trace of the dither stays, and sprites drawn with a dot pattern (the stone platforms) keep it, because sprites are not cleaned.
- Conversions stopped from the menu, by closing the program and by killing the converter went on where they were.
- Tests: 346 passed, 0 failed, 0 skipped.
- *Not checked:* 1920 x 1080 and full screen at 144 Hz with the screen on (the picture rate was measured in a window), other computers and graphics cards, the locations of M5.

### M5. The whole game (XL)
- Map screen, remaining locations, bosses, bonus scenes, passwords, high scores and ending.
- One location per step, each checked against the original.

**Done when:** the game can be completed from new game to ending, with no unknown operations logged.

*State: **in progress** (begun 2026-12-14).*

**Order** (read from the scripts: ARCMAP 6275 opens the files, 6254 counts on by one; the scripts' own title texts agree)

| Nr (g5104) | Location | Files | Form |
|---|---|---|---|
| 1 | Alcatraz | ARCALC | platforms |
| 2 | Las Vegas | ARCVEG | platforms |
| 3 | Grand Canyon | ARCCAN | platforms |
| 4 | Mount Rushmore | ARCRUS | platforms |
| 5 | Oklahoma | ARCOKL, ARCOKL1 | a field seen from above, nine screens; hidden second file |
| 6 | Alamo | ARCALA | platforms |
| 7 | Mardi Gras | ARCMAR | platforms |
| 8 | Miami | ARCMIA, ARCMIA1 | like Oklahoma |
| 9 | Washington | ARCWAS | platforms |
| 10 | New York | ARCNEW, ARCNEW1 | platforms; second file |
| 11 | Woodstock | ARCWOO | the ending, three versions, then the menu |

**Steps**
1. Start every file directly, and let nothing unknown pass. *Done: no file uses an operation the engine does not know.*
2. One location after the other in this order: played to the end by the automatic player, with and without its piece; compared with the original; random keys on all three difficulties; options of M4 and M4b.
3. Map between all locations, saves, passwords, continuing, demonstrations, high scores.
4. The three endings, and one run from "Start new game" to the ending.

**Engine mistakes found with the new locations**
- A picture placed by a table reports the number of its place, not that of the bitmap. Without it the ride on the turning rope in Las Vegas stood still.
- Operation 0x19 was missing: a sprite leaves the loops of its path at the next turn.
- Built-in functions 90 and 91 do nothing when the number is not a sprite (the original's check at 660A). The finale of Las Vegas does that when it is opened out of turn.

**Compared with the original** (room pictures: each room opened by the developers' shortcut in the original under otvdm and in the engine, six pictures 0.7 s apart, `aaprobe compare`, which leaves out what moves; tools/out/m5/rooms.sh)
- Of the pixels that stand still, 99.3 to 100 % are the same in every room of Las Vegas (0 to 8), Grand Canyon (0 to 4), Mount Rushmore (0 to 5), Oklahoma (0 to 8), Alamo (0 to 4), Mardi Gras (0 to 4), Miami (0 to 8), Washington (0 to 6) and New York (0 to 2). The differences lie in the top strip (clock, score, counters), because the two games do not reach a room at the same moment. Las Vegas rooms 1 and 4 have 98.5 and 98.9 %: there the moving rides stand still long enough to count.
- Alamo room 5: 94.9 % of only 8772 still pixels. The room is full of moving enemies, and the pictures show the same room.
- Not compared: New York room 3 (the shortcut did not open it in the original, which stayed in room 0), the second Las Vegas run's room 6, ARCOKL1, ARCMIA1, ARCNEW1, Woodstock, the map between locations and the endings.
- *Passwords give 5 lives, 10 ammunition and 4 health* whatever the run had: that is the password screen's own script (ARCSETUP 377, offsets 1258 to 1282), which the engine runs as it is, so the original does the same.
- *Sound in the engine* (the whole automatic run with the probe's sound log, which now marks speech): every location plays its sounds, from 23 in the ape scene to about 900 in Mount Rushmore, with 20 to 54 different clips. Every location speaks (1 to 29 lines in this run), and no speech starts while other speech still plays. This shows that sounds play and talk does not overlap; it does not show that they are the same sounds at the same moments as in the original.
- *Options of M4 and M4b in every location:* saving and loading go on exactly when saved about once a minute through the whole run (`TheRunGoesOnExactlyAfterASaveInEveryLocation`). With HD pictures and smooth movement on, the whole run ends in exactly the same game state (`TheWholeRunIsTheSameGameWithHdPicturesAndSmoothMovement`). With both off the picture is the original's, as before. The gamepad, the text options and speech loudness were not checked location by location: they work on all input, texts and speech alike, and were tested in M4 on Alcatraz.
- *HD pictures of every file* were made (20,162 pictures in about 7 minutes with waifu2x on this computer). Looked at in a section of one room of every location at full size: no seams, halos or stray dots on backgrounds, figures, the map or the numbers. *Edges against bright backgrounds stay stepped,* most visible on Washington's red curtain platforms: every picture has its HD version (checked with `aaprobe play`'s `hdmissing`), but waifu2x gives the outline back almost black and white (7 partly see-through pixels in the curtain's 226 x 60), so the stair steps of the original's edge come out twice as large. This holds for every figure; against dark backgrounds the black outlines hide it. Softer edges would need a new recipe and new packs (a choice for the user, not done).
- *Timing and sound against the original* (2026-12-15; tools/out/m5/tm.sh: each location started directly in both programs, its opening scene played, then 2.5 s right, 2.5 s left, 1.2 s right; the figure's place recorded in both and the original's sound recorded):
  - **Walking:** the same steps in the same order (15 pixels each, 42 ms apart, in both). On average a step took 56.3 / 55.3 ms (original / engine) in Las Vegas, 60.6 / 57.9 Grand Canyon, 56.4 / 54.9 Rushmore, 71.3 / 70.3 Alamo, 60.9 / 56.0 Mardi Gras, 83.6 / 82.8 Miami, 58.5 / 55.3 Washington, 57.1 / 52.1 New York. *Cause:* the original under otvdm leaves out a picture now and then (a step of 84 instead of 42 ms), as M3 found in busy scenes; the engine does not imitate that (M3's decision). Oklahoma not measured: started directly its figure is not where the probe looks for it.
  - **Starting again after a fall:** 736 ms in the engine every time, 760 to 876 ms in the original (cause: probably the same left-out pictures, Hypothesis). After it the two runs part ways, because the next key press finds the figure in another state: no difference of the game.
  - **Sounds:** each location's opening talk starts at the same moment in both (8.0 s after the game is activated, within 0.05 s), and the first sounds of the level come within about a second of each other. Of 333 clips the engine started in the nine locations, 262 are heard in the original's recording at the same moment, within 2 s (15 of 18 Las Vegas, 12 of 21 Grand Canyon, 15 of 25 Rushmore, 51 of 57 Oklahoma, 43 of 49 Alamo, 44 of 59 Mardi Gras, 16 of 18 Miami, 26 of 33 Washington, 40 of 53 New York). The others are enemies' sounds with random timing, sounds of falls that happen at other moments once the runs have parted, and clips covered by louder ones (half of them match at 0.4 to 0.6, below the 0.6 needed). No clip was found missing as a rule; one example checked by hand: Las Vegas's falling cry (1436) seemed missing, but it is there 0.6 s before each landing, as in the engine (0.5 s).
  - **A trap for such comparisons:** the original starts inactive and paused; the engine started by the probe was running already, and the probe's `activate` then counted as a return to the game, which stops the talk and skips the opening scene (script 30, as in the original). The game's window does not pass on its first activation, so players are not affected; for comparisons leave `activate` out in the engine.
  - Not compared: jumps, enemies and bosses one by one, the side files (they stay black when the original is started in them), Woodstock and the map.

**What each location wants** (M6 needs this: where the game does not tell the player what to do)

Common to all: room g5028, countdown g5101 (shown as minutes and seconds), piece found g5103, pieces won g5100 (one bit each), lives g5105, health g5106, ammunition g5108. Leaving without the piece is possible everywhere; only the bit is missing then.

- **Las Vegas:** five rooms. The exits of the first four are handles. *Piece, obscure:* pulling the box on the third room's platform at the top of the circus opens a hole at the bottom ladder. Behind it: up on the turning rope, stand on the upper left platform until the green one has seen you, then go down to the middle and wait under it. The coin falls there, and must be pulled. *Last room, very obscure:* the machines only ever show the letters O J O J. That is the hint: type O, then J, then pull the lever (looking left). It works from the 3rd, 4th or 5th pull on, by difficulty.
- **Grand Canyon:** four rooms. Planks hang in the air; some sink or tip (kept in a list by kind). *Piece, obscure:* in the last room pull the bone that sticks out of the rock below the middle; the cave door at the upper left then shows the piece, which must be pulled too. The last room has three parts (g4517); the exit of the third is a handle at the top right. Falling into the water costs a life but is often the quickest way back down.
- **Mount Rushmore:** five rooms and a hidden one behind the mouth of the second. *Piece, obscure:* in the hidden room a pickaxe hangs in a cage overhead. Shoot upward (hold Up and shoot) five times; you must bring the ammunition with you. The finale room has several parts (g4513).
- **Oklahoma:** a field of nine screens seen from above, joined at the edges as on a ring (the top of the lowest row leads to the bottom of the highest). *Piece, very obscure:* knock down at least three of the four leaning corn stalks in the left middle screen (bits 12 and 13 of g5050, bits 0 and 1 of g5051). That opens a wall in the middle screen, which you must enter from below. Walk into the bush: a motorbike rides a loop, and the jump key must be held as it leaves the ramp. If not, a life is lost. A hole in the top middle screen leads to the second file, ARCOKL1: a bonus scene of falling cows and cow pats, crossed to a portal on the right, which leads back to screen 7 (played by the automatic player, no life lost; its rules beyond that not read). The exit is at the right of the top right screen; the start is at the bottom left.
- **Alamo:** six rooms. Room 1 is a side room behind the big door of room 0, with bullets and an extra life; its purple door leads back. *Room 3, a hidden room (found and played 2026-12-20):* in room 2 a horseshoe sticks out of the barrel at the top middle (sprite 3238 at 0,-166). Touching it (any state but 15) opens a window of 5 seconds (ARCALA 2957, 2967): standing then on the top-left platform, where room 2 begins (-270,-168), takes the player into room 3 (3116). Room 3 is a dark arena with four flaming wheels. Every 2 seconds a drop falls from one of them, chosen at random, straight down to the platform below and splats there (3132, sprite 3161; seen in the engine: from the wheel at the top middle left it lands on the middle platform's left end, as in the longplay). A drop that touches the player is a hit (3131, 3133, 1494; seen in the engine: the player standing at the arrival swirl went into the hit state). *Room 3 is run as a bonus game* (g25 = 1, ARCALA 1757, 310, 1756; read): on entering, health is put aside; a hit there takes no health but is counted (g27; what more than three hits do, g610 = 1508, is not known); leaving puts the health back as it was; the lives counter there shows lives plus angels caught minus one. The player arrives in a purple swirl on a short platform at the bottom left (-289,189); about a second later the same sprite moves to the bottom right (216,158), where a swirl stands as the other way back (3194, 1918; both lead to room 2). The automatic player left the other way: it stepped right off the arrival platform, fell through the gap below the middle platform and was back in room 2 on the top-left platform, with the same lives and health (engine, 2026-12-20). The grey pot hanging from the middle platform is sprite 2086. Coming back that way, the horseshoe in room 2 does nothing (3118 sets g4551 to 0, 2957 then skips it), so the room is entered once per visit to room 2. The automatic player went in and back (`TheAlamosHiddenRoomIsPlayedAndLeadsBack`, no test settings). *Hypothesis, read only:* hitting the angel that bounces around the room with something the player takes up there (sprite 2086, aimed with the arrows, 3136, 3137) gives an extra life (1933); a 15-minute search of the automatic player did not manage it. *Seen in the original (longplay, 40:20 to 40:44, stepped through by the coordinating session; video only, positions rough):* in room 2 the player touches the horseshoe, a purple swirl opens at once on the top-left platform, the player jumps into it and arrives in room 3 in a swirl at the bottom left; the room as the engine draws it (pole frame, four flaming wheels, the angel at the top middle, the grey pot under the middle platform, two orange creatures); the player steps off the arrival platform, falls through the gap and is back in room 2 on the top-left platform. *Open difference, the life (2026-12-20):* the original loses a real life here: the longplay shows 6 lives before room 3, 5 after with the counter dimmed as in a restart, still 5 in room 4 and 4 after the next death, so the lives variable itself went down. In the engine it does not: with 5 lives set in room 2 before entering, the lives variable stays 5 before, inside and after, whether the player falls or is hit by a drop. The scripts as read agree with the engine: a fall below the bottom of room 3 goes to 1493, which in a bonus room (g25 = 1) ends the bonus through 1756 (health back, out to room 2) instead of the death (1511) it is in other rooms; a hit there is counted, not taken from health. A death in room 3 would restart through g1113 = 1508, back to room 2, which is what the video shows. So in the original the player died in room 3 by some way the engine does not take, or g25 was not 1 at that moment. Candidates, none checked: the drop hitting the player in the air (1494 in states 2, 9, 10, 11), and the bonus room's hit count over 3 (1757: g610 = 1508). The engine is unchanged: nothing read says it should do otherwise. Settling it needs the original's variables during that fall (the probe cannot start room 3 directly). The swirl on the top-left platform matches the scripts (1999 moves the swirl sprite 1978 there for the 5 seconds); a timer at the top right in the video ("0 07", unreadable) has not been looked for in the engine. *Way on, obscure:* room 0 has a chain of three cannons that turn by themselves. Jump down into the first (left) one from the plank above it; the game takes you in only when you fall into it from that plank. Press shoot when the cannon points at the next one: on easy two or three of its eight directions are right, on medium and hard only one. Two hits and the third shot put you through the window at the top right into room 2. Leaving room 2 by its exit at the top right drops you into room 4 and costs a point of health. *Piece, obscure:* in room 4 pull the horseshoe at the left (it only gives the piece when the room was entered normally), then touch what appears. Room 4 has a chain of four cannons by the same rules, which leads to room 5, the finale.
- **Mardi Gras:** rooms 0 to 2 in order, room 3 a side room (Verified by the automatic player). *Piece:* in room 1 pull standing on the plank in the middle, above the purple door (seen by the automatic player; what exactly is pulled not checked). The end is in room 2: stand in a small area at the top middle (x -80 to -40, y -145 to -100, script 3155). With the piece the location ends; without it you go to room 5.
- **Miami:** nine screens of water seen from above, like Oklahoma. *Piece, very obscure:* in the middle screen (4) three reed posts stand on the top logs. Knock them by dashing into them. With the keyboard the dash is the pull key (Shift), in the direction you last moved. With a joystick it is a double tap of a direction (scripts 2161 and 2152). Each knock flips a post; the post on the left vertical log puts all of them back. On medium and hard the left and the right posts must be down and the middle one up (Verified by the automatic player on medium). On easy all three must be down (Hypothesis, from script 2870). After that a treasure chest appears at the bottom right of screen 5, inside logs: swim into it from above and press the pull key. Eels and crocodiles block the rows; a shot clears an eel for a moment. The end: scene 10 with the piece, 11 without. Script 2842 leads there. *Second file ARCMIA1, obscure (ARCMIA 2758, 2759):* a whirlpool at the bottom right of screen 2 (sprite 590 at 250,190), inside a ring of logs. Swimming within 25 pixels of its middle leads to ARCMIA1, but only while g5095 is 0 (the bonus not yet used; ARCOKL1 and ARCMIA1 set it to 1). Two logs of that ring (4308 and 4309, ARCMIA 2755) are only built while reed switch 46 in screen 3 has not been knocked (bit 16 of g5051; knocking a reed is a dash into it, as with the piece's posts, script 1272). **The way, found and played (2026-12-15):** the screens lie 6 7 8 / 3 4 5 / 0 1 2 (screen 3 above screen 0). Reed 46 hangs from the lower end of the second log column in screen 3, over a strip along that screen's bottom which is walled off from the rest of screen 3 and open only downwards into screen 0. From Miami's start in screen 0 swim up the second column, right to the middle column, up into screen 3's bottom strip, left under the reed, which falls when touched while swimming (state 4, 9 or 10, script 1272), then back down, right along the bottom of screen 0 into screen 1, through screen 1 into screen 2, where the ring is now open from above, and into the whirlpool. The automatic player did all of it (`MiamisHiddenBonusIsPlayedAndLeadsBack`, no test settings). How it was found: the logs are only pictures; the walls are a grid of 7 x 6 cells per screen (g4076, ARCMIA 1798, 1799, 2755, 2846, 2868), read from the engine for each set of reeds and searched cell by cell (tools/out/m5/bfs.js). Earlier searches started at screen 3's own entrance, which does not lead to that strip. *Other reeds move logs too:* 45 (screen 2) the top-left log of screen 3, 45 and 40 (screen 0) a log each in screen 6, 47 (screen 3) one in screen 5 or 7; screen 1's reeds (42 to 44) none. The user's frames of a longplay of the original show screen 2 with the ring open exactly where the engine opens it. ARCMIA1 plays (a dark screen with a fat sign, a bottle and a purple portal, about 7 s) and leads back to screen 2 with the bonus used (`MiamisHiddenBonusIsPlayedAndLeadsBack`). *Seen in the original (the user found it in a YouTube longplay, 2026-12-15, blurry):* screen 2 with exactly these two logs gone, and the bonus scene on black with pink bottles, the purple portal at the bottom right and a one-eyed creature in a chair under a hair dryer, as the engine draws it. The coordinating session's frame-by-frame look at the same video (53:56 to 54:03) shows the player coming down into the opened ring from above, as the automatic player does. Not compared with the original: the side files (ARCOKL1, ARCMIA1, ARCNEW1) stay black when the original is started in them directly, and the probe cannot set the bit in the original.
- **Washington:** room 0 (the Capitol) leads at the top right (x 260, y -185) to room 1 (the Pentagon, missiles to ride), and that leads to room 3 (the White House). In room 3, pulling the blue safe on the roof works a lever. Pulling at the water tank at the right leads to room 4. *Room 2, a hidden bonus room (found and played 2026-12-15):* a red screen with "RED ALERT", gold coins, bombs and a purple portal; the portal leads back to the Pentagon. *The way in* (ARCWAS 2377, 2585, 2586, 2263, 2265, 2589; my first reading looked only for a literal "room 2" and missed it): in the Pentagon every enemy beaten while it is stunned (bump it, then hit it) adds one to a count (g4426), which entering the Pentagon sets to 0. With more than two, the launcher box over the top-left platform blinks, and while it shows it opens a window of 5 seconds: a player standing on that platform (in a standing, walking or jumping state) is pulled into room 2. If the window passes with nobody there, the count goes back to 0, so the third enemy is best beaten on the platform itself. The automatic player did exactly that (`WashingtonsHiddenBonusIsPlayedAndLeadsBack`, no test settings). *Seen in the original:* the coordinating session stepped through a longplay of the original (1:01:44 to 1:01:52): the player bumps a dark enemy on that same platform, stands under the box's left end, "RED ALERT" appears with a dark hole around the player, then room 2 with coins, bombs and the hole, as the engine draws it (video only, positions rough). *Piece, obscure (scripts 2849 to 2857, seen in the automatic run):* room 4 ("Watergate") has three panels. Stand under one and shoot upward. The first two shots always miss, and each miss costs a point of health. After that the right panel is drawn at random (g4569): in the recorded run it was the middle one. So come with at least three points of health. Afterwards the White House gives the end. Without the piece the end is 2811. If a life is lost on the way back, the piece is lost too, so the run must reach the end with the piece still held.
- **New York:** room 0 (Broadway) has a door at the right, opened by pulling in front of it (x 194 to 244). It leads to room 3. Coming back from room 3 puts you at that door (g4542). *Piece, obscure (ARCNEW 3057, ARCNEW1 1937 to 1943 and 2180, seen in the automatic run):* room 1 has a door hanging above a small middle platform (sprite 3059), reached by the moving platforms. Bump into it with X, facing it, until it gives way (counter g4544, three bumps from 1). Without the piece it leads to room 4 and into ARCNEW1, a rooftop fight with a giant ape. Shoot the ape 15 times (g3612 counts down; g3624 = beaten). Being hit while at 1 health sets g3623, and then leaving the roof gives no piece. So arrive with at least 3 health. On leaving, ARCNEW1 returns to room 1 with the piece.
- **Woodstock:** no play, only the ending (ARCWOO 2773). The game clock (g5091:g5092) starts at 9:00 and runs while driving on the map and while playing. Arriving with all ten pieces (g5100 = 1023) before 13:00 gives the good ending (g199 = 1, a crater scene). On time with pieces missing gives g199 = 3 and script 2300 with argument 0. Late gives g199 = 2 and 2300 with argument 1 (both in front of the festival stage). Then comes the name entry for the "Top 20" table. Seen in the automatic runs (`tests/WholeGameTests.cs`): the good ending at 11:27, and the missing-pieces ending at 11:25 without Washington's and New York's pieces. The late ending was only reached with the clock set to 13:00 before Woodstock: playing two hours slower is not practical. The time column of the table (2:27:57 in the good run) has not been checked against the original.
- **Game over and passwords:** losing the last life shows the grave, then the main menu. From there the game goes on only with a saved game or a password. After each location the game shows a password (ten letters in g140 to g149, or g141 to g150 in ARCALC, ARCMAR, ARCMIA and ARCNEW). Typed on the next location's postcard it opens that location with the pieces and the clock. It gives 5 lives, 10 ammunition and 4 health, whatever the run had (the script's own numbers, see above). *A fault in the original's scripts, Hypothesis (not tried on the real program):* the check (ARCSETUP 377) refuses pieces from 2 to the power of the location number upward. But Oklahoma's piece is bit 7 and Miami's bit 8 (ARCOKL 2174 and the others give each location its bit). So the passwords after Oklahoma, the Alamo, Mardi Gras and Miami are refused when they carry Oklahoma's piece. The engine follows the scripts.

- **Test runs (2026-12-15):** every run keeps a report of its own in `tests/TestResults` (`tests/tests.runsettings`, one file per run, named by time; not committed), so a test that fails only now and then is named. The rare failure was `HdArtTests.BothOptionsAreOffAtFirstAndTheMenuSaysWhatIsMissing` (named by such a report, 2026-12-16): making the pictures hands its work to the shared thread pool and waits for all of it, and the whole-game tests beside it fill that pool's queue, so the making waited behind them for over a minute, under heavy load over ten. With the queue filled on purpose it took 121 s against 1.2 s. The end itself is never lost (it is handed over under a lock, and the test now checks that the first Update after the making stops tells it). Fix: the HD tests (19, about 3 s) run alone after the others; 7 full runs afterwards, 6 of them three at once, all passed, that test taking 1 to 6 s. The only tests that wait on the real clock are `SessionTests` (30 s a step; if it runs out it now says at which line) and one HD-art test (60 s). Time: 1.5 to 2 minutes on a quiet computer, 7 to 10 minutes while the probe or other suites run alongside. The whole-game tests and the two Alcatraz runs through every option and save moment carry `Category=Slow`: `dotnet test ArcadeAmerica.slnx -c Release --filter "Category!=Slow"` runs the other 406 in about 1 m 15 s against 2 m for all 419. Before a commit the full run stays the rule.

### M6. Relaxed mode and accessibility (M)
Each is a separate switch, off by default:

- Countdown: normal, slower, off. Lives and ammo: normal, generous, unlimited.
- Villains off and location select, using the game's own leftover settings if they still work.
- Tips mode (see below).
- Gentler jumping: a short grace period at edges, buffered jump presses, adjustable air control.
- Game speed, hold/toggle choices, reduced flashing, colour-blind filters, captions for speech.

**Tips mode.** Many secrets can only be found by trying every part of a hectic screen: the Rushmore cage that needs five shots upward, Oklahoma's corn stalks and the bush, the Alamo cannons that only take a jump from one plank, Miami's posts that need a dash, and Washington's panels that always miss twice. The notes in M5's "What each location wants" are the source. The text is newly written in our own words, never taken from the game.
- **A hint key** ("what do I do here?") and the same thing in the pause menu. Each press gives a stronger tip: first a nudge ("something in this room can be moved"), then the place ("the horseshoe on the left"), then the action ("stand under it and pull"). The tip depends on the room and on what is already done, read from the game's own variables (piece found, flags such as Oklahoma's corn stalks or Miami's posts, the cannon reached). The player never gets told something they have already done.
- **Show me:** an optional outline or arrow on the thing to use, drawn over the picture like the M4 text options, and a short pause of the game while the tip is shown.
- **Quiet nudges**, off by default: a small mark in a corner when the player has spent a long time in a room without progress.
- **A tips page** for each location in the menu, folded so that each secret is only shown when asked for. It also covers the side rooms and the ways to the other endings.
- Off by default. With it off nothing is drawn or paused, and the game is the original.

**Done when:** each option works alone and combined, and switching everything off gives the original behaviour again. Each location has its tips, and a test follows the automatic player's M5 run to check that every tip names the next step that run takes.

The simple switches (countdown, lives, ammo) may be pulled forward to just after M3.

*State: **done**, accepted by the user on 2026-12-20 ("captions work in cutscenes now"; begun 2026-12-17).*

**Left open after M6**
- Captions: most speakers show as "Someone speaks". The words alone rarely say who talks, so more names need a person who knows the voices (`src/Shell/speakers.txt`).
- Captions: how many words Whisper misheard is not measured; that needs a person listening. The player can correct `captions.txt` by hand.
- Captions: which clips are speech (`SoundClip.IsSpeech`) and that clips shorter than 2 s hold no talk (`SpeechWatch.LongClip`) are Hypotheses. Short talk that is not marked as speech gets no caption.
- Captions: quitting the game while captions are being made may leave one whisper-cli process running until that clip is done (up to 2 minutes).
- Gentler jumping: stronger steering in the air was not shown to help the automatic player, which overshoots with it; how it behaves against walls is a Hypothesis.
- The automatic player is confused by unlimited ammunition alone (cause not looked into); the option itself works, and the player finishes Alcatraz with every easier option on together.
- Tips: Oklahoma's bonus rooms are not covered by an automatic run, so their tips are checked by reading only.
- The feel of each option (jumping, game speed, colour-blind filters, reduced flashing, the pitch of the tips) was accepted with M6 as a whole, not reported on one by one.

**What the scripts do, and where each switch acts** (read from the scripts of all 17 files, 2026-12-17; the numbers are ARCVEG's, the other files have the same scripts under other numbers)
- *Countdown:* a timer of 1000 ms (number 8, script 1963) adds a second to the show clock (script 63) and takes one off g5101 with `g5101 = g5101 - 1`. At 0 it sets the health g5106 to 0, which kills. The engine can leave out or halve these steps as they are written: the scripts stay as they are. The show clock (g5091 to g5093, 13:00 for the good ending) is not touched: it decides the ending.
- *Lives* (g5105) go down by one in the death script (1714, also `g5105--`), *ammunition* (g5108) by one per shot, *health* (g5106) by the damage of a hit (`g5106 = g5106 - L0`) and to 0 at death or when time runs out. Passwords, saves and the start set them anew (higher or lower). So the engine looks at single steps down: one less life, one shot, a hit.
- *Leftover settings of the original:* ARCSETUP script 655 reads `Location`, `Scene`, `VillainsOff` and `SpecialItem` from 7THLEVEL.INI only behind `if (3 == 1)`, so never. The levels still read g5110 (VillainsOff): in ARCALA, ARCALC, ARCCAN, ARCMAR, ARCMIA, ARCNEW, ARCOKL, ARCRUS, ARCVEG and ARCWAS enemy scripts begin with `if g5110 return`, and some rooms build their enemies only when it is 0 (for example ARCVEG 2844). ARCNEW1 (the ape), ARCMIA1, ARCOKL1 and ARCWOO do not look at it. What it does in play is tested in step 3. Every file also still has the developers' cheat scripts 310 to 351 (lives, ammunition, health, countdown, invincibility g5102, and 322 to 345: to each location directly, or by the map). Nothing calls them; the engine does not use them, but location select does what 322 to 332 do.
- *Movement* is entirely in the scripts: a key changes the scripts' joystick, its script (1725) reads it and starts a path for the figure. A jump is a path (1718 builds it); its sideways step depends on the direction held (6 to 15 pixels a step, so the original already steers in the air), and a fall (1720) moves 8 pixels a step to the side when a direction is held. Walking off an edge: state 4 (walking) becomes 18 (begins to fall) at once, then 16. A jump pressed while the figure is busy is lost; holding the key does not jump again on landing.
- *Gentler jumping* therefore works around the scripts: (1) a jump pressed in the air is pressed again for the scripts as soon as the figure stands or walks, within 250 ms; (2) a jump pressed within 150 ms after walking off an edge takes the game back to the last moment on the ground (the engine can save and restore its whole state, M4) and presses it there; (3) air control: the sideways step of the player's jump and fall paths is made larger (built-in 91, step 9, only for the player's sprite while it jumps or falls). Hypothesis until tested: larger steps could carry the figure into a wall where the original's could not.

**Steps**
1. A fingerprint of the whole-game run with every option off, recorded with `51a40ef` before anything was changed (`tests/RelaxedOffTests.cs`): every word the scripts write and a picture every second.
2. Countdown (normal, slower, off), lives, ammunition and health (normal, generous, unlimited): the engine looks at the scripts' writes to these four variables. Generous lets only every second loss count, unlimited none.
3. Villains off (g5110, the original's own setting) and location select (F10: go to any location; as the developers' scripts 322 to 332 do, with a new game's lives when coming from the menu).
4. Game speed (50 to 100 %, the clock of the game's thread) and hold or toggle for shooting, jumping and pulling.
5. Gentler jumping: buffered presses, the grace period at edges, air control.
6. Reduced flashing and colour-blind filters, both on the finished picture.
7. Tips mode: our own text in `src/Shell/tips.txt`, chosen by file, room and the game's variables; hint key and pause-menu entry, three levels, show-me outline with a pause, quiet nudges, a folded tips page per location.
8. Captions for speech: who speaks, always, in our own words; and the words themselves, if the player has made a captions file with a speech-to-text program on their own computer (the user's choice, 2026-12-18). The spoken words are game content and are never committed.
9. Each option alone and all together with the automatic player; notes; the user's check.
**Done so far** (each switch is in F10 and stored in `[Engine]`; with all of them off `RelaxedOffTests` gives the fingerprint of `51a40ef` unchanged)
- *Steps 1 to 4* (`28f4de0`): countdown, lives, ammunition and health act on the scripts' writes (`Machine.Rules`, a guard in `DataSegment`); villains off writes g5110; "Go to a location" in "Easier play"; game speed 50 to 100 %; "Press once" for shoot, jump and pull. Verified by `RelaxedRulesTests` (each rule alone, the whole run still reaches the good ending with the countdown and lives rules, the automatic player finishes Alcatraz with the others and all of them together) and `EasierControlsTests`. *Not covered:* unlimited ammunition alone and with unlimited health, the automatic player loses its way in Alcatraz room 3 (its own weakness: it was made for the original's numbers); the combined set with villains off passes.
- *Step 5, gentler jumping:* "Early jumps", "Late jumps", "Steering in the air" (100 to 200 %) on the "Easier play" page; `src/Engine/JumpHelp.cs`, which watches the player's state through the file's layout (`src/Engine/Layout.cs`, moved from the probe). "Late jumps" keeps a copy of the game every 40 ms only while the figure walks within 45 pixels of the end of its platform (a copy costs about 7 ms and 577 KB on this computer when quiet, measured 2026-12-19; 46 copies in the first 160 s of the whole run), and a jump pressed within 150 ms of leaving the edge goes back to that copy and jumps there. Not in the files seen from above (Oklahoma, Miami), where there are no edges. Verified by `JumpHelpTests`: a jump 60 ms after the edge jumps from it (in the original the figure falls); 170 ms after, it is too late; a jump pressed about 120 ms before landing happens on landing (1 jump without the option, 2 with); 150 % steering carries further; the automatic player finishes Alcatraz with early jumps. *Hypothesis, not tested:* stronger steering could carry the figure into a wall where the original's could not; the automatic player overshoots with it (its jumps are worked out for the original's distances), a person steers, so only the user can judge it.
- *Step 6, reduced flashing and colour-blind filters* (on the "Display" page; `src/Shell/ScreenFilters.cs`): filters for red, green and blue weakness by the matrices of Machado, Oliveira and Fernandes (2009) on the picture's values, on the palette of the 800 x 600 picture and on every pixel of the fine one; reduced flashing lets the average brightness change at most 960 steps of 255 a second, so a white flash of the whole picture takes a quarter of a second and flicker every picture stays dark. Verified by `ScreenFilterTests` (off changes nothing, red and green further apart for someone who cannot see green, greys stay grey, the flash and flicker cases, small moving things not slowed) and a look at Las Vegas with each filter (`--shot`). Whether they help is for the user to say.
- *Step 7, tips:* `src/Shell/tips.txt` (our own words, written from M5's notes; editable, read at start, its first lines explain the form) and `src/Shell/Tips.cs`. The tip key F7 (the scripts use F1 to F3) and "Tips" in F10: three levels (nudge, place, action), then the location's secret if it has one; "Show me" rings the place on the clearest level and holds the game 2.5 s; "Quiet nudges" give the nudge once after two minutes on the same step; a folded page per location with every step, its side files, secrets and Woodstock's three endings. All off at first. Verified by `TipsFollowTheRunsTests`: along the whole run and inside the three hidden bonus rooms (Miami, Washington, the Alamo), at every change of file, room or piece the tip shown before named that step (or a room on its way), and no tip was about something done; `TipKeyTests` (the key in the running program, its levels, the ring and the pause) and pictures with `--input` (the ring sits on Alcatraz's exit; long tips wrap). *Not covered by a run:* Oklahoma's bonus (no recorded run), and the tips for leaving a location without its piece.
- *Step 8, captions:* "Captions" on the "Sound" page shows, while speech plays, who speaks (our names in `src/Shell/speakers.txt`, "Someone speaks" where we have none yet) and after the name the words of the player's own `captions.txt` next to the settings, read again when it changes. "Make captions" appears when whisper.cpp is found (a folder "whisper..." with whisper-cli.exe and a ggml model next to the program, the game or in "art-tools", or `Whisper=` in `[Engine]`) and writes a line per speech clip, leaving lines that exist alone. 767 clips are speech by the engine's reading of the files (about 46 minutes; Hypothesis, see `SoundClip.IsSpeech`: scene recordings that mix talk into one clip, such as Alcatraz's opening 5463, are not counted). Verified with a stand-in for Whisper (`CaptionsTests`: every clip once, a corrected line stays, the ghosts' laughter 5462 is named while it plays, without Whisper the page says what is missing and offers nothing to make). With the user's OK (2026-12-20) whisper.cpp (build b5907, whisper-bin-x64) and the model small.en were put in `art-tools/whisper` (not committed): `--make-captions` made a line for each of the 767 clips in 71 minutes on this computer (Verified: none empty; 63 hold only a description of a sound such as a door or music, so those clips are likely sound effects that `IsSpeech` counts as speech; about 15 mix words and sound tags; 4 are over 200 characters, one a song). How many words Whisper got wrong is not measured: that needs a person listening. The caption shows at the bottom of the picture while the clip plays (Verified with `--shot` in Alcatraz's opening). *Cutscenes (the user's report, 2026-12-20: no captions in the opening and the ending):* Verified cause: those scenes are single long recordings of talk and music that `IsSpeech` does not count (the opening in ARCADE.BIN, 8 clips, 154 s; the ending in ARCWOO.BIN, 3 clips, 99 s; the setup, the map and a scene in each location; 82 such clips of 4 s or more). Now every clip of 2 s or more may be captioned as well (`SpeechWatch.MayHoldWords`, Hypothesis: a shorter effect holds no talk); the speech option and the mixer still use `IsSpeech`, so the sound is unchanged. Clips of 8 s or more get timed lines (`ARCADE 12@8.5: ...`, from whisper.cpp's csv), shown from that second of the clip on. A line that only describes a sound, or is all singing between ♪ marks (Whisper's guesses at the jingles 226 and 227 of every file), shows nothing, unless speakers.txt names who it is, so effects that Whisper only describes stay quiet. Tested in `CaptionsTests` (timed lines, sound-only lines, Alcatraz's opening scene 5463 shows its words). Made again in a test folder (the user's file untouched): 1038 clips in 29 minutes for the 271 new long clips and the 70 speech clips of 8 s or more, 1328 lines. 706 speech clips show words, 61 speech clips only describe a sound and stay quiet, 25 long clips show words (the opening 7, the setup 6, the ending 5, the map 4, and scenes in the locations), 246 long clips are effects or music and stay quiet. Verified with `--shot`: the opening's phone call shows its lines one after the other, and so does the ending in Woodstock; the menu after it shows none. *Open:* most speakers are still "Someone speaks"; the words alone rarely say who talks (a set of about 17 short remarks is shared by every location, speaker not known), so more names need a person who knows the voices.

### M7. Release (S)
- Folder picker with clear messages when files are missing or from a different version.
- Single download, a short guide, and a check that nothing from the game is included.

*State: **done**, accepted by the user on 2026-12-20 ("I tried it and it works"). Public as `arcade-america-native` (MIT), first release v0.7.0.*

**Plan** (2026-12-20)
- *What the player gets:* one zip, `ArcadeAmerica-<version>-win-x64.zip`: the program as a single self-contained file (no .NET to install; no .pdb, so no paths of this computer), our `tips.txt` and `speakers.txt`, `README.txt` (the player's guide), `CHANGELOG.txt` and `THIRD-PARTY-NOTICES.txt`. Nothing of the game, no waifu2x, no Whisper.
- *No installer (recommendation):* the program needs no admin rights, no registry and no shortcut; unzipping is the install and deleting the folder (and `%LOCALAPPDATA%\ArcadeAmericaEngine`) the uninstall. An installer would not remove Windows' SmartScreen warning; only code signing does. Worth looking at again only if the project goes public (winget or Scoop entry, or Inno Setup).
- *Version:* 0.7.0, set once in `Directory.Build.props`; pre-1.0 while M5's play-through by the user is open.
- Step 1, this plan. Step 2, version check: `src/Platform/GameVersion.cs` holds the size and SHA-256 of the 20 files the engine reads (17 `.BIN` needed; `ARCADE.EXE` and the two fonts optional), measured on the user's copy. Step 3, first start: `--game`, then the folder chosen before, then an `ARCADE` folder near the program, then Windows' folder dialog; the folder may be `ARCADE` itself, the CD or an unpacked ISO; plain messages for missing files and for a different version; the choice is remembered; `--choose-game` asks again. Step 4, `src/Release`: one command makes the zip and checks it; the check can be run again on any zip. Step 5, the guide, changelog and notices. Step 6, the zip started from a fresh folder, the check on the final zip, this roadmap marked, pushed.

**What was built** (2026-12-20)
- *Step 2, version check (done, `5ea2356`):* `src/Platform/GameVersion.cs`, the size and SHA-256 of the 20 files the engine reads (Verified: measured with sha256sum on the user's copy; `GameChoiceTests.ThePlayersCopyIsTheKnownVersion`). The hashes are read once; a stamp of each file's size and time in `GameStamp=` skips them on later starts.
- *Step 3, first start (done, `75092c8`):* `src/Platform/GameChoice.cs` (tested with stand-in folders in `GameChoiceTests`: missing files named, an empty folder, another version, the CD's top folder, a saved folder that is gone, `--choose-game`, settings inside the game refused) and `src/Game/FolderPicker.cs` (Windows' own folder dialog and message boxes). Seen in the built program from a fresh folder: the welcome message, the dialog, the message after closing it, the missing-files message (a copy without two files) and the different-version message (a copy with one changed file), all in the scratch folder, never in `ARCADE`.
- *Step 4, release (done, `30a8bb4`):* `dotnet run --project src/Release -c Release` makes `dist/ArcadeAmerica-0.7.0-win-x64.zip` (about 33 MB): `arcadeamerica.exe` (single file, .NET inside), `SDL2.dll` and `openal.dll` beside it (OpenAL Soft is LGPL, so it stays a replaceable file), `tips.txt`, `speakers.txt`, `README.txt`, `CHANGELOG.txt`, `THIRD-PARTY-NOTICES.txt`. The check (`ReleaseCheck`, 31 tests with made-up zips, and `TheMadeReleasePasses` on the real one) fails on any file not on that list, on kinds and names of game or player files (`.BIN .DLL .TTF .INI .PNG .WAV .MID .hdpack .aasave`, `captions.txt`, `settings*`, `saves`, `whisper*`, `waifu2x*`, `ggml*`, `ARCADE`...), on a file with a known size and hash of the game, on any file equal to one in the game's folder, on the start of a `.BIN` anywhere, on sounds or pictures in the text files, on secret keys and passwords, and on the user's name, home folder, e-mail or the repository's place (also as UTF-16 inside the program). Passed on the final zip (sha256 `3ad1b2b6...`).
- *Step 5, guide (done, `52e005d`):* `release/README.txt` (installing, SmartScreen, first start, controls and gamepad, F10, saves and passwords, HD art and captions with where to get waifu2x and whisper.cpp, uninstalling, known gaps), `release/CHANGELOG.txt`, `release/THIRD-PARTY-NOTICES.txt`.
- *Step 6:* the final zip, unpacked into a fresh folder with its own settings file, started with the game's top folder named (it found `ARCADE` inside), showed the opening, and started a second time with no folder named, from the remembered one.

**Left open after M7**
- The dialog was opened and closed, but choosing a folder in it was not done by hand: the background tools could not type a path into it. What happens after a choice is tested in `GameChoiceTests`.
- "Play anyway" after the different-version message is tested, not tried in the built program.
- The message boxes' buttons are named by Windows in the player's language ("Reintentar" here); the text says "Retry", "Yes", "No", "Cancel" in English.
- `CaptionsTests.TheStandInWritesEveryClipOnceAndCorrectionsStay` timed out its fixed 60 s wait twice in full runs while this computer was loaded (13 to 15 minutes a suite instead of about 2); it passes alone. Not changed in M7.
- Only the user's copy (the 1996 Windows CD) is known; any other copy gets the different-version message.
- *Code signing (wanted by the user, not done):* the free route for open-source projects is the SignPath Foundation (https://signpath.org, https://about.signpath.io/product/open-source). It needs the public repository, an OSI licence (MIT), builds on GitHub Actions and a first release, which v0.7.0 gives; the user applies, with two-factor sign-in on GitHub and SignPath. Once approved, a signing step goes into `release.yml` after the zip's program is built, and the README gets the code signing policy SignPath asks for. Paid alternatives (a certificate from a certificate authority, or Microsoft's Artifact Signing) need the user's identity and money.

## Risks

| Risk | What we do |
|---|---|
| Movement and collision live in the program, not the scripts | Read the disassembly, port routines whole, compare variable traces in M3 |
| The original's state cannot be read, or readings do not line up with game steps | Find out in M1b, then fall back to screenshots and recorded video |
| Sound decoding is subtly wrong | Listen to samples in M1a, before any mixer is built |
| Script timing depends on 1995 hardware speed | Measure under otvdm, then choose one fixed rate and write down why |
| Music timing or instruments sound wrong | Ship sound effects first; music is not needed for the M3 decision |
| Only this copy of the game has been examined | Identify the version by file size and checksum, and warn about others |

## Out of scope

Shipping redrawn or upscaled copies of the original art (M4b makes them on the player's computer), new levels, the Mac version, the bundled `DEMO` programs, and online features.

## Decisions for you

1. **Public name.** Decided by the user on 2026-12-20: `arcade-america-native`, "Arcade America Native" (the working repository stays private).
2. **Going public.** Decided by the user on 2026-12-20: yes, after M7 (see 3).
3. **A release (M7).** Decided by the user on 2026-12-20: public, as a separate repository `joehonko/arcade-america-native` with a fresh history (like the user's `axelay-native` and `yonoid-native`; this private repository keeps the working history), MIT licence, first release v0.7.0 built by `.github/workflows/release.yml`. No installer. Code signing: wanted; the free route is SignPath Foundation, which the user applies for (see M7).
