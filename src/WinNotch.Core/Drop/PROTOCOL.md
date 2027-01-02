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
message, `2` for file data and `3` for input. A receiver ignores kinds and messages it does not know.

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

## Sharing the clipboard

Each side sends `{"t":"clipboard","state"}` after `hello` and on every change: `on` when its person wants to share the
clipboard, otherwise `off`. A side that has not said `on`, such as an older version, does not take part.

While both are `on`, a side sends `{"t":"clip","text"}` when its person copies text, up to 200,000 UTF-16 units. Longer
text, pictures and files are not shared. The receiver puts the text on its own clipboard, and does not send it back.

Neither side sends what the copying program marked as private, as password managers do.

## Controlling the PC from the Mac

The Mac's mouse and keyboard can work on the PC. The PC decides: its owner has to turn this on, it is off for a newly
paired Mac, and the PC ignores input while it is off.

The PC sends `{"t":"control","state"}`, with `id` and `at` where they are listed:

| State | Meaning |
| --- | --- |
| `allowed`, `denied` | Sent after `hello` and on every change. It is `denied` while Windows is locked |
| `alive` | The answer to a ping. Has `id` |
| `left` | The pointer was pushed back over the edge it came from. Has `id`, and `at`, how far down that edge from 0 to 1 |
| `taken` | Someone used the PC's own mouse or keyboard. Has `id` |
| `blocked` | Windows does not accept input now, for example because it asks for an administrator. Has `id` |

After `left`, `taken`, `blocked` and `denied` the PC has let go of every key and button, and ignores input until the
next enter. The Mac ignores an answer whose `id` is not that of its last enter.

The Mac sends input frames. Each holds one or more of these, one after the other, with big-endian numbers:

| Input | Bytes |
| --- | --- |
| Enter | `1`, 4-byte `id`, side (`0` the PC's left edge, `1` its right), 2 bytes for how far down (0 to 65535) |
| Move | `2`, signed 2-byte points to the right, signed 2-byte points down |
| Button | `3`, button (`0` left, `1` right, `2` middle, `3` back, `4` forward), `1` down or `0` up |
| Scroll | `4`, signed 2-byte right, signed 2-byte up, in 120ths of a wheel step |
| Key | `5`, 2-byte scan code (set 1, with `E000` added for extended keys), `1` down or `0` up |
| Leave | `6`. The Mac took its pointer back |
| Ping | `7`. Every second while controlling |

A trackpad sends many small scrolls. The PC passes them on as they are, evened out over the time between two
arrivals. Programs made with WPF take each message as a full step, so for those it gathers them into steps of 120.

Scan codes name places on the keyboard, so the PC's own layout decides which letter a key types.

When nothing has arrived for 3 seconds the PC lets go of everything, and the Mac takes its pointer back. Neither can
be left with a stuck key or a lost pointer when the Wi-Fi drops.
