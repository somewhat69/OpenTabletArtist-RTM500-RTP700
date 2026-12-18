using System;
using System.IO;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace OpenTabletArtist.Services;

/// <summary>Which image format(s) the developer screenshot aids write. Default is <see cref="PNG"/>.</summary>
public enum ScreenshotFormat { PNG, JPG, Both }

/// <summary>Outcome of pressing the on-page Capture button.</summary>
public readonly record struct CaptureResult(int SavedFiles, bool Copied)
{
    public bool AnySucceeded => SavedFiles > 0 || Copied;
}

/// <summary>
/// Renders app controls to image files for the developer screenshot aids (#437). Captures the live visual
/// tree at physical resolution (RenderScaling) so the image is crisp on scaled displays. Saved under
/// <c>Pictures\OpenTabletArtist</c>; the "screenshot all pages" sweep groups its shots in a timestamped
/// sub-folder.
/// </summary>
public static class PageScreenshot
{
    private const int JpegQuality = 92;

    /// <summary>The base folder all screenshots live under (<c>Pictures\OpenTabletArtist</c>).</summary>
    public static string Directory()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "OpenTabletArtist");
        System.IO.Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>Create (and return) a fresh timestamped sub-folder under <see cref="Directory"/> for one
    /// "screenshot all pages" run, so a burst's shots are grouped together instead of scattered.</summary>
    public static string CreateSweepDirectory()
    {
        var dir = Path.Combine(Directory(), $"pages-{DateTime.Now:yyyyMMdd-HHmmss}");
        System.IO.Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>Render <paramref name="visual"/> into <paramref name="dir"/> as <paramref name="baseName"/>
    /// with the requested format(s). Returns the number of files written (0 if the control isn't laid out
    /// yet). Used by the sweep, where the folder already carries the timestamp.</summary>
    public static int RenderTo(Control visual, double scale, string baseName, string dir, ScreenshotFormat format)
    {
        using var rtb = RenderBitmap(visual, scale);
        return rtb == null ? 0 : SaveFormats(rtb, baseName, dir, format);
    }

    /// <summary>Render <paramref name="visual"/> once and apply whichever actions the user enabled
    /// (saving to <c>Pictures\OpenTabletArtist</c> and/or copying the image to the clipboard).</summary>
    public static CaptureResult Capture(Control visual, double scale, string suffix, ScreenshotFormat format,
        bool saveToFile, bool copyToClipboard)
    {
        if (!saveToFile && !copyToClipboard) return new CaptureResult(0, false);
        using var rtb = RenderBitmap(visual, scale);
        if (rtb == null) return new CaptureResult(0, false);

        int saved = saveToFile
            ? SaveFormats(rtb, $"OTA-{suffix}-{DateTime.Now:yyyyMMdd-HHmmss}", Directory(), format)
            : 0;
        bool copied = copyToClipboard && CopyToClipboard(rtb);
        return new CaptureResult(saved, copied);
    }

    /// <summary>Render <paramref name="visual"/> to a timestamped file in the base folder, in the requested
    /// format(s); returns the number of files written. The <paramref name="suffix"/> keeps a burst from
    /// colliding within the same second. Used by tests and callers that always save.</summary>
    public static int Render(Control visual, double scale, string suffix, ScreenshotFormat format) =>
        Capture(visual, scale, suffix, format, saveToFile: true, copyToClipboard: false).SavedFiles;

    private static RenderTargetBitmap? RenderBitmap(Control visual, double scale)
    {
        if (visual.Bounds.Width < 1 || visual.Bounds.Height < 1) return null;
        var pixels = new PixelSize(
            Math.Max(1, (int)Math.Ceiling(visual.Bounds.Width * scale)),
            Math.Max(1, (int)Math.Ceiling(visual.Bounds.Height * scale)));
        var rtb = new RenderTargetBitmap(pixels, new Vector(96 * scale, 96 * scale));
        rtb.Render(visual);
        return rtb;
    }

    private static int SaveFormats(RenderTargetBitmap rtb, string baseName, string dir, ScreenshotFormat format)
    {
        int saved = 0;
        if (format is ScreenshotFormat.PNG or ScreenshotFormat.Both)
        {
            rtb.Save(Path.Combine(dir, baseName + ".png"), PngBitmapEncoderOptions.Default);
            saved++;
        }
        if (format is ScreenshotFormat.JPG or ScreenshotFormat.Both)
        {
            SaveJpeg(rtb, Path.Combine(dir, baseName + ".jpg"));
            saved++;
        }
        return saved;
    }

    private static bool CopyToClipboard(RenderTargetBitmap rtb)
    {
        using var png = new MemoryStream();
        rtb.Save(png, PngBitmapEncoderOptions.Default);
        png.Position = 0;
        using var decoded = SKBitmap.Decode(png);
        if (decoded == null || decoded.Width <= 0 || decoded.Height <= 0) return false;

        using var bgraBitmap = decoded.ColorType == SKColorType.Bgra8888
            ? null : decoded.Copy(SKColorType.Bgra8888);
        var source = bgraBitmap ?? decoded;
        var src = source.GetPixels();
        if (src == IntPtr.Zero) return false;

        int w = source.Width, h = source.Height, stride = w * 4, srcStride = source.RowBytes;
        var bgra = new byte[stride * h];
        for (int y = 0; y < h; y++)
            Marshal.Copy(src + (nint)((long)y * srcStride), bgra, y * stride, stride);
        return ClipboardImage.CopyBgra(bgra, w, h);
    }

    // Re-encodes through SkiaSharp (already referenced for the Test-tab paint surface) for JPEG. The PNG
    // round-trip is fine for a developer aid.
    //
    // Avalonia 12.1 added JpegBitmapEncoderOptions, so Save could write the JPEG directly and this whole
    // method could go. Left alone here because that swaps the encoder producing the file, which is a
    // change to the output rather than to a deprecated call — worth doing on its own, not inside a
    // warning fix.
    private static void SaveJpeg(RenderTargetBitmap rtb, string path)
    {
        using var png = new MemoryStream();
        rtb.Save(png, PngBitmapEncoderOptions.Default);
        png.Position = 0;
        using var bitmap = SKBitmap.Decode(png);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, JpegQuality);
        using var file = File.Create(path);
        data.SaveTo(file);
    }
}
