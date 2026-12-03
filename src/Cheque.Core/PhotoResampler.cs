namespace Cheque.Core;

// A photo's pixels: 4 bytes a pixel, row after row. Every colour byte is treated the same way, so it does not matter
// whether the order is blue-green-red or red-green-blue; the 4th byte is alpha (see-through).
public sealed class PhotoPixels
{
    public int Width { get; }
    public int Height { get; }
    public byte[] Data { get; }

    public PhotoPixels(int width, int height, byte[] data)
    {
        if (width <= 0 || height <= 0 || data.Length < width * height * 4) throw new ArgumentException("The picture has no pixels.");
        Width = width;
        Height = height;
        Data = data;
    }

    // Pictures with see-through parts are put on white (the colours are premultiplied by alpha)
    public PhotoPixels OnWhite()
    {
        var d = Data;
        var n = Width * Height * 4;
        for (var i = 0; i < n; i += 4)
        {
            var a = d[i + 3];
            if (a == 255) continue;
            var add = 255 - a;
            d[i] = (byte)Math.Min(255, d[i] + add);
            d[i + 1] = (byte)Math.Min(255, d[i + 1] + add);
            d[i + 2] = (byte)Math.Min(255, d[i + 2] + add);
            d[i + 3] = 255;
        }
        return this;
    }

    // Turned a quarter to the right (clockwise): the pixel at (x, y) moves to (Height - 1 - y, x)
    public PhotoPixels RotateRight()
    {
        var w = Height;
        var h = Width;
        var o = new byte[w * h * 4];
        for (var y = 0; y < Height; y++)
            for (var x = 0; x < Width; x++)
                Buffer.BlockCopy(Data, (y * Width + x) * 4, o, (x * w + (Height - 1 - y)) * 4, 4);
        return new PhotoPixels(w, h, o);
    }

    // Half the size: each new pixel is the average of four
    public PhotoPixels Half()
    {
        var w = Math.Max(1, Width / 2);
        var h = Math.Max(1, Height / 2);
        var o = new byte[w * h * 4];
        var d = Data;
        for (var y = 0; y < h; y++)
        {
            var y0 = Math.Min(2 * y, Height - 1);
            var y1 = Math.Min(2 * y + 1, Height - 1);
            for (var x = 0; x < w; x++)
            {
                var x0 = Math.Min(2 * x, Width - 1);
                var x1 = Math.Min(2 * x + 1, Width - 1);
                int a = (y0 * Width + x0) * 4, b = (y0 * Width + x1) * 4, c = (y1 * Width + x0) * 4, e = (y1 * Width + x1) * 4;
                var t = (y * w + x) * 4;
                for (var k = 0; k < 4; k++) o[t + k] = (byte)((d[a + k] + d[b + k] + d[c + k] + d[e + k] + 2) >> 2);
            }
        }
        return new PhotoPixels(w, h, o);
    }
}

// The photo at full size and at half, quarter ... size, so any zoom is drawn from a size close to it (fast and clean)
public sealed class PhotoPyramid
{
    private readonly List<PhotoPixels> _levels = new();

    public PhotoPyramid(PhotoPixels full)
    {
        _levels.Add(full);
        while (Math.Min(_levels[^1].Width, _levels[^1].Height) >= 128) _levels.Add(_levels[^1].Half());
    }

    public PhotoPixels Full => _levels[0];
    public int Width => Full.Width;
    public int Height => Full.Height;

    public PhotoPyramid RotateRight() => new(Full.RotateRight());

    // The smallest size that still has at least one of its pixels for each pixel drawn
    internal PhotoPixels LevelFor(double scale)
    {
        var i = 0;
        while (i + 1 < _levels.Count && scale * Width / _levels[i + 1].Width <= 1.0) i++;
        return _levels[i];
    }
}

