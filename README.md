# OpenMic

Use your Android phone as a microphone on your Windows PC, over your own network.
No ads, no account, no internet connection needed.

![OpenMic on Windows](docs/pc.png)

## What it does

- Sends the phone's microphone to the PC as uncompressed 48 kHz audio.
- Appears in Discord, games, OBS and other apps as a normal microphone, through VB-CABLE.
- Keeps working with the phone's screen off.
- Smooths over lost Wi-Fi packets and adjusts its delay to your network.
- Only accepts phones you have allowed on the PC.

That is all it does. It does not send PC audio to the phone.

## Set up

**On the PC (Windows 10 or 11, 64-bit)**

1. Install [VB-CABLE](https://vb-audio.com/Cable/). Extract the download, right-click `VBCABLE_Setup_x64.exe`,
   choose *Run as administrator*, then restart the PC.
2. Start `OpenMic.exe`. If Windows Firewall asks, allow it on **private networks**.

**On the phone (Android 10 or newer)**

3. Install `OpenMic.apk`. Android asks you to allow installs from the app you opened it with.
4. Open OpenMic and tap your PC. If it is not listed, tap *Enter the PC's address* and type the
   address shown in the PC window.
5. Click **Allow** on the PC. This is only needed the first time.

**In Discord, your game or OBS**

6. Choose **CABLE Output (VB-Audio Virtual Cable)** as the microphone.

Tap the ring in either app to mute. Minimising the PC window hides it next to the clock; closing it exits.

## If something is wrong

| Problem | Try this |
| --- | --- |
| The PC does not show up on the phone | Put both on the same network. Guest Wi-Fi often blocks devices from seeing each other. Then enter the address by hand. |
| The phone stays on "Connecting" | Allow `OpenMic.exe` in Windows Firewall, and check that Windows treats the network as *Private*. |
| The ring moves but other apps hear nothing | OpenMic must send to **CABLE Input**; the other app must listen to **CABLE Output**. |
| Too quiet | Raise the volume in the PC window. It goes up to 400%. |
| Voice sounds processed | Turn off *Reduce background noise* on the phone before connecting. |
| Dropouts | Use 5 GHz Wi-Fi, or USB tethering from the phone. |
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
