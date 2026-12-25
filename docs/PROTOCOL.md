# Protocol

UDP, port 48123 on the PC. The phone uses any port, and the PC answers to it.

Every packet starts with 6 bytes: `OMIC`, version `1`, and a type. Numbers are big-endian unless noted.

| Type | Name | Direction | After the header |
| --- | --- | --- | --- |
| 1 | Discover | phone, broadcast | nothing |
| 2 | Announce | PC | PC name, UTF-8 |
| 3 | Hello | phone | 16-byte phone token, then phone name in UTF-8 |
| 4 | Status | PC | 1-byte code, then 8-byte session ID |
| 5 | Audio | phone | 8-byte session ID, 4-byte sequence number, 480 samples |
| 6 | Bye | phone | 8-byte session ID |

Status codes: `0` waiting for approval, `1` accepted, `2` blocked, `3` busy with another phone.
The session ID is only meaningful with code 1.

**Audio** is mono, 48 kHz, signed 16-bit **little-endian**. One packet holds 10 ms and is 978 bytes,
which is about 0.8 Mbit/s.

**Connecting.** The phone sends Hello every half second for as long as it is on. The PC answers each one
with a Status. This also keeps the session alive: either side treats 3 seconds of silence as a lost
connection, and the phone keeps trying until it is stopped.

## Security

- The phone creates a random token the first time it connects. The PC asks before trusting a new token.
- The PC only takes audio from the address, port and session ID it accepted.
- Nothing is encrypted. Someone who can capture packets on the network can hear the audio and could copy
  a token to pose as the phone.
