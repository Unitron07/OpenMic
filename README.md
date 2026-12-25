# OpenMic

Use your Android phone as a microphone on your Windows PC, over Wi-Fi or a USB cable.
No ads, no account, no internet connection needed.

![OpenMic on Windows](docs/pc.png)

## What it does

- Sends the phone's microphone to the PC as uncompressed 48 kHz audio.
- Appears in Discord, games, OBS and other apps as a normal microphone, through VB-CABLE.
- Keeps working with the phone's screen off.
- Smooths over lost Wi-Fi packets and keeps the delay as short as your network allows.
- Shows ping, buffer, packet loss, Wi-Fi signal and phone battery while connected.
- Has gain, a noise gate, a low cut and loudness evening. A limiter always prevents clipping.
- Lets you hear yourself through your own headphones.
- Only accepts phones you have allowed on the PC.

That is all it does. It does not send PC audio to the phone.

## Set up

**On the PC (Windows 10 or 11, 64-bit)**

1. Install [VB-CABLE](https://vb-audio.com/Cable/). Extract the download, right-click `VBCABLE_Setup_x64.exe`,
   choose *Run as administrator*, then restart the PC.
2. Start `OpenMic.exe`. If Windows Firewall asks, allow it on **private networks**.

**On the phone (Android 10 or newer)**

3. Install `OpenMic.apk`. Android asks you to allow installs from the app you opened it with.
4. Open OpenMic and tap your PC. If it is not listed, tap *Add a PC by address* and type the
   address shown in the PC window. The phone remembers it; hold a remembered PC to remove it.
5. Click **Allow** on the PC. This is only needed the first time.

**In Discord, your game or OBS**

6. Choose **CABLE Output (VB-Audio Virtual Cable)** as the microphone.

Tap the ring in either app to mute. Minimising the PC window hides it next to the clock; closing it exits.

## USB cable

1. On the phone, open *Settings > About phone > Software information*, tap *Build number* seven times, then turn
   on *USB debugging* in *Developer options*. The exact names differ between phones.
2. The PC needs Google's free [platform-tools](https://developer.android.com/tools/releases/platform-tools).
   Extract them so that the `platform-tools` folder is next to `OpenMic.exe`. If you have Android Studio, skip this.
3. Turn on **USB cable** in OpenMic on the PC, plug in the phone and accept the question it shows.
4. In the phone app, tap your PC marked **USB**.

USB debugging gives a computer you approve wide access to the phone. Turn it off when you do not need it.

## Settings

| Setting | What it does |
| --- | --- |
| Gain | Makes you louder or quieter, from -12 to +30 dB. |
| Noise gate | Silences the mic when you are quieter than the slider. The bar shows your level: put the knob above the background noise and below your voice. |
| Cut low rumble | Removes sound below about 90 Hz, such as desk bumps and fans. |
| Even out loudness | Brings quiet and loud speech closer together. |
| Reduce background noise (phone) | The phone's own noise reduction. Turning it off sounds more natural and may shorten the delay. |

## Delay

On a development PC, sound took about 77 ms from reaching the PC to coming out of `CABLE Output`, on a steady
simulated network. Around 55 to 60 ms of that is inside VB-CABLE and Windows. The phone's microphone and the
Wi-Fi come on top and have not been measured. Use 5 GHz Wi-Fi or USB for the shortest delay.

## If something is wrong

| Problem | Try this |
| --- | --- |
| The PC does not show up on the phone | Put both on the same network. Guest Wi-Fi often blocks devices from seeing each other. Then enter the address by hand. |
| The phone stays on "Connecting" | Allow `OpenMic.exe` in Windows Firewall, and check that Windows treats the network as *Private*. |
| The ring moves but other apps hear nothing | OpenMic must send to **CABLE Input**; the other app must listen to **CABLE Output**. |
| Too quiet | Raise the gain in the PC window. |
| Voice sounds processed | Turn off *Reduce background noise* on the phone before connecting. |
| Dropouts | Use 5 GHz Wi-Fi or the USB cable. |
| It stops when the screen is off | Some phones close background apps. Set OpenMic's battery use to *Unrestricted*. |

## Privacy

Audio goes straight from the phone to the PC and nowhere else. It is **not encrypted**, so someone who
can already capture traffic on your network could listen in. Use it on networks you trust.
Details are in [docs/PROTOCOL.md](docs/PROTOCOL.md).

## Build it

Run these in PowerShell. Results go to `dist`.

```powershell
.\pc\build.ps1 -Test
```

```powershell
.\android\build.ps1
```

The PC app uses the C# compiler that comes with Windows, so there is nothing to install.
The Android app needs a JDK (17 or newer) and an Android SDK with platform 36 and build-tools 36.0.0.
Neither app uses any third-party library. More in [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md).

## License

[MIT](LICENSE). VB-CABLE is separate donationware by VB-Audio. It is not included here because its
licence does not allow bundling without an agreement.