// Draws part of a photo at another size, cleanly: no little squares when zoomed in, no jagged edges when made smaller.
//  - smaller: Lanczos (sharp, the way photo programs shrink pictures)
//  - bigger (zoomed in past the photo's own pixels): Mitchell (smooth, no blocks), then a light sharpening, so it looks
//    clear instead of blurry
public static class PhotoResampler
{
    // The square of the photo at (x, y) with this side (in the photo's own pixels; it may reach past the edges, which
    // are filled with the background grey), drawn as outSize x outSize pixels
    public static PhotoPixels Render(PhotoPyramid photo, double x, double y, double side, int outSize, byte background = 0xF4)
    {
        if (outSize <= 0 || side <= 0) throw new ArgumentException("Nothing to draw.");
        var scale = outSize / side;                                 // drawn pixels for each pixel of the photo
        var level = photo.LevelFor(scale);
        var fx = (double)level.Width / photo.Width;
        var fy = (double)level.Height / photo.Height;

        var cols = Weights(x * fx, scale / fx, outSize, level.Width);
        var rows = Weights(y * fy, scale / fy, outSize, level.Height);

        // Across: only the rows that are needed. Near the photo's edge the edge pixels are used again, so the edge
        // stays the photo's own colour (no grey seam); a drawn pixel that is outside the photo gets the background.
        var rMin = int.MaxValue;
        var rMax = int.MinValue;
        foreach (var r in rows)
            if (!r.Outside) foreach (var idx in r.Index) { rMin = Math.Min(rMin, idx); rMax = Math.Max(rMax, idx); }
        var o = new byte[outSize * outSize * 4];
        if (rMin > rMax)                                    // the whole view is outside the photo
        {
            Fill(o, background);
            return new PhotoPixels(outSize, outSize, o);
        }
        var rowCount = rMax - rMin + 1;
        var across = new float[rowCount * outSize * 4];
        var d = level.Data;
        var lw = level.Width;
        for (var r = 0; r < rowCount; r++)
        {
            var sy = rMin + r;
            var t = r * outSize * 4;
            for (var i = 0; i < outSize; i++, t += 4)
            {
                var col = cols[i];
                if (col.Outside) continue;
                float c0 = 0, c1 = 0, c2 = 0, c3 = 0;
                for (var k = 0; k < col.W.Length; k++)
                {
                    var p = (sy * lw + col.Index[k]) * 4;
                    var w = col.W[k];
                    c0 += w * d[p]; c1 += w * d[p + 1]; c2 += w * d[p + 2]; c3 += w * d[p + 3];
                }
                across[t] = c0; across[t + 1] = c1; across[t + 2] = c2; across[t + 3] = c3;
            }
        }

        // Down
        for (var j = 0; j < outSize; j++)
        {
            var row = rows[j];
            for (var i = 0; i < outSize; i++)
            {
                var q = (j * outSize + i) * 4;
                if (row.Outside || cols[i].Outside)
                {
                    o[q] = background; o[q + 1] = background; o[q + 2] = background; o[q + 3] = 255;
                    continue;
                }
                float c0 = 0, c1 = 0, c2 = 0, c3 = 0;
                for (var k = 0; k < row.W.Length; k++)
                {
                    var p = ((row.Index[k] - rMin) * outSize + i) * 4;
                    var w = row.W[k];
                    c0 += w * across[p]; c1 += w * across[p + 1]; c2 += w * across[p + 2]; c3 += w * across[p + 3];
                }
                o[q] = Clamp(c0); o[q + 1] = Clamp(c1); o[q + 2] = Clamp(c2); o[q + 3] = Clamp(c3);
            }
        }

        var result = new PhotoPixels(outSize, outSize, o);
        // Zoomed in past the photo's own pixels: slanted edges (hair, a chin, a sword) would show as little steps.
        // They are smoothed along the edge, twice, which takes the steps away but keeps the edge sharp across
        // (like the anti-aliasing of games), and then lightly sharpened.
        if (scale > 1.25)
        {
            var reach = (float)(0.75 * Math.Min(scale, 4));
            SmoothAlongEdges(result, reach);
            SmoothAlongEdges(result, reach);
            Sharpen(result, (float)Math.Min(0.35, 0.2 * (scale - 1)));
        }
        return result;
    }

    private static void Fill(byte[] o, byte background)
    {
        for (var i = 0; i < o.Length; i += 4) { o[i] = background; o[i + 1] = background; o[i + 2] = background; o[i + 3] = 255; }
    }

    // For one drawn pixel: which pixels of the photo it mixes, and how much of each (they add up to 1).
    // Outside: the drawn pixel's middle is not on the photo at all.
    private readonly record struct Taps(int[] Index, float[] W, bool Outside);

    private static Taps[] Weights(double origin, double scale, int outSize, int length)
    {
        var list = new Taps[outSize];
        var up = scale >= 1;
        var support = up ? 2.0 : 3.0 / scale;
        for (var i = 0; i < outSize; i++)
        {
            var center = origin + (i + 0.5) / scale - 0.5;
            var outside = center < -0.5 || center > length - 0.5;
            var first = (int)Math.Floor(center - support) + 1;
            var last = (int)Math.Floor(center + support);
            var n = Math.Max(1, last - first + 1);
            var w = new float[n];
            var index = new int[n];
            double sum = 0;
            for (var k = 0; k < n; k++)
            {
                var t = first + k - center;
                var v = up ? Mitchell(t) : Lanczos3(t * scale);
                w[k] = (float)v;
                index[k] = Math.Clamp(first + k, 0, length - 1);      // past the edge: the edge pixel again
                sum += v;
            }
            if (Math.Abs(sum) < 1e-9) { w[0] = 1; sum = 1; }
            for (var k = 0; k < n; k++) w[k] = (float)(w[k] / sum);
            list[i] = new Taps(index, w, outside);
        }
        return list;
    }

