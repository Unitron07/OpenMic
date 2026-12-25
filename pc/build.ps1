# Builds dist\OpenMic.exe with the C# compiler that ships with Windows. Nothing to install.
#   .\pc\build.ps1          build
#   .\pc\build.ps1 -Test    build, then run the tests
param([switch]$Test)
$ErrorActionPreference = 'Stop'

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw "C# compiler not found at $csc" }
$dist = Join-Path (Split-Path $PSScriptRoot) 'dist'
$obj = Join-Path $PSScriptRoot 'obj'
New-Item -ItemType Directory -Force $dist, $obj | Out-Null

$refs = '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll'
$src = Join-Path $PSScriptRoot 'src'

& $csc /nologo /optimize+ /warn:4 /target:winexe /platform:x64 "/win32manifest:$PSScriptRoot\app.manifest" "/win32icon:$PSScriptRoot\app.ico" "/resource:$PSScriptRoot\app.ico,app.ico" $refs "/out:$dist\OpenMic.exe" "$src\*.cs"
if ($LASTEXITCODE) { throw 'Build failed' }
Write-Host "Built $dist\OpenMic.exe"

if ($Test) {
    & $csc /nologo /optimize+ /target:exe /platform:x64 $refs "/out:$obj\Tests.exe" "$src\JitterBuffer.cs" "$src\Wasapi.cs" "$src\Receiver.cs" "$src\VoiceChain.cs" "$PSScriptRoot\test\Tests.cs"
    if ($LASTEXITCODE) { throw 'Test build failed' }
    & "$obj\Tests.exe"
    if ($LASTEXITCODE) { throw 'Tests failed' }
}
