# How Space Daddy works

For anyone changing the code. To use the app, see the [README](../README.md).

## Layout

| Folder | What it holds |
|---|---|
| `src/SpaceDaddy.Core` | Scanning, saved checks, growth, forecasts, rules and the chart's layout maths. It has no windows in it, so it's easy to test |
| `src/SpaceDaddy.App` | The WPF app. `SpaceDaddy.exe --watch` is the nightly check |
| `tests/SpaceDaddy.Tests` | All the tests |
| `tools/SpaceDaddy.Preview` | Draws the app to picture files, using a made-up drive |

The app uses no NuGet packages, only .NET and Windows.

## From disk to screen

1. **`Scanner`** reads folder listings with eight workers and builds a tree of `FolderNode`. It never opens the files.
2. **`Snapshot`** turns the tree into a flat list of sizes. `SnapshotStore` saves it as compressed JSON in `%LOCALAPPDATA%\Space Daddy\snapshots`, and keeps the newest 90 for each drive.
3. The app opens the newest snapshot and turns it back into a tree. That's why it opens without scanning.
4. **`MapView`** is the Explore screen. It owns where you are, what you've picked and the folder list.
5. **`ChartView`** and **`GalaxyView`** draw it. Both are an `ISkyMap`, and only the one on show is kept up to date. The other catches up when you switch.

**`Growth`** compares two snapshots and names the deepest folder that explains most of a change. **`Forecast`** uses up to eight days of history to guess when a drive fills up. **`RuleFinder`** finds folders that are past their rule.

## The star chart

- **`ChartLayout.Spread`** places the constellations so that none overlap, and says so when they can't fit.
- **`ChartLayout.Join`** draws the lines that link the stars. They reach every star and never cross.
- The same folder always gets the same shape, so you come to know it by sight.
- **`Nebula`** paints the clouds once and keeps them as pictures. Drawing a frame is then cheap.

## Choices worth keeping

- **Calm first.** Nothing moves unless you move it. There's one next step on Overview and one notification a night at most. Turning off animations in Windows is respected.
- **Plain words.** The space theme is in the pictures, not the buttons. "Move to Recycle Bin" says what it does.
- **The list matters.** The two maps are drawn by hand, so don't count on a screen reader seeing inside them. Anything the maps can do, the list should do as well.
- **Wrapper folders are skipped.** If one subfolder holds 98% or more of its parent, people want what's inside it.
- **No admin rights.** The app reports what it couldn't read and doesn't ask for more access.
- **`Protected` is the one list of what must never be offered.** Both the buttons and the rules use it.

## Traps

- **Names ending in a dot or space.** Windows quietly trims them, so a folder called `x.` opens its parent and a scan never ends. The `\\?\` prefix in `Scanner` stops that.
- **OneDrive folders look like links.** They're reparse points that hold real files. `Links.PointsElsewhere` tells them apart from junctions and symlinks.
- **Don't create `SpaceDaddy.App.App` in a tool or a test.** WPF runs its start-up code by itself, which opens the real window. Use a plain `Application`, as `SpaceDaddy.Preview` does.
- **Don't start parallel work while a class is being set up.** The helper threads wait for the setup to finish and the setup waits for them. That froze the app at launch during development, so `Nebula.Sky` is painted on first use.

## Testing

```powershell
dotnet test tests/SpaceDaddy.Tests
```

The tests click and scroll the real map controls without opening a window. Every bug fixed gets a test that fails without the fix.

To see a change without opening the app, or to update the README pictures:

```powershell
dotnet run --project tools/SpaceDaddy.Preview -- docs
```

These aren't covered by tests, so try them by hand: moving things to the Recycle Bin, emptying it, and the notification.
