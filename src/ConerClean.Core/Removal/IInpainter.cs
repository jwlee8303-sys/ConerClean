using ConerClean.Core.Imaging;

namespace ConerClean.Core.Removal;

public enum RemovalStrategyKind
{
    None,
    TransparentClear,
    ReverseAlpha,
    Inpaint,
}

public enum ManualRemoveMode
{
    Auto,
    TransparentClear,
    Inpaint,
}

/// <summary>인페인팅 백엔드 추상화 (기본 Telea 내장, 추후 ONNX AI 백엔드 교체 가능).</summary>
public interface IInpainter
{
    /// <summary>mask[y * w + x]가 true인 픽셀을 주변 알려진 픽셀로부터 복원한다.</summary>
    void Inpaint(PixelBuffer image, int x0, int y0, int w, int h, bool[] mask);
}
