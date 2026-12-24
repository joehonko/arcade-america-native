# Script operations and built-in functions

The one list of what each script operation does. `tools/optable.js` checks that every operation and built-in used by the game files has exactly one row here, and the engine's tests read this file.

**Status.** `Hypothesis` = read from the disassembly, never observed. `Verified` = a passing test or a matching trace proves it (say which). Reading the code carefully is not enough to write Verified.
"Side by side" (M8) means `aaprobe lockstep`: the original with the probe's clock and the engine play the same keys with the same random numbers, through every room of all 14 location files, the menu and the map, and all 5,521 variables, the sprites' states and most pictures are the same every millisecond (what differs: tools/FORMAT.md, "What the comparison side by side has shown"). An operation is marked so when it ran in those plays.
"Intro trace" and "menu trace" mean the recordings of 13 December 2026: all script variables of the engine equal the original's after the same keys (tools/trace-diff.js). The *length* of every operation is verified, because all 13,590 scripts parse to exactly their stated size.

**Evidence** gives the handler's address: `exe` = ARCADE.EXE segment 2, `spr`/`aud`/`utl` = the sprite, audio and utility DLLs, segment 1. Print one with `node tools/fn.js exe/seg2 3f30`.

**Operands** are 16-bit words after the opcode unless marked `b` (byte). `v` = value operand (see FORMAT.md: a literal, a variable or a local), `&` = variable that receives a result, `str` = string number, `spr` = value naming a type 0x11 sprite, `scr` = value naming a script, `raw` = used as is.

## Operations (70)

