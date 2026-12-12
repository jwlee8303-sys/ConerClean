using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ConerClean.Core.Gif;
using ConerClean.Core.Imaging;
using ConerClean.Core.Naming;

namespace ConerClean.IO;

/// <summary>WIC 기반 단일 이미지/애니메이션 GIF 읽기 및 알파 보존/GIF89a 저장.</summary>
internal static class ImageIo
{
    public sealed class LoadedMedia
    {
        public LoadedMedia(
            List<PixelBuffer> frames,
            bool isGif,
            bool hasAlpha,
            double dpiX,
            double dpiY,
            ushort loopCount,
            int[] frameDelaysCs)
        {
            Frames = frames;
            IsGif = isGif;
            HasAlpha = hasAlpha;
            DpiX = dpiX;
            DpiY = dpiY;
            LoopCount = loopCount;
            FrameDelaysCs = frameDelaysCs;
        }

        public List<PixelBuffer> Frames { get; }
        public bool IsGif { get; }
        public bool IsAnimated => Frames.Count > 1;
        public bool HasAlpha { get; }
        public double DpiX { get; }
        public double DpiY { get; }
        public ushort LoopCount { get; }
        public int[] FrameDelaysCs { get; }

        public int Width => Frames[0].Width;
        public int Height => Frames[0].Height;
    }

    public static LoadedMedia Load(string path)
    {
        using var stream = File.OpenRead(path);
        var decoder = BitmapDecoder.Create(
            stream,
            BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile,
            BitmapCacheOption.OnLoad);

        bool isGif = decoder is GifBitmapDecoder || OutputNamer.IsGif(path);
        if (isGif)
            return LoadGif(decoder);

        var frame = decoder.Frames[0];
        var pixels = FrameToBgra32(frame);
        bool hasAlpha = FrameHasAlphaFormat(frame) || pixels.HasAnyTransparency();

        return new LoadedMedia(
            [pixels],
            isGif: false,
            hasAlpha: hasAlpha,
            dpiX: frame.DpiX > 0 ? frame.DpiX : 96,
            dpiY: frame.DpiY > 0 ? frame.DpiY : 96,
            loopCount: 0,
            frameDelaysCs: [10]);
    }

    private static LoadedMedia LoadGif(BitmapDecoder decoder)
    {
        var first = decoder.Frames[0];
        int canvasW = first.PixelWidth;
        int canvasH = first.PixelHeight;
        ushort loopCount = 0;

        if (decoder.Metadata is BitmapMetadata globalMeta)
        {
            if (TryGetQuery<ushort>(globalMeta, "/logscrdesc/Width", out var lw) && lw > 0)
                canvasW = lw;
            if (TryGetQuery<ushort>(globalMeta, "/logscrdesc/Height", out var lh) && lh > 0)
                canvasH = lh;
            loopCount = ReadNetscapeLoopCount(globalMeta);
        }

        var rawFrames = new List<GifRawFrame>(decoder.Frames.Count);
        foreach (var frame in decoder.Frames)
        {
            int left = 0, top = 0, delay = 10, disposal = 1;
            if (frame.Metadata is BitmapMetadata meta)
            {
                if (TryGetQuery<ushort>(meta, "/imgdesc/Left", out var l)) left = l;
                if (TryGetQuery<ushort>(meta, "/imgdesc/Top", out var t)) top = t;
                if (TryGetQuery<ushort>(meta, "/grctlext/Delay", out var d)) delay = d;
                if (TryGetQuery<byte>(meta, "/grctlext/Disposal", out var disp)) disposal = disp;
            }
            if (delay <= 0) delay = 10;

            var px = FrameToBgra32(frame);
            rawFrames.Add(new GifRawFrame(px, left, top, delay, disposal));
        }

        var doc = GifCanvasCompositor.Composite(canvasW, canvasH, loopCount, rawFrames);
        var frames = doc.Frames.Select(f => f.Pixels).ToList();
        var delays = doc.Frames.Select(f => f.DelayCs).ToArray();
        bool hasAlpha = frames.Any(f => f.HasAnyTransparency());

        return new LoadedMedia(
            frames,
            isGif: true,
            hasAlpha: hasAlpha,
            dpiX: 96,
            dpiY: 96,
            loopCount: doc.LoopCount,
            frameDelaysCs: delays);
    }

    private const int ErrorFileExists = unchecked((int)0x80070050);

    public static bool IsFileExists(IOException ex) => ex.HResult == ErrorFileExists;

