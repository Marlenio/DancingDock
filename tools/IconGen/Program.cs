// icongen: decode the source artwork, crop it to its opaque bounding box, and write the
// shipped icon assets:
//   * a multi-size .ico (PNG-compressed entries) used as the executable icon,
//   * a 256 px PNG (framed) for large uses,
//   * a tight PNG for the notification-area / title-bar resource.
//
// The small sizes get a simplified rendering of the same artwork - the centre icon and
// the bar, with outlines that survive 16 px - because at that size the three icons and
// the thin outlines of the full artwork merge into a blob.
//
//   icongen <source image> <output .ico> <output .png> [output tray .png]
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

var src = args.Length > 0 ? args[0] : throw new Exception("source image required");
var icoPath = args.Length > 1 ? args[1] : throw new Exception("output .ico required");
var pngPath = args.Length > 2 ? args[2] : throw new Exception("output .png required");
var trayPngPath = args.Length > 3 ? args[3] : null;

int[] sizes = [16, 24, 32, 48, 64, 128, 256];
int compactMax = 48;   // sizes up to this get the simplified drawing

// ---------- decode ----------
byte[] srcPx;
int srcW, srcH;
using (var fs = File.OpenRead(src))
using (var ras = fs.AsRandomAccessStream())
{
    var decoder = await BitmapDecoder.CreateAsync(ras);
    srcW = (int)decoder.PixelWidth;
    srcH = (int)decoder.PixelHeight;
    var provider = await decoder.GetPixelDataAsync(
        BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
        new BitmapTransform(), ExifOrientationMode.RespectExifOrientation,
        ColorManagementMode.ColorManageToSRgb);
    srcPx = provider.DetachPixelData();
}
Console.WriteLine($"decoded {srcW}x{srcH} from {src}");

// ---------- crop to the opaque bounding box ----------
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

// ---------- the colours of the artwork, sampled from the source ----------
// The logo has three flat colours: the cyan fill of the icons, the light fill of the
// bar and the dark outline around both. Guessing them from a global colour histogram
// picks the two fills and misses the outline, so each part is sampled where it actually
// is: the centre icon in the middle of the crop, the bar along its bottom edge. Inside a
// region the most common colour is the fill and the darkest one is the outline.
static (byte b, byte g, byte r) MostCommon(byte[] px, int w, int x0, int y0, int x1, int y1, bool darkest)
{
    var clusters = new Dictionary<int, (long n, long b, long g, long r)>();
    for (int y = y0; y <= y1; y++)
    {
        for (int x = x0; x <= x1; x++)
        {
            int i = (y * w + x) * 4;
            if (px[i + 3] < 250) continue;   // ignore antialiased edges
            int key = ((px[i] >> 4) << 8) | ((px[i + 1] >> 4) << 4) | (px[i + 2] >> 4);
            clusters[key] = (clusters.TryGetValue(key, out var c) ? c.n + 1 : 1,
                             c.b + px[i], c.g + px[i + 1], c.r + px[i + 2]);
        }
    }
    if (clusters.Count == 0) throw new Exception("sampled region is empty");
    var pick = darkest
        ? clusters.Values.OrderBy(v => 0.299 * v.r / v.n + 0.587 * v.g / v.n + 0.114 * v.b / v.n).First()
        : clusters.Values.OrderByDescending(v => v.n).First();
    return ((byte)Math.Round((double)pick.b / pick.n),
            (byte)Math.Round((double)pick.g / pick.n),
            (byte)Math.Round((double)pick.r / pick.n));
}

int iconX0 = minX + (int)(cropW * 0.42), iconX1 = minX + (int)(cropW * 0.58);
int iconY0 = minY + (int)(cropH * 0.15), iconY1 = minY + (int)(cropH * 0.55);
int barX0 = minX + (int)(cropW * 0.15), barX1 = minX + (int)(cropW * 0.85);
int barY0 = minY + (int)(cropH * 0.88), barY1 = minY + (int)(cropH * 0.97);

var iconFill = MostCommon(srcPx, srcW, iconX0, iconY0, iconX1, iconY1, false);
var barFill = MostCommon(srcPx, srcW, barX0, barY0, barX1, barY1, false);
// The outline is the darkest colour of the whole artwork: inside the centre icon there
// is only its fill, so a per-region darkest sample just returns the fill again.
var outline = MostCommon(srcPx, srcW, minX, minY, maxX, maxY, true);
Console.WriteLine($"icon  fill #{iconFill.r:X2}{iconFill.g:X2}{iconFill.b:X2}");
Console.WriteLine($"bar   fill #{barFill.r:X2}{barFill.g:X2}{barFill.b:X2}");
Console.WriteLine($"outline     #{outline.r:X2}{outline.g:X2}{outline.b:X2}");

// Framing of the full artwork: the notification area is 16 px at 100% scaling and 24 px
// at 150%, so the margin only makes sense on the large sizes.
double MarginFor(int size) => size <= 32 ? 0.0 : size <= 64 ? 0.02 : 0.055;

