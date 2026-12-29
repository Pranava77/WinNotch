using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WinNotch.Core.Drop;

public sealed record DropDevice(string Id, string Name);

/// <param name="Key">The 32 bytes both computers saved when they were paired.</param>
public sealed record DropPeer(string Id, string Name, byte[] Key);

/// <summary>The other computer answered, but said no.</summary>
public sealed class DropRefusedException(string reason) : Exception($"The other computer refused: {reason}")
{
    public string Reason { get; } = reason;
}

/// <summary>Every field that a handshake frame can have.</summary>
public sealed record Hello
{
    [JsonPropertyName("v")] public int? Version { get; init; }
    [JsonPropertyName("mode")] public string? Mode { get; init; }
    [JsonPropertyName("id")] public string? Id { get; init; }
    [JsonPropertyName("name")] public string? Name { get; init; }
    [JsonPropertyName("commit")] public byte[]? Commit { get; init; }
    [JsonPropertyName("pk")] public byte[]? PublicKey { get; init; }
    [JsonPropertyName("n")] public byte[]? Nonce { get; init; }
    [JsonPropertyName("error")] public string? Error { get; init; }
}

/// <summary>The PC's side of connecting. The Mac's side is in Xotch, and in tests/WinNotch.Peer. See PROTOCOL.md.</summary>
public static class Handshake
{
    public static async Task<SecureChannel> ConnectAsync(Stream stream, string myId, DropPeer peer, CancellationToken ct)
    {
        using var mine = new KeyShare();
        var said = new Transcript(stream);
        await said.SendAsync(new() { Version = 1, Mode = "session", Id = myId, PublicKey = mine.PublicKey, Nonce = mine.Nonce }, ct).ConfigureAwait(false);
        var theirs = await said.ReceiveAsync(ct).ConfigureAwait(false);
        var (pcKey, macKey) = SessionKeys(mine.SharedWith(theirs), peer.Key, said.Hash());
        return new(stream, sendKey: pcKey, receiveKey: macKey);
    }

    public static async Task<Pairing> PairAsync(Stream stream, DropDevice me, CancellationToken ct)
    {
        using var mine = new KeyShare();
        var said = new Transcript(stream);
        await said.SendAsync(new() { Version = 1, Mode = "pair", Id = me.Id, Name = me.Name, Commit = mine.Commitment }, ct).ConfigureAwait(false);
        var theirs = await said.ReceiveAsync(ct).ConfigureAwait(false);
        if (string.IsNullOrEmpty(theirs.Id) || theirs.Id.Length > 64) throw new DropProtocolException("No ID");
        var shared = mine.SharedWith(theirs);
        await said.SendAsync(new() { PublicKey = mine.PublicKey, Nonce = mine.Nonce }, ct).ConfigureAwait(false);
        var (key, pcKey, macKey, code) = PairingKeys(shared, said.Hash());
        return new(new(theirs.Id, CleanName(theirs.Name), key), code, new(stream, sendKey: pcKey, receiveKey: macKey));
    }

    public static (byte[] Pc, byte[] Mac) SessionKeys(byte[] shared, byte[] pairingKey, byte[] transcript)
    {
        var k = HKDF.DeriveKey(HashAlgorithmName.SHA256, [.. shared, .. pairingKey], 64, transcript, "notch-drop session"u8.ToArray());
        return (k[..32], k[32..]);
    }

    public static (byte[] Key, byte[] Pc, byte[] Mac, string Code) PairingKeys(byte[] shared, byte[] transcript)
    {
        var k = HKDF.DeriveKey(HashAlgorithmName.SHA256, shared, 100, transcript, "notch-drop pair"u8.ToArray());
        return (k[..32], k[32..64], k[64..96], (BinaryPrimitives.ReadUInt32BigEndian(k.AsSpan(96)) % 1_000_000).ToString("D6"));
    }

    /// <summary>A name from the network, made safe to show: one short line without control or direction characters.</summary>
    public static string CleanName(string? name)
    {
        var clean = new string([.. (name ?? "").Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format)]).Trim();
        return clean.Length == 0 ? "Mac" : clean.Length > 40 ? clean[..40].TrimEnd() : clean;
    }
}

/// <summary>A key pair and random bytes that are used for one connection and then forgotten.</summary>
public sealed class KeyShare : IDisposable
{
    private readonly ECDiffieHellman _key = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);

    public KeyShare()
    {
        var q = _key.ExportParameters(false).Q;
        PublicKey = [4, .. q.X!, .. q.Y!];
    }

    public byte[] PublicKey { get; }
    public byte[] Nonce { get; } = RandomNumberGenerator.GetBytes(32);
    public byte[] Commitment => SHA256.HashData([.. PublicKey, .. Nonce]);

    public byte[] SharedWith(Hello theirs)
    {
        if (theirs.PublicKey is not { Length: 65 } pk || pk[0] != 4 || theirs.Nonce is not { Length: 32 }) throw new DropProtocolException("Bad key");
        // Importing checks that the point is on the curve.
        using var other = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new() { X = pk[1..33], Y = pk[33..] } });
        return _key.DeriveRawSecretAgreement(other.PublicKey);
    }

    public void Dispose() => _key.Dispose();
}

/// <summary>Sends and receives the plain handshake frames, and remembers them so that both sides can check they saw the same.</summary>
public sealed class Transcript(Stream stream)
{
    private static readonly JsonSerializerOptions Options = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    private readonly MemoryStream _all = new();

    public async Task SendAsync(Hello hello, CancellationToken ct)
    {
        var frame = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(hello, Options));
        _all.Write(frame);
        await Frame.WriteAsync(stream, frame, ct).ConfigureAwait(false);
    }

    public async Task<Hello> ReceiveAsync(CancellationToken ct)
    {
        var frame = await Frame.ReadAsync(stream, Frame.HandshakeMax, ct).ConfigureAwait(false);
        _all.Write(frame);
        Hello? hello;
        try { hello = JsonSerializer.Deserialize<Hello>(frame, Options); }
        catch (JsonException) { throw new DropProtocolException("Not a handshake"); }
        if (hello is null) throw new DropProtocolException("Not a handshake");
        return hello.Error is { } error ? throw new DropRefusedException(error) : hello;
    }

    public byte[] Hash() => SHA256.HashData(_all.ToArray());
}

/// <summary>Both computers show <see cref="Code"/>. The pairing counts once both people said that the codes match.</summary>
public sealed class Pairing(DropPeer peer, string code, SecureChannel channel) : IDisposable
{
    public DropPeer Peer => peer;
    public string Code => code;

    public Task ConfirmAsync() => channel.SendAsync(SecureChannel.Message, new DropMessage { Type = "confirm" }.ToBytes());
    public Task RefuseAsync() => channel.SendAsync(SecureChannel.Message, new DropMessage { Type = "no" }.ToBytes());

    /// <summary>Waits for the answer given on the other computer. False when it was no.</summary>
    public async Task<bool> OtherConfirmedAsync(CancellationToken ct)
    {
        var (kind, body) = await channel.ReceiveAsync(ct).ConfigureAwait(false);
        return kind == SecureChannel.Message && DropMessage.Parse(body.Span).Type == "confirm";
    }

    public void Dispose() => channel.Dispose();
}
