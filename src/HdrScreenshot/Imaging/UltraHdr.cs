using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HdrScreenshot.Imaging;

/// <summary>
/// Ultra HDR JPEG (Android Ultra HDR v1 / Adobe gain map, hdrgm 1.0). The file is an ordinary tone-mapped SDR JPEG
/// with a second JPEG appended that holds a per-pixel log2 gain. HDR-aware viewers (Chrome, Edge, Android) apply the
/// gain to rebuild the HDR image; everything else just shows the SDR one.
/// <para>
/// Layout: primary JPEG with an XMP packet (Container directory) and an MPF index inserted after SOI/APP0,
/// then the gain map JPEG carrying its own XMP packet with the hdrgm parameters.
/// </para>
/// </summary>
public static class UltraHdr
{
    /// <summary>Offsets keep the gain finite for black pixels (the value libultrahdr and Adobe use).</summary>
    private const double Offset = 1.0 / 64;
    private const string XmpHeader = "http://ns.adobe.com/xap/1.0/\0";
    private const int MpfSegmentLength = 90;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly float[] SrgbToLinear = BuildSrgbToLinear();

    // ================================================================== write

    /// <param name="sdrBgra">The tone-mapped SDR image (BGRA32) that becomes the base image.</param>
    public static void Save(HdrImage img, byte[] sdrBgra, string path, int quality = 95, int gainMapQuality = 90)
    {
        int w = img.Width, h = img.Height;
        var half = HdrImage.HalfToFloat;
        var px = img.Pixels;
        float hdrScale = (float)(80.0 / img.SdrWhiteNits);   // scRGB -> linear relative to SDR white (1.0)
        float off = (float)Offset;

        // log2(HDR / SDR) of luminance per pixel. The tone mappers scale colour uniformly (except Filmic, which is
        // per channel), so one channel of gain rebuilds the HDR colour too.
        var logGain = new float[w * h];
        var rowMin = new float[h];
        var rowMax = new float[h];
        Parallel.For(0, h, y =>
        {
            float lo = float.MaxValue, hi = float.MinValue;
            for (int x = 0, i = y * w; x < w; x++, i++)
            {
                int s = i * 4;
                float ys = 0.2126f * SrgbToLinear[sdrBgra[s + 2]] + 0.7152f * SrgbToLinear[sdrBgra[s + 1]] + 0.0722f * SrgbToLinear[sdrBgra[s]];
                float yh = MathF.Max(0, (0.2126f * half[px[s]] + 0.7152f * half[px[s + 1]] + 0.0722f * half[px[s + 2]]) * hdrScale);
                float g = MathF.Log2((yh + off) / (ys + off));
                logGain[i] = g;
                if (g < lo) lo = g;
                if (g > hi) hi = g;
            }
            rowMin[y] = lo; rowMax[y] = hi;
        });

        double min = rowMin.Min(), max = rowMax.Max();
        if (max - min < 1e-3) max = min + 1e-3;

        var map = new byte[w * h];
        float fMin = (float)min, range = (float)(max - min);
        Parallel.For(0, h, y =>
        {
            for (int i = y * w, end = i + w; i < end; i++)
                map[i] = (byte)Math.Clamp((int)((logGain[i] - fMin) / range * 255f + 0.5f), 0, 255);
        });

        var gainJpeg = EncodeJpeg(BitmapSource.Create(w, h, 96, 96, PixelFormats.Gray8, null, map, w), gainMapQuality);
        var primaryJpeg = EncodeJpeg(new FormatConvertedBitmap(Exporters.ToBitmap(sdrBgra, w, h), PixelFormats.Bgr24, null, 0), quality);

        // HDR capacity: the display headroom (log2) at which the full gain is applied
        double capacityMax = Math.Max(max, 0.01);
        var gainFile = InsertAfterApp0(gainJpeg, App1(GainMapXmp(min, max, capacityMax)));

        var xmpSegment = App1(PrimaryXmp(gainFile.Length));
        int insertAt = AfterApp0(primaryJpeg);
        int primaryLength = primaryJpeg.Length + xmpSegment.Length + MpfSegmentLength;
        // MPF offsets count from the MPF TIFF header: after FF E2, the length and "MPF\0"
        int tiffHeaderPos = insertAt + xmpSegment.Length + 8;
        var mpfSegment = MpfSegment(primaryLength, gainFile.Length, primaryLength - tiffHeaderPos);

        using var fs = File.Create(path);
        fs.Write(primaryJpeg, 0, insertAt);
        fs.Write(xmpSegment);
        fs.Write(mpfSegment);
        fs.Write(primaryJpeg, insertAt, primaryJpeg.Length - insertAt);
        fs.Write(gainFile);
    }