| Op | Name | Operands | What it does | Status | Evidence |
|---|---|---|---|---|---|
| 0x01 | call | v script, b locals, b count, v args... | Calls a script with arguments in a new frame of locals | Verified | exe CEA2; InterpreterTests.ACallGetsItsOwnLocals… |
| 0x02 | load | v resource | Loads a resource and everything it refers to | Verified | exe 69D4, by type; menu and intro screenshots (tools/FORMAT.md, last section) |
| 0x03 | unload | v resource | Releases a loaded resource | Verified | exe 67F2, by type; menu and intro screenshots (tools/FORMAT.md, last section) |
| 0x04 | spriteClickScript | spr or 0=screen, raw script, v x0,y0,x1,y1, b+0xE all, b+0xF enable, b+0x10 disable | Sets, clears or switches the mouse-click script of a sprite or of a screen rectangle | Verified | exe 30EC, 2B16; MachineTests.AClickOnOptionsDoesWhatItsKeyDoes |
| 0x05 | spriteRunPath | spr, v path (0xF) or 0=stop, b hideFirst | Starts a sprite following a path list, or stops it | Verified | exe AB38, spr 4DE8/4D6C; MachineTests.TheIntroRunsInTheOriginalsOrder… |
| 0x06 | background | raw mode, v image, v altImage, v colour, v transition | 0 = background picture, 1 = solid colour, 2 = none | Verified | exe 0602, 038A, spr 5C2/622; menu and intro screenshots (tools/FORMAT.md, last section) |
| 0x08 | playSound | v sound (0x9), raw repeats (-1 for ever), b own volume, b+7 run done script, b+8 what is already on its way to the sound card is not mixed anew (aud 3B9A, Hypothesis; no effect on loudness), b+9 volume, +0xA fade in, +0xE fade out, +0x12 delay, v doneScript at +0x1A | Plays a clip; the fade out (only the map uses it, once) lowers the volume evenly over the last milliseconds (aud 3822, Hypothesis); a second start of the same clip begins it again. Marks in the clip decide whether it ends others or is refused (FORMAT.md). The done script is queued with the sound as argument | Verified | exe 909A, aud 3EC4; MachineTests.TheRingingInTheIntro…, SoundsEndOthers… |
| 0x09 | audioPower | b on | Opens or releases the audio device | Verified | exe 9080, aud 6D6; side by side (M8; the CD as the source of music, g5094 = 1) |
| 0x0A | fadeIn | raw speed 1-100 | Fades the screen in and waits | Verified | exe 3F30, 3D42; side by side (M8) |
| 0x0B | fadeOut | raw speed 1-100 | Fades the screen out and waits | Verified | exe 3F30, 3E3C; side by side (M8) |
| 0x0C | keyScript | raw key or 0=all, raw script, b+6 with Ctrl, b+7 with Shift, b+8 enable only, b+9 disable only, b+0xA on release | Attaches a script to a key (Windows key number). Key repeat counts as presses | Verified | exe 2CFA, 11-byte table at 4B15; MachineTests.OptionsChange… |
| 0x0D | quitOrReturn | none | Ends the program, or returns to the calling .BIN when one is set | Verified | exe D238; side by side (M8) |
| 0x0E | stopMusicDevice | none | Releases the music device if open | Verified | exe AC34, aud 73A; side by side (M8; the CD as the source of music, g5094 = 1) |
| 0x0F | stopSound | v sound or 0=all, raw options | Stops one clip or all | Verified | exe AC48, aud 3F62; side by side (M8) |
| 0x10 | compute | & result, raw count, {v, operator...} 6 bytes each | Older form of arithmetic: a running value with a list of steps | Verified | exe 9F82, 8F1A; InterpreterTests.ComputeRoundsItsDivision |
| 0x11 | compareCall | raw script, raw else, b hasElse, v a, v b, b test | Compares two values (bits: 1 ==, 2 <, 4 >, 8 or, 0x10 and, 0x20 remainder, 0x80 not) and calls a script | Verified | exe 99B6, 8E20; InterpreterTests.OldStyleComparison, CompareCallWithoutAScript… |
| 0x12 | runFile | 16-byte file name, b+0x12 release loading picture, b+0x13 return | Switches to another .BIN file, or back to the one before it; without one the game ends | Verified | exe 93F8; MachineTests.TheIntroRunsInTheOriginalsOrder… |
| 0x13 | startTimer | raw id, v script, u32 ms, b msIsValue, b repeat | Starts a timer; up to 20 exist | Verified | exe E5D4; InterpreterTests.TimersRunWhenDue…; intro trace |
| 0x14 | stopTimer | raw id, b all | Stops one timer or all | Verified | exe E560; side by side (M8) |
| 0x15 | runOnce | raw script | Remembers a script that the main loop runs once, then forgets | Verified | exe D314, F7F0; side by side (M8) |
| 0x16 | randomCall | b count, b last, scripts or block | Runs one entry at random, avoiding the same entry twice running | Verified | exe 9EE8; side by side (M8) |
| 0x17 | rotateCall | b count, b next, scripts or block | Runs the entries in turn | Verified | exe A582; InterpreterTests.RotationTakesTheScriptsInTurn |
| 0x18 | spriteSwap | spr from, spr to, v path (0xF), raw script, b release, b hideFirst | Hands position and display over from one sprite to another, starts a path on the new one, then runs the script | Verified | exe EF9E, E8EE; debug text "Transfer Sprite1"; side by side (M8) |
| 0x19 | spriteLeaveLoops | spr, b on | With 1 the sprite leaves the loops of its path at their next turn, as if they had been counted down; starting a path clears it (+61) | Verified | exe 9196, spr 67E4, 422A; LevelTests.ALoopOfAPath… |
| 0x1C | spriteDepth | spr, v depth | Changes drawing order; lower depth is drawn first (behind) | Verified | exe 9BA8, spr 6DBA; side by side (M8) |
| 0x1D | activationScript | raw script | Stores the script run when the window becomes the active one (DS:151A) | Verified | exe D402, F650; side by side (M8) |
| 0x1E | postCall | v script, v a, v b | Queues a script call for the main loop (40 at most) | Verified | exe F29C; InterpreterTests.PostedCallsWaitForTheMainLoop |
| 0x1F | cursor | b shape | Chooses the mouse cursor: 1 Windows' arrow, 4 none, the others from ARCADE.EXE: 2 arrow, 3 hourglass, 5 crosshair, 6 eye, 7 mouse, 8 hand, 9 empty. 3 and 4 also ignore clicks. Scripts use 1, 2, 3 and 9. The engine reads them from the player's ARCADE.EXE | Verified | exe 014D to 01EC, F114, F4DC; SceneTests.TheGamesOwnMouseCursors… |
| 0x21 | collisionPair | spr a, spr b, v script (0=remove), v arg1, v arg2, b keep, b clearAll, b aEvenHidden, b bEvenHidden, b sameDepthOnly | Watches two sprites; when visible pixels of both overlap, queues the script. One-shot unless keep is set. All pairs are looked at once per round of the main loop, after the timers | Verified | exe 3540, 3802, spr 9B6; LevelTests.TouchingSprites…, OnlyVisiblePixelsTouch |
| 0x22 | callFromBlock | v block (0xB), raw else, & index, b useElse, b advance | Runs instruction number *index* of an instruction block | Verified | exe A768, D858; menu trace (MachineTests.HelpAndPasswords…) |
| 0x23 | setScript151E | raw script | Stores the script asked when the Pause key is pressed (DS:151E), with 1 = pause, 0 = go on; an answer other than 0 refuses | Verified | exe D55C, 2AA1; MachineTests.TheMenuRefusesThePauseKey, ThePauseKeyStops… |
| 0x25 | goto | raw distance | Jumps within the script | Verified | exe D71E; intro and menu trace |
| 0x26 | ifCompare | raw jump, v a, v b, b test | Jumps when the comparison fails (older form of if) | Verified | exe 9A94; InterpreterTests.OldStyleComparison |
| 0x28 | spriteGetPos | spr, & x, & y | Reads a sprite's position | Verified | exe 97E6, spr 136; side by side (M8) |
| 0x29 | textFormat | v text (0x12), str format, v value | Puts formatted text into a text item | Verified | exe E03C, USER wsprintf; menu and intro screenshots (tools/FORMAT.md, last section) |
| 0x2A | setClip | v x0, y0, x1, y1 | Sets the visible window inside the screen | Verified | exe 91F8, spr 6C2; side by side (M8) |
| 0x2B | switchValue | v value, raw table, raw default, b count | Jumps by value through a table (older form of switch) | Verified | exe A826; side by side (M8) |
| 0x2C | return | none | Ends the script | Verified | exe D59E; intro and menu trace |
| 0x2D | nothing | none | Does nothing | Verified | exe D65D; side by side (M8) |
| 0x32 | clampedRay | & x, & y, v x, v y, v angle, v rect | Finds where a ray from a point leaves a rectangle. Tenths of a degree: 0 down, 900 right, 1800 up, 2700 left | Verified | exe 73B0, 6E44; LevelTests.ARayEndsOnTheEdge… |
| 0x35 | muteClips | b mode: -1 toggle, 0, 1 | Off sets the volume of sound and music to 0, on brings back the one from before; the volume keys go on from 0 while it is off | Verified | exe D5D6, aud E8E; side by side with the data of the original's sound library (M8); ExactnessTests.VolumeKeysAreHeardWhileTheSoundIsOff… |
| 0x36 | textInput | raw text (0x12) or 0=close, raw target string, raw done script, b+0xA longest, b+0xB digits only | Typing into a text: Enter accepts, Esc brings the old text back; then the done script is queued | Verified | exe E3D0; side by side (M8) |
| 0x37 | spriteGetRect | spr, & left, & top, & right, & bottom | Reads a sprite's rectangle | Verified | exe 94B4, spr F4; menu and intro screenshots (tools/FORMAT.md, last section) |
| 0x38 | textPrintf | str target, str format, raw count, {v or str, b isValue} | Formats text into a string slot (no arguments = plain copy) | Verified | exe A368; menu and intro screenshots (tools/FORMAT.md, last section) |
| 0x39 | compareText | & result, str, str | Compares two strings, case ignored; only one use in the game | Verified | exe A6D4, USER 430/471; side by side (M8) |
| 0x3B | iniRead | raw target, str key, str section, b crypt, b text | Reads a setting as text (b text) or number from 7THLEVEL.INI | Verified | exe B282, B036, B0B6; MachineTests.OptionsChange… |
| 0x3C | iniWrite | raw source, str key, str section, b crypt, b text | Writes a setting | Verified | exe B282, B12E, B1B4; MachineTests.OptionsChange…: same seven values as 7THLEVEL.INI |
| 0x3D | hotspot | v x0,y0,x1,y1, v enter, v leave, b clear | Adds or removes a rectangle that runs scripts as the mouse enters or leaves (40 at most) | Verified | exe 392A, 2398; side by side (M8) |
| 0x3F | spriteMoveTo | spr, v x, v y | Places a sprite | Verified | exe A274, spr 21E, 380E; MachineTests.MovingToAPlaceTakesTheGivenSteps |
| 0x40 | setScript1516 | raw script | Stores the script asked about every mouse event (DS:1516): 1 pressed, 2 released, 4 moved; the answer 0 swallows the event | Verified | exe D636, 2A62; side by side (M8) |
| 0x44 | spriteIsVisible | & result, spr | 1 when the sprite is shown | Verified | exe A95E, spr 6A74; side by side (M8) |
| 0x46 | getTime | & hour, & minute, & second, & hundredth | Reads the clock | Verified | exe 98C4; side by side (M8) |
| 0x47 | spriteStamp | spr or 0=all, b keep | Draws a sprite into the background picture permanently, then hides it unless keep is set | Verified | exe 92F8, spr 4DA, 426; menu and intro screenshots (tools/FORMAT.md, last section) |
| 0x48 | joystickScript | raw stick and direction or button, raw script | Sets the script for a direction or button of a real joystick (table at DS:409C). No effect without one | Hypothesis | needs a real joystick, not tried; exe D676, read by 4CE4 and 4F18 only |
| 0x4B | spriteGetFrames | spr, & id... | Returns the resource numbers of the images the sprite shows now; a placed image (0xC) by its own number | Verified | exe 95EC, spr 695A; level trace (g983); exe 5DDC; LevelTests.ASpriteNamesItsPlacedPicture… |
| 0x4C | expression | raw size, tokens | Evaluates an expression; assignments happen inside it | Verified | exe 1F74; intro and menu trace |
| 0x4D | if | raw else, raw size, tokens | Jumps when the expression is zero | Verified | exe 9B2E; intro and menu trace |
| 0x4E | switch | raw table, raw default, b count, tokens | Jumps by the value of an expression | Verified | exe A8CA; InterpreterTests.SwitchJumps…; menu trace |
| 0x4F | while | raw exit, raw size, tokens | Loop test | Verified | exe A9EE; side by side (M8) |
| 0x50 | playMusic | v music (0x4), raw repeats (-1 for ever), b+6 run done script, v doneScript at +8 | Starts a piece of music; the done script runs at its natural end only | Verified | exe 9D3E, aud 19E8; side by side (M8) |
| 0x51 | stopMusic | v music or 0=current | Stops music | Verified | exe A670, aud 1ACE; side by side (M8) |
| 0x52 | stickSequenceScript | v stick, raw id, raw script (0=remove), raw value, raw mask, b all, b on, b off | Runs a script when the last two presses on a stick, within 200 ms, give the value (0x33 = up, up) | Verified | exe 45E0, 40F6, 42BC, 0x201-byte records at 44F4; LevelTests.ADoublePress… |
| 0x53 | stickSetup | v stick, v source, b kind, b on, b letGo | Says what moves a stick: kind 1 a joystick, 2 a part of the keyboard, 5 the mouse, 0 nothing. The engine knows 2 and 0, and treats 1 as 2, so that gamepads mapped to keys work with "Input: JoyStick" | Verified | exe 496C, 41CE, 538A; LevelTests.ThePlayerWalksAndJumps… |
| 0x54 | stickMoveScript | v stick, v script | Sets the script queued with (stick, code) at each change: 0 middle, 3 up, 5 down, 6 left, 7 right, 9 to 12 diagonals, 1/2/4/8 button down, 0xFE/FD/FB/F7 button up | Verified | exe 4B68, 4402; LevelTests.ArrowKeys… |
| 0x58 | stickRead | v stick, & direction, & buttons, & sequence | Reads a stick. The third value needs an operation the game does not use and is always 0 | Verified | exe 46A4; LevelTests.ThePlayerWalksAndJumps… |
| 0x59 | returnValue | raw size, tokens | Ends the script and returns the expression's value | Verified | exe D788; InterpreterTests.AnExpressionCallUsesTheReturnedValueOrZero |
| 0x5D | volume | b up, b group: 0 all, 1 clips, 2 music, 3 third group | Moves a volume one of 31 steps up or down (step x 65535 / 31) and writes it to 7THLEVEL.INI, `[audio]` WaveVolume and MidiVolume, for the next start | Verified | exe A4DA, 8EAC; side by side with the data of the original's sound library (M8); ExactnessTests.VolumeKeysAreHeardWhileTheSoundIsOff… |
| 0x5E | textColour | v text (0x12), raw colour | Sets a text item's palette colour and redraws it | Verified | exe E10C, DCF4; side by side (M8) |
| 0x60 | setPalette | v palette (0xE) | Loads 236 colours into entries 10 to 245 | Verified | exe 071E, spr 5128; side by side (M8) |
| 0x71 | case | raw value, raw jump | One entry of the table used by 0x2B and 0x4E; never executed | Verified | exe A8CA, A826; InterpreterTests.SwitchJumps… |

