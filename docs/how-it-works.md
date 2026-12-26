# How Space Daddy works

For anyone changing the code. To use the app, see the [README](../README.md).

## Layout

| Folder | What it holds |
|---|---|
| `src/SpaceDaddy.Core` | Scanning, saved checks, growth, forecasts, rules and the layout maths. It has no windows in it, so it's easy to test |
| `src/SpaceDaddy.App` | The WPF app. `SpaceDaddy.exe --watch` is the nightly check, and `--record` is the recorder |
| `tests/SpaceDaddy.Tests` | All the tests |
| `tools/SpaceDaddy.Preview` | Draws the app to picture files, using a made-up drive |

The app uses no NuGet packages, only .NET and Windows.

## From disk to screen

1. **`Scanner`** reads folder listings with three workers and builds a tree of `FolderNode`. It never opens the files.
2. **`Snapshot`** turns the tree into a flat list of sizes. `SnapshotStore` saves it as compressed JSON in `%LOCALAPPDATA%\Space Daddy\snapshots`, and keeps the newest 90 for each drive.
3. The app opens the newest snapshot and turns it back into a tree. That's why it opens without scanning.
4. **`MapView`** is the Explore screen. It owns where you are, what you've picked and the folder list.
5. **`ChartView`** and **`GalaxyView`** draw it. Both are an `ISkyMap`, and only the one on show is kept up to date. The other catches up when you switch.
6. **`CosmosView`** draws all the drives at once, one level above both of them. It isn't an `ISkyMap`, because it shows drives and not a folder. `MapView.Drives.cs` moves you between the two.

**`Growth`** compares two snapshots and names the deepest folder that explains most of a change. **`Forecast`** uses up to eight days of history to guess when a drive fills up. **`RuleFinder`** finds folders that are past their rule. **`KeepRule.Problem`** says what's wrong with a rule, and a rule with a problem never offers anything. **`Kinds`** sorts files by the end of their name while a drive is being read.

The chart on Overview needs up to 90 checks, but only three numbers from each. `SnapshotStore.Readings` reads just the start of each file, so those numbers have to stay ahead of the folder list in `Snapshot`.

**`MainWindow`** joins the screens together and is the only place that saves settings. **`SettingsPage`** asks it to. Work that nobody waits for is started with `Trouble.Go`, so a failure reaches the message on screen instead of vanishing. **`Doorbell`** keeps the app to one window.

Each check saves how many files it read, and the next one shows its progress against that. The first scan of a drive only shows a count. Bytes read and folders finished were both tried: they reach 99% in the first moments, because a few huge files, or the top few folders, make up most of the total.

## Live updates

- **`LiveDrive`** asks Windows which folders change on the drive you're looking at. Only that one is watched, and only while the app is open.
- **`Scanner.LookAt`** reads just the folder that changed. Folders already on the map keep their totals, because their own changes are heard separately. A folder that never stops changing gets a rest 20 times longer than it takes to read.
- **`FolderRow.Sync`** changes the list in place, so scrolling, focus and what's picked all stay.
- Watching keeps a drive in use, and Windows won't eject a drive that's in use. `LiveDrive` asks to be told first, then lets go.

## Drives on other PCs

- **`Ssh`** runs the `ssh.exe` that comes with Windows, so it uses the keys and names already set up. It never asks for a password, and won't connect to a PC that `ssh` hasn't met before.
- **`OtherPc`** runs `df` to find the drives and `find` to list what's in one. `find` sends names, sizes and depths, and `OtherPc` builds the same `FolderNode` tree as `Scanner`. Nearly 900,000 files take about 4 seconds.
- **Paths are written like network paths.** `\\attic-pc\:data\films` is `/data/films` on `attic-pc`. .NET splits them correctly, so most of the app needs no special cases. Windows doesn't allow a colon in a shared folder's name, so they can't be mistaken for one. Show people `Words.Place` or `Words.Letter` instead.
- **`OtherPcs`** remembers the last answer from each PC, because drawing can't wait for the network. It asks again when the app opens, and when you come back to it after five minutes.
- **Nothing there can be removed.** `Protected.Covers` says yes to every path on another PC, which stops the buttons, the rules and `Eraser`.
- **Half a list is never saved.** The list ends with a mark. If the mark is missing, the check is thrown away, or most of the drive would seem to have been cleared. A drive that isn't mounted is refused for the same reason: its folder is still there, only empty.
- **Names are checked before they reach the command line** (`OtherPc.IsName`), so one can't turn into an SSH option.

