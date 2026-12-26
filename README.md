# Space Daddy

See what is filling your disks, what grew overnight, what is safe to clear, and how hard your PCs are working. A small, calm Windows app.

![A drive shown as a star chart. Each folder is a constellation, and its stars are the biggest things inside.](docs/star-chart.png)

- **One look tells you where the space went.** Each folder is a constellation. A bigger star means more space.
- **It opens on your last scan.** Only the first scan of a drive makes you wait.
- **It remembers.** A nightly check notes folder sizes, so it can tell you what grew and show your free space over time.
- **It's careful.** Things go to the Recycle Bin unless you choose **Delete for good**, and never without you pressing a button.
- **It never makes you wait.** Reading and deleting happen in the background, so you can keep looking around.
- **It's private.** Everything stays on your PC. The app never goes online, and only talks to [other PCs you add](#drives-on-other-pcs). The one exception is yours to press: [Ask AI](#ask-ai-what-to-clean-up).

## Install

You need 64-bit Windows 10 (version 2004 or later) or Windows 11.

1. Download `SpaceDaddy-Setup` from the [latest release](https://github.com/miyagisan221b/Space-Daddy/releases/latest).
2. Open it. It installs for you only, and doesn't need admin rights.

**Windows may warn you, because the app isn't signed.** If you see "Windows protected your PC", choose **More info**, then **Run anyway**. Some antivirus apps may be suspicious too. If Smart App Control is on, Windows may block it with no way past.

To update, download the newer version and open it. Your settings and history stay.

### Build it yourself

With the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), run this in PowerShell from this folder:

```powershell
.\install.ps1
```

It builds the app, installs it for you only, and adds it to the Start menu. Run it again to update.

## Use

