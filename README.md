# Space Daddy

A small Windows app that shows what is filling the disks, what grew overnight, and what is safe to clear.

## Use it

- **Install or update:** run `.\install.ps1` in PowerShell. It builds the app, installs it for you only, and adds it to the Start menu.
- **Explore:** the drive as a star chart. Each folder is a constellation, its stars are the biggest things inside, and a bigger star means more space. It opens from the last saved check, so there is no waiting.
- **Galaxy** and **List** (top right) show the same thing as worlds you fly through, or as folders at full width.
- **Overview:** how each drive is going, what grew, and one next step.
- **Tidy:** folders older than your rules allow. Nothing moves until you press the button, and it goes to the Recycle Bin.

## Getting around

| Do this | To |
|---|---|
| Click | Pick something, then use the buttons at the bottom |
| Scroll | Zoom towards the pointer, or away from it. Keep going to enter a folder or leave it |
| Drag | Move around |
| Double-click | Fly in |
| Backspace | Go up |
| Left and right arrows, in the folder list | Close and open a folder |
| Right-click | Go in, show in Explorer, copy path, move to Recycle Bin |
| Alt+Left, Alt+Right, or the mouse side buttons | Back and forward |
| Ctrl+F | Find a folder or big file on this drive |
| Delete | Move the picked thing to the Recycle Bin (it asks first) |
| F5 | Read this folder again |

A folder that is nearly all one subfolder (98% or more), like Steam's `common`, is skipped. Its contents show in the folder above.

On the star chart, the glowing sun is what you've picked, or the biggest thing there when you haven't picked anything. In the galaxy, worlds with a ring are folders you can go into. If animations are off in Windows, the app jumps instead of flying.

## Rules

Rules live in `%LOCALAPPDATA%\Space Daddy\settings.json`. "Change the rules" on the Tidy screen opens it.

A rule looks at the folders directly inside `Folder` whose name matches `Match`. It offers one for clearing only when nothing inside it has been written for `KeepDays` days. Names in `AlwaysKeep` are never offered.

## Good to know

- The nightly check runs at 3:45 am and only reads. Turn it on or off on Overview. It sends one notification at most.
- Folders and files under 20 MB are counted in their parent's total and not listed by name.
- Windows and program folders are shown, but the app won't remove them.
- "Hidden by Windows" is space that can't be read without admin rights.
- Files with several hard links (the pnpm store, parts of Windows) are counted once per link, so those folders can look bigger than they are.
- Junctions and symlinks are never followed. OneDrive files that are online only count as zero.

## Develop

- `src/SpaceDaddy.Core`: scanning, saved checks, growth, forecast, rules. No UI.
- `src/SpaceDaddy.App`: the WPF app. `SpaceDaddy.exe --watch` is the nightly check.
- `dotnet test tests/SpaceDaddy.Tests`
