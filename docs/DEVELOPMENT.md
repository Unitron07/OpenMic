# Development

```
pc/src/Receiver.cs       network, pairing, sessions
pc/src/SecureChannel.cs  encryption, through Windows' own AES-GCM and P-256
pc/src/JitterBuffer.cs   packet reordering, loss concealment, clock drift
pc/src/NoiseRemover.cs   DeepFilterNet, loaded from inside the exe
pc/src/VoiceChain.cs     low cut, noise gate, gain, EQ, compressor, de-esser, limiter
pc/src/UsbLink.cs        USB cable mode, through adb
pc/src/Wasapi.cs         Windows audio devices and output
pc/src/LocalMic.cs       records a microphone on the PC instead of the phone
pc/src/SystemSound.cs    captures the PC's sound and copies it to other outputs and the phone
pc/src/SoundPage.cs      the Speaker tab
pc/src/OutputGuard.cs    keeps Windows from playing into the virtual cable
pc/src/Hotkey.cs         the mute hotkey and its button
pc/src/Connections.cs    how outputs are connected, Bluetooth battery and disconnecting
pc/src/MainForm.cs       window and tray icon
pc/src/SettingsPage.cs   settings page behind the gear
pc/src/Startup.cs        starting with Windows
pc/src/Controls.cs       colours and the custom dark controls
pc/test/Tests.cs         tests
android/src/.../Discovery.java     finds PCs
android/src/.../Link.java          UDP and USB connections
android/src/.../SecureChannel.java encryption, same as on the PC
android/src/.../SecureLink.java    agrees on a key and remembers the PC's key
android/src/.../KnownPcs.java      remembered PCs
android/src/.../MicService.java    recording and streaming, as a foreground service
android/src/.../Speaker.java       plays the PC's sound
android/src/.../JitterBuffer.java  the same buffer as on the PC, in stereo
android/src/.../SwitchSync.java    keeps mute and speaker the same on both sides
android/src/.../MainActivity.java  screens
android/src/.../ModePicker.java    Mic, Mic + Speaker or Speaker
android/src/.../Toggle.java        a row with a switch, and Card.java around it
android/src/.../Feel.java          vibration and movement when touched
android/src/.../LevelRing.java     the ring, same drawing as on the PC
```

Path of the audio: phone microphone → UDP → jitter buffer → noise removal → voice processing and mute → WASAPI → `CABLE Input` →
`CABLE Output`, renamed to `OpenMic Output` → your app. A microphone on the PC joins in before the noise removal.

The other way: Windows output → loopback capture → one buffer per extra output, or UDP → jitter buffer → phone.

Phones cancel the echo of their own speaker reliably only during calls. So with the microphone on and no headphones,
`Speaker.java` switches the phone to call mode. `MicService` then opens the microphone again with echo cancellation.
*Cancel Echo* in the app turns both off, also while connected.

Encrypting adds nothing noticeable to the delay. Sealing or opening a packet took about 0.5 µs on the development PC and 4 µs in the
Android emulator on the same PC.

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

To check sound sharing on real devices, this plays a tone on one output and listens to its copy on another:

```powershell
.\pc\obj\Tests.exe share "FROM" "TO"
```

Virtual devices can stutter by themselves, so use real ones. Set `OPENMIC_MAIN` to part of an output's name to share that
output's sound instead of the Windows default. `OPENMIC_CABLE` does the same for where the microphone goes, and
`OPENMIC_ANYMIC=1` also lists virtual microphones under *Input*.

Settings are in `%APPDATA%\OpenMic\settings.txt`. Set `OPENMIC_DATA` to use another folder, and
`OPENMIC_PORT` to run a second copy on another port. On the phone, enter `address:port` to reach it.

## Android

There is no Gradle project; `android\build.ps1` calls the SDK tools directly.
`-Test` also runs the tests of the sound buffer, on the PC.

The first build creates `android\signing.keystore`, which git ignores. Android only installs an update that
is signed with the same key, so back it up. If you lose it, uninstall the app before installing a new build.
