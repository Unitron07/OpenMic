# Development

```
pc/src/Receiver.cs       network, pairing, sessions
pc/src/JitterBuffer.cs   packet reordering, loss concealment, clock drift
pc/src/NoiseRemover.cs   DeepFilterNet, loaded from inside the exe
pc/src/VoiceChain.cs     low cut, noise gate, gain, EQ, compressor, de-esser, limiter
pc/src/UsbLink.cs        USB cable mode, through adb
pc/src/Wasapi.cs         Windows audio output
pc/src/MainForm.cs       window and tray icon
pc/src/SettingsPage.cs   settings page behind the gear
pc/src/Startup.cs        starting with Windows
pc/src/Controls.cs       colours and the custom dark controls
pc/test/Tests.cs         tests
android/src/.../Discovery.java     finds PCs
android/src/.../Link.java          UDP and USB connections
android/src/.../KnownPcs.java      remembered PCs
android/src/.../MicService.java    recording and streaming, as a foreground service
android/src/.../MainActivity.java  screens
android/src/.../LevelRing.java     the ring, same drawing as on the PC
```

Path of the audio: phone microphone → UDP → jitter buffer → noise removal → voice processing and mute → WASAPI → `CABLE Input` →
`CABLE Output` → your app.

## PC

The compiler that ships with Windows only knows C# 5, so there is no `$"..."` or `?.` in the code.

The jitter buffer starts at 20 ms. Each dropout adds 10 ms, up to 200 ms. Every 8 seconds in which there was
audio to spare take 5 ms off, down to 10 ms. The phone's clock and the PC's never match exactly, so
it also plays up to 0.5% faster or slower to keep the buffer level.

`pc\build.ps1 -Test` runs the tests. They need no audio hardware. To check a real virtual cable, build with
`-Test` once and then run:

```powershell
.\pc\obj\Tests.exe cable "VB-Audio Virtual Cable"
```

It plays a tone into the cable and checks that it comes out as a microphone.

`Wasapi.cs` asks Windows for the shortest period the device supports, and falls back to ordinary 10 ms audio.

After changing the logo in `Controls.cs`, compile `pc\tools\MakeIcon.cs` together with it and run it with the path
of `pc\app.ico`.

Noise removal uses the official Windows build of DeepFilterNet 0.5.6. `pc\build.ps1` downloads it once, checks its
SHA-256 and packs it into the exe, which is why the exe is about 40 MB. It is unpacked to `%LOCALAPPDATA%\OpenMic` when
noise removal is first switched on.

Settings are in `%APPDATA%\OpenMic\settings.txt`. Set `OPENMIC_DATA` to use another folder, and
`OPENMIC_PORT` to run a second copy on another port. On the phone, enter `address:port` to reach it.

## Android

There is no Gradle project; `android\build.ps1` calls the SDK tools directly.

The first build creates `android\signing.keystore`, which git ignores. Android only installs an update that
is signed with the same key, so back it up. If you lose it, uninstall the app before installing a new build.
