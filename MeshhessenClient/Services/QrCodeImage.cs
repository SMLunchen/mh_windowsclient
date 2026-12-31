using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ZXing;
using ZXing.Common;
using ZXing.QrCode;
using ZXing.QrCode.Internal;

namespace MeshhessenClient.Services;

/// <summary>
/// QR codes for channel links. ZXing computes the bit matrix and reads a code out of pixel data; the
/// drawing and the picture file handling are ours (no camera, no drawing binding of the library).
/// </summary>
public static class QrCodeImage
{
    /// <summary>Modules of quiet zone around the code; the standard asks for four.</summary>
    public const int QuietZone = 4;

    /// <summary>The code as modules, true = dark, quiet zone included.</summary>
    public static bool[,] Encode(string text)
    {
        var hints = new Dictionary<EncodeHintType, object>
        {
            [EncodeHintType.ERROR_CORRECTION] = ErrorCorrectionLevel.M,
            [EncodeHintType.MARGIN] = QuietZone,
            [EncodeHintType.CHARACTER_SET] = "UTF-8",
        };
        // width and height 0: one matrix cell per module
        BitMatrix matrix = new QRCodeWriter().encode(text, BarcodeFormat.QR_CODE, 0, 0, hints);
        var modules = new bool[matrix.Height, matrix.Width];
        for (int y = 0; y < matrix.Height; y++)
            for (int x = 0; x < matrix.Width; x++)
                modules[y, x] = matrix[x, y];
        return modules;
    }

    /// <summary>The modules as BGRA pixels, <paramref name="scale"/> pixels per module.</summary>
    public static (byte[] Pixels, int Width, int Height) ToBgra(bool[,] modules, int scale)
    {
        scale = Math.Max(1, scale);
        int rows = modules.GetLength(0), cols = modules.GetLength(1);
        int width = cols * scale, height = rows * scale;
        var pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                // colour-ok: QR codes must be black on white, whatever the colour scheme: a scanner needs the contrast
                byte level = modules[y / scale, x / scale] ? (byte)0x00 : (byte)0xFF;
                int i = (y * width + x) * 4;
                pixels[i] = level; pixels[i + 1] = level; pixels[i + 2] = level; pixels[i + 3] = 0xFF;
            }
        }
        return (pixels, width, height);
    }

    /// <summary>The text of a QR code in BGRA pixel data, or null when none is found.</summary>
    public static string? DecodeBgra(byte[] pixels, int width, int height)
    {
        var reader = new BarcodeReaderGeneric
        {
            AutoRotate = true,
            Options = new DecodingOptions
            {
                TryHarder = true,
                TryInverted = true,
                PossibleFormats = new List<BarcodeFormat> { BarcodeFormat.QR_CODE },
            },
        };
        return reader.Decode(pixels, width, height, RGBLuminanceSource.BitmapFormat.BGRA32)?.Text;
    }

    /// <summary>A picture of the code for the window and for "save picture".</summary>
    public static WriteableBitmap ToBitmap(bool[,] modules, int scale)
    {
        var (pixels, width, height) = ToBgra(modules, scale);
        var bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
        bitmap.WritePixels(new Int32Rect(0, 0, width, height), pixels, width * 4, 0);
        bitmap.Freeze();
        return bitmap;
    }

    public static void SavePng(BitmapSource bitmap, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    /// <summary>Reads a QR code from a picture file (PNG, JPEG, BMP, GIF, TIFF). Null when the picture
    /// holds none; throws when the file is no picture.</summary>
    public static string? DecodeFile(string path)
    {
        BitmapSource source;
        using (var stream = File.OpenRead(path))
        {
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            source = decoder.Frames[0];
        }
        var bgra = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        int width = bgra.PixelWidth, height = bgra.PixelHeight;
        var pixels = new byte[width * height * 4];
        bgra.CopyPixels(pixels, width * 4, 0);
        // A transparent background reads as black to the luminance source: put the picture on white first.
        for (int i = 0; i < pixels.Length; i += 4)
        {
            int alpha = pixels[i + 3];
            if (alpha == 255) continue;
            pixels[i]     = (byte)((pixels[i]     * alpha + 255 * (255 - alpha)) / 255);
            pixels[i + 1] = (byte)((pixels[i + 1] * alpha + 255 * (255 - alpha)) / 255);
            pixels[i + 2] = (byte)((pixels[i + 2] * alpha + 255 * (255 - alpha)) / 255);
            pixels[i + 3] = 255;
        }
        return DecodeBgra(pixels, width, height);
    }
}
