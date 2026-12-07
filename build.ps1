# Builds Sonos Presence with the C# compiler shipped with .NET Framework 4.8 (no SDK needed), then runs the tests.
$ErrorActionPreference = 'Stop'
$compilerPath = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $compilerPath)) { $compilerPath = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
Push-Location $PSScriptRoot
try {
    New-Item -ItemType Directory -Force -Path bin | Out-Null
    $app = 'Presence.cs', 'Sonos.cs', 'PublicCovers.cs', 'Bridge.cs', 'MainForm.cs', 'App.cs' | ForEach-Object { Join-Path src $_ }
    $tests = 'Presence.cs', 'Sonos.cs', 'PublicCovers.cs', 'Tests.cs', 'SonosTests.cs' | ForEach-Object { Join-Path src $_ }
    & $compilerPath /nologo /target:winexe /platform:anycpu /optimize+ /out:bin\SonosPresence.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /r:System.Net.Http.dll @app
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
    & $compilerPath /nologo /target:exe /out:bin\Tests.exe /r:System.Drawing.dll /r:System.Web.Extensions.dll /r:System.Net.Http.dll @tests
    if ($LASTEXITCODE -ne 0) { throw 'Test build failed.' }
    & .\bin\Tests.exe
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
} finally { Pop-Location }
