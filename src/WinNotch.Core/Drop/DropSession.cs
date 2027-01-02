using System.Buffers.Binary;

namespace WinNotch.Core.Drop;

public enum TransferState { Waiting, Moving, Finished, Cancelled, Failed }

/// <summary>One group of files on its way in or out.</summary>
public sealed class Transfer
{
    private long _done;

    internal Transfer(bool incoming, IReadOnlyList<DropFile> files)
    {
        Incoming = incoming;
        Total = files.Sum(f => f.Size);
        // Everything inside one folder counts as that folder.
        var top = files.Select(f => f.Path.Split('/')[0]).Distinct().ToList();
        Label = top.Count == 1 ? top[0] : $"{top.Count} items";
    }

    public bool Incoming { get; }
    public string Label { get; }
    public long Total { get; }
    public long Done { get => Interlocked.Read(ref _done); internal set => Interlocked.Exchange(ref _done, value); }
    public double Fraction => Total == 0 ? 0 : (double)Done / Total;
    public TransferState State { get; internal set; }
    /// <summary>Why it failed, in words for the person.</summary>
    public string? Problem { get; internal set; }
    /// <summary>Where received files ended up.</summary>
    public IReadOnlyList<string> Saved { get; internal set; } = [];
}

/// <summary>
/// Sends and receives files over a connection that is already secure. Both computers run the same code. See PROTOCOL.md.
/// <see cref="Changed"/> is raised on a background thread, at most about ten times a second for each transfer.
/// </summary>
public sealed class DropSession(SecureChannel channel, string folder) : IDisposable
{
    private const int Chunk = 128 * 1024;

    private sealed class Outgoing(uint id, Transfer transfer, CancellationTokenSource stop)
    {
        public uint Id => id;
        public Transfer Transfer => transfer;
        /// <summary>Set when this person cancels, the other side stops it, or the connection ends.</summary>
        public CancellationTokenSource Stop => stop;
        public TaskCompletionSource Accepted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string? Reason;
    }

    private sealed class Incoming(uint id, Transfer transfer, List<DropFile> files, string staging)
    {
        public uint Id => id;
        public Transfer Transfer => transfer;
        public List<DropFile> Files => files;
        public string Staging => staging;
        public int Index;
        public long Left;
        public FileStream? File;
    }

    private readonly SemaphoreSlim _sending = new(1);
    private readonly CancellationTokenSource _ended = new();
    private volatile Outgoing? _out;
    private volatile Incoming? _in;
    private uint _lastId;
    private long _outShown, _inShown;

    public event Action<Transfer>? Changed;
    /// <summary>The name that the other computer goes by now.</summary>
    public event Action<string>? Named;
    /// <summary>The person on the other computer removed the pairing.</summary>
    public event Action? Forgotten;
    /// <summary>The Mac's mouse and keyboard, in order.</summary>
    public event Action<List<ControlEvent>>? Input;
    /// <summary>What the PC says about being controlled. Only a Mac gets these.</summary>
    public event Action<DropMessage>? Control;

    /// <summary>The other computer wants to share the clipboard, or no longer does. Older versions never say.</summary>
    public event Action<bool>? ClipboardShared;
    /// <summary>Text that was copied on the other computer.</summary>
    public event Action<string>? Copied;

    /// <summary>Handles everything the other side sends until the connection ends. Always ends with an exception that says why.</summary>
    public async Task RunAsync(string myName, CancellationToken ct)
    {
        try
        {
            await SayAsync(new() { Type = "hello", Name = myName }).ConfigureAwait(false);
            while (true)
            {
                var (kind, body) = await channel.ReceiveAsync(ct).ConfigureAwait(false);
                if (kind == SecureChannel.Data) await OnDataAsync(body).ConfigureAwait(false);
                else if (kind == SecureChannel.Message) OnMessage(DropMessage.Parse(body.Span));
                else if (kind == SecureChannel.Input) Input?.Invoke(ControlEvent.Parse(body.Span));
                // Other kinds are for later versions.
            }
        }
        finally
        {
            _ended.Cancel();
            channel.Dispose();
            if (_in is { } i) End(i, TransferState.Failed, "The connection was lost.");
        }
    }

    /// <summary>Tells the Mac something about controlling this PC. Never waits, and never fails.</summary>
    public void SayControl(string state, uint? id = null, double? at = null) => Post(new() { Type = "control", State = state, Id = id, At = at });

    public const int MaxClip = 200_000;
    public void SayClipboard(bool shared) => Post(new() { Type = "clipboard", State = shared ? "on" : "off" });
    public void SendClip(string text) { if (text.Length is > 0 and <= MaxClip) Post(new() { Type = "clip", Text = text }); }

    public Task SendInputAsync(params ControlEvent[] events) => channel.SendAsync(SecureChannel.Input, ControlEvent.Write(events));

