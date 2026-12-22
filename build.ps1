# Builds Claude-A9.exe (and the test program) with the C# compiler that ships with Windows.
# -Out builds into another folder, for example while the app is running.
param([string]$Out = $PSScriptRoot)
$ErrorActionPreference = 'Stop'
$null = New-Item -ItemType Directory -Force $Out, "$Out\test"
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$src = "$PSScriptRoot\src"
$common = '/nologo', '/optimize+', '/platform:x64', '/warn:4', '/codepage:65001'

# The optional macro feature. The app carries its SHA-256 and accepts no other file, so the two belong together.
& $csc $common /target:library "/out:$Out\A9Macros.dll" "$src\Controls.cs" "$src\Mouse.cs" "$PSScriptRoot\macros\*.cs"
if ($LASTEXITCODE) { throw 'Macro build failed' }
$hash = "$Out\test\macros.sha256"
[IO.File]::WriteAllText($hash, (Get-FileHash "$Out\A9Macros.dll" -Algorithm SHA256).Hash)

& $csc $common /target:winexe "/win32manifest:$src\app.manifest" "/resource:$src\logo.png,logo.png" "/resource:$hash,macros.sha256" "/out:$Out\Claude-A9.exe" "$src\*.cs"
if ($LASTEXITCODE) { throw 'App build failed' }
& $csc $common /target:exe "/out:$Out\test\Tests.exe" "$src\Mouse.cs" "$src\Engine.cs" "$src\Updater.cs" "$src\Controls.cs" "$PSScriptRoot\macros\*.cs" "$PSScriptRoot\test\Tests.cs"
if ($LASTEXITCODE) { throw 'Test build failed' }
Remove-Item $hash
Get-Item "$Out\Claude-A9.exe", "$Out\A9Macros.dll" | Select-Object Name, Length