    private static string PrimaryXmp(int gainMapLength) => $"""
        <x:xmpmeta xmlns:x="adobe:ns:meta/" x:xmptk="Adobe XMP Core 5.1.2">
          <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
            <rdf:Description rdf:about=""
                xmlns:Container="http://ns.google.com/photos/1.0/container/"
                xmlns:Item="http://ns.google.com/photos/1.0/container/item/"
                xmlns:hdrgm="http://ns.adobe.com/hdr-gain-map/1.0/"
                hdrgm:Version="1.0">
              <Container:Directory>
                <rdf:Seq>
                  <rdf:li rdf:parseType="Resource">
                    <Container:Item Item:Semantic="Primary" Item:Mime="image/jpeg"/>
                  </rdf:li>
                  <rdf:li rdf:parseType="Resource">
                    <Container:Item Item:Semantic="GainMap" Item:Mime="image/jpeg" Item:Length="{gainMapLength}"/>
                  </rdf:li>
                </rdf:Seq>
              </Container:Directory>
            </rdf:Description>
          </rdf:RDF>
        </x:xmpmeta>
        """;

    private static string GainMapXmp(double min, double max, double capacityMax) => $"""
        <x:xmpmeta xmlns:x="adobe:ns:meta/" x:xmptk="Adobe XMP Core 5.1.2">
          <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
            <rdf:Description rdf:about=""
                xmlns:hdrgm="http://ns.adobe.com/hdr-gain-map/1.0/"
                hdrgm:Version="1.0"
                hdrgm:GainMapMin="{F(min)}"
                hdrgm:GainMapMax="{F(max)}"
                hdrgm:Gamma="1"
                hdrgm:OffsetSDR="{F(Offset)}"
                hdrgm:OffsetHDR="{F(Offset)}"
                hdrgm:HDRCapacityMin="0"
                hdrgm:HDRCapacityMax="{F(capacityMax)}"
                hdrgm:BaseRenditionIsHDR="False"/>
          </rdf:RDF>
        </x:xmpmeta>
        """;

    private static string F(double v) => v.ToString("0.######", Inv);