## Built-in functions (21)

Called as `call#N(...)` inside expressions (token 0x0C). Arguments are ordinary values.

| N | Name | Arguments | What it does | Status | Evidence |
|---|---|---|---|---|---|
| call#46 | random | a, b | Random whole number from a to b, both included | Verified | exe 110C; side by side (M8) |
| call#57 | compareText | str, str | Compares two strings, upper and lower case differ (lstrcmp) | Verified | exe 11A0, USER 430; side by side (M8) |
| call#68 | spriteIsVisible | spr | 1 when loaded and shown | Verified | exe 1274, spr 6A74; side by side (M8) |
| call#90 | spriteDo | spr, action, values... | Does a path step at once (actions: FORMAT.md, type 0xF); steps that need time take the place of the path. Its number was mixed up with 91 until M3 | Verified | exe table 0FC6, 12BC, spr 5952; LevelTests.AStepIsDoneAtOnceOrAppended |
| call#91 | spriteQueue | spr, action, values... | Adds a step to the end of the sprite's path. With the option "Steering in the air" (M6) the sideways size of step 9 of the player's own jump and fall paths is enlarged; off, nothing changes | Verified | exe table 0FC6, 1310, spr 5952; LevelTests.AStepIsDoneAtOnceOrAppended; JumpHelpTests |
| call#98 | abs | n | Absolute value | Verified | exe 1376; side by side (M8) |
| call#99 | textLength | str | Length of a string | Verified | exe 138C, KERNEL lstrlen; side by side (M8) |
| call#101 | spriteClone | spr | Copies a sprite resource and returns the new number, 0 on failure | Verified | exe 1456, 6754; side by side (M8) |
| call#102 | spriteFreeClone | spr | Unloads any sprite, a clone or not, unless its number is no resource's | Verified | exe 146C, 6796; side by side (M8) |
| call#105 | setScript1518 | script | Stores the script asked about every key press (DS:1518) and returns the one before; its answer 0 swallows the key | Verified | exe 149E; side by side (M8) |
| call#107 | stickKey | stick, entry, key | Chooses a key of the keyboard part of a stick: entries 3 up, 5 down, 7 left, 6 right, 1 2 4 8 buttons | Verified | exe 14FC, 540C; LevelTests.ArrowKeys… |
| call#108 | pauseSprites | spr or 0=all, on | Pauses or resumes sprite paths, keeping their timing | Verified | exe 1532, spr 6AC6; side by side (M8) |
| call#109 | pauseTimers | on | Pauses or resumes timers, keeping their remaining time | Verified | exe 1594, E86E; side by side (M8) |
| call#112 | pauseAudio | on | Pauses or resumes sound and music | Verified | exe 1608, aud EDE; side by side (M8) |
| call#114 | pointOnLine | &x, &y, i, steps, x0, y0, x1, y1 | Point i of a number of steps on a straight line | Verified | exe 1622, spr 6A8C, 3F34; side by side (M8) |
| call#115 | pointOnCurve | &x, &y, i, steps, x0, y0, x1, y1, x2, y2 | Point i on a curve through the first point (halfway) to the second | Verified | exe 16D6, spr 68DA, 1754; LevelTests.ACurveHasTheOriginalsPoints (same routine as path step 5) |
| call#116 | charAt | str, index | Reads one character code of a string | Verified | exe 17B2; side by side (M8) |
| call#117 | setCharAt | str, index, code | Writes one character into the 128 bytes of a string slot, also behind the end of the text | Verified | exe 1800; side by side (M8) |
| call#126 | distance | x0, y0, x1, y1 | Distance between two points, without its fraction | Verified | exe 1B12, utl 1004; side by side (M8) |
| call#142 | setScript151C | script | Stores the script run with 1 or 0 when the window gains or loses the focus (DS:151C) | Verified | exe 1E16; side by side (M8) |
| call#144 | windowsVersion | none | Returns 95 on Windows 95, otherwise 31 | Verified | exe 1E34, KERNEL GetVersion; MachineTests.TheInputChoiceGoesRound… (95 in the recording) |
