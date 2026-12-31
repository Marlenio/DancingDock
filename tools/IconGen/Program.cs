// icongen: decode the source artwork and write the shipped icon assets:
//   * a multi-size .ico (PNG-compressed entries) used as the executable icon,
//   * a 256 px PNG, the large version of the artwork,
//   * a tight PNG for the notification-area / title-bar resource.
//
// The artwork is reproduced as-is: every size is an area-filtered resample of the
// source, so the tray icon is the same picture as the source file (three icons over
// the bar), not a simplified redraw of it. The .ico and the 256 px PNG keep the
// source's own composition; only the tray resource is cropped to the opaque bounding
// box, so the artwork fills the small shell slot as much as possible.
//
//   icongen <source image> <output .ico> <output .png> [output tray .png]
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

var src = args.Length > 0 ? args[0] : throw new Exception("source image required");
var icoPath = args.Length > 1 ? args[1] : throw new Exception("output .ico required");
var pngPath = args.Length > 2 ? args[2] : throw new Exception("output .png required");
var trayPngPath = args.Length > 3 ? args[3] : null;

// Same size set the shipped .ico has always carried, plus 20 px (the shell asks for
// it in a few notification-area / small-tile contexts).
int[] sizes = [16, 20, 24, 32, 48, 64, 128, 256];

// The tray resource is rendered bigger than the shell slot (16 px at 100% scaling,
// 24 px at 150%) so TrayService can resample it with a high-quality filter instead of
// the shell scaling a 256 px bitmap with a cheap one.
const int traySize = 64;

// ---------- decode ----------
byte[] srcPx;
int srcW, srcH;
using (var fs = File.OpenRead(src))
using (var ras = fs.AsRandomAccessStream())
{
    var decoder = await BitmapDecoder.CreateAsync(ras);
    // RespectExifOrientation rotates the pixel buffer; use the oriented
    // dimensions so row/column indexing matches the decoded buffer.
    srcW = (int)decoder.OrientedPixelWidth;
    srcH = (int)decoder.OrientedPixelHeight;
    var provider = await decoder.GetPixelDataAsync(
        BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
        new BitmapTransform(), ExifOrientationMode.RespectExifOrientation,
        ColorManagementMode.ColorManageToSRgb);
    srcPx = provider.DetachPixelData();
}
if (srcW <= 0 || srcH <= 0)
    throw new InvalidDataException($"decoded image has invalid dimensions {srcW}x{srcH}");
long expectedPixelBytes = (long)srcW * srcH * 4;
if (srcPx.LongLength != expectedPixelBytes)
    throw new InvalidDataException($"decoded pixel buffer has {srcPx.LongLength} bytes; expected {expectedPixelBytes}");
Console.WriteLine($"decoded {srcW}x{srcH} from {src}");

// ---------- crop to the opaque bounding box (used by the tight tray resource) ----------
int minX = srcW, minY = srcH, maxX = -1, maxY = -1;
for (int y = 0; y < srcH; y++)
{
    for (int x = 0; x < srcW; x++)
    {
        byte a = srcPx[(y * srcW + x) * 4 + 3];
        if (a == 0) continue;
        if (x < minX) minX = x;
        if (x > maxX) maxX = x;
        if (y < minY) minY = y;
        if (y > maxY) maxY = y;
    }
}
if (maxX < minX) throw new Exception("source image is fully transparent");
int cropW = maxX - minX + 1, cropH = maxY - minY + 1;
Console.WriteLine($"opaque bounds: x {minX}..{maxX}, y {minY}..{maxY} ({cropW}x{cropH})");