    private static byte[] EncodeJpeg(BitmapSource src, int quality)
    {
        var enc = new JpegBitmapEncoder { QualityLevel = quality };
        enc.Frames.Add(BitmapFrame.Create(src));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    /// <summary>APP1 segment holding an XMP packet.</summary>
    private static byte[] App1(string xmp)
    {
        var payload = Encoding.UTF8.GetBytes(XmpHeader + xmp);
        if (payload.Length > 65533) throw new InvalidOperationException("XMP packet is too large for one JPEG segment.");
        var seg = new byte[4 + payload.Length];
        seg[0] = 0xFF; seg[1] = 0xE1;
        BinaryPrimitives.WriteUInt16BigEndian(seg.AsSpan(2), (ushort)(2 + payload.Length));
        payload.CopyTo(seg, 4);
        return seg;
    }

    /// <summary>
    /// APP2 Multi-Picture Format index (CIPA DC-007), big-endian: MPFVersion, NumberOfImages = 2 and two MP entries
    /// (the primary image at offset 0, then the gain map).
    /// </summary>
    private static byte[] MpfSegment(int primaryLength, int gainMapLength, int gainMapOffset)
    {
        var s = new byte[MpfSegmentLength];
        var span = s.AsSpan();
        s[0] = 0xFF; s[1] = 0xE2;
        BinaryPrimitives.WriteUInt16BigEndian(span[2..], MpfSegmentLength - 2);
        "MPF\0"u8.CopyTo(span[4..]);

        var t = span[8..];                       // TIFF header; every offset below is relative to it
        t[0] = (byte)'M'; t[1] = (byte)'M';
        BinaryPrimitives.WriteUInt16BigEndian(t[2..], 0x2A);
        BinaryPrimitives.WriteUInt32BigEndian(t[4..], 8);

        var ifd = t[8..];
        BinaryPrimitives.WriteUInt16BigEndian(ifd, 3);
        IfdEntry(ifd[2..], 0xB000, 7, 4, 0); "0100"u8.CopyTo(ifd[10..]);   // MPFVersion, inline
        IfdEntry(ifd[14..], 0xB001, 4, 1, 2);                              // NumberOfImages
        IfdEntry(ifd[26..], 0xB002, 7, 32, 50);                            // MPEntry -> t + 50
        BinaryPrimitives.WriteUInt32BigEndian(ifd[38..], 0);               // no next IFD

        var e = t[50..];
        BinaryPrimitives.WriteUInt32BigEndian(e, 0x030000);                // JPEG, baseline primary image
        BinaryPrimitives.WriteUInt32BigEndian(e[4..], (uint)primaryLength);
        BinaryPrimitives.WriteUInt32BigEndian(e[8..], 0);
        BinaryPrimitives.WriteUInt32BigEndian(e[16..], 0);                 // JPEG, undefined type (gain map)
        BinaryPrimitives.WriteUInt32BigEndian(e[20..], (uint)gainMapLength);
        BinaryPrimitives.WriteUInt32BigEndian(e[24..], (uint)gainMapOffset);
        return s;
    }

    private static void IfdEntry(Span<byte> e, ushort tag, ushort type, uint count, uint value)
    {
        BinaryPrimitives.WriteUInt16BigEndian(e, tag);
        BinaryPrimitives.WriteUInt16BigEndian(e[2..], type);
        BinaryPrimitives.WriteUInt32BigEndian(e[4..], count);
        BinaryPrimitives.WriteUInt32BigEndian(e[8..], value);
    }

    /// <summary>Where new APPn segments go: after SOI, and after a JFIF APP0 (which must come first) if there is one.</summary>
    private static int AfterApp0(byte[] jpeg)
    {
        if (jpeg.Length < 4 || jpeg[0] != 0xFF || jpeg[1] != 0xD8) throw new InvalidDataException("Not a JPEG.");
        if (jpeg[2] == 0xFF && jpeg[3] == 0xE0) return 4 + BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(4));
        return 2;
    }

    private static byte[] InsertAfterApp0(byte[] jpeg, byte[] segment)
    {
        int at = AfterApp0(jpeg);
        var result = new byte[jpeg.Length + segment.Length];
        jpeg.AsSpan(0, at).CopyTo(result);
        segment.CopyTo(result, at);
        jpeg.AsSpan(at).CopyTo(result.AsSpan(at + segment.Length));
        return result;
    }

    // ================================================================== read

