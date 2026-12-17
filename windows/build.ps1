# Builds cool-retro-term for Windows into dist\: runs the emulator tests, publishes the program and zips it.
#
#   .\build.ps1                      needs the .NET 10 Desktop Runtime on the computer it runs on
#   .\build.ps1 -SelfContained       brings the runtime along (larger, runs anywhere)
#   .\build.ps1 -Runtime win-arm64   for Windows on Arm
param(
    [string]$Runtime = 'win-x64',
    [switch]$SelfContained
)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

dotnet run --project tests/EmulatorTests -c Release
if ($LASTEXITCODE -ne 0) { throw 'The emulator tests failed.' }

$name = "cool-retro-term-$Runtime" + $(if ($SelfContained) { '-standalone' } else { '' })
$out = Join-Path 'dist' $name
if (Test-Path $out) { Remove-Item $out -Recurse -Force }

$sc = $SelfContained.IsPresent.ToString().ToLowerInvariant()
dotnet publish src/CoolRetroTerm/CoolRetroTerm.csproj -c Release -r $Runtime --self-contained $sc -o $out
if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }
Copy-Item README.md $out

$zip = "$out.zip"
if (Test-Path $zip) { Remove-Item $zip }
Compress-Archive -Path "$out\*" -DestinationPath $zip
"Built $zip"