    public static void Save(LoadedMedia media, string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        byte[] encodedBytes;

        if (ext == ".gif")
        {
            var compositeFrames = new List<GifCompositeFrame>(media.Frames.Count);
            for (int i = 0; i < media.Frames.Count; i++)
            {
                int delay = i < media.FrameDelaysCs.Length ? media.FrameDelaysCs[i] : 10;
                compositeFrames.Add(new GifCompositeFrame(media.Frames[i], delay));
            }
            var doc = new GifDocument(media.Width, media.Height, media.LoopCount, compositeFrames);
            encodedBytes = GifEncoder.Encode(doc);
        }
        else
        {
            var px = media.Frames[0];
            BitmapSource source = BitmapSource.Create(
                px.Width, px.Height, media.DpiX, media.DpiY, PixelFormats.Bgra32, null, px.Data, px.Stride);

            BitmapEncoder encoder = ext switch
            {
                ".png" => new PngBitmapEncoder(),
                ".jpg" or ".jpeg" => new JpegBitmapEncoder { QualityLevel = 95 },
                ".bmp" => new BmpBitmapEncoder(),
                _ => throw new NotSupportedException($"저장할 수 없는 형식입니다: {ext}"),
            };

            bool keepAlpha = encoder is PngBitmapEncoder && (media.HasAlpha || px.HasAnyTransparency());
            if (!keepAlpha)
                source = new FormatConvertedBitmap(source, PixelFormats.Bgr24, null, 0);

            encoder.Frames.Add(BitmapFrame.Create(source));
            using var ms = new MemoryStream();
            encoder.Save(ms);
            encodedBytes = ms.ToArray();
        }

        var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        try
        {
            using (stream)
                stream.Write(encodedBytes, 0, encodedBytes.Length);
        }
        catch
        {
            TryDelete(path);
            throw;
        }
    }

    /// <summary>PixelBuffer를 UI 미리보기용 체커보드 합성 BitmapSource로 변환한다.</summary>
    public static BitmapSource ToPreviewBitmap(PixelBuffer px, bool withCheckerboard = true)
    {
        if (!withCheckerboard)
        {
            var raw = BitmapSource.Create(px.Width, px.Height, 96, 96, PixelFormats.Bgra32, null, px.Data, px.Stride);
            raw.Freeze();
            return raw;
        }

        var dst = new byte[px.Width * px.Height * 4];
        var src = px.Data;
        for (int y = 0; y < px.Height; y++)
        {
            int sRow = y * px.Stride;
            int dRow = y * px.Width * 4;
            for (int x = 0; x < px.Width; x++)
            {
                int so = sRow + x * 4;
                int doff = dRow + x * 4;
                float a = src[so + 3] * (1f / 255f);
                byte bg = (((x >> 3) + (y >> 3)) & 1) == 0 ? (byte)215 : (byte)185;
                dst[doff]     = (byte)Math.Clamp(MathF.Round(src[so]     * a + bg * (1f - a)), 0f, 255f);
                dst[doff + 1] = (byte)Math.Clamp(MathF.Round(src[so + 1] * a + bg * (1f - a)), 0f, 255f);
                dst[doff + 2] = (byte)Math.Clamp(MathF.Round(src[so + 2] * a + bg * (1f - a)), 0f, 255f);
                dst[doff + 3] = 255;
            }
        }
        var bmp = BitmapSource.Create(px.Width, px.Height, 96, 96, PixelFormats.Bgra32, null, dst, px.Width * 4);
        bmp.Freeze();
        return bmp;
    }

    private static PixelBuffer FrameToBgra32(BitmapFrame frame)
    {
        var converted = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        int width = converted.PixelWidth;
        int height = converted.PixelHeight;
        int stride = width * 4;
        var data = new byte[stride * height];
        converted.CopyPixels(data, stride, 0);
        return new PixelBuffer(width, height, stride, data);
    }

    private static bool FrameHasAlphaFormat(BitmapFrame frame) =>
        frame.Format == PixelFormats.Bgra32
        || frame.Format == PixelFormats.Pbgra32
        || frame.Format == PixelFormats.Rgba64
        || frame.Format == PixelFormats.Prgba64
        || frame.Format == PixelFormats.Rgba128Float
        || frame.Format == PixelFormats.Prgba128Float
        || (frame.Palette?.Colors.Any(c => c.A < 255) ?? false);

    private static ushort ReadNetscapeLoopCount(BitmapMetadata globalMeta)
    {
        // /appext 또는 /[1]appext 등 여러 Application Extension 중 NETSCAPE2.0 탐색
        string[] prefixes = ["/appext", "/[1]appext", "/[2]appext", "/[3]appext"];
        foreach (var p in prefixes)
        {
            if (TryGetQuery<byte[]>(globalMeta, $"{p}/Application", out var app)
                && app.Length >= 11
                && System.Text.Encoding.ASCII.GetString(app, 0, 11) == "NETSCAPE2.0"
                && TryGetQuery<byte[]>(globalMeta, $"{p}/Data", out var data)
                && data.Length >= 4
                && data[1] == 1)
            {
                return (ushort)(data[2] | (data[3] << 8));
            }
        }
        return 0;
    }

    private static bool TryGetQuery<T>(BitmapMetadata meta, string query, out T value)
    {
        try
        {
            if (meta.ContainsQuery(query) && meta.GetQuery(query) is T typed)
            {
                value = typed;
                return true;
            }
        }
        catch
        {
        }
        value = default!;
        return false;
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
