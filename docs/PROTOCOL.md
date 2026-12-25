# Protocol

UDP, port 48123 on the PC. The phone uses any port, and the PC answers to it.

Every packet starts with 6 bytes: `OMIC`, version `1`, and a type. Numbers are big-endian unless noted.

| Type | Name | Direction | After the header |
| --- | --- | --- | --- |
| 1 | Discover | phone, broadcast | nothing |
| 2 | Announce | PC | PC name, UTF-8 |
| 3 | Hello | phone | 16-byte phone token, then phone name in UTF-8 |
| 4 | Status | PC | 1-byte code, 8-byte session ID, 1 byte (`1`: takes 5 ms audio packets) |
| 5 | Audio | phone | 8-byte session ID, 4-byte sequence number, 240 samples |
| 6 | Bye | phone | 8-byte session ID |
| 7 | Info | phone | 8-byte session ID, battery % (255 unknown), signed Wi-Fi signal in dBm (0 unknown), ping in 0.1 ms as 2 bytes (65535 unknown), flags (`1`: can play sound; missing before 1.4) |
| 8 | Sound | PC | 8-byte session ID, 4-byte sequence number, 240 stereo samples |
| 9 | Mute | both | 8-byte session ID, 4-byte change number, 1 byte (`1`: muted). Since 1.4 |

Status codes: `0` waiting for approval, `1` accepted, `2` blocked, `3` busy with another phone.
The session ID is only meaningful with code 1.

**Audio** is mono, 48 kHz, signed 16-bit **little-endian**. One packet holds 5 ms and is 498 bytes,
which is about 0.8 Mbit/s. Version 1.0 used 480 samples per packet and has no last byte in Status. Both sides still
work with version 1.0.

**Sound** is the PC's sound: stereo, 48 kHz, signed 16-bit little-endian, left first. One packet holds 5 ms and is 978 bytes,
about 1.6 Mbit/s. The PC only sends it when that is switched on and the phone's last Info said it can play it.

**Mute.** Either side can mute the microphone. Each change raises the change number by one and is sent at once. The higher
number wins, and the PC wins a tie. A side that receives a lower number answers with its own state. The phone also repeats its
state after every accepted Hello, in case a packet was lost. A new session starts at 1 if muted and 0 if not, so if
either side is muted, both are. The PC only sends Mute after it received one. A phone used only as a speaker does not send it.

**USB.** The PC also listens on TCP port 48123, on its loopback address only. In USB mode it runs
`adb reverse tcp:48123 tcp:48123`, which makes that port appear on the phone's loopback address. The packets are the
same, each preceded by its length in two bytes.

**Connecting.** The phone sends Hello every half second for as long as it is on. The PC answers each one
with a Status. This also keeps the session alive: either side treats 3 seconds of silence as a lost
connection, and the phone keeps trying until it is stopped.

## Security

- The phone creates a random token the first time it connects. The PC asks before trusting a new token.
- The PC only takes audio from the address, port and session ID it accepted.
- Nothing is encrypted. Someone who can capture packets on the network can hear the audio and could copy
  a token to pose as the phone.
