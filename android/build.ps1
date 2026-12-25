# Builds dist\OpenMic.apk with the Android SDK tools and a JDK. No Gradle needed.
# Needs: JDK 17 or newer, and an Android SDK with platform 36 and build-tools 36.0.0.
#   .\android\build.ps1          build
#   .\android\build.ps1 -Test    build, then run the tests on this PC
param([switch]$Test)
$ErrorActionPreference = 'Stop'

$sdk = @($env:ANDROID_HOME, $env:ANDROID_SDK_ROOT, "$env:LOCALAPPDATA\Android\Sdk") | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if (-not $sdk) { throw 'Android SDK not found. Set ANDROID_HOME.' }
$tools = Join-Path $sdk 'build-tools\36.0.0'
$platform = Join-Path $sdk 'platforms\android-36\android.jar'
foreach ($p in $tools, $platform) { if (-not (Test-Path $p)) { throw "Missing: $p" } }

$build = Join-Path $PSScriptRoot 'build'
$dist = Join-Path (Split-Path $PSScriptRoot) 'dist'
$key = Join-Path $PSScriptRoot 'signing.keystore'
if (Test-Path $build) { Remove-Item -Recurse -Force $build }
New-Item -ItemType Directory -Force $dist, "$build\gen", "$build\classes", "$build\dex" | Out-Null

function Invoke-Tool([string]$Exe, [string[]]$Arguments) {
    & $Exe @Arguments
    if ($LASTEXITCODE) { throw "$Exe failed" }
}

Invoke-Tool "$tools\aapt2.exe" @('compile', '--dir', "$PSScriptRoot\res", '-o', "$build\res.zip")
Invoke-Tool "$tools\aapt2.exe" @('link', '-I', $platform, '--manifest', "$PSScriptRoot\AndroidManifest.xml", '--java', "$build\gen", '-o', "$build\app.zip", "$build\res.zip")

$sources = @(Get-ChildItem -Recurse -Filter *.java "$PSScriptRoot\src", "$build\gen" | ForEach-Object FullName)
Invoke-Tool 'javac' (@('-nowarn', '-Xlint:-options', '-encoding', 'UTF-8', '-source', '11', '-target', '11', '-classpath', $platform, '-d', "$build\classes") + $sources)
$classes = @(Get-ChildItem -Recurse -Filter *.class "$build\classes" | ForEach-Object FullName)
Invoke-Tool 'java' (@('-cp', "$tools\lib\d8.jar", 'com.android.tools.r8.D8', '--release', '--min-api', '29', '--lib', $platform, '--output', "$build\dex") + $classes)

Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::Open("$build\app.zip", 'Update')
[void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, "$build\dex\classes.dex", 'classes.dex')
$zip.Dispose()

# Android only installs an update that is signed with the same key, so keep this file.
if (-not (Test-Path $key)) {
    Invoke-Tool 'keytool' @('-genkeypair', '-keystore', $key, '-storepass', 'openmic', '-keypass', 'openmic', '-alias', 'openmic', '-keyalg', 'RSA', '-keysize', '2048', '-validity', '10000', '-dname', 'CN=OpenMic')
}
Invoke-Tool "$tools\zipalign.exe" @('-f', '4', "$build\app.zip", "$build\aligned.apk")
Invoke-Tool 'java' @('-jar', "$tools\lib\apksigner.jar", 'sign', '--ks', $key, '--ks-pass', 'pass:openmic', '--out', "$dist\OpenMic.apk", "$build\aligned.apk")
Remove-Item "$dist\OpenMic.apk.idsig" -ErrorAction SilentlyContinue
Write-Host "Built $dist\OpenMic.apk"

if ($Test) {
    New-Item -ItemType Directory -Force "$build\test" | Out-Null
    Invoke-Tool 'javac' @('-encoding', 'UTF-8', '-classpath', "$build\classes", '-d', "$build\test", "$PSScriptRoot\test\org\openmic\app\JitterBufferTest.java", "$PSScriptRoot\test\org\openmic\app\SecureChannelTest.java")
    Invoke-Tool 'java' @('-cp', "$build\classes;$build\test", 'org.openmic.app.JitterBufferTest')
    Invoke-Tool 'java' @('-cp', "$build\classes;$build\test", 'org.openmic.app.SecureChannelTest')
}
