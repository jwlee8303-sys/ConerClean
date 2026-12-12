using System.Buffers.Binary;
using ConerClean.Core.Imaging;

namespace ConerClean.Core.Templates;

/// <summary>
/// 정규화된 정사각형 워터마크 형태 템플릿 (S(x,y) ∈ [0, 1], 내부=1, 외부=0).
/// 불투명도 강도 k는 이미지별로 자동 추정하며, 템플릿은 순수 기하 형태와 안티앨리어싱 프로파일만 보유한다.
/// </summary>
public sealed class ShapeTemplate
{
    public ShapeTemplate(int size, float[] values)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size);
        ArgumentNullException.ThrowIfNull(values);
        if (values.Length != size * size)
            throw new ArgumentException($"값 개수는 {size * size}이어야 합니다.", nameof(values));

        Size = size;
        Values = new float[values.Length];

        double sum = 0;
        for (int i = 0; i < values.Length; i++)
        {
            float v = Math.Clamp(values[i], 0f, 1f);
            Values[i] = v;
            sum += v;
        }

        Mean = (float)(sum / values.Length);
        Centered = new float[values.Length];
        double varSum = 0;
        for (int i = 0; i < values.Length; i++)
        {
            float c = Values[i] - Mean;
            Centered[i] = c;
            varSum += c * c;
        }
        Variance = varSum;

        ImageMath.ComputeSobel(Values, size, size, out var gx, out var gy);
        GradX = gx;
        GradY = gy;

        double gradEnergy = 0;
        int edgeCount = 0;
        for (int i = 0; i < values.Length; i++)
        {
            float m2 = gx[i] * gx[i] + gy[i] * gy[i];
            gradEnergy += m2;
            if (m2 > 1e-3f)
                edgeCount++;
        }
        GradEnergy = gradEnergy;
        EdgePixelCount = edgeCount;
    }

    public int Size { get; }
    public float[] Values { get; }
    public float Mean { get; }
    public float[] Centered { get; }
    public double Variance { get; }
    public float[] GradX { get; }
    public float[] GradY { get; }
    public double GradEnergy { get; }
    public int EdgePixelCount { get; }

    public float this[int x, int y] => Values[y * Size + x];

    public ShapeTemplate Resize(int targetSize)
    {
        if (targetSize == Size)
            return this;
        var resampled = ImageMath.Resample(Values, Size, Size, targetSize, targetSize);
        // 리샘플링 후 최대값을 1로 재정규화해 내부 불투명도 일관성 유지
        float max = 0f;
        for (int i = 0; i < resampled.Length; i++)
            if (resampled[i] > max) max = resampled[i];
        if (max > 1e-4f && max < 0.999f)
        {
            float inv = 1f / max;
            for (int i = 0; i < resampled.Length; i++)
                resampled[i] = Math.Clamp(resampled[i] * inv, 0f, 1f);
        }
        return new ShapeTemplate(targetSize, resampled);
    }

    public static ShapeTemplate FromBytes(int size, ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != size * size * 4)
            throw new ArgumentException($"바이트 길이는 {size * size * 4}이어야 합니다.", nameof(bytes));

        var values = new float[size * size];
        for (int i = 0; i < values.Length; i++)
            values[i] = BinaryPrimitives.ReadSingleLittleEndian(bytes.Slice(i * 4, 4));
        return new ShapeTemplate(size, values);
    }

    public byte[] ToBytes()
    {
        var bytes = new byte[Values.Length * 4];
        for (int i = 0; i < Values.Length; i++)
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * 4, 4), Values[i]);
        return bytes;
    }

    /// <summary>임베디드 리소스 <c>Templates/Resources/star{size}.bin</c>을 읽는다. 없으면 null.</summary>
    public static ShapeTemplate? LoadEmbedded(int size)
    {
        var asm = typeof(ShapeTemplate).Assembly;
        using var stream = asm.GetManifestResourceStream($"ConerClean.Core.Templates.Resources.star{size}.bin");
        if (stream is null)
            return null;

        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return FromBytes(size, ms.ToArray());
    }

    /// <summary>테스트·폴백용 절차적 4각 오목 별 형태 템플릿 생성.</summary>
    public static ShapeTemplate CreateProceduralStar(int size)
    {
        var values = new float[size * size];
        float c = (size - 1) / 2f;
        float r = size / 2f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float f = MathF.Pow(MathF.Abs(x - c) / r, 0.58f) + MathF.Pow(MathF.Abs(y - c) / r, 0.58f);
                values[y * size + x] = Math.Clamp((1f - f) * r * 0.55f, 0f, 1f);
            }
        }
        return new ShapeTemplate(size, values);
    }
}
