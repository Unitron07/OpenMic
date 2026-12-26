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
| 7 | Info | phone | 8-byte session ID, battery % (255 unknown), signed Wi-Fi signal in dBm (0 unknown), ping in 0.1 ms as 2 bytes (65535 unknown), flags (`1`: can play sound, `2`: the microphone is off; missing before 1.4) |
| 8 | Sound | PC | 8-byte session ID, 4-byte sequence number, 240 stereo samples |
| 9 | Mute | both | 8-byte session ID, 4-byte change number, 1 byte (`1`: muted). Since 1.4 |
| 10 | Key | phone | 64-byte one-time public key, 64-byte lasting public key. Since 1.4 |
| 11 | Key answer | PC | first 8 bytes of the phone's one-time key, then the PC's one-time and lasting public keys. Since 1.4 |
| 12 | Sealed | both | 8-byte counter, an encrypted packet, 16-byte tag. Since 1.4 |
| 13 | Speaker | both | 8-byte session ID, 4-byte change number, 1 byte (`1`: the phone plays the PC's sound). Since 2.0 |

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
either side is muted, both are. The PC only sends Mute after it received one.

**Speaker** works like Mute. Only the first number of a session differs: the PC starts at 0, and the phone at 1, so that the
choice made on the phone counts. The phone starts at 0 too if nothing was ever chosen there, or if it only lost the connection
for a while and nothing changed on it since. Then the PC's choice counts.

**USB.** The PC also listens on TCP port 48123, on its loopback address only. In USB mode it runs
`adb reverse tcp:48123 tcp:48123`, which makes that port appear on the phone's loopback address. The packets are the
same, each preceded by its length in two bytes.

**Connecting.** The phone sends Hello every half second for as long as it is on. The PC answers each one
with a Status. This also keeps the session alive: either side treats 3 seconds of silence as a lost
connection, and the phone keeps trying until it is stopped.

## Encryption

Used over the network, not over USB. Keys are P-256 points, written as X then Y.

1. The phone sends Key until it gets a Key answer. Both sides then have two shared secrets: one from the one-time
   keys and one from the lasting keys.
2. `K = SHA-256("OpenMic 1" | SHA-256(one-time secret) | SHA-256(lasting secret) | phone one-time | phone lasting | PC one-time | PC lasting)`.
   The phone encrypts with `HMAC-SHA-256(K, "phone")` and the PC with `HMAC-SHA-256(K, "pc")`.
3. Every later packet, header included, is encrypted with AES-256-GCM and sent as Sealed. The nonce is 4 zero bytes and
   the counter. Counters that were already used, or are 64 or more behind the newest, are dropped.

The phone makes a new one-time key, and so a new `K`, for every connection.

**Older versions.** They ignore Key but do answer Discover. If a PC does that for 1.6 seconds without a Key answer, the
phone continues unencrypted, unless it has used encryption with this PC before.

## Security

- The phone creates a random token the first time it connects. The PC asks before trusting a new token.
- The PC only takes audio from the address, port and session ID it accepted.
- When a phone is allowed, the PC remembers its lasting key. From then on the token only works over the network together with
  that key; otherwise the PC asks again. An allowed phone that updates from an older version is linked to the first key it uses.
- The phone remembers the PC's lasting key by the PC's name and refuses to connect if it changes or is missing.
- Someone who controls the network during the very first connection could pose as the other side. Later they cannot.
- Finding PCs is not encrypted, so the PC's name is visible on the network.
- With a version before 1.4 on either side, and over USB, nothing is encrypted.
- The PC's lasting key is stored encrypted by Windows for the user's account; the phone's is in the app's private storage.