// ---------- resample a source box into a square bitmap with an area filter ----------
// boxX/boxY/boxW/boxH select what of the source is drawn (the whole image, or the
// opaque bounds); margin adds breathing room around it inside the square.
async Task<byte[]> RenderPng(int size, int boxX, int boxY, int boxW, int boxH, double margin)
{
    if (size <= 0) throw new ArgumentOutOfRangeException(nameof(size));
    if (boxW <= 0 || boxH <= 0) throw new ArgumentException("source box dimensions must be positive");
    if (boxX < 0 || boxY < 0 || (long)boxX + boxW > srcW || (long)boxY + boxH > srcH)
        throw new ArgumentException("source box is outside the decoded image");
    if (margin < 0 || margin >= 0.5) throw new ArgumentOutOfRangeException(nameof(margin));
    long pixelBytes = (long)size * size * 4;
    if (pixelBytes > int.MaxValue) throw new ArgumentOutOfRangeException(nameof(size));

    double side = Math.Max(boxW, boxH) / (1.0 - 2 * margin);
    double offX = (side - boxW) / 2.0;
    double offY = (side - boxH) / 2.0;
    double scale = side / size;   // source square units per destination pixel

    var px = new byte[(int)pixelBytes];
    for (int dy = 0; dy < size; dy++)
    {
        double v0 = dy * scale, v1 = (dy + 1) * scale;
        // The source rows this destination row covers. Starting at floor(v0 - offY)
        // (not floor(v1 - offY)) matters when scale <= 1 — a 1:1 copy has integer
        // boundaries, where floor(v1) == ceil(v1) and the range would come out empty.
        int sy0 = Math.Max(0, (int)Math.Floor(v0 - offY));
        int sy1 = Math.Min(boxH, (int)Math.Ceiling(v1 - offY));
        for (int dx = 0; dx < size; dx++)
        {
            double u0 = dx * scale, u1 = (dx + 1) * scale;
            int sx0 = Math.Max(0, (int)Math.Floor(u0 - offX));
            int sx1 = Math.Min(boxW, (int)Math.Ceiling(u1 - offX));

            double r = 0, g = 0, b = 0, a = 0, wsum = 0;
            for (int sy = sy0; sy < sy1; sy++)
            {
                double wy = Math.Min(v1, offY + sy + 1) - Math.Max(v0, offY + sy);
                if (wy <= 0) continue;
                for (int sx = sx0; sx < sx1; sx++)
                {
                    double wx = Math.Min(u1, offX + sx + 1) - Math.Max(u0, offX + sx);
                    if (wx <= 0) continue;
                    double w = wx * wy;
                    int i = ((boxY + sy) * srcW + (boxX + sx)) * 4;
                    b += srcPx[i] * w;
                    g += srcPx[i + 1] * w;
                    r += srcPx[i + 2] * w;
                    a += srcPx[i + 3] * w;
                    wsum += w;
                }
            }
            int o = (dy * size + dx) * 4;
            if (wsum <= 0) continue;   // fully transparent destination pixel
            px[o] = (byte)Math.Round(b / wsum);
            px[o + 1] = (byte)Math.Round(g / wsum);
            px[o + 2] = (byte)Math.Round(r / wsum);
            px[o + 3] = (byte)Math.Round(a / wsum);
        }
    }
    return await EncodePng(px, size);
}

static async Task<byte[]> EncodePng(byte[] px, int size)
{
    using var ms = new InMemoryRandomAccessStream();
    var enc = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, ms);
    enc.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
        (uint)size, (uint)size, 96, 96, px);
    await enc.FlushAsync();
    ms.Seek(0);
    using var reader = new DataReader(ms.GetInputStreamAt(0));
    await reader.LoadAsync((uint)ms.Size);
    var png = new byte[ms.Size];
    reader.ReadBytes(png);
    return png;
}

// ---------- .ico container: PNG-compressed entries ----------
// The whole source image is drawn, so the composition (and its own margins) is the
// one of the artwork file.
var blobs = new List<(int size, byte[] png)>();
foreach (int size in sizes)
{
    var png = await RenderPng(size, 0, 0, srcW, srcH, 0.0);
    blobs.Add((size, png));
    Console.WriteLine($"  {size}x{size} png {png.Length} bytes");
}

using (var outFs = File.Create(icoPath))
using (var bw = new BinaryWriter(outFs))
{
    bw.Write((ushort)0);              // reserved
    bw.Write((ushort)1);              // type: icon
    bw.Write((ushort)blobs.Count);
    int offset = 6 + 16 * blobs.Count;
    foreach (var (size, png) in blobs)
    {
        bw.Write((byte)(size >= 256 ? 0 : size));
        bw.Write((byte)(size >= 256 ? 0 : size));
        bw.Write((byte)0);            // colour count
        bw.Write((byte)0);            // reserved
        bw.Write((ushort)1);          // planes
        bw.Write((ushort)32);         // bits per pixel
        bw.Write((uint)png.Length);
        bw.Write((uint)offset);
        offset += png.Length;
    }
    foreach (var (_, png) in blobs) bw.Write(png);
}
Console.WriteLine($"wrote {icoPath} ({new FileInfo(icoPath).Length} bytes)");

// ---------- framed 256 px PNG ----------
File.WriteAllBytes(pngPath, blobs[^1].png);
Console.WriteLine($"wrote {pngPath} ({blobs[^1].png.Length} bytes)");

// ---------- tight PNG for the notification area and the title bars ----------
if (trayPngPath != null)
{
    var tray = await RenderPng(traySize, minX, minY, cropW, cropH, 0.0);
    File.WriteAllBytes(trayPngPath, tray);
    Console.WriteLine($"wrote {trayPngPath} ({tray.Length} bytes, tight {traySize}px)");
}