    /// <summary>
    /// Rebuilds the full HDR rendition of an Ultra HDR / gain-map JPEG, or returns null for an ordinary JPEG.
    /// </summary>
    /// <param name="sdrWhiteNits">Brightness given to the base image's white.</param>
    public static HdrImage? TryLoad(byte[] data, double sdrWhiteNits, string name)
    {
        if (data.Length < 4 || data[0] != 0xFF || data[1] != 0xD8) return null;
        if (FindGainMap(data) is not (int start, int length)) return null;
        var gainMap = data.AsSpan(start, length);

        string? xmp = null;
        foreach (var (marker, pos, len) in Segments(gainMap))
            if (marker == 0xE1 && StartsWith(gainMap.Slice(pos, len), XmpHeader))
                xmp = Encoding.UTF8.GetString(gainMap.Slice(pos + XmpHeader.Length, len - XmpHeader.Length));
        if (xmp == null || !xmp.Contains("hdr-gain-map")) return null;   // e.g. an ISO 21496-1-only file
        if (Regex.IsMatch(xmp, @"BaseRenditionIsHDR\s*=\s*""True""|<hdrgm:BaseRenditionIsHDR>\s*True", RegexOptions.IgnoreCase)) return null;

        double[] gMin = Param(xmp, "GainMapMin", 0), gMax = Param(xmp, "GainMapMax", 1), gamma = Param(xmp, "Gamma", 1);
        double[] offSdr = Param(xmp, "OffsetSDR", Offset), offHdr = Param(xmp, "OffsetHDR", Offset);

        var (sdr, w, h) = DecodeBgra(data);
        var (gm, gw, gh) = DecodeBgra(gainMap.ToArray());

        // Gain map byte -> log2 gain, per channel (r, g, b). Grey maps decode with all three channels equal.
        var logLut = new float[3][];
        for (int c = 0; c < 3; c++)
        {
            logLut[c] = new float[256];
            for (int v = 0; v < 256; v++)
                logLut[c][v] = (float)(gMin[c] + (gMax[c] - gMin[c]) * Math.Pow(v / 255.0, 1 / gamma[c]));
        }

        float toScRgb = (float)(sdrWhiteNits / 80.0);
        float sx = (float)gw / w, sy = (float)gh / h;
        var px = new ushort[(long)w * h * 4];
        ushort one = BitConverter.HalfToUInt16Bits((Half)1f);
        Parallel.For(0, h, y =>
        {
            // Bilinear sample of the (possibly smaller) gain map
            float fy = Math.Clamp((y + 0.5f) * sy - 0.5f, 0, gh - 1);
            int y0 = (int)fy, y1 = Math.Min(y0 + 1, gh - 1);
            float ty = fy - y0;
            for (int x = 0; x < w; x++)
            {
                float fx = Math.Clamp((x + 0.5f) * sx - 0.5f, 0, gw - 1);
                int x0 = (int)fx, x1 = Math.Min(x0 + 1, gw - 1);
                float tx = fx - x0;
                int a = (y0 * gw + x0) * 4, b = (y0 * gw + x1) * 4, cc = (y1 * gw + x0) * 4, d = (y1 * gw + x1) * 4;
                int s = (y * w + x) * 4;
                for (int c = 0; c < 3; c++)
                {
                    int bi = 2 - c;   // BGRA byte for channel c
                    var lut = logLut[c];
                    float top = lut[gm[a + bi]] + (lut[gm[b + bi]] - lut[gm[a + bi]]) * tx;
                    float bottom = lut[gm[cc + bi]] + (lut[gm[d + bi]] - lut[gm[cc + bi]]) * tx;
                    float logGain = top + (bottom - top) * ty;
                    float lin = SrgbToLinear[sdr[s + bi]];
                    float hdr = (lin + (float)offSdr[c]) * float.Exp2(logGain) - (float)offHdr[c];
                    px[s + c] = BitConverter.HalfToUInt16Bits((Half)(hdr * toScRgb));
                }
                px[s + 3] = one;
            }
        });
        return new HdrImage(w, h, px, sdrWhiteNits, fromHdrDisplay: true, name);
    }

    /// <summary>Start and length of the gain map JPEG: from the MPF index, else from the XMP container directory.</summary>
    private static (int, int)? FindGainMap(byte[] data)
    {
        string? xmp = null;
        foreach (var (marker, pos, len) in Segments(data))
        {
            var payload = data.AsSpan(pos, len);
            if (marker == 0xE2 && StartsWith(payload, "MPF\0") && MpfSecondImage(data, pos + 4, len - 4) is (int, int) found)
                return found;
            if (marker == 0xE1 && StartsWith(payload, XmpHeader))
                xmp = Encoding.UTF8.GetString(payload[XmpHeader.Length..]);
        }

        if (xmp == null) return null;
        var item = Regex.Match(xmp, @"<Container:Item\b[^>]*Semantic=""GainMap""[^>]*>");
        var length = item.Success ? Regex.Match(item.Value, @"Item:Length=""(\d+)""") : Match.Empty;
        if (!length.Success || !int.TryParse(length.Groups[1].Value, out int l) || l <= 4 || l >= data.Length) return null;
        int start = data.Length - l;
        return data[start] == 0xFF && data[start + 1] == 0xD8 ? (start, l) : null;
    }

