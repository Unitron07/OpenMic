# Development

```
pc/src/Receiver.cs       network, pairing, sessions
pc/src/JitterBuffer.cs   packet reordering, loss concealment, clock drift
pc/src/Wasapi.cs         Windows audio output
pc/src/MainForm.cs       window and tray icon
pc/src/Controls.cs       colours and the custom dark controls
pc/test/Tests.cs         tests
android/src/.../Discovery.java     finds PCs
android/src/.../MicService.java    recording and streaming, as a foreground service
android/src/.../MainActivity.java  screens
android/src/.../LevelRing.java     the ring, same drawing as on the PC
```

Path of the audio: phone microphone → UDP → jitter buffer → volume and mute → WASAPI → `CABLE Input` →
`CABLE Output` → your app.

## PC

The compiler that ships with Windows only knows C# 5, so there is no `$"..."` or `?.` in the code.

The jitter buffer waits for 30 ms of audio before it plays. Each dropout adds 10 ms, up to 200 ms, and
every 30 seconds without one takes 10 ms off again. The phone's clock and the PC's never match exactly, so
it also plays up to 0.5% faster or slower to keep the buffer level.

`pc\build.ps1 -Test` runs the tests. They need no audio hardware. To check a real virtual cable, build with
`-Test` once and then run:

```powershell
.\pc\obj\Tests.exe cable "VB-Audio Virtual Cable"
```

It plays a tone into the cable and checks that it comes out as a microphone.

Settings are in `%APPDATA%\OpenMic\settings.txt`. Set `OPENMIC_DATA` to use another folder.

## Android

There is no Gradle project; `android\build.ps1` calls the SDK tools directly.

The first build creates `android\signing.keystore`, which git ignores. Android only installs an update that
is signed with the same key, so back it up. If you lose it, uninstall the app before installing a new build.
