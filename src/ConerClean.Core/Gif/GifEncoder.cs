using ConerClean.Core.Imaging;

namespace ConerClean.Core.Gif;

/// <summary>
/// 외부 의존성 없는 순수 C# GIF89a 표준 인코더.
/// NETSCAPE2.0 반복 확장, 프레임 딜레이, 5-5-5 히스토그램 기반 Median Cut 256색 양자화,
/// 안전 Dirty-Rect 차분 최적화 및 표준 가변폭 LZW 압축을 지원한다.
/// </summary>
public static class GifEncoder
{
    public static byte[] Encode(GifDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (doc.Frames.Count == 0)
            throw new ArgumentException("GIF 프레임이 최소 1개 이상 필요합니다.", nameof(doc));

        using var ms = new MemoryStream(Math.Max(4096, doc.Width * doc.Height));
        using var bw = new BinaryWriter(ms);

        // 1. Header
        bw.Write("GIF89a"u8);

        // 2. Logical Screen Descriptor (Global Color Table 없음 — 각 프레임별 최적 Local Color Table 사용)
        bw.Write((ushort)doc.Width);
        bw.Write((ushort)doc.Height);
        bw.Write((byte)0x70); // GCT=0, ColorRes=7 (8bit), Sort=0, GCTSize=0
        bw.Write((byte)0);    // Background Color Index
        bw.Write((byte)0);    // Pixel Aspect Ratio

        // 3. NETSCAPE2.0 Application Extension (애니메이션인 경우)
        if (doc.Frames.Count > 1)
        {
            bw.Write((byte)0x21); // Extension Introducer
            bw.Write((byte)0xFF); // Application Extension Label
            bw.Write((byte)11);   // Block Size
            bw.Write("NETSCAPE2.0"u8);
            bw.Write((byte)3);    // Sub-block Size
            bw.Write((byte)1);    // Sub-block ID
            bw.Write(doc.LoopCount);
            bw.Write((byte)0);    // Terminator
        }

        // 이전 프레임 투명 여부 확인 (불투명→투명 전환이 있으면 Disposal=2 풀 프레임 사용)
        bool hasAnyAlpha = doc.Frames.Any(f => f.Pixels.HasAnyTransparency());

        PixelBuffer? prevCanvas = null;

        for (int i = 0; i < doc.Frames.Count; i++)
        {
            var frame = doc.Frames[i];
            var cur = frame.Pixels;

            int left = 0, top = 0, fw = doc.Width, fh = doc.Height;
            bool useDiff = !hasAnyAlpha && prevCanvas is not null;

            if (useDiff)
            {
                if (!FindDirtyRect(prevCanvas!, cur, out left, out top, out fw, out fh))
                {
                    // 완전히 동일한 프레임이면 1x1 투명 픽셀만 기록
                    left = 0; top = 0; fw = 1; fh = 1;
                }
            }

            bool reserveTransparent = hasAnyAlpha || useDiff;
            int maxColors = reserveTransparent ? 255 : 256;
            const int transIndex = 255;

            var palette = QuantizeMedianCut(cur, prevCanvas, useDiff, left, top, fw, fh, maxColors);
            var indices = MapPixelsToIndices(cur, prevCanvas, useDiff, left, top, fw, fh, palette, reserveTransparent, transIndex);

            // Graphic Control Extension
            int disposal = hasAnyAlpha ? 2 : 1;
            byte packedGce = (byte)((disposal << 2) | (reserveTransparent ? 0x01 : 0x00));
            ushort delay = (ushort)Math.Clamp(frame.DelayCs, 0, ushort.MaxValue);

            bw.Write((byte)0x21);
            bw.Write((byte)0xF9);
            bw.Write((byte)4);
            bw.Write(packedGce);
            bw.Write(delay);
            bw.Write((byte)(reserveTransparent ? transIndex : 0));
            bw.Write((byte)0);

            // Image Descriptor (Local Color Table = 256색 → packed = 0x87)
            bw.Write((byte)0x2C);
            bw.Write((ushort)left);
            bw.Write((ushort)top);
            bw.Write((ushort)fw);
            bw.Write((ushort)fh);
            bw.Write((byte)0x87); // LCT=1, Interlace=0, Sort=0, Size=7 (2^(7+1)=256)

            // Local Color Table (256 * 3 = 768 bytes)
            for (int c = 0; c < 256; c++)
            {
                if (c < palette.Length)
                {
                    bw.Write(palette[c].R);
                    bw.Write(palette[c].G);
                    bw.Write(palette[c].B);
                }
                else
                {
                    bw.Write((byte)0);
                    bw.Write((byte)0);
                    bw.Write((byte)0);
                }
            }

            // Image Data (LZW minCodeSize = 8)
            WriteLzwImageData(bw, indices, minCodeSize: 8);

            prevCanvas = cur;
        }

        // 4. Trailer
        bw.Write((byte)0x3B);
        bw.Flush();
        return ms.ToArray();
    }

