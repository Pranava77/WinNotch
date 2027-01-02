using System.Collections.Specialized;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;
using WinNotch.Core;
using WinNotch.Interop;

namespace WinNotch.Services;

/// <summary>
/// Fills the clipboard history when Windows says the clipboard changed. Content that password managers mark
/// as private is skipped, and nothing is written to disk.
/// </summary>
internal sealed class ClipboardService(ClipboardHistory history)
{
    private const int MaxText = 200_000;
    private IntPtr _hwnd;
    private bool _reading, _keep, _share;
    private string? _received;

    public ClipboardHistory History => history;

    /// <summary>Text was copied on this PC, and is not private. Only raised while sharing.</summary>
    public event Action<string>? TextCopied;

    /// <param name="keep">Fill the history.</param>
    /// <param name="share">Tell about copied text.</param>
    public void Enable(IntPtr hwnd, bool keep, bool share)
    {
        if (_keep && !keep) history.Clear();
        (_keep, _share) = (keep, share);
        var on = keep || share;
        if (on == (_hwnd != IntPtr.Zero)) return;
        if (on) { Native.AddClipboardFormatListener(hwnd); _hwnd = hwnd; }
        else { Native.RemoveClipboardFormatListener(_hwnd); _hwnd = IntPtr.Zero; }
    }

    /// <summary>Puts text from the Mac on this PC's clipboard, without sending it back.</summary>
    public async void Receive(string text)
    {
        _received = text;
        for (var attempt = 0; attempt < 5 && _received == text; attempt++)
        {
            try { Clipboard.SetText(text); return; }
            catch (COMException) { await Task.Delay(80 * (attempt + 1)); }
        }
    }

    public async void OnClipboardUpdate()
    {
        if (_reading) return;
        _reading = true;
        try
        {
            await Task.Delay(60);   // the copying program often still holds the clipboard
            _reading = false;
            for (var attempt = 0; attempt < 4; attempt++)
            {
                try { Read(); return; }
                catch (COMException) { await Task.Delay(80 * (attempt + 1)); }
            }
        }
        catch (Exception e) { Log.Error("Reading the clipboard", e); }
        finally { _reading = false; }
    }

    private void Read()
    {
        if (_hwnd == IntPtr.Zero || Clipboard.GetDataObject() is not { } data || IsPrivate(data)) return;
        if (_share && data.GetDataPresent(DataFormats.UnicodeText) && data.GetData(DataFormats.UnicodeText) is string copied)
        {
            if (copied != _received && !string.IsNullOrWhiteSpace(copied)) TextCopied?.Invoke(copied);
            _received = null;   // copying the same text here later counts again
        }
        if (!_keep) return;

        if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
        {
            var name = Path.GetFileName(files[0].TrimEnd('\\'));
            if (name.Length == 0) name = files[0];
            history.Add(new(ClipKind.Files, string.Join('|', files), files.Length == 1 ? name : $"{name} and {files.Length - 1} more",
                files, files.Sum(f => f.Length * 2L)));
        }
        else if (data.GetDataPresent(DataFormats.UnicodeText) && data.GetData(DataFormats.UnicodeText) is string text && !string.IsNullOrWhiteSpace(text))
        {
            if (text.Length <= MaxText) history.Add(new(ClipKind.Text, text, Format.Preview(text), text, text.Length * 2L));
        }
        else if (data.GetDataPresent(DataFormats.Bitmap) && Clipboard.GetImage() is { } image)
        {
            // Copy the pixels: the clipboard's own bitmap goes away when its owner does.
            var opaque = new FormatConvertedBitmap(image, System.Windows.Media.PixelFormats.Bgr32, null, 0);
            var stride = opaque.PixelWidth * 4;
            var bytes = (long)stride * opaque.PixelHeight;
            if (bytes > 40 * 1024 * 1024) return;
            var pixels = new byte[bytes];
            opaque.CopyPixels(pixels, stride, 0);
            var copy = BitmapSource.Create(opaque.PixelWidth, opaque.PixelHeight, 96, 96, opaque.Format, null, pixels, stride);
            copy.Freeze();
            var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(pixels));
            history.Add(new(ClipKind.Image, key, $"Image {copy.PixelWidth} × {copy.PixelHeight}", copy, bytes));
        }
    }

    // https://learn.microsoft.com/windows/win32/dataxchg/clipboard-formats#cloud-clipboard-and-clipboard-history-formats
    private static bool IsPrivate(IDataObject data)
    {
        if (data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing")) return true;
        if (!data.GetDataPresent("CanIncludeInClipboardHistory")) return false;
        return data.GetData("CanIncludeInClipboardHistory") is MemoryStream { Length: >= 4 } s
            && new BinaryReader(s).ReadInt32() == 0;
    }

    /// <summary>Puts an old entry back on the clipboard.</summary>
    public async Task<bool> Copy(ClipEntry entry)
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                switch (entry.Payload)
                {
                    case string text: Clipboard.SetText(text); break;
                    case BitmapSource image: Clipboard.SetImage(image); break;
                    case string[] files:
                        var list = new StringCollection();
                        list.AddRange(files);
                        Clipboard.SetFileDropList(list);
                        break;
                }
                return true;
            }
            catch (COMException) { await Task.Delay(80); }
        }
        return false;
    }
}
