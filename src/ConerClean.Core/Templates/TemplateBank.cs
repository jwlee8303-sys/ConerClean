using System.Collections.Concurrent;

namespace ConerClean.Core.Templates;

/// <summary>
/// 실측 기준 템플릿(star96, star48)을 보관하고, 요청된 임의 크기(16~160px)에 대해
/// 가장 가까운 기준에서 리샘플링된 <see cref="ShapeTemplate"/>을 캐싱해 제공한다.
/// </summary>
public sealed class TemplateBank
{
    private readonly ShapeTemplate _base48;
    private readonly ShapeTemplate _base96;
    private readonly ConcurrentDictionary<int, ShapeTemplate> _cache = new();

    public TemplateBank(ShapeTemplate base48, ShapeTemplate base96)
    {
        _base48 = base48 ?? throw new ArgumentNullException(nameof(base48));
        _base96 = base96 ?? throw new ArgumentNullException(nameof(base96));
        _cache[base48.Size] = base48;
        _cache[base96.Size] = base96;
    }

    /// <summary>임베디드 리소스를 우선 로드하고, 없으면 절차적 별로 폴백한다.</summary>
    public static TemplateBank CreateDefault()
    {
        var t96 = ShapeTemplate.LoadEmbedded(96) ?? ShapeTemplate.CreateProceduralStar(96);
        var t48 = ShapeTemplate.LoadEmbedded(48) ?? t96.Resize(48);
        return new TemplateBank(t48, t96);
    }

    public ShapeTemplate Get(int size)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 8);
        return _cache.GetOrAdd(size, s =>
        {
            // 64px 이하는 48px 실측 기준, 초과는 96px 실측 기준에서 리샘플링 (단, 축소 시 더 고해상도인 96px가 유리할 수 있음)
            var source = s >= 64 ? _base96 : (s == _base48.Size ? _base48 : (s > _base48.Size ? _base96 : _base48));
            return source.Resize(s);
        });
    }
}
