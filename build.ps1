# Builds A9Tray.exe (and the test program) with the C# compiler that ships with Windows.
$ErrorActionPreference = 'Stop'
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$src = "$PSScriptRoot\src"
$common = '/nologo', '/optimize+', '/platform:x64', '/warn:4', '/codepage:65001'

& $csc $common /target:winexe "/win32manifest:$src\app.manifest" "/resource:$src\logo.png,logo.png" "/out:$PSScriptRoot\A9Tray.exe" "$src\*.cs"
if ($LASTEXITCODE) { throw 'App build failed' }
& $csc $common /target:exe "/out:$PSScriptRoot\test\Tests.exe" "$src\Mouse.cs" "$src\Engine.cs" "$PSScriptRoot\test\Tests.cs"
if ($LASTEXITCODE) { throw 'Test build failed' }
Get-Item "$PSScriptRoot\A9Tray.exe" | Select-Object Name, Length