    private static bool FindDirtyRect(PixelBuffer prev, PixelBuffer cur, out int left, out int top, out int w, out int h)
    {
        int minX = cur.Width, maxX = -1, minY = cur.Height, maxY = -1;
        var pData = prev.Data;
        var cData = cur.Data;

        for (int y = 0; y < cur.Height; y++)
        {
            int pRow = y * prev.Stride;
            int cRow = y * cur.Stride;
            for (int x = 0; x < cur.Width; x++)
            {
                int po = pRow + x * 4;
                int co = cRow + x * 4;
                if (pData[po] != cData[co] || pData[po + 1] != cData[co + 1] || pData[po + 2] != cData[co + 2] || pData[po + 3] != cData[co + 3])
                {
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
        }

        if (maxX < minX)
        {
            left = top = w = h = 0;
            return false;
        }
        left = minX;
        top = minY;
        w = maxX - minX + 1;
        h = maxY - minY + 1;
        return true;
    }

    private readonly record struct Rgb(byte R, byte G, byte B);

    private sealed class ColorBox
    {
        public required List<int> Buckets;
        public required int[] Counts;
        public int MinR, MaxR, MinG, MaxG, MinB, MaxB;
        public long TotalPixels;

        public void RecomputeBounds()
        {
            MinR = MinG = MinB = 31;
            MaxR = MaxG = MaxB = 0;
            TotalPixels = 0;
            foreach (int b in Buckets)
            {
                int r = (b >> 10) & 31;
                int g = (b >> 5) & 31;
                int bl = b & 31;
                if (r < MinR) MinR = r; if (r > MaxR) MaxR = r;
                if (g < MinG) MinG = g; if (g > MaxG) MaxG = g;
                if (bl < MinB) MinB = bl; if (bl > MaxB) MaxB = bl;
                TotalPixels += Counts[b];
            }
        }

        public int LongestRange => Math.Max(MaxR - MinR, Math.Max(MaxG - MinG, MaxB - MinB));
    }

    private static Rgb[] QuantizeMedianCut(
        PixelBuffer cur,
        PixelBuffer? prev,
        bool useDiff,
        int left, int top, int fw, int fh,
        int maxColors)
    {
        // 5-5-5 히스토그램 + 각 버킷의 정확한 8비트 가중 합계
        var counts = new int[32768];
        var sumR = new long[32768];
        var sumG = new long[32768];
        var sumB = new long[32768];

        var cData = cur.Data;
        var pData = prev?.Data;

        for (int y = 0; y < fh; y++)
        {
            int gy = top + y;
            int cRow = gy * cur.Stride;
            int pRow = prev is not null ? gy * prev.Stride : 0;
            for (int x = 0; x < fw; x++)
            {
                int gx = left + x;
                int co = cRow + gx * 4;
                if (cData[co + 3] < 128) continue;

                if (useDiff && pData is not null)
                {
                    int po = pRow + gx * 4;
                    if (pData[po] == cData[co] && pData[po + 1] == cData[co + 1] && pData[po + 2] == cData[co + 2])
                        continue;
                }

                byte b = cData[co], g = cData[co + 1], r = cData[co + 2];
                int bucket = ((r >> 3) << 10) | ((g >> 3) << 5) | (b >> 3);
                counts[bucket]++;
                sumR[bucket] += r;
                sumG[bucket] += g;
                sumB[bucket] += b;
            }
        }

        var active = new List<int>(1024);
        for (int i = 0; i < 32768; i++)
            if (counts[i] > 0) active.Add(i);

        if (active.Count == 0)
            return [new Rgb(0, 0, 0)];

        if (active.Count <= maxColors)
        {
            var direct = new Rgb[active.Count];
            for (int i = 0; i < active.Count; i++)
            {
                int bk = active[i];
                int cnt = counts[bk];
                direct[i] = new Rgb((byte)(sumR[bk] / cnt), (byte)(sumG[bk] / cnt), (byte)(sumB[bk] / cnt));
            }
            return direct;
        }

        var root = new ColorBox { Buckets = active, Counts = counts };
        root.RecomputeBounds();
        var boxes = new List<ColorBox>(maxColors) { root };

        while (boxes.Count < maxColors)
        {
            // 분할 가능한 박스 중 (범위 * log(픽셀수))가 가장 큰 박스 선택
            int bestIdx = -1;
            double bestScore = -1;
            for (int i = 0; i < boxes.Count; i++)
            {
                var box = boxes[i];
                if (box.Buckets.Count <= 1 || box.LongestRange == 0) continue;
                double score = box.LongestRange * Math.Log(box.TotalPixels + 1.0);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestIdx = i;
                }
            }
            if (bestIdx < 0) break;

            var target = boxes[bestIdx];
            int rRange = target.MaxR - target.MinR;
            int gRange = target.MaxG - target.MinG;
            int bRange = target.MaxB - target.MinB;

            if (rRange >= gRange && rRange >= bRange)
                target.Buckets.Sort((a, b) => ((a >> 10) & 31).CompareTo((b >> 10) & 31));
            else if (gRange >= rRange && gRange >= bRange)
                target.Buckets.Sort((a, b) => ((a >> 5) & 31).CompareTo((b >> 5) & 31));
            else
                target.Buckets.Sort((a, b) => (a & 31).CompareTo(b & 31));

            long half = target.TotalPixels / 2;
            long acc = 0;
            int split = 1;
            for (int i = 0; i < target.Buckets.Count - 1; i++)
            {
                acc += counts[target.Buckets[i]];
                split = i + 1;
                if (acc >= half) break;
            }

            var leftBuckets = target.Buckets.GetRange(0, split);
            var rightBuckets = target.Buckets.GetRange(split, target.Buckets.Count - split);

            var leftBox = new ColorBox { Buckets = leftBuckets, Counts = counts };
            var rightBox = new ColorBox { Buckets = rightBuckets, Counts = counts };
            leftBox.RecomputeBounds();
            rightBox.RecomputeBounds();

            boxes[bestIdx] = leftBox;
            boxes.Add(rightBox);
        }

        var palette = new Rgb[boxes.Count];
        for (int i = 0; i < boxes.Count; i++)
        {
            long sr = 0, sg = 0, sb = 0, sc = 0;
            foreach (int bk in boxes[i].Buckets)
            {
                sr += sumR[bk];
                sg += sumG[bk];
                sb += sumB[bk];
                sc += counts[bk];
            }
            palette[i] = sc > 0
                ? new Rgb((byte)(sr / sc), (byte)(sg / sc), (byte)(sb / sc))
                : new Rgb(0, 0, 0);
        }

        return palette;
    }

    private static byte[] MapPixelsToIndices(
        PixelBuffer cur,
        PixelBuffer? prev,
        bool useDiff,
        int left, int top, int fw, int fh,
        Rgb[] palette,
        bool reserveTransparent,
        int transIndex)
    {
        var indices = new byte[fw * fh];
        var lut = new short[32768];
        Array.Fill(lut, (short)-1);

        var cData = cur.Data;
        var pData = prev?.Data;

        for (int y = 0; y < fh; y++)
        {
            int gy = top + y;
            int cRow = gy * cur.Stride;
            int pRow = prev is not null ? gy * prev.Stride : 0;
            int dstRow = y * fw;

            for (int x = 0; x < fw; x++)
            {
                int gx = left + x;
                int co = cRow + gx * 4;

                if (reserveTransparent && cData[co + 3] < 128)
                {
                    indices[dstRow + x] = (byte)transIndex;
                    continue;
                }

                if (useDiff && pData is not null)
                {
                    int po = pRow + gx * 4;
                    if (pData[po] == cData[co] && pData[po + 1] == cData[co + 1] && pData[po + 2] == cData[co + 2])
                    {
                        indices[dstRow + x] = (byte)transIndex;
                        continue;
                    }
                }

                byte b = cData[co], g = cData[co + 1], r = cData[co + 2];
                int bucket = ((r >> 3) << 10) | ((g >> 3) << 5) | (b >> 3);
                short mapped = lut[bucket];
                if (mapped < 0)
                {
                    int bestIdx = 0;
                    int bestDist = int.MaxValue;
                    for (int i = 0; i < palette.Length; i++)
                    {
                        int dr = r - palette[i].R;
                        int dg = g - palette[i].G;
                        int db = b - palette[i].B;
                        int d = dr * dr + dg * dg + db * db;
                        if (d < bestDist)
                        {
                            bestDist = d;
                            bestIdx = i;
                            if (d == 0) break;
                        }
                    }
                    mapped = (short)bestIdx;
                    lut[bucket] = mapped;
                }
                indices[dstRow + x] = (byte)mapped;
            }
        }

        return indices;
    }

    /// <summary>표준 GIF 가변폭 LZW 인코더 (해시 테이블 기반, GC 할당 최소화).</summary>
    private static void WriteLzwImageData(BinaryWriter bw, byte[] indices, int minCodeSize)
    {
        bw.Write((byte)minCodeSize);

        int clearCode = 1 << minCodeSize;
        int eoiCode = clearCode + 1;
        int nextCode = eoiCode + 1;
        int codeSize = minCodeSize + 1;
        int maxCodeForSize = 1 << codeSize;

        const int tableSize = 8192; // power of 2, > 4096*1.5 for fast open addressing
        const int tableMask = tableSize - 1;
        var keys = new int[tableSize];
        var vals = new short[tableSize];
        Array.Fill(keys, -1);

        var subBlock = new byte[255];
        int subLen = 0;
        uint bitBuf = 0;
        int bitCount = 0;

        void Emit(int code, int bits)
        {
            bitBuf |= (uint)code << bitCount;
            bitCount += bits;
            while (bitCount >= 8)
            {
                subBlock[subLen++] = (byte)(bitBuf & 0xFF);
                bitBuf >>= 8;
                bitCount -= 8;
                if (subLen == 255)
                {
                    bw.Write((byte)255);
                    bw.Write(subBlock, 0, 255);
                    subLen = 0;
                }
            }
        }

        Emit(clearCode, codeSize);

        if (indices.Length > 0)
        {
            int prefix = indices[0];
            for (int i = 1; i < indices.Length; i++)
            {
                byte k = indices[i];
                int key = (prefix << 8) | k;
                int slot = ((prefix * 31) ^ (k * 131)) & tableMask;
                int found = -1;

                while (keys[slot] != -1)
                {
                    if (keys[slot] == key)
                    {
                        found = vals[slot];
                        break;
                    }
                    slot = (slot + 1) & tableMask;
                }

                if (found >= 0)
                {
                    prefix = found;
                }
                else
                {
                    Emit(prefix, codeSize);

                    if (nextCode < 4096)
                    {
                        keys[slot] = key;
                        vals[slot] = (short)nextCode++;
                        if (nextCode > maxCodeForSize && codeSize < 12)
                        {
                            codeSize++;
                            maxCodeForSize = 1 << codeSize;
                        }
                    }
                    else
                    {
                        Emit(clearCode, codeSize);
                        Array.Fill(keys, -1);
                        nextCode = eoiCode + 1;
                        codeSize = minCodeSize + 1;
                        maxCodeForSize = 1 << codeSize;
                    }

                    prefix = k;
                }
            }

            Emit(prefix, codeSize);
        }

        Emit(eoiCode, codeSize);

        if (bitCount > 0)
            subBlock[subLen++] = (byte)(bitBuf & 0xFF);

        if (subLen > 0)
        {
            bw.Write((byte)subLen);
            bw.Write(subBlock, 0, subLen);
        }

        bw.Write((byte)0); // Block Terminator
    }
}