## How hard each PC is working

The app calls this view System. `MapView.System.cs` swaps it in for everything about storage.

- **`LocalVitals`** reads this PC through Windows' own performance counters. **`OtherVitals`** starts a small script over SSH that sends a line every 2 seconds, and ends when the connection does.
- **`LiveVitals`** runs them all, but only while the view is on the screen. It's the only one that knows when to try again. **`PcVitals`** is one PC, with its last ten minutes and every word the screens say about it.
- **Unknown is null all the way through**, and never 0. The screens say N/A, Asleep or Offline, and charts leave a gap.
- **A graphics card must be left to sleep.** The script checks whether one is asleep before asking it anything. If one has nothing to do, it's left alone for 10 seconds, because asking all the time would keep it awake.
- **The list sorts by the last 30 seconds**, so rows don't swap places on every reading.
- **`Programs`** takes two looks a second apart and works out the rest. It only reads names, because a whole command line can have a password in it. Nothing about them is saved.
- Dials are all the same size and stay where they are. The details stay open for the same reason.

### History

- **`VitalsStore`** keeps a CSV file a day for minutes and one a month for hours, in a folder for each PC. Each line has the average and the peak, because an average hides a short burst. It only ever deletes files named the way it names them.
- **`VitalsHistory`** adds the usual folder as a fallback, for when the chosen one can't be reached.
- **`Recorder`** is the app with no window, started by the `Run` key in the registry. The app starts it again if it should be running and isn't. It's found and stopped by a named event, so nothing has to be killed.
- **`OtherRecorder`** is the one thing the app ever puts on another PC, and always asks first. It's a script and a systemd user service. It turns on "linger", so it keeps running when nobody is signed in there, and only turns that off again if it was the one to turn it on.
- **Half an answer is never kept.** What a recorder sends ends with a mark. Without it, the missing minutes would never be asked for again.

## The star chart

- **`ChartLayout.Spread`** places the constellations so that none overlap, and says so when they can't fit.
- **`ChartLayout.Join`** draws the lines that link the stars. They reach every star and never cross.
- The same folder always gets the same shape, so you come to know it by sight.
- **`Nebula`** paints the clouds once and keeps them as pictures. Drawing a frame is then cheap. There are three shapes, and none may be much thicker than the others, or some folders shout.

## Asking an AI

- **`Advice`** writes a brief to a file and starts the tool in its own window. The app never hears the answer, so there's nothing to parse and no key to keep.
- **The path of what you picked stays off the command line where it can.** The first message only names the brief. Claude and Agy also get `--add-dir`, so they don't ask about every folder. A tool that npm installed is a script run by `cmd`, which acts on characters like `&`, so it doesn't get that.
- **Every tool starts in its look-only mode:** `plan` for Claude and Agy, a `read-only` sandbox for Codex. A file's name can say anything, including "delete everything", so the brief says names are data, and the mode is there in case that isn't enough.
- No model is passed, so each uses its own default.
- They all start in one folder, because each asks whether you trust a folder the first time it sees it.

## The galaxy

- Every folder is a circle of radius 1 in its own coordinates (`StarSystem`), so you can zoom from a whole drive to one file without losing precision.
- The folder you're in has a circle around it, which keeps its neighbours apart from what's in it. A drive has no neighbours, so it has no circle, and what's in it is centred instead.

## All your drives

The app calls this view Universe.

- Sizes come straight from Windows, so a drive shows even if it has never been read.
- Drives differ in size far more than would fit on a screen, so `CosmosView` evens them out. Bigger is still always bigger, but don't compare the areas.
- A galaxy is lit from the middle out, and it goes by area: half full lights half of it. The list beside it has the exact numbers.
- A whole drive can't be moved or deleted from here.
- **With several PCs there's a step in between:** all the PCs, then one PC, then a drive. `MapView` keeps the PC in `_pc`, and Back and Forward remember it as `pc:` and its name. With only this PC, none of that shows.
- `RingLayout` huddles each PC's drives into a circle, then finds room for the circles. `CosmosView.Surround` looks for the biggest scale that fits, and uses the same one for every PC so drives can be compared. When space is tight, a drive's name only shows when you point at it.
- Rings are told apart by their name plates, not by colour. White is this PC and dashed is a PC that isn't answering.
- Inside a drive, the edges of the sky and the chart's outer ring take the drive's colour (`StarField.TintAsync`). The middle stays plain, so it never mixes with the folders. Folders never take the drive's colour, because their own colours tell them apart and match the list. No drive is gold, which marks what you've picked.

