# Notch Drop, version 1

How WinNotch on a PC and [Xotch](https://github.com/Pranava77/Xotch) on a Mac send files to each other. The two apps
implement this separately, so change both together. Xotch's side is in `Sources/Xotch/Services/Drop`.

## Finding each other

The Mac advertises `_notchdrop._tcp` with Bonjour and listens, on port 48620 when it is free. Its TXT record has `id`,
the Mac's random ID. The PC connects, and files travel both ways over that one connection. The PC never listens, so
Windows Firewall has nothing to ask about.

The Mac only listens while it is paired or its owner has pressed Connect a PC.

## Frames

Everything is a 4-byte big-endian length followed by that many bytes, at most 4 MiB (4 KiB until the handshake is done).

The first two or three frames are plain JSON. Byte strings in them are base64. `pk` is an uncompressed P-256 public key
(65 bytes) made for this connection only, and `n` is 32 random bytes.

After the handshake each frame is AES-256-GCM: ciphertext, then the 16-byte tag. Each direction has its own key. The nonce
is four zero bytes and an 8-byte big-endian counter that starts at 0. Inside, the first byte is the kind: `1` for a JSON
message and `2` for file data.

`HKDF` below is HKDF-SHA256. `x` is the 32-byte ECDH shared secret. `T` is the SHA-256 of the bytes of every handshake
frame so far, in order, without their lengths.

## Pairing, once

1. PC: `{"v":1,"mode":"pair","id","name","commit"}`, where `commit` is SHA-256(`pk` + `n`)
2. Mac: `{"id","name","pk","n"}`, or `{"error":"not-pairing"}`
3. PC: `{"pk","n"}`. The Mac checks them against `commit`.

`HKDF(x, salt T, info "notch-drop pair", 100 bytes)` gives, in order: the 32-byte pairing key, the PC's sending key, the
Mac's sending key, and a 4-byte big-endian number. That number modulo 1,000,000 is the code on both screens.

The commitment is why six digits are enough. Someone in the middle has to choose their keys before they can see what
the code will be, so each attempt has a one in a million chance, and a person is looking at both screens.

Each side sends `{"t":"confirm"}` when its person says the codes match, and saves the pairing key once it has both sent
and received one. `{"t":"no"}` or a closed connection means no. Then the PC closes the connection and starts a session.

## Session

1. PC: `{"v":1,"mode":"session","id","pk","n"}`
2. Mac: `{"pk","n"}`, or `{"error":"unpaired"}`

`HKDF(x + pairing key, salt T, info "notch-drop session", 64 bytes)` gives the PC's and the Mac's sending keys. Both sides
then send `{"t":"hello","name"}`. Being able to read the other's hello proves that it has the pairing key. Keys from old
sessions cannot be worked out later, even by someone who gets the pairing key.

A new session replaces an older one, which may be left over from before the PC slept.

## Sending files

Either side may send. A side sends one transfer at a time, numbered by `id`; the two directions are independent.

| Message | From | Meaning |
| --- | --- | --- |
| `{"t":"offer","id","files":[{"path","size"}]}` | sender | Paths use `/` and are relative. At most 20,000 files |
| `{"t":"accept","id"}` | receiver | Start sending |
| data: 4-byte big-endian `id`, then bytes | sender | The files' contents, joined, in the order offered |
| `{"t":"done","id"}` | receiver | Every byte arrived and the files are in place |
| `{"t":"cancel","id"}` | sender | Stopped, or the answer to `stop`. The receiver deletes what it has |
| `{"t":"stop","id","reason"}` | receiver | Refused or stopped. `reason` is `cancelled`, `space`, `busy`, `invalid` or `failed` |
| `{"t":"forget"}` | either | The person removed this pairing |

A receiver must keep reading while it waits to send, or two computers sending at once could each wait for the other.

Ignore a message for a transfer that is already over: the two sides can stop at the same moment.

The receiver must not trust `path`. It refuses empty parts, `.` and `..`, replaces characters its system does not allow,
never overwrites a file, and only moves files into Downloads once all of them have arrived.
