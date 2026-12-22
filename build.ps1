# Builds A9Tray.exe (and the test program) with the C# compiler that ships with Windows.
# -Out builds into another folder, for example while the app is running.
param([string]$Out = $PSScriptRoot)
$ErrorActionPreference = 'Stop'
$null = New-Item -ItemType Directory -Force $Out, "$Out\test"
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$src = "$PSScriptRoot\src"
$common = '/nologo', '/optimize+', '/platform:x64', '/warn:4', '/codepage:65001'

& $csc $common /target:winexe "/win32manifest:$src\app.manifest" "/resource:$src\logo.png,logo.png" "/out:$Out\A9Tray.exe" "$src\*.cs"
if ($LASTEXITCODE) { throw 'App build failed' }
& $csc $common /target:exe "/out:$Out\test\Tests.exe" "$src\Mouse.cs" "$src\Engine.cs" "$PSScriptRoot\test\Tests.cs"
if ($LASTEXITCODE) { throw 'Test build failed' }
Get-Item "$Out\A9Tray.exe" | Select-Object Name, Length
