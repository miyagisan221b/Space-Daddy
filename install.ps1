# Builds Space Daddy and installs it for the current user. No admin rights needed. Safe to run again to update.
$ErrorActionPreference = 'Stop'
$target = Join-Path $env:LOCALAPPDATA 'Programs\Space Daddy'
$exe = Join-Path $target 'SpaceDaddy.exe'
$files = Join-Path $PSScriptRoot 'dist\install'

# The recorder is the same program with no window. Only it can be stopped without anyone noticing.
$open = Get-CimInstance Win32_Process -Filter "Name='SpaceDaddy.exe'" | Where-Object { $_.ExecutablePath -eq $exe -and $_.CommandLine -notlike '*--record*' }
if ($open) { throw 'Close Space Daddy first, then run this again.' }

if (Test-Path $files) { Remove-Item $files -Recurse }
# ReadyToRun prepares the code now, so Windows doesn't have to do it at every launch.
dotnet publish (Join-Path $PSScriptRoot 'src\SpaceDaddy.App') -c Release -r win-x64 --self-contained false -p:PublishReadyToRun=true -o $files --nologo -v q
if ($LASTEXITCODE) { throw 'The build failed. Nothing was changed.' }

# Older versions don't know this argument and would open, so it's only used when there is a recorder. See Recorder.cs.
$records = (Test-Path $exe) -and (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'Space Daddy recorder' -ErrorAction SilentlyContinue)
if ($records) { Start-Process $exe '--stop-recording' -Wait }

# A copy from SpaceDaddy-Setup.exe brings its own .NET, and any of that left behind stops this build from starting. Its uninstaller (unins*) stays.
New-Item -ItemType Directory -Force $target | Out-Null
Get-ChildItem $target -Exclude 'unins*' | Remove-Item -Recurse -Force
Copy-Item "$files\*" $target -Recurse

$shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut((Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\Space Daddy.lnk'))
$shortcut.TargetPath = $exe
$shortcut.Save()
if ($records) { Start-Process $exe '--record' }
"Installed. Open Space Daddy from the Start menu."
