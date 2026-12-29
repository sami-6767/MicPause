# MicPause

Silences your PC while any app uses the microphone (dictation, voice chat), then turns the sound back on.
Windows 10 (2004 or newer) and Windows 11. One small .exe, no admin rights, no internet connection, nothing recorded.

<p align="center"><img src="images/window.png" alt="The MicPause window" width="340"></p>

## Install

### Option 1: download it (easiest)

1. Download [MicPause.exe](https://github.com/sami-6767/MicPause/releases/latest/download/MicPause.exe).
2. Double-click the downloaded file.
3. If Windows shows "Windows protected your PC", click **More info > Run anyway** (the app is not code-signed).
4. In the MicPause window, click **Install on this PC**.
5. Play a video, click a mic button and talk. The sound mutes, then comes back when you stop.

It installs to `%LOCALAPPDATA%\Programs\MicPause`, appears in the Start menu and starts with Windows.
You can delete the downloaded file.

### Option 2: let Claude Code or Codex do it

Open Claude Code or Codex **on your own Windows PC** (not a cloud task), copy this and paste it:

```text
Install MicPause on this Windows PC from https://github.com/sami-6767/MicPause
1. Clone the repository (or download its ZIP) into a new folder.
2. Read MicPause.cs, Dashboard.cs and build.ps1 and tell me in simple words what they do
   and whether you see anything risky. Stop if you do.
3. Build it: powershell -ExecutionPolicy Bypass -File build.ps1
4. Start dist\MicPause.exe.
5. Tell me to click "Install on this PC" in the window, then check with me that it works.
Do not run anything else and do not change other settings on my PC.
```

This builds the app on your PC from the code you can see.

### Where to find it afterwards

Look near the clock. You may need to click the `^` arrow.

<p align="center"><img src="images/tray.png" alt="The MicPause icon near the clock" width="400"></p>

## Use

Play something, click any mic button, talk, stop. The sound mutes (the video keeps playing), then comes back.

Click the orange icon near the clock (it may be under the `^` arrow) to open the window:

| Setting | What it does |
|---|---|
| Enabled | Turns MicPause on or off |
| Start with Windows | Starts it in the background when you sign in |
| Mute sound / Pause media | Mute (default) keeps playing silently; pause stops the player and resumes it |
| Ignore the mic for these apps | Part of an app name, such as `zoom` or `obs64` |

**Calls are left alone.** Google Meet, Zoom and Teams meetings keep their sound, recognised by the window title.
Join with the meeting tab in front. To add another call site, edit the `calls=` line in `settings.ini`
(start of the window title, or `*text` for anywhere in it), then restart MicPause.

**Recording does not trigger it.** Cap, OBS, Snipping Tool, Sound Recorder, Camera, Game Bar, Camtasia,
Audacity, Loom and similar can use the mic without anything being muted. If you dictate in another app
while recording, the sound still mutes as usual (so your recording of PC sound is silent for that moment).
To add a recording app, edit the `recorders=` line in `settings.ini`, then restart MicPause.

Closing the window keeps it running. To quit, right-click the icon > **Exit**.

## Uninstall

Open the window > **Uninstall**, or Windows **Settings > Apps > Installed apps > MicPause**.

## Update

Right-click the icon > **Exit**, run the new `MicPause.exe`, click **Install on this PC**.

## If something is off

- `log.txt` in the install folder shows which app turned the mic on and what was paused.
- Sound stays off: an app is still holding the mic. Add it to the ignore list or close it.
- A video does not resume in Pause mode: switch to **Mute sound**.
- Your dictation app has its own mute option: turn that off so the two do not overlap.

## Build from source

Uses the compiler already included in Windows.

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

The result is `dist\MicPause.exe`.
