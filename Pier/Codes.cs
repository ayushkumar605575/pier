using System;
using System.Collections.Generic;
using System.Linq;
using ZXing;
using ZXing.Common;

namespace Pier;

/// <summary>What the mirror read, and whether it is on the clipboard now.</summary>
internal sealed record Scan(string Text, bool Copied);

/// <summary>
/// Reads QR codes and barcodes in the pictures of the camera mirror (Mirror.cs). The only file that uses ZXing.Net, the one library in Pier that isn't from Microsoft: it turns grey values into a text and does nothing else.
/// Without Windows calls and with the time passed in, so it can be tested on its own. A code can come from anyone: its text is only copied and shown, and nothing opens without a click.
/// </summary>
internal sealed class Codes
{
    private const long Away = 5000; // milliseconds
    private static readonly List<BarcodeFormat> Lines = new() { BarcodeFormat.EAN_13, BarcodeFormat.EAN_8, BarcodeFormat.UPC_A, BarcodeFormat.UPC_E, BarcodeFormat.CODE_128, BarcodeFormat.CODE_39, BarcodeFormat.ITF }, Squares = new() { BarcodeFormat.QR_CODE, BarcodeFormat.DATA_MATRIX, BarcodeFormat.AZTEC, BarcodeFormat.PDF_417 };
    private readonly MultiFormatReader _all = Reader(Squares.Concat(Lines).ToList(), false), _square = Reader(Squares, false), _lines = Reader(Lines, true);
    private readonly Dictionary<string, long> _seen = new(); private int _turn; private string? _maybe; private long _maybeAt;
    static Codes() => System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance); // for codes in the older Japanese and Chinese encodings, which .NET leaves out at first
    private static MultiFormatReader Reader(List<BarcodeFormat> formats, bool hard) { var h = new Dictionary<DecodeHintType, object> { [DecodeHintType.POSSIBLE_FORMATS] = formats }; if (hard) h[DecodeHintType.TRY_HARDER] = true; return new MultiFormatReader { Hints = h }; }

    /// <summary>The text of a code that has just come into the picture, or null. One that stays there is told only once, so that it doesn't replace what the user copies meanwhile.</summary>
    /// <param name="grey">One byte for each point.</param>
    public string? Look(byte[] grey, int wide, int high, long now)
    {
        if (Read(grey, wide, high) is not { } r || Clean(r.Text) is not { Length: > 0 } text) return null;
        if (Lines.Contains(r.BarcodeFormat) && !(_maybe == text && now - _maybeAt < 2000)) { if (!Known(text, now)) { _maybe = text; _maybeAt = now; return null; } } // stripes have little or no check of their own, so they must be read twice
        lock (_seen) { bool fresh = !Known(text, now); _seen[text] = now; if (_seen.Count > 50) foreach (var old in _seen.Where(s => now - s.Value > Away).Select(s => s.Key).ToList()) _seen.Remove(old); return fresh ? text : null; }
    }
    private bool Known(string text, long now) { lock (_seen) return _seen.TryGetValue(text, out long at) && now - at < Away; }
    /// <summary>It couldn't be copied, so it counts as new again.</summary>
    public void Forget(string text) { lock (_seen) _seen.Remove(text); }

    /// <summary>One look is cheap; what only some codes need takes turns: light ones on dark, large or blurred ones held close to the camera (in half the size), and stripes from top to bottom.</summary>
    private Result? Read(byte[] grey, int wide, int high)
    {
        int turn = _turn++ % 4; if (turn == 2) (grey, wide, high) = Half(grey, wide, high); var from = new RGBLuminanceSource(grey, wide, high, RGBLuminanceSource.BitmapFormat.Gray8); var reader = turn is 1 or 2 ? _square : turn == 3 ? _lines : _all;
        try { return reader.decodeWithState(new BinaryBitmap(new HybridBinarizer(turn == 1 ? from.invert() : from))); }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; } /* whatever a broken code leads to */ finally { reader.reset(); }
    }
    private static (byte[], int, int) Half(byte[] g, int wide, int high)
    {
        int w = wide / 2, h = high / 2; var o = new byte[w * h]; for (int y = 0, i = 0; y < h; y++) for (int x = 0, p = 2 * y * wide; x < w; x++, p += 2, i++) o[i] = (byte)((g[p] + g[p + 1] + g[p + wide] + g[p + wide + 1]) >> 2); return (o, w, h);
    }
    /// <summary>Without the signs that a program could take for a command, and without a line break at the end, which would start a line pasted into a terminal.</summary>
    private static string Clean(string? s) => s == null ? "" : new string(s.Where(c => !char.IsControl(c) || c is '\n' or '\r' or '\t').ToArray()).Trim();
}
