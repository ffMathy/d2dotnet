---
name: screen-recording
description: Get the last 10 seconds of the game window as frames, from the SampleBot's always-running recording - written out at every death on its own, and whenever a watch or an agent asks. Use when diagnosing something that happens between the trail's screenshots (a death, a fight lost, a teleport into a pack, standing in fire or hydras, a stall), and to add a new trigger for such a moment.
---

# The recording of the last seconds

Screenshots every 3 seconds miss what happens between them. While the SampleBot runs with `--trail`, it keeps the game
window's last 10 seconds all the time (`GameRecording` in `D2Dotnet.Automation.Windows`): one frame a second (`GameRecordingOptions.FramesPerSecond`), at a
quarter of its size, with the overlay's panel on them, in memory only. Nothing is written until something asks.

## Where a recording goes

`%LOCALAPPDATA%\D2Dotnet\screenshots\recordings\<yyyyMMdd-HHmmss>-<reason>\NNN-HHmmss-fff.jpg`, the frames in order,
each named by the time it was taken. The log says where: `Recording of "<reason>": N frames over S s in <folder>.`
Recordings count in the screenshots' 1 GB budget (the oldest files go first).

## What writes one out

- **Every death**, one second after it (the fall included): reason `died`. Nothing to do.
- **A request file**: write a reason into `%LOCALAPPDATA%\D2Dotnet\dump-recording`. The bot takes it at its next frame,
  writes the recording and deletes the file. From a shell or a watch script:

  ```bash
  echo "driven out of the Council fight" > "$LOCALAPPDATA/D2Dotnet/dump-recording"
  ```

  A watch on the bot's log (`loopwatch.sh`, `levelwatch.sh`, a one-off `grep` loop) writes it the moment its line shows,
  so the recording holds the seconds before that line.
- **Code**: anything with `IScreenRecording` injected calls `Dump("why")`. Add such a call where a moment is always worth
  seeing again (a fight given up, a flight out of a pack); keep them rare, each writes some 40 pictures.

## Reading one

Look at the frames with the Read tool, not only at the last: the first ones show what led to it. A quick pass is every
4th frame (one a second); then the frames round the moment that matters, one by one. Check what the log says against
what the frames show (where the character stood, what was cast at what, what came at them). Send the user the telling frames along
the way (`live-screenshots.md`).

## Limits

- Only while the bot runs with `--trail` (`GameRecordingOptions.Enabled`); the frames are of the game window alone, never
  the desktop.
- A capture waits for the window's next frame, so a frame comes about every 250 ms: fast blows between two frames are not
  seen; the log's lines fill the gaps. The first recording logs what a frame costs.

# Stills and clips for the docs

`clip-recorder/` films the game's window with the overlay on it, at any size and rate, without the desktop, the focus or the
pointer: Windows itself scales both windows into a small one of the recorder's own, off the screen.

1. Copy the folder to the scratch folder, take `.txt` off `Program.cs.txt` and `cap.csproj.txt`, and build it there
   (`dotnet build -c Release -o capout`; it runs with `DOTNET_ROOT` set to `~/.dotnet`).
2. `capout/cap.exe <folder> <seconds> <frames a second> <width>` writes `HHmmssfff.jpg` frames and `cap.log`. Width 2188 is the
   window's own size, for stills; 1500 at 16 a second for a clip. A file named `stop` in the folder ends it early.
3. **A clip needs the screen on.** With it off, Windows composes 4 pictures a second, whatever is asked for (`DwmFlush` then takes
   250 ms, else 7 to 17): enough for stills only. Wait for the screen; don't wake it.
4. `enc.py` turns frames into a WebM through a headless Edge (`enc.html`), Pillow into the animated WebP of the README.
5. `minimap-shot.ps1 <file.png>` pictures the minimap's window alone.

Which picture is which, and when they are made again: `.claude/rules/docs-pictures.md`.
