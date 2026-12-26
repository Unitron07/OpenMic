# OpenMic

Use your Android phone as a microphone, a speaker or both for your Windows PC, over Wi-Fi or a USB cable.
No ads, no account, no internet connection needed.

**[Download the latest version](https://github.com/Unitron07/OpenMic/releases/latest)**: `OpenMic.exe` for the PC and `OpenMic.apk` for the phone.

![OpenMic on Windows](docs/pc.png)

## What it does

- Sends the phone's microphone to the PC as uncompressed 48 kHz audio.
- Appears in Discord, games, OBS and other apps as **OpenMic Output**, a normal microphone, through VB-CABLE.
- Also works with a headset, USB or other microphone on the PC, with the same noise removal and voice settings.
- Keeps working with the phone's screen off.
- Smooths over lost Wi-Fi packets and keeps the delay as short as your network allows.
- Shows ping, buffer, packet loss, Wi-Fi signal and phone battery while connected.
- Has gain, a noise gate, a low cut and loudness evening. A limiter always prevents clipping.
- Removes background noise such as keyboard clicks, with [DeepFilterNet](https://github.com/Rikorose/DeepFilterNet) built in.
- Has voice EQ presets and softens harsh S sounds.
- Lets you hear yourself, or record a test and play it back.
- Plays the PC's sound on the phone, also while its microphone is in use.
- Plays the PC's sound on several headphones and speakers at once.
- Only accepts phones you have allowed on the PC, and encrypts everything sent over Wi-Fi.

## Set up

**On the PC (Windows 10 or 11, 64-bit)**

1. Install [VB-CABLE](https://vb-audio.com/Cable/). Extract the download, right-click `VBCABLE_Setup_x64.exe`,
   choose *Run as administrator*, then restart the PC.
2. Download [OpenMic.exe](https://github.com/Unitron07/OpenMic/releases/latest) and start it. Windows may warn about an
   unknown publisher, because it is not signed with a paid certificate. If Windows Firewall asks, allow it on **private networks**.

**On the phone (Android 10 or newer)**

3. Download and install [OpenMic.apk](https://github.com/Unitron07/OpenMic/releases/latest). Android asks you to allow installs from the app you opened it with.
4. Open OpenMic, choose *Mic*, *Mic + Speaker* or *Speaker*, and tap your PC. If it is not listed, tap *Add A PC By Address* and type the
   address shown in the PC window. The phone remembers it; hold a remembered PC to remove it.
5. Click **Allow** on the PC. This is only needed the first time.

**In Discord, your game or OBS**

6. Choose **OpenMic Output (VB-Audio Virtual Cable)** as the microphone. That is VB-CABLE's *CABLE Output*, which OpenMic
   renames when it starts. If you give it another name in Windows, OpenMic keeps yours.

Tap the ring in either app to mute. Minimising the PC window hides it next to the clock; closing it exits.

## Muting

Click the microphone in the PC window or tap it on the phone. Both always show the same.
To mute from inside a game, choose a **Mute Hotkey** in the settings. The tray icon turns grey while you are muted.

## PC sound on the phone and on more headphones

Open the **Speaker** tab in the PC window. Your main device, the one chosen in Windows, comes first. Its volume and
switch are the Windows volume and mute. Below it you can switch on copies:

- **Your phone.** This is the same switch as *Mic*, *Mic + Speaker* and *Speaker* on the phone, so you can change it on
  either side, also while connected. Without headphones on the phone, Android's echo cancellation keeps the PC's sound out of the
  microphone, and the phone plays it in call quality. With headphones, or with *Cancel Echo* turned off in the phone app,
  it plays in full quality.
- **Any other headphones or speakers** connected to the PC.

The ring shows what the PC is playing; click it to mute everything. Small symbols show how each
device is connected, and the battery if it reports one.

When your headphones disconnect, Windows can switch its output to CABLE Input, which would send the PC's sound into your
microphone. OpenMic then switches to another real device, and back when the headphones return.

Double-click a device to make it the main one. Right-click for the same, and to disconnect Bluetooth devices.

Each copy has its own volume and delay, shown while it is switched on. Copies play slightly later than the
main device, and Bluetooth adds more. To line two up, make the slowest one the main device and delay the others.

To use the phone only as a speaker, choose *Speaker* in the phone app. The PC can switch the phone's speaker on and off, but
never its microphone.

Everything the PC plays is copied, including calls. With some devices the Windows volume also changes the copies.
The phone pauses while you use *Hear Yourself*.

## USB cable

1. On the phone, open *Settings > About phone > Software information*, tap *Build number* seven times, then turn
   on *USB debugging* in *Developer options*. The exact names differ between phones.
2. The PC needs Google's free [platform-tools](https://developer.android.com/tools/releases/platform-tools).
   Extract them so that the `platform-tools` folder is next to `OpenMic.exe`. If you have Android Studio, skip this.
3. Turn on **USB Cable** in OpenMic on the PC, plug in the phone and accept the question it shows.
4. In the phone app, tap your PC marked **USB**.

USB debugging gives a computer you approve wide access to the phone. Turn it off when you do not need it.

## Settings

| Setting | What it does |
| --- | --- |
| Input | The phone, or a microphone on the PC. A Bluetooth headset usually plays in call quality while its microphone is in use. |
| Remove Background Noise | Removes everything that is not speech, including typing while you talk. Adds about 30 ms of delay. Turn off noise reduction in the phone app and in Discord when you use it. |
| Voice EQ | Natural: less boxy. Warm: fuller. Clear: easier to understand. |
| Soften S Sounds | Turns down sharp "s" and "sh" sounds. |
| Gain | Makes you louder or quieter, from -12 to +30 dB. |
| Noise Gate | Silences the mic when you are quieter than the slider. The bar shows your level: put the knob above the background noise and below your voice. |
| Cut Low Rumble | Removes sound below about 90 Hz, such as desk bumps and fans. |
| Even Out Loudness | Brings quiet and loud speech closer together. |
| Record A Test | Records up to 15 seconds as other apps hear it. Click again to play it back. |
| Run At Startup | Starts OpenMic when you sign in to Windows. |
| Start Minimized To Tray | With *Run At Startup* on: starts in the tray, next to the clock, without opening the window. |
| Close Button Minimizes To Tray | Keeps OpenMic running when you close the window. Right-click the tray icon to exit. |
| Mute Hotkey | Mutes and unmutes from any program. Click it and press the keys; Delete clears it. Off at first. |
| Connect Automatically (phone) | Connects to the last PC when you open the app. Off at first. |
| Mic, Mic + Speaker, Speaker (phone) | What the phone is used for. With *Speaker*, OpenMic does not touch its microphone. |
| Keep Screen On (phone) | Keeps the screen on while connected, which can make Wi-Fi delay shorter. The first time, it also asks Android not to stop OpenMic to save battery. |
| Reduce Background Noise (phone) | The phone's own noise reduction. Turning it off sounds more natural and may shorten the delay. Shown while connected. |

The startup, tray and hotkey settings are behind the gear, together with the version number and buttons to forget paired phones
and reset the voice settings.

## Delay

On a development PC, sound took about 77 ms from reaching the PC to coming out of VB-CABLE, on a steady
simulated network. Around 55 to 60 ms of that is inside VB-CABLE and Windows. The phone's microphone and the
Wi-Fi come on top. Use 5 GHz Wi-Fi or USB for the shortest delay.

## If something is wrong

| Problem | Try this |
| --- | --- |
| The PC does not show up on the phone | Put both on the same network. Guest Wi-Fi often blocks devices from seeing each other. Then enter the address by hand. |
| The phone stays on "Connecting" | Allow `OpenMic.exe` in Windows Firewall, and check that Windows treats the network as *Private*. |
| The ring moves but other apps hear nothing | The other app must listen to **OpenMic Output**. Restart it if it still shows the old name, *CABLE Output*. |
| "Microphone unavailable" | The microphone chosen under *Input* is unplugged, used by another program, or blocked in Windows' privacy settings. |
| "PC not recognized" on the phone | The PC's key is not the one the phone remembers, for example after OpenMic's settings were deleted or an older version was installed. Hold the PC in the list to remove it, then pair again. |
| Too quiet | Raise the gain in the PC window. |
| Voice sounds processed | Turn off *Reduce Background Noise* on the phone. |
| Others hear themselves | The phone's speaker reaches its microphone. Turn it down or use headphones with the phone. |
| Other outputs are silent | Windows must play on real headphones or speakers, not on CABLE Input. |
| Dropouts | Use 5 GHz Wi-Fi or the USB cable. |
| It stops when the screen is off | Some phones close background apps. Set OpenMic's battery use to *Unrestricted*. |

## Privacy

Audio goes straight between the phone and the PC and nowhere else. Over Wi-Fi it is encrypted when
both apps are version 1.4 or newer; with an older version on either side it is not. Pair for the first time on a network you
trust, because that is when the phone and the PC learn to recognize each other.
Details are in [docs/PROTOCOL.md](docs/PROTOCOL.md).

## Build it

Run these in PowerShell. Results go to `dist`.

```powershell
.\pc\build.ps1 -Test
```

```powershell
.\android\build.ps1
```

The PC app uses the C# compiler that comes with Windows, so there is nothing to install. The first build downloads DeepFilterNet.
The Android app needs a JDK (17 or newer) and an Android SDK with platform 36 and build-tools 36.0.0.
DeepFilterNet, in the PC app, is the only third-party software either app uses. More in [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md).

## License

[MIT](LICENSE). VB-CABLE is separate donationware by VB-Audio. It is not included here because its
license does not allow bundling without an agreement. DeepFilterNet is included under the MIT License, see
[THIRD_PARTY.md](THIRD_PARTY.md). The licenses of everything inside it are in
[THIRD_PARTY_LICENSES.txt](THIRD_PARTY_LICENSES.txt).
