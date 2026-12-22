# Builds Space Daddy and installs it for the current user. No admin rights needed. Safe to run again to update.
$ErrorActionPreference = 'Stop'
$target = Join-Path $env:LOCALAPPDATA 'Programs\Space Daddy'
$exe = Join-Path $target 'SpaceDaddy.exe'

if (Get-Process SpaceDaddy -ErrorAction SilentlyContinue | Where-Object Path -eq $exe) { throw 'Close Space Daddy first, then run this again.' }

# ReadyToRun prepares the code now, so Windows doesn't have to do it at every launch.
dotnet publish (Join-Path $PSScriptRoot 'src\SpaceDaddy.App') -c Release -r win-x64 --self-contained false -p:PublishReadyToRun=true -o $target --nologo -v q
if ($LASTEXITCODE) { throw 'The build failed. Nothing else was changed.' }

$shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut((Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\Space Daddy.lnk'))
$shortcut.TargetPath = $exe
$shortcut.Save()
"Installed. Open Space Daddy from the Start menu."