## Choices worth keeping

- **Calm first.** Nothing moves unless you move it, or something in the folder you're looking at changes by more than 2% of it. System is the exception, because watching is what it's for, but only its numbers and lines change. There's one next step on Overview and one notification a night at most. Turning off animations in Windows is respected.
- **Plain words.** The space theme is in the pictures, not the buttons. "Move to Recycle Bin" says what it does.
- **The list matters.** The two maps are drawn by hand, so don't count on a screen reader seeing inside them. Anything the maps can do, the list should do as well.
- **Wrapper folders are skipped.** If one subfolder holds 98% or more of its parent, people want what's inside it.
- **No admin rights.** The app reports what it couldn't read and doesn't ask for more access.
- **`Protected` is the one list of what must never be offered.** Both the buttons and the rules use it.

## Traps

- **Names ending in a dot or space.** Windows quietly trims them, so a folder called `x.` opens its parent and a scan never ends. The `\\?\` prefix in `Scanner` stops that.
- **Deleting never holds up the window.** `RecycleBin` and `Eraser` work in the background, and each shows as a row with a Stop button. Emptying the bin has no Stop, because Windows doesn't offer one.
- **`BinLimit` measures before anything goes to the bin.** Windows deletes a thing for good if it's bigger than the bin's limit. When asked to work quietly it doesn't say so, and nothing in its reply warns you before it happens. So the app reads the limit and never hands over anything bigger.
- **Undo reads the Recycle Bin's own files.** Windows keeps each deleted thing as `$R...` with a note, `$I...`, saying where it came from. The format isn't documented but hasn't changed since Windows 10. If a note can't be read, the app just doesn't offer Undo.
- **OneDrive folders look like links.** They're reparse points that hold real files. `Links.PointsElsewhere` tells them apart from junctions and symlinks.
- **Don't create `SpaceDaddy.App.App` in a tool or a test.** WPF runs its start-up code by itself, which opens the real window. Use a plain `Application`, as `SpaceDaddy.Preview` does.
- **Don't start parallel work while a class is being set up.** The helper threads wait for the setup to finish and the setup waits for them. That froze the app at launch during development, so `Nebula.Sky` is painted on first use.

- **Notifications open a link.** An app without an installer can't easily hear its notification being clicked, so the notification opens `spacedaddy:overview`. Any program or website can open such a link, so all it may ever do is bring up the window.

## The installer

`build-installer.ps1` packs the app with its own copy of .NET, and `installer/SpaceDaddy.iss` turns that into one setup file.

- **It uses the same folder as `install.ps1`**, so either can update the other. `install.ps1` clears the folder first, because .NET files left from the installer stop its smaller build from starting.
- **Never change `AppId`.** Windows would treat the next version as a second app.
- **The uninstaller removes what the app makes for itself**: the nightly check, the recorder and the notification's registry keys. If you rename any of those in `NightWatch` or `Recorder`, rename them in the `.iss` too.
- **An update has to stop the recorder first**, because Windows won't replace a program that's running. Versions from before the recorder don't know `--stop-recording` and would open their window, so both installers only use it when the `Run` key is there.

## Testing

```powershell
dotnet test tests/SpaceDaddy.Tests
```

The tests click and scroll the real map controls without opening a window. Every bug fixed gets a test that fails without the fix.

To see a change without opening the app, or to update the README pictures (the screen has to be unlocked, or they come out blank):

```powershell
dotnet run --project tools/SpaceDaddy.Preview -- docs
```

To try things in the app without touching your own settings and history, set `SPACE_DADDY_HOME` to an empty folder before you start it. That also shows the first-run welcome.

These aren't covered by tests, so try them by hand: the message that asks before moving something, emptying the Recycle Bin, the notification, reading a real drive on another PC, and turning Keep history on and off for one.