- **Explore:** find your way around a drive.
  - **Constellations:** the star chart above. The glowing sun is what you've picked, or the biggest thing there if you haven't picked anything.
  - **Galaxy:** folders as worlds you fly through. A ring means you can go in.
  - **Universe:** keep zooming out, from either picture, to see every drive as its own galaxy. A bigger galaxy is a bigger drive, and the lit part is what's used. Go into one and the edges of the sky take on its colour. With drives on [other PCs](#drives-on-other-pcs) too, each PC gets a ring round its drives.
  - **List:** folders at full width, with no picture.
  - **Beside the picture:** your folders, the biggest files, what grew, and the kinds of file taking up space.
  - **System:** how busy the CPU, GPU and memory are on [each of your PCs](#how-hard-your-pcs-are-working). **Storage** takes you back to where you were.
- **Overview:** one next step, how each drive is going, free space over time, and what grew in the last day, week or month.
- **Tidy:** folders older than [your rules](#rules) allow, and the rules themselves.
- **Settings:** which drives to watch, the nightly check, when to warn you, and what to keep about your PCs.

To add a drive, press **+** next to your drives in Explore, or tick it in Settings. It can also show [drives on other PCs](#drives-on-other-pcs).

Drives are read in the background, several at once if you like. Keep looking around, and you'll get a message when a new one is ready.

Sizes update by themselves while you look at a drive. That covers changes since you opened it, so to catch up on anything older, right-click a folder and choose **Rescan this**.

| Do this | To |
|---|---|
| Click | Pick something, then use the buttons at the bottom |
| Ctrl+click or Shift+click, in the folder list | Pick several things and move them together |
| Double-click | Go into a folder |
| Scroll | Zoom. Keep going to enter a folder or leave it, all the way out to your drives |
| Drag | Move around |
| Right-click | Go in, show in Explorer, copy the path, rescan, ask an AI what to clean up, set a rule, move to the Recycle Bin, or delete for good |
| Backspace | Go up a folder. From the top of a drive, it shows all your drives, or the ones on that PC first if you have several |
| Left and right arrows, in the folder list | Close and open a folder |
| Alt+Left and Alt+Right, or the mouse side buttons | Go back and forward |
| Ctrl+F | Find a folder or big file on this drive |
| Delete | Move the picked thing to the Recycle Bin. It asks first |
| Shift+Delete | Delete the picked thing for good. It asks first, and it can't be undone |
| Ctrl+Z | Put it back, while the Undo message is showing |
| F5 | Read this folder again |
| Ctrl+1 to Ctrl+4 | Switch between Explore, Overview, Tidy and Settings |

If animations are off in Windows, the app jumps instead of flying.

It opens where you left off: same place on screen, same picture, same folder. Opening it twice brings up the window you already have.

![The same drive as a galaxy of worlds](docs/galaxy.png)

![All the drives, each one a galaxy](docs/drives.png)

![Drives on four PCs, with a ring round each PC. One of the PCs is off](docs/pcs.png)

## Drives on other PCs

You can look at drives in a Linux PC too, such as a home server. This needs SSH to be working already: typing `ssh` and the PC's name in a terminal has to get you in without a password.

1. In Explore, press **+** and choose **On another PC**.
2. Type the PC's name, or pick one from the list. The list comes from your SSH settings.
3. Press **Find its drives**, then tick the ones you want.

Zoom all the way out to see every PC. Each one has a ring round its drives, and yours is the bright one. Click a PC's name to see just its drives, or double-click a drive to go straight in. A dashed ring means that PC isn't answering.

They work like your other drives, with a few differences:

- **Space Daddy only looks.** There's no Recycle Bin over there, so you can't move or delete anything, and rules don't work.
- **Sizes don't update by themselves.** Press **Rescan drive**. It's quick, because the other PC does the reading. The nightly check covers these drives too.
- **If the PC is off, you can still look around.** You see how it was at the last check.
- **"Can't be read"** is space your login on that PC can't see.

Nothing is installed on the other PC, unless you ask Space Daddy to [keep its history](#keeping-history). It never asks for a password.

## How hard your PCs are working

In Explore, switch from **Storage** to **System**.

![Four PCs as dials, with the details of one beside them](docs/system.png)

- **Universe** shows each PC as a dial. The outer arc is the CPU, the middle one the GPU, and the inner one memory.
- **List** puts them side by side. Click a heading to sort. PCs with nothing to compare are always last.
- **Pick a PC** to see its charts for the last 10 minutes, day, week, month or year. **Top processes** shows what's using it.

Readings change every 2 seconds, and stop when you leave this view or minimise the window. If a PC goes quiet, its last reading fades, and then it says **Offline** and when it was last seen. **N/A** means there's no way to read it. **Asleep** means a graphics card is saving power, and Space Daddy won't wake it.

This PC works straight away. Other PCs need [SSH](#drives-on-other-pcs), a drive added here, and **Turn on** pressed once. They're only read, and nothing is installed.

![The same PCs in a list](docs/system-list.png)

### Keeping history

Nothing is saved until you ask. Turn on **Keep history** for a PC in Settings, or from its charts.

- **On this PC**, a small recorder starts when you sign in and carries on while Space Daddy is closed.
- **On a Linux PC**, Space Daddy puts a small script in `~/.local/share/space-daddy` and starts it with the PC. It needs systemd, but no admin rights. It holds up to 30 days, so nothing is missed while this PC is off. Space Daddy collects from it every hour, and every minute while you're looking.
- **Turning it off** stops the recorder and removes it. The history you already have stays.

By default, each minute is kept for 30 days and each hour for a year. In Settings you can change both, keep them forever, or pick another folder. The files are plain CSV, so a spreadsheet can open them. If the folder is on a drive that isn't there, new history waits in the usual place and moves over later.

Only CPU, GPU and memory are kept. What was running never is.

## Ask AI what to clean up

Not sure what's safe to clear? If you have [Claude Code](https://claude.com/claude-code), [Codex](https://openai.com/codex/) or Agy (Antigravity CLI) on your PC, one of them can take a look.

1. In Explore, pick a constellation, a star, a file or a folder. You can pick several in the list. With nothing picked, it's about the folder you're in.
2. Press **Ask AI**, or right-click and choose **Ask what to clean up**, then pick which one.

It opens in its own window with the names and sizes Space Daddy already knows, and suggests what to clear, what to keep, and why. You can carry on talking to it there.

- **It starts in its look-only mode.** Nothing is cleared unless you tell it to in that window, or do it yourself in Space Daddy.
- **What it looks at goes to the company that makes it,** the same as when you use it by itself. That's the names and sizes, and anything in a file it opens.
- It uses your own account there, and whichever model you've set.
- The first time, it may ask whether you trust the folder it starts in. That's where Space Daddy leaves the question: `%LOCALAPPDATA%\Space Daddy\advice`. Each one is cleared after a week.

## Rules

Some folders are only useful for a while: recordings, logs, old builds. A rule says how long to keep them. There are no rules until you add one.

- On **Tidy**, press **Add a rule**. Or right-click a folder in Explore and choose **Only keep recent things in here**.
- Pick the folder, how many days to keep things, and any names it should never offer.
- Before you save, it shows what the rule would offer right now.

A rule looks at what's directly inside the folder you pick. A folder is only offered when nothing in it has been added or changed for that many days.

Loose files are left alone unless you tick **Loose files too**, which is handy for Downloads. Hidden files, and OneDrive files that are only online, are never offered.

### The settings file

Everything you set is kept in `%LOCALAPPDATA%\Space Daddy\settings.json`. You never need to edit it by hand, but you can. Close the app first.

```json
{
  "Drives": ["C:\\", "D:\\"],
  "Rules": [
    {
      "Name": "Old recordings",
      "Folder": "C:\\Projects\\Recordings",
      "Match": "*",
      "KeepDays": 14,
      "AlwaysKeep": ["Best of"],
      "LooseFiles": false
    }
  ],
  "LowGB": 60,
  "GrewGB": 20,
  "Notify": true,
  "Readings": {
    "On": ["attic-pc"],
    "Kept": ["attic-pc"],
    "KeepsThisPc": true,
    "Folder": null,
    "MinuteDays": 30,
    "HourDays": 365
  }
}
```

Use two backslashes in paths. Drives of 8 TB or more are left out to begin with, because they can be slow to read. Network drives aren't listed in the app, but you can add one here if it has a drive letter. A drive in another PC looks like `"\\\\attic-pc\\:data"`, which means `/data` on `attic-pc`. In `Readings`, 0 days means forever, and no `Folder` means the usual one. To start or stop keeping a PC's history, use the app, because that also sets up or removes the recorder.

## What it will and won't do

- **It only moves things when you say so.** Explore asks first. Tidy lists everything first, and the button moves whatever is ticked.
- **Moved things go to the Recycle Bin**, and a message offers to undo it. If something is too big for the bin, it's left where it is and the app says so.
- **Delete for good skips the bin.** It asks first with a red button, and never touches what Windows or your programs need.
- **It never offers** the Windows folder, program folders, Windows' own system files at the top of a drive, or your whole user folder. That goes for rules too.
- **It checks again** just before tidying. A folder that has been used since is left alone.
- **The nightly check never changes your files.** It runs at 3:45 am, or when the PC is next on, but doesn't start on battery. It sends one notification at most: when a drive is getting full, or something grew by 20 GB or more. Click it to open Overview. You can change all of this in Settings.

## Why the numbers may differ from other tools

- Folders and files under 20 MB are counted in the total of the folder they're in, but not listed by name.
- **Kinds** go by the end of each file's name, and are only counted when a whole drive is read.
- "Hidden by Windows" is space the app can't read without admin rights.
- A file with several hard links is counted once for each, except on other PCs. This makes the pnpm store and parts of Windows look bigger than they are.
- Links to other folders (junctions and symlinks) aren't followed.
- OneDrive files that are online only count as zero.
- On other PCs, sizes are the space files really take up on the disk, which can be less than their length.
- A folder that is nearly all one subfolder (98% or more) is skipped, and you see what's inside it instead. Steam's `common` is the usual one.

## If something goes wrong

The app shows a message and keeps running where it can. The details go in `%LOCALAPPDATA%\Space Daddy\errors.log`, which Settings can open. It has folder names in it, so look before you share it.

## Uninstall

If you keep the history of other PCs, turn that off in Settings first. Otherwise their recorders stay on them.

If you used `SpaceDaddy-Setup.exe`, uninstall it from **Installed apps** in Windows Settings. That also removes the nightly check and this PC's recorder, and asks whether to delete your settings and scan history.

If you used `install.ps1`, turn off the nightly check and **Keep history** in Settings, and close the app. Then, in PowerShell:

```powershell
Remove-Item "$env:LOCALAPPDATA\Programs\Space Daddy" -Recurse
Remove-Item "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\Space Daddy.lnk"

# Your settings and scan history
Remove-Item "$env:LOCALAPPDATA\Space Daddy" -Recurse

# Only there if it has ever sent a notification
Remove-Item "HKCU:\Software\Classes\AppUserModelId\D20.SpaceDaddy" -ErrorAction SilentlyContinue
Remove-Item "HKCU:\Software\Classes\spacedaddy" -Recurse -ErrorAction SilentlyContinue
```

## Work on it

```powershell
dotnet test tests/SpaceDaddy.Tests
```

To make an installer that people can use without .NET, get [Inno Setup 6](https://jrsoftware.org/isinfo.php) and run `.\build-installer.ps1`. It runs the tests, then puts `SpaceDaddy-Setup-<version>.exe` in `dist\installer`.

[How it works](docs/how-it-works.md) covers how the code is laid out, why it's built this way, and the traps to avoid.

## Credits

Made by [D20 Studios](https://d20studios.com.au/). If it helped, you can [buy me a coffee](https://ko-fi.com/d20studios).

- Coded by Opus 5.6
- Art by Nanobanana 3
- QA by Danny Summers at D20 Studios

## Licence

[MIT](LICENSE). Use it, change it and share it, as long as you keep the copyright notice.
