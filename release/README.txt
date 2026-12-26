Arcade America Native 1.0.2: the player's guide
==============================================

This program plays your own copy of Arcade America (7th Level, 1996) on
today's Windows, without DOSBox or other helpers. It runs the game's own
scripts, so the game plays as it always did; modern extras are options you
switch on yourself.

The game is NOT included. You need your own Arcade America CD (or an ISO of
it, or the game already installed). Your files are only read, never changed.


1. Installing
-------------
- Needs: 64-bit Windows 10 or 11. Nothing else to install.
- Unzip the download into any folder you like, for example
  "Documents\Arcade America". Start arcadeamerica.exe.
- Windows may warn "Windows protected your PC", because this program is not
  signed. Click "More info", then "Run anyway".
- To remove it: delete the folder. Settings, saves and anything made on your
  computer are in %LOCALAPPDATA%\ArcadeAmericaEngine (paste that into the
  Explorer address bar); delete that folder too if you want them gone.


2. First start: choosing the game
---------------------------------
On the first start a window asks where your game is. Choose one of:
- the ARCADE folder of the installed game (it holds ARCADE.BIN), or
- your Arcade America CD drive, or
- the folder you unpacked the CD's ISO into (or the mounted ISO's drive).
Choosing the folder above ARCADE is fine too.

The program checks the files against the 1996 Windows CD it knows, by size
and checksum, and says plainly what is wrong:
- "Missing: ..." names the files that are not there. Choose another folder.
  If you play from the CD, keep it in the drive.
  When a file cannot be read later, the game asks and tries again.
- "These files are not the same ..." means another version or changed
  files. You may play anyway (it may not work right) or choose another.
The choice is remembered. To choose again, start the program with
  arcadeamerica.exe --choose-game
(or delete the line "Game=" in settings.ini in the folder above).
If you put the ARCADE folder next to arcadeamerica.exe it is found without
asking.


3. Playing
----------
- The game's own keys and menus work as in the original (arrow keys to
  move; the game's own menus show the rest).
- Gamepad: any Xbox-style pad. Stick or D-pad to move, A jump, X or right
  trigger shoot, B pull, Y the second action, LB confirm (Enter), RB skip a
  scene (Space), Back leaves (Esc), Start opens the engine options.
  F10 > Controls changes every button and key and the stick's dead zone.
- Alt+Enter: full screen or window.
- F10: engine options (pauses the game). Escape goes back.
- F5 quick save, F9 quick load.
- F7 a tip, when tips are switched on (F10 > Tips).


4. Saves and passwords
----------------------
- F10 > Save keeps this very moment, anywhere in a level, with a picture.
  F10 > Load goes back to it. F5 and F9 do the same with one quick slot.
  Saves are in the "saves" folder next to settings.ini.
- The game's own saves and passwords work by the original's rules: they
  keep the location, score and lives, not the place in the level.
- F10 > Load > "Saves of the original" copies the old game's saves into the
  game's own "Restore saved game"
  (from its 7THLEVEL.INI, if one is on this computer; it is only read).


5. Engine options (F10)
-----------------------
Display  full screen, size (fit or whole multiples), smoothing, smooth
         movement (figures glide between the original's steps), HD art (see
         6), softer edges for it, colour-blind filters (red, green, blue
         weakness) and reduced flashing.
Sound    louder speech, music and effects volume, captions (see 7).
Text     larger text, an outline, a plainer font, colours under the mouse.
Controls gamepad buttons, keys, dead zone, and "press once" instead of
         holding a button down.
Easier play (all off at first: then it is the original game)
         a slower or no countdown, more or unlimited lives, ammunition and
         health, villains off, go to any location, game speed, early and
         late jumps and stronger steering in the air.
Tips     help in three steps (a nudge, the place, what to do), "Show me"
         rings the place, quiet nudges after two minutes on one step, and
         every location's tips folded. You may edit tips.txt next to the
         program.


6. HD art (optional)
--------------------
The engine can draw the game's pictures at twice the size, made on YOUR
computer from YOUR files by waifu2x. They are never downloaded or shared.
- Get waifu2x-ncnn-vulkan (free, MIT licence) from
  https://github.com/nihui/waifu2x-ncnn-vulkan/releases
  (the Windows zip; tested with release 20250915).
- Unzip it so that its folder (its name starts with "waifu2x") sits next to
  arcadeamerica.exe, or next to your game folder, or inside a folder named
  "art-tools" in either place.
- In the game: F10 > Display > HD pictures > make them. All of the game
  takes about 7 minutes on a recent graphics card and several hundred MB of
  disk. Then switch on HD art. The pictures are kept in %LOCALAPPDATA%\
  ArcadeAmericaEngine\hd.
Without waifu2x everything else works; the page says what is missing.


7. Captions (optional)
----------------------
Captions show who speaks and the words of the speech. Names come with the
program (speakers.txt; most speakers have none yet). The WORDS are made
on YOUR computer by whisper.cpp from the game's own speech, into
captions.txt next to settings.ini; they are never downloaded or shared.
- Get whisper.cpp for Windows (free, MIT licence) from
  https://github.com/ggml-org/whisper.cpp/releases
  (whisper-bin-x64.zip; tested with b5907), and a model, for example
  ggml-small.en.bin, from https://huggingface.co/ggerganov/whisper.cpp
- Make a folder whose name starts with "whisper" next to arcadeamerica.exe
  (or next to the game, or in "art-tools"), and put whisper-cli.exe, the
  files that come with it, and the ggml-....bin model in it.
- F10 > Sound > Make captions (or start with --make-captions). All of the
  game took about 70 minutes on a fast computer; you can play meanwhile.
  Then switch on Captions. You may correct captions.txt by hand.


8. Known gaps
-------------
- Only the 1996 Windows CD version has been examined. Others may work but
  are not known; the program says so when it sees one.
- Most speakers in captions have no name yet, and Whisper mishears some
  words: compared with its largest model, the small one gets about one word
  in four differently. A larger model from the same page does better and
  takes longer. Captions made before version 0.8 stay as they are; delete
  captions.txt and make them again to get the short calls too.
- Passwords written down from version 0.7 lack their last letter and are
  refused; saves from 0.7 still load.
- The passwords after Oklahoma, the Alamo, Mardi Gras and Miami are refused
  when Oklahoma's piece was found. That is a fault of the original, kept as
  it is; a saved game (F10 > Save) goes on from there.
- Real joysticks have not been tried; gamepads have.
- Windows only.
Problems are written to settings.log next to settings.ini.


Version and changes: see CHANGELOG.txt. Other people's software inside this
download: see THIRD-PARTY-NOTICES.txt.

Source code, newer versions and problem reports:
  https://github.com/joehonko/arcade-america-native
The engine's own code is under the MIT licence (LICENSE.txt). An unofficial
fan project, not made or endorsed by 7th Level or the owners of Arcade
America.