    public Task ForgetAsync() => SayAsync(new() { Type = "forget" });

    /// <summary>Sends files and folders, after any that are already being sent. Returns when it is over, however it ended.</summary>
    public async Task SendAsync(IReadOnlyCollection<string> paths)
    {
        await _sending.WaitAsync().ConfigureAwait(false);
        Outgoing? o = null;
        try
        {
            var files = await Task.Run(() => DropFiles.List(paths)).ConfigureAwait(false);
            if (files.Count == 0) throw new IOException("That folder is empty.");
            var offer = new DropMessage { Type = "offer", Id = ++_lastId, Files = [.. files.Select(f => f.File)] };
            var bytes = offer.ToBytes();
            if (bytes.Length > Frame.Max - 64) throw new IOException("Too many files. Zip the folder and send the zip.");
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(_ended.Token);
            o = new(_lastId, new(incoming: false, offer.Files), stop);
            _out = o;
            Changed?.Invoke(o.Transfer);
            await channel.SendAsync(SecureChannel.Message, bytes).ConfigureAwait(false);
            await o.Accepted.Task.WaitAsync(stop.Token).ConfigureAwait(false);
            o.Transfer.State = TransferState.Moving;
            await SendContentsAsync(o, files).ConfigureAwait(false);
            await o.Done.Task.WaitAsync(stop.Token).ConfigureAwait(false);
            Finish(o.Transfer, TransferState.Finished);
        }
        catch (Exception e)
        {
            var t = o?.Transfer ?? new Transfer(incoming: false, [.. paths.Select(p => new DropFile(Path.GetFileName(p.TrimEnd('\\', '/')), 0))]);
            var lost = _ended.IsCancellationRequested || e is DropDisconnectedException;
            if (o is not null && !lost) Post(new() { Type = "cancel", Id = o.Id });
            if (e is OperationCanceledException && !lost && o?.Reason is null or "cancelled") Finish(t, TransferState.Cancelled);
            else Finish(t, TransferState.Failed, lost ? "The connection was lost." : o?.Reason switch
            {
                "space" => "The other computer does not have enough free space.",
                { } => "The other computer could not save it.",
                null => e is IOException or UnauthorizedAccessException ? e.Message : "Something went wrong.",
            });
            if (e is not (OperationCanceledException or IOException or UnauthorizedAccessException)) throw;
        }
        finally { _out = null; _sending.Release(); }
    }

