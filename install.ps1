# Builds Disco Daddy and installs it for the current user. No admin rights needed. Safe to run again to update.
$ErrorActionPreference = 'Stop'
$target = Join-Path $env:LOCALAPPDATA 'Programs\Disco Daddy'
$exe = Join-Path $target 'DiscoDaddy.exe'

if (Get-Process DiscoDaddy -ErrorAction SilentlyContinue | Where-Object Path -eq $exe) { throw 'Close Disco Daddy first, then run this again.' }

dotnet publish (Join-Path $PSScriptRoot 'src\DiscoDaddy.App') -c Release -o $target --nologo -v q
if ($LASTEXITCODE) { throw 'The build failed. Nothing else was changed.' }

$shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut((Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\Disco Daddy.lnk'))
$shortcut.TargetPath = $exe
$shortcut.Save()
"Installed. Open Disco Daddy from the Start menu."
