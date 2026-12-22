# Space Daddy

See what is filling your disks, what grew overnight, and what is safe to clear. A small, calm Windows app.

![A drive shown as a star chart. Each folder is a constellation, and its stars are the biggest things inside.](docs/star-chart.png)

- **One look tells you where the space went.** Each folder is a constellation. A bigger star means more space.
- **It opens on your last scan.** Only the first scan of a drive makes you wait.
- **It remembers.** A nightly check notes folder sizes, so it can tell you what grew.
- **It's careful.** Things go to the Recycle Bin, and never without you pressing a button.
- **It's private.** Everything stays on your PC. The app never goes online.

## Install

You need Windows 10 (version 2004 or later) or Windows 11, and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). There is no ready-made download yet.

In PowerShell, from this folder:

```powershell
.\install.ps1
```

It builds the app, installs it for you only, and adds it to the Start menu. It doesn't need admin rights. Run it again to update.

The app isn't signed, so an antivirus may be suspicious of a fresh build.

## Use

- **Explore:** find your way around a drive.
  - **Constellations:** the star chart above. The glowing sun is what you've picked, or the biggest thing there if you haven't picked anything.
  - **Galaxy:** folders as worlds you fly through. A ring means you can go in.
  - **List:** folders at full width, with no picture.
- **Overview:** how each drive is going, what grew, and one next step.
- **Tidy:** folders older than [your rules](#rules) allow, and the rules themselves.

| Do this | To |
|---|---|
| Click | Pick something, then use the buttons at the bottom |
| Double-click | Go into a folder |
| Scroll | Zoom. Keep going to enter a folder or leave it |
| Drag | Move around |
| Right-click | Go in, show in Explorer, copy the path, set a rule, or move to the Recycle Bin |
| Backspace | Go up a folder |
| Left and right arrows, in the folder list | Close and open a folder |
| Alt+Left and Alt+Right, or the mouse side buttons | Go back and forward |
| Ctrl+F | Find a folder or big file on this drive |
| Delete | Move the picked thing to the Recycle Bin. It asks first |
| Ctrl+Z | Put it back, while the Undo message is showing |
| F5 | Read this folder again |

If animations are off in Windows, the app jumps instead of flying.

![The same drive as a galaxy of worlds](docs/galaxy.png)

## Rules

Some folders are only useful for a while: recordings, logs, old builds. A rule says how long to keep them. There are no rules until you add one.

- On **Tidy**, press **Add a rule**. Or right-click a folder in Explore and choose **Only keep recent folders in here**.
- Pick the folder, how many days to keep things, and any names it should never offer.
- Before you save, it shows what the rule would offer right now.

A rule looks at whole folders directly inside the one you pick. Loose files are left alone. A folder is only offered when nothing in it has been added or changed for that many days.

### The settings file

Rules and drives are kept in `%LOCALAPPDATA%\Space Daddy\settings.json`. You only need to edit it by hand to change which drives are shown. Restart the app afterwards.

```json
{
  "Drives": ["C:\\", "D:\\"],
  "Rules": [
    {
      "Name": "Old recordings",
      "Folder": "C:\\Projects\\Recordings",
      "Match": "*",
      "KeepDays": 14,
      "AlwaysKeep": ["Best of"]
    }
  ]
}
```

Use two backslashes in paths. `Drives` is the list of drives to show and check. Drives of 8 TB or more are left out to begin with, because they're slow to read. Add them here if you want them.

## What it will and won't do

- **It only moves things when you say so.** Explore asks before each one. Tidy lists everything first, and the button moves whatever is ticked.
- **Moved things go to the Recycle Bin**, and a message offers to undo it. If something is too big for the bin, Windows warns you before deleting it for good.
- **It never offers** the Windows folder, program folders, Windows' own system files at the top of a drive, or your whole user folder. That goes for rules too.
- **It checks again** just before tidying. A folder that has been used since is left alone.
- **The nightly check never changes your files.** It runs at 3:45 am, or when the PC is next on, but doesn't start on battery. It sends one notification at most: when a drive is getting full, or something grew by 20 GB or more. Turn it on or off on Overview.

## Why the numbers may differ from other tools

- Folders and files under 20 MB are counted in the total of the folder they're in, but not listed by name.
- "Hidden by Windows" is space the app can't read without admin rights.
- A file with several hard links is counted once for each. This makes the pnpm store and parts of Windows look bigger than they are.
- Links to other folders (junctions and symlinks) aren't followed.
- OneDrive files that are online only count as zero.
- A folder that is nearly all one subfolder (98% or more) is skipped, and you see what's inside it instead. Steam's `common` is the usual one.

## Uninstall

Turn off the nightly check on Overview and close the app. Then, in PowerShell:

```powershell
Remove-Item "$env:LOCALAPPDATA\Programs\Space Daddy" -Recurse
Remove-Item "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\Space Daddy.lnk"

# Your settings and scan history
Remove-Item "$env:LOCALAPPDATA\Space Daddy" -Recurse

# Only there if it has ever sent a notification
Remove-Item "HKCU:\Software\Classes\AppUserModelId\D20.SpaceDaddy" -ErrorAction SilentlyContinue
```

## Work on it

```powershell
dotnet test tests/SpaceDaddy.Tests
```

[How it works](docs/how-it-works.md) covers how the code is laid out, why it's built this way, and the traps to avoid.

## Licence

[MIT](LICENSE). Use it, change it and share it, as long as you keep the copyright notice.
