using System.Security.Cryptography;
using WinNotch.Core.Drop;

namespace WinNotch.Peer;

/// <summary>The Mac's side of the handshake, as Xotch does it.</summary>
public static class MacSide
{
    /// <summary>Answers one connection. Gives a session, or a pairing when <paramref name="me"/> is waiting for one.</summary>
    public static async Task<(SecureChannel? Session, Pairing? Pairing)> AcceptAsync(Stream stream, DropDevice me, DropPeer? peer, bool pairing, CancellationToken ct)
    {
        using var mine = new KeyShare();
        var said = new Transcript(stream);
        var first = await said.ReceiveAsync(ct);
        if (first.Mode == "session")
        {
            if (peer is null || peer.Id != first.Id) { await said.SendAsync(new() { Error = "unpaired" }, ct); return default; }
            var shared = mine.SharedWith(first);
            await said.SendAsync(new() { PublicKey = mine.PublicKey, Nonce = mine.Nonce }, ct);
            var (pc, mac) = Handshake.SessionKeys(shared, peer.Key, said.Hash());
            return (new(stream, sendKey: mac, receiveKey: pc), null);
        }
        if (!pairing) { await said.SendAsync(new() { Error = "not-pairing" }, ct); return default; }
        await said.SendAsync(new() { Id = me.Id, Name = me.Name, PublicKey = mine.PublicKey, Nonce = mine.Nonce }, ct);
        var second = await said.ReceiveAsync(ct);
        var secret = mine.SharedWith(second);
        if (!SHA256.HashData([.. second.PublicKey!, .. second.Nonce!]).AsSpan().SequenceEqual(first.Commit)) throw new DropProtocolException("The keys changed");
        var (key, pcKey, macKey, code) = Handshake.PairingKeys(secret, said.Hash());
        return (null, new(new(first.Id!, Handshake.CleanName(first.Name), key), code, new(stream, sendKey: macKey, receiveKey: pcKey)));
    }
}