    private static (int, int)? MpfSecondImage(byte[] data, int tiff, int length)
    {
        try
        {
            var t = data.AsSpan(tiff, length);
            bool little = t[0] == 'I';
            uint U32(ReadOnlySpan<byte> s) => little ? BinaryPrimitives.ReadUInt32LittleEndian(s) : BinaryPrimitives.ReadUInt32BigEndian(s);
            ushort U16(ReadOnlySpan<byte> s) => little ? BinaryPrimitives.ReadUInt16LittleEndian(s) : BinaryPrimitives.ReadUInt16BigEndian(s);

            int ifd = (int)U32(t[4..]);
            int count = U16(t[ifd..]);
            for (int k = 0; k < count; k++)
            {
                var e = t[(ifd + 2 + k * 12)..];
                if (U16(e) != 0xB002) continue;
                int entries = (int)U32(e[4..]) / 16, at = (int)U32(e[8..]);
                for (int n = 1; n < entries; n++)
                {
                    var me = t[(at + n * 16)..];
                    int size = (int)U32(me[4..]), offset = (int)U32(me[8..]);
                    int start = tiff + offset;
                    if (offset > 0 && size > 4 && start + size <= data.Length && data[start] == 0xFF && data[start + 1] == 0xD8)
                        return (start, size);
                }
            }
        }
        catch (ArgumentOutOfRangeException) { }   // malformed index: fall back to the XMP directory
        return null;
    }

    /// <summary>The marker segments before the scan data: (marker, payload start, payload length).</summary>
    private static List<(byte Marker, int Pos, int Len)> Segments(ReadOnlySpan<byte> jpeg)
    {
        var list = new List<(byte, int, int)>();
        int i = 2;
        while (i + 4 <= jpeg.Length && jpeg[i] == 0xFF)
        {
            byte marker = jpeg[i + 1];
            if (marker == 0xFF) { i++; continue; }       // fill byte
            if (marker is 0xDA or 0xD9) break;           // start of scan / end of image
            int len = BinaryPrimitives.ReadUInt16BigEndian(jpeg[(i + 2)..]);
            if (len < 2 || i + 2 + len > jpeg.Length) break;
            list.Add((marker, i + 4, len - 2));
            i += 2 + len;
        }
        return list;
    }

    private static bool StartsWith(ReadOnlySpan<byte> data, string ascii) =>
        data.Length >= ascii.Length && data[..ascii.Length].SequenceEqual(Encoding.ASCII.GetBytes(ascii));

    /// <summary>hdrgm values come as attributes, as elements, or (multi-channel) as an rdf:Seq of three.</summary>
    private static double[] Param(string xmp, string name, double fallback)
    {
        var attr = Regex.Match(xmp, $@"hdrgm:{name}\s*=\s*""([^""]*)""");
        if (attr.Success && TryParse(attr.Groups[1].Value, out double a)) return [a, a, a];

        var element = Regex.Match(xmp, $@"<hdrgm:{name}>(.*?)</hdrgm:{name}>", RegexOptions.Singleline);
        if (element.Success)
        {
            var items = Regex.Matches(element.Groups[1].Value, @"<rdf:li>\s*([^<]*?)\s*</rdf:li>");
            if (items.Count >= 3 && TryParse(items[0].Groups[1].Value, out double r) &&
                TryParse(items[1].Groups[1].Value, out double g) && TryParse(items[2].Groups[1].Value, out double b))
                return [r, g, b];
            if (TryParse(element.Groups[1].Value.Trim(), out double v)) return [v, v, v];
        }
        return [fallback, fallback, fallback];
    }

    private static bool TryParse(string s, out double v) => double.TryParse(s, NumberStyles.Float, Inv, out v);

    private static (byte[] Bgra, int W, int H) DecodeBgra(byte[] jpeg)
    {
        using var ms = new MemoryStream(jpeg);
        var dec = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var src = new FormatConvertedBitmap(dec.Frames[0], PixelFormats.Bgra32, null, 0);
        int w = src.PixelWidth, h = src.PixelHeight;
        var px = new byte[w * h * 4];
        src.CopyPixels(px, w * 4, 0);
        return (px, w, h);
    }

    private static float[] BuildSrgbToLinear()
    {
        var t = new float[256];
        for (int i = 0; i < 256; i++)
        {
            double v = i / 255.0;
            t[i] = (float)(v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4));
        }
        return t;
    }
}
