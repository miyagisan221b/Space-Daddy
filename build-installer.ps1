# Makes dist\installer\SpaceDaddy-Setup-<version>.exe, which installs Space Daddy on PCs without .NET.
# Needs Inno Setup 6: winget install JRSoftware.InnoSetup
# The version comes from SpaceDaddy.App.csproj, so change it there before each release.
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'src\SpaceDaddy.App\SpaceDaddy.App.csproj'
$files = Join-Path $PSScriptRoot 'dist\installer\files'

$compiler = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe" |
    Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $compiler) { throw 'Inno Setup 6 is missing. Get it with: winget install JRSoftware.InnoSetup' }

dotnet test (Join-Path $PSScriptRoot 'tests\SpaceDaddy.Tests') -c Release --nologo -v q
if ($LASTEXITCODE) { throw 'The tests failed, so there is no installer.' }

# Start empty, so nothing left from an older build gets packed.
if (Test-Path $files) { Remove-Item $files -Recurse }
dotnet publish $project -c Release -r win-x64 --self-contained true -p:PublishReadyToRun=true -o $files --nologo -v q
if ($LASTEXITCODE) { throw 'The build failed, so there is no installer.' }

$version = (dotnet msbuild $project -getProperty:Version).Trim()
& $compiler /Qp "/DAppVersion=$version" "/DAppFiles=$files" (Join-Path $PSScriptRoot 'installer\SpaceDaddy.iss')
if ($LASTEXITCODE) { throw 'Inno Setup could not make the installer.' }

$setup = Get-Item (Join-Path $PSScriptRoot "dist\installer\SpaceDaddy-Setup-$version.exe")
"Made $($setup.FullName) ($([math]::Round($setup.Length / 1MB)) MB)"
