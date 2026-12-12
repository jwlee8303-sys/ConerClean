// 개발 전용: 자체 기하학 디자인 앱 아이콘(app.ico, 16/32/48/256px PNG 내장) 생성.
// 제3자 상표·로고를 사용하지 않는 단순 지우개 + 클린 코너 모티프.

using System.Buffers.Binary;
using System.IO.Compression;

if (args.Length != 1)
{
    Console.Error.WriteLine("사용법: IconGen <출력.ico>");
    return 2;
}

int[] sizes = [16, 32, 48, 256];
var pngs = sizes.Select(RenderIconPng).ToArray();

using var ms = new MemoryStream();
using var bw = new BinaryWriter(ms);

// ICO Header
bw.Write((ushort)0);
bw.Write((ushort)1);
bw.Write((ushort)sizes.Length);

int offset = 6 + sizes.Length * 16;
for (int i = 0; i < sizes.Length; i++)
{
    byte dim = sizes[i] >= 256 ? (byte)0 : (byte)sizes[i];
    bw.Write(dim);
    bw.Write(dim);
    bw.Write((byte)0);
    bw.Write((byte)0);
    bw.Write((ushort)1);
    bw.Write((ushort)32);
    bw.Write((uint)pngs[i].Length);
    bw.Write((uint)offset);
    offset += pngs[i].Length;
}

foreach (var p in pngs)
    bw.Write(p);

bw.Flush();
string? dir = Path.GetDirectoryName(args[0]);
if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
File.WriteAllBytes(args[0], ms.ToArray());
Console.WriteLine($"아이콘 생성 완료: {args[0]} ({ms.Length} bytes)");
return 0;

static byte[] RenderIconPng(int size)
{
    var rgba = new byte[size * size * 4];
    float r = size * 0.18f;
    float margin = size * 0.08f;

    for (int y = 0; y < size; y++)
    {
        for (int x = 0; x < size; x++)
        {
            // 둥근 사각형 프레임 (딥 슬레이트 블루 배경)
            float dx = Math.Max(0, Math.Max(margin + r - x, x - (size - 1 - margin - r)));
            float dy = Math.Max(0, Math.Max(margin + r - y, y - (size - 1 - margin - r)));
            float dist = MathF.Sqrt(dx * dx + dy * dy) - r;
            float cov = Math.Clamp(0.5f - dist, 0f, 1f);
            if (cov <= 0f) continue;

            float nx = (float)x / size;
            float ny = (float)y / size;

            // 우측 하단 클린 코너 (체커보드 투명 느낌 강조)
            bool inCorner = nx > 0.52f && ny > 0.52f;
            byte cr, cg, cb;
            if (inCorner)
            {
                bool chk = (((int)(nx * 8) + (int)(ny * 8)) & 1) == 0;
                cr = cg = cb = chk ? (byte)242 : (byte)208;
            }
            else
            {
                // 부드러운 그라데이션 (슬레이트 → 틸 블루)
                cr = (byte)(30 + 18 * nx);
                cg = (byte)(58 + 56 * ny);
                cb = (byte)(110 + 75 * (nx + ny) * 0.5f);
            }

            // 대각선 지우개 바(중앙→우측 하단 방향)
            float rx = (nx - 0.46f) * 0.707f + (ny - 0.46f) * 0.707f;
            float ry = -(nx - 0.46f) * 0.707f + (ny - 0.46f) * 0.707f;
            if (MathF.Abs(rx) < 0.22f && MathF.Abs(ry) < 0.10f)
            {
                if (rx > 0.04f) { cr = 248; cg = 250; cb = 252; } // 흰 지우개 팁
                else { cr = 244; cg = 114; cb = 148; }            // 코랄 핑크 바디
            }

            int o = (y * size + x) * 4;
            rgba[o] = cr;
            rgba[o + 1] = cg;
            rgba[o + 2] = cb;
            rgba[o + 3] = (byte)Math.Clamp(MathF.Round(cov * 255f), 0f, 255f);
        }
    }

    return EncodePngRgba(size, size, rgba);
}

static byte[] EncodePngRgba(int w, int h, byte[] rgba)
{
    using var ms = new MemoryStream();
    ms.Write([137, 80, 78, 71, 13, 10, 26, 10]);

    var ihdr = new byte[13];
    BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), w);
    BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), h);
    ihdr[8] = 8; // bit depth
    ihdr[9] = 6; // RGBA
    WriteChunk(ms, "IHDR"u8, ihdr);

    var raw = new byte[h * (1 + w * 4)];
    for (int y = 0; y < h; y++)
    {
        raw[y * (1 + w * 4)] = 0;
        Buffer.BlockCopy(rgba, y * w * 4, raw, y * (1 + w * 4) + 1, w * 4);
    }

    using var zms = new MemoryStream();
    using (var zlib = new ZLibStream(zms, CompressionLevel.Optimal, leaveOpen: true))
        zlib.Write(raw, 0, raw.Length);
    WriteChunk(ms, "IDAT"u8, zms.ToArray());
    WriteChunk(ms, "IEND"u8, []);
    return ms.ToArray();
}

static void WriteChunk(Stream s, ReadOnlySpan<byte> type, byte[] data)
{
    Span<byte> len = stackalloc byte[4];
    BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
    s.Write(len);
    s.Write(type);
    s.Write(data);

    uint crc = 0xFFFFFFFFu;
    foreach (byte b in type) crc = UpdateCrc(crc, b);
    foreach (byte b in data) crc = UpdateCrc(crc, b);
    crc ^= 0xFFFFFFFFu;
    Span<byte> crcBytes = stackalloc byte[4];
    BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
    s.Write(crcBytes);
}

static uint UpdateCrc(uint crc, byte b)
{
    crc ^= b;
    for (int i = 0; i < 8; i++)
        crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : (crc >> 1);
    return crc;
}