    // Mitchell-Netravali (B = C = 1/3): smooth enlarging, no blocks and no halos
    private static double Mitchell(double t)
    {
        const double B = 1.0 / 3, C = 1.0 / 3;
        var x = Math.Abs(t);
        if (x < 1) return ((12 - 9 * B - 6 * C) * x * x * x + (-18 + 12 * B + 6 * C) * x * x + (6 - 2 * B)) / 6;
        if (x < 2) return ((-B - 6 * C) * x * x * x + (6 * B + 30 * C) * x * x + (-12 * B - 48 * C) * x + (8 * B + 24 * C)) / 6;
        return 0;
    }

    private static double Lanczos3(double t)
    {
        var x = Math.Abs(t);
        if (x < 1e-8) return 1;
        if (x >= 3) return 0;
        var px = Math.PI * x;
        return 3 * Math.Sin(px) * Math.Sin(px / 3) / (px * px);
    }

    // Edge-directed smoothing: where there is an edge, each pixel becomes the mix of 5 points along the edge
    // (not across it). Steps along a slanted edge disappear; the edge itself stays as sharp as it was.
    // Flat areas and fine texture (small differences) are left alone.
    private static void SmoothAlongEdges(PhotoPixels p, float reach)
    {
        int w = p.Width, h = p.Height;
        if (w < 3 || h < 3) return;
        var src = (byte[])p.Data.Clone();
        var lum = new float[w * h];
        for (var i = 0; i < w * h; i++) lum[i] = (src[i * 4] + src[i * 4 + 1] + src[i * 4 + 2]) / 3f;
        float L(int x, int y) => lum[Math.Clamp(y, 0, h - 1) * w + Math.Clamp(x, 0, w - 1)];

        var d = p.Data;
        ReadOnlySpan<float> offsets = stackalloc float[] { -2, -1, 0, 1, 2 };
        ReadOnlySpan<float> weights = stackalloc float[] { 1, 2, 3, 2, 1 };
        Span<float> sum = stackalloc float[3];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                // Sobel: how strongly, and which way, the brightness changes here
                var gx = L(x + 1, y - 1) + 2 * L(x + 1, y) + L(x + 1, y + 1) - L(x - 1, y - 1) - 2 * L(x - 1, y) - L(x - 1, y + 1);
                var gy = L(x - 1, y + 1) + 2 * L(x, y + 1) + L(x + 1, y + 1) - L(x - 1, y - 1) - 2 * L(x, y - 1) - L(x + 1, y - 1);
                var m = MathF.Sqrt(gx * gx + gy * gy);
                var strength = Math.Min(1f, m / 160f);
                if (strength < 0.02f) continue;
                var tx = -gy / m;                            // along the edge
                var ty = gx / m;

                sum.Clear();
                float total = 0;
                for (var k = 0; k < 5; k++)
                {
                    var sx = x + tx * offsets[k] * reach;
                    var sy = y + ty * offsets[k] * reach;
                    Bilinear(src, w, h, sx, sy, sum, weights[k]);
                    total += weights[k];
                }
                var q = (y * w + x) * 4;
                for (var c = 0; c < 3; c++)
                    d[q + c] = Clamp(src[q + c] * (1 - strength) + sum[c] / total * strength);
            }
    }

    private static void Bilinear(byte[] src, int w, int h, float x, float y, Span<float> sum, float weight)
    {
        x = Math.Clamp(x, 0, w - 1.001f);
        y = Math.Clamp(y, 0, h - 1.001f);
        var x0 = (int)x;
        var y0 = (int)y;
        var fx = x - x0;
        var fy = y - y0;
        int a = (y0 * w + x0) * 4, b = a + 4, c = a + w * 4, e = c + 4;
        for (var k = 0; k < 3; k++)
            sum[k] += weight * (src[a + k] * (1 - fx) * (1 - fy) + src[b + k] * fx * (1 - fy) + src[c + k] * (1 - fx) * fy + src[e + k] * fx * fy);
    }

    // Unsharp mask with a small blur: edges come out clear again after enlarging
    private static void Sharpen(PhotoPixels p, float amount)
    {
        int w = p.Width, h = p.Height;
        var src = (byte[])p.Data.Clone();
        var d = p.Data;
        for (var y = 1; y < h - 1; y++)
            for (var x = 1; x < w - 1; x++)
                for (var c = 0; c < 3; c++)
                {
                    int At(int dx, int dy) => src[((y + dy) * w + x + dx) * 4 + c];
                    var blur = (At(-1, -1) + At(1, -1) + At(-1, 1) + At(1, 1) + 2 * (At(0, -1) + At(-1, 0) + At(1, 0) + At(0, 1)) + 4 * At(0, 0)) / 16f;
                    var v = At(0, 0);
                    d[(y * w + x) * 4 + c] = Clamp(v + amount * (v - blur));
                }
    }

    private static byte Clamp(float v) => v <= 0 ? (byte)0 : v >= 255 ? (byte)255 : (byte)(v + 0.5f);
}