    private async Task SendContentsAsync(Outgoing o, List<(string Source, DropFile File)> files)
    {
        var buffer = new byte[4 + Chunk];
        BinaryPrimitives.WriteUInt32BigEndian(buffer, o.Id);
        foreach (var (source, file) in files)
        {
            await using var from = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.Asynchronous | FileOptions.SequentialScan);
            for (var left = file.Size; left > 0;)
            {
                var n = await from.ReadAsync(buffer.AsMemory(4, (int)Math.Min(Chunk, left)), o.Stop.Token).ConfigureAwait(false);
                if (n == 0) throw new IOException($"{Path.GetFileName(source)} changed while it was being sent.");
                await channel.SendAsync(SecureChannel.Data, buffer.AsMemory(0, 4 + n)).ConfigureAwait(false);
                left -= n;
                o.Transfer.Done += n;
                Progress(o.Transfer, ref _outShown);
            }
        }
    }

    /// <summary>Stops a transfer in either direction. It may still finish if it was almost done.</summary>
    public void Cancel(Transfer transfer)
    {
        // Only the receiving loop touches the open file, so it does the rest when the sender answers with "cancel".
        if (_in is { } i && i.Transfer == transfer) Post(new() { Type = "stop", Id = i.Id, Reason = "cancelled" });
        else if (_out is { } o && o.Transfer == transfer)
            try { o.Stop.Cancel(); } catch (ObjectDisposedException) { /* it has just ended */ }
    }

    private Task SayAsync(DropMessage m) => channel.SendAsync(SecureChannel.Message, m.ToBytes());

    // The receiving loop must never wait for a send. If both computers did that at once, neither would read and both would hang.
    private async void Post(DropMessage m)
    {
        try { await SayAsync(m).ConfigureAwait(false); }
        catch (DropDisconnectedException) { /* the receiving loop ends as well, and says so */ }
    }

    private void OnMessage(DropMessage m)
    {
        switch (m.Type)
        {
            case "hello": Named?.Invoke(Handshake.CleanName(m.Name)); break;
            case "forget": Forgotten?.Invoke(); break;
            case "control": Control?.Invoke(m); break;
            case "clipboard": ClipboardShared?.Invoke(m.State == "on"); break;
            case "clip" when m.Text is { Length: > 0 and <= MaxClip } text: Copied?.Invoke(text); break;
            case "offer": OnOffer(m); break;
            case "cancel" when _in is { } i && i.Id == m.Id: End(i, TransferState.Cancelled); break;
            case "accept" when _out is { } o && o.Id == m.Id: o.Accepted.TrySetResult(); break;
            case "done" when _out is { } o && o.Id == m.Id && o.Transfer.Done == o.Transfer.Total: o.Done.TrySetResult(); break;
            case "stop" when _out is { } o && o.Id == m.Id:
                o.Reason = m.Reason ?? "failed";
                try { o.Stop.Cancel(); } catch (ObjectDisposedException) { }
                break;
        }
    }

    private void OnOffer(DropMessage m)
    {
        if (m.Id is not { } id || m.Files is not { Count: > 0 and <= DropFiles.MaxFiles } files) throw new DropProtocolException("Bad offer");
        // The sender only starts another transfer once it knows the last one is over.
        if (_in is not null) { Post(new() { Type = "stop", Id = id, Reason = "busy" }); return; }
        long total = 0;
        foreach (var f in files)
            if (f is null || f.Size < 0 || DropFiles.Safe(f.Path) is null || (total += f.Size) < 0)
            {
                Post(new() { Type = "stop", Id = id, Reason = "invalid" });
                return;
            }
        var t = new Transfer(incoming: true, [.. files.Select(f => f with { Path = DropFiles.Safe(f.Path)!.Replace(Path.DirectorySeparatorChar, '/') })]);
        try
        {
            var staging = DropFiles.CreateStaging(folder);
            _in = new(id, t, files, staging) { Index = -1 };
            // Leave a little, because a full disk causes trouble everywhere.
            if (DropFiles.FreeSpace(staging) - 100_000_000 < total) { Fail(_in, "space", "There is not enough free space."); return; }
            t.State = TransferState.Moving;
            Changed?.Invoke(t);
            Post(new() { Type = "accept", Id = id });
            Advance(_in);   // there may be nothing but empty files
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (_in is { } i) Fail(i, "failed", e.Message);
            else { Finish(t, TransferState.Failed, e.Message); Post(new() { Type = "stop", Id = id, Reason = "failed" }); }
        }
    }

    private async Task OnDataAsync(ReadOnlyMemory<byte> body)
    {
        if (body.Length < 4) throw new DropProtocolException("Data too short");
        // Data for a transfer that was just stopped can still be on its way.
        if (_in is not { } i || i.Id != BinaryPrimitives.ReadUInt32BigEndian(body.Span)) return;
        body = body[4..];
        try
        {
            while (body.Length > 0)
            {
                if (i.File is null) throw new DropProtocolException("More data than was offered");
                var n = (int)Math.Min(body.Length, i.Left);
                await i.File.WriteAsync(body[..n]).ConfigureAwait(false);
                body = body[n..];
                i.Left -= n;
                i.Transfer.Done += n;
                if (i.Left == 0) Advance(i);
            }
            Progress(i.Transfer, ref _inShown);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Fail(i, "failed", e.Message); }
    }

    /// <summary>Closes the finished file and opens the next one that has contents. After the last, moves everything into place.</summary>
    private void Advance(Incoming i)
    {
        while (true)
        {
            i.File?.Dispose();
            i.File = null;
            if (++i.Index == i.Files.Count) break;
            var path = Path.Combine(i.Staging, DropFiles.Safe(i.Files[i.Index].Path)!);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            i.File = new FileStream(DropFiles.Unused(path), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.Asynchronous);
            i.Left = i.Files[i.Index].Size;
            if (i.Left > 0) return;
        }
        var saved = new List<string>();
        foreach (var item in new DirectoryInfo(i.Staging).GetFileSystemInfos())
        {
            var to = DropFiles.Unused(Path.Combine(folder, item.Name));
            if (item is DirectoryInfo d) d.MoveTo(to); else ((FileInfo)item).MoveTo(to);
            saved.Add(to);
        }
        i.Transfer.Saved = saved;
        End(i, TransferState.Finished);
        Post(new() { Type = "done", Id = i.Id });
    }

    private void Fail(Incoming i, string reason, string problem)
    {
        End(i, TransferState.Failed, problem);
        Post(new() { Type = "stop", Id = i.Id, Reason = reason });
    }

    private void End(Incoming i, TransferState state, string? problem = null)
    {
        _in = null;
        i.File?.Dispose();
        try { Directory.Delete(i.Staging, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* removed at the next start */ }
        Finish(i.Transfer, state, problem);
    }

    private void Finish(Transfer t, TransferState state, string? problem = null)
    {
        t.State = state;
        t.Problem = problem;
        Changed?.Invoke(t);
    }

    private void Progress(Transfer t, ref long shown)
    {
        if (t.State != TransferState.Moving || Environment.TickCount64 - shown < 100) return;
        shown = Environment.TickCount64;
        Changed?.Invoke(t);
    }

    public void Dispose() => channel.Dispose();
}
