# Builds dist\OpenMic.exe with the C# compiler that ships with Windows. Nothing to install.
# The first build downloads DeepFilterNet (48 MB) from its GitHub releases and checks it.
#   .\pc\build.ps1          build
#   .\pc\build.ps1 -Test    build, then run the tests
param([switch]$Test)
$ErrorActionPreference = 'Stop'

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw "C# compiler not found at $csc" }
$dist = Join-Path (Split-Path $PSScriptRoot) 'dist'
$obj = Join-Path $PSScriptRoot 'obj'
New-Item -ItemType Directory -Force $dist, $obj | Out-Null

$refs = '/r:System.dll', '/r:System.Core.dll', '/r:System.Security.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll'
$src = Join-Path $PSScriptRoot 'src'

$hash = 'F97E34275EB884B6076A96D261683D2A43C6B2D97DDF9E346BC06F7C8057EB04' # also in NoiseRemover.cs
$library = Join-Path $obj 'deepfilternet.dll'
$packed = Join-Path $obj 'deepfilternet.gz'
if (-not (Test-Path $packed)) {
    [Net.ServicePointManager]::SecurityProtocol = 'Tls12'
    (New-Object Net.WebClient).DownloadFile('https://github.com/Rikorose/DeepFilterNet/releases/download/v0.5.6/deep_filter_ladspa-0.5.6-x86_64-pc-windows-msvc.dll', $library)
    if ((Get-FileHash $library -Algorithm SHA256).Hash -ne $hash) { throw 'DeepFilterNet download does not match the expected file' }
    $in = [IO.File]::OpenRead($library)
    $out = [IO.File]::Create("$packed.partial")
    $zip = New-Object IO.Compression.GZipStream($out, [IO.Compression.CompressionLevel]::Optimal)
    $in.CopyTo($zip)
    $zip.Dispose(); $out.Dispose(); $in.Dispose()
    Move-Item "$packed.partial" $packed
    Remove-Item $library
}
$noise = "/resource:$packed,deepfilternet.gz"

& $csc /nologo /optimize+ /warn:4 /target:winexe /platform:x64 "/win32manifest:$PSScriptRoot\app.manifest" "/win32icon:$PSScriptRoot\app.ico" "/resource:$PSScriptRoot\app.ico,app.ico" $noise $refs "/out:$dist\OpenMic.exe" "$src\*.cs"
if ($LASTEXITCODE) { throw 'Build failed' }
Write-Host "Built $dist\OpenMic.exe"

if ($Test) {
    & $csc /nologo /optimize+ /target:exe /platform:x64 $noise $refs "/out:$obj\Tests.exe" "$src\JitterBuffer.cs" "$src\Wasapi.cs" "$src\Receiver.cs" "$src\SecureChannel.cs" "$src\VoiceChain.cs" "$src\NoiseRemover.cs" "$src\SystemSound.cs" "$src\OutputGuard.cs" "$PSScriptRoot\test\Tests.cs"
    if ($LASTEXITCODE) { throw 'Test build failed' }
    & "$obj\Tests.exe"
    if ($LASTEXITCODE) { throw 'Tests failed' }
}