// ---------- render the full artwork, resampled with an area filter ----------
async Task<byte[]> RenderPng(int size, double margin)
{
    double side = Math.Max(cropW, cropH) / (1.0 - 2 * margin);
    double offX = (side - cropW) / 2.0;
    double offY = (side - cropH) / 2.0;
    double scale = side / size;   // source square units per destination pixel

    var px = new byte[size * size * 4];
    for (int dy = 0; dy < size; dy++)
    {
        double v0 = dy * scale, v1 = (dy + 1) * scale;
        int sy0 = Math.Max(0, (int)Math.Floor(v1 - offY));
        int sy1 = Math.Min(cropH, (int)Math.Ceiling(v1 - offY));
        for (int dx = 0; dx < size; dx++)
        {
            double u0 = dx * scale, u1 = (dx + 1) * scale;
            int sx0 = Math.Max(0, (int)Math.Floor(u1 - offX));
            int sx1 = Math.Min(cropW, (int)Math.Ceiling(u1 - offX));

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
                    int i = ((minY + sy) * srcW + (minX + sx)) * 4;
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

// ---------- render the simplified artwork: centre icon + bar ----------
// Same shapes and colours as the full logo, minus the two side icons, with an outline
// thick enough to stay visible at 16 px.
async Task<byte[]> RenderCompactPng(int size)
{
    double stroke = Math.Max(1.0, size * 0.08);    // ~1.3 px at 16, ~3.8 px at 48
    double cell = size;

    // Centre icon: a rounded square, and the bar under it as a pill.
    double sq = cell * 0.56;
    double sqL = (cell - sq) / 2.0, sqT = cell * 0.10;
    double sqRad = sq * 0.22;
    double barH = Math.Max(2.0, cell * 0.14);
    double barL = cell * 0.06, barR = cell * 0.94, barT = cell * 0.78;
    double barRad = barH / 2.0;

    var px = new byte[size * size * 4];
    const int ss = 4;   // supersampling per axis, for clean antialiased edges
    for (int dy = 0; dy < size; dy++)
    {
        for (int dx = 0; dx < size; dx++)
        {
            double rSum = 0, gSum = 0, bSum = 0, cov = 0;
            for (int sy = 0; sy < ss; sy++)
            {
                double y = dy + (sy + 0.5) / ss;
                for (int sx = 0; sx < ss; sx++)
                {
                    double x = dx + (sx + 0.5) / ss;
                    (byte r, byte g, byte b) col;
                    if (InRoundRect(x, y, sqL, sqT, sqL + sq, sqT + sq, sqRad, 0))
                        col = InRoundRect(x, y, sqL, sqT, sqL + sq, sqT + sq, sqRad, stroke)
                            ? (iconFill.r, iconFill.g, iconFill.b)
                            : (outline.r, outline.g, outline.b);
                    else if (InRoundRect(x, y, barL, barT, barR, barT + barH, barRad, 0))
                        col = InRoundRect(x, y, barL, barT, barR, barT + barH, barRad, stroke)
                            ? (barFill.r, barFill.g, barFill.b)
                            : (outline.r, outline.g, outline.b);
                    else continue;
                    rSum += col.r; gSum += col.g; bSum += col.b; cov += 1;
                }
            }
            if (cov <= 0) continue;
            double alpha = cov / (ss * ss);
            int o = (dy * size + dx) * 4;
            px[o] = (byte)Math.Round(bSum / cov * alpha);       // BGRA, premultiplied
            px[o + 1] = (byte)Math.Round(gSum / cov * alpha);
            px[o + 2] = (byte)Math.Round(rSum / cov * alpha);
            px[o + 3] = (byte)Math.Round(alpha * 255);
        }
    }
    return await EncodePng(px, size);
}

// Coverage test: is (x,y) inside the rounded rectangle, optionally inset by the stroke?
static bool InRoundRect(double x, double y, double l, double t, double r, double b,
                        double rad, double inset)
{
    l += inset; t += inset; r -= inset; b -= inset;
    double rr = rad - inset;
    if (r <= l || b <= t) return false;
    if (x < l || x > r || y < t || y > b) return false;
    if (rr <= 0) return true;
    double dx = 0, dy = 0;
    if (x < l + rr) dx = l + rr - x; else if (x > r - rr) dx = x - (r - rr);
    if (y < t + rr) dy = t + rr - y; else if (y > b - rr) dy = y - (b - rr);
    return dx * dx + dy * dy <= rr * rr;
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
var blobs = new List<(int size, byte[] png)>();
foreach (int size in sizes)
{
    var png = size <= compactMax
        ? await RenderCompactPng(size)
        : await RenderPng(size, MarginFor(size));
    blobs.Add((size, png));
    Console.WriteLine($"  {size}x{size} png {png.Length} bytes "
        + (size <= compactMax ? "(compact)" : $"(full, margin {MarginFor(size):0.000})"));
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
    var tray = await RenderCompactPng(48);
    File.WriteAllBytes(trayPngPath, tray);
    Console.WriteLine($"wrote {trayPngPath} ({tray.Length} bytes, compact)");
}
