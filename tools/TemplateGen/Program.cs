// 개발 전용: 실측 샘플에서 정규화 워터마크 형태 템플릿(S ∈ [0,1], float32 LE)을 추출한다.
//
// 사용법:
//   TemplateGen -o <출력.bin> --mode alpha --size 48 --margin 96 [--floor 2] <투명PNG...>
//   TemplateGen -o <출력.bin> --mode black --size 96 --margin 64 [--floor 3] <검은배경PNG...>

using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ConerClean.Core.Imaging;
using ConerClean.Core.Templates;

string? output = null;
string mode = "alpha";
int size = 48;
int margin = 96;
int floor = 2;
var inputs = new List<string>();

for (int i = 0; i < args.Length; i++)
{
    string a = args[i];
    if (a.StartsWith('-'))
    {
        if (i + 1 >= args.Length) return Fail($"{a} 값이 없습니다.");
        string v = args[++i];
        switch (a)
        {
            case "-o": output = v; break;
            case "--mode": mode = v.ToLowerInvariant(); break;
            case "--size": if (!int.TryParse(v, out size)) return Fail("잘못된 --size"); break;
            case "--margin": if (!int.TryParse(v, out margin)) return Fail("잘못된 --margin"); break;
            case "--floor": if (!int.TryParse(v, out floor)) return Fail("잘못된 --floor"); break;
            default: return Fail($"알 수 없는 옵션: {a}");
        }
    }
    else
    {
        inputs.Add(a);
    }
}

if (output is null || inputs.Count == 0)
    return Fail("출력 경로(-o)와 입력 이미지가 필요합니다.");

var sum = new double[size * size];

foreach (var input in inputs)
{
    var img = Load(input);
    int x0 = img.Width - margin - size;
    int y0 = img.Height - margin - size;
    if (x0 < 0 || y0 < 0 || x0 + size > img.Width || y0 + size > img.Height)
        return Fail($"{input}: 영역 ({x0},{y0},{size})이 이미지 밖입니다.");

    double maxVal = 0;
    var patch = new double[size * size];
    for (int y = 0; y < size; y++)
    {
        for (int x = 0; x < size; x++)
        {
            int o = img.OffsetOf(x0 + x, y0 + y);
            int raw = mode == "alpha"
                ? img.Data[o + 3]
                : Math.Max(img.Data[o], Math.Max(img.Data[o + 1], img.Data[o + 2]));
            if (raw <= floor) raw = 0;
            patch[y * size + x] = raw;
            if (raw > maxVal) maxVal = raw;
        }
    }

    if (maxVal <= 0)
        return Fail($"{input}: 신호를 찾지 못했습니다.");

    for (int i = 0; i < patch.Length; i++)
        sum[i] += patch[i] / maxVal;

    Console.WriteLine($"{Path.GetFileName(input)}: {img.Width}x{img.Height}, pos=({x0},{y0}), size={size}, maxRaw={maxVal:F0} (alpha≈{maxVal / 255.0:F3})");
}

var norm = new float[size * size];
float maxAvg = 0;
for (int i = 0; i < norm.Length; i++)
{
    norm[i] = (float)(sum[i] / inputs.Count);
    if (norm[i] > maxAvg) maxAvg = norm[i];
}
if (maxAvg > 0)
{
    for (int i = 0; i < norm.Length; i++)
    {
        float v = norm[i] / maxAvg;
        norm[i] = v < 0.01f ? 0f : Math.Clamp(v, 0f, 1f);
    }
}

string? dir = Path.GetDirectoryName(output);
if (!string.IsNullOrEmpty(dir))
    Directory.CreateDirectory(dir);

var template = new ShapeTemplate(size, norm);
File.WriteAllBytes(output, template.ToBytes());
int nonZero = norm.Count(v => v > 0);
Console.WriteLine($"완료: {inputs.Count}장 평균, nonZero={nonZero}/{norm.Length} → {output}");
return 0;

static int Fail(string msg)
{
    Console.Error.WriteLine(msg);
    return 2;
}

static PixelBuffer Load(string path)
{
    using var fs = File.OpenRead(path);
    var frame = BitmapDecoder.Create(
        fs,
        BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile,
        BitmapCacheOption.OnLoad).Frames[0];
    var conv = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
    int stride = conv.PixelWidth * 4;
    var data = new byte[stride * conv.PixelHeight];
    conv.CopyPixels(data, stride, 0);
    return new PixelBuffer(conv.PixelWidth, conv.PixelHeight, stride, data);
}
