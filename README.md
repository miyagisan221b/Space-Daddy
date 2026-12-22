# Disco Daddy

A small Windows app that shows what is filling the disks, what grew overnight, and what is safe to clear.

## Use it

- **Install or update:** run `.\install.ps1` in PowerShell. It builds the app, installs it for you only, and adds it to the Start menu.
- **Home:** how each drive is going, what grew, and one next step.
- **Look around:** one folder at a time, biggest first. It opens from the last saved check, so there is no waiting.
- **Tidy:** folders older than your rules allow. Nothing moves until you press the button, and it goes to the Recycle Bin.

## Rules

Rules live in `%LOCALAPPDATA%\Disco Daddy\settings.json`. "Change the rules" on the Tidy screen opens it.

A rule looks at the folders directly inside `Folder` whose name matches `Match`. It offers one for clearing only when nothing inside it has been written for `KeepDays` days. Names in `AlwaysKeep` are never offered.

## Good to know

- The nightly check runs at 3:45 am and only reads. Turn it on or off on Home. It sends one notification at most.
- Folders under 20 MB are counted in their parent's total and not listed by name.
- "Hidden by Windows" is space that can't be read without admin rights.
- Files with several hard links (the pnpm store, parts of Windows) are counted once per link, so those folders can look bigger than they are.
- Junctions and symlinks are never followed. OneDrive files that are online only count as zero.

## Develop

- `src/DiscoDaddy.Core`: scanning, saved checks, growth, forecast, rules. No UI.
- `src/DiscoDaddy.App`: the WPF app. `DiscoDaddy.exe --watch` is the nightly check.
- `dotnet test tests/DiscoDaddy.Tests`
