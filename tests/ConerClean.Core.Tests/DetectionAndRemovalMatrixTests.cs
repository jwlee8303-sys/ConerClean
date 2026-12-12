using ConerClean.Core.Detection;
using ConerClean.Core.Pipeline;
using ConerClean.Core.Removal;
using ConerClean.Core.Templates;
using Xunit;

namespace ConerClean.Core.Tests;

public class DetectionAndRemovalMatrixTests
{
    private readonly TemplateBank _bank = TemplateBank.CreateDefault();
    private readonly WatermarkCleaner _cleaner = WatermarkCleaner.CreateDefault();

    [Fact]
    public void Scenario1_OpaqueLegacyLarge96_DetectsAndRestoresLosslessly()
    {
        var original = TestHelpers.CreateOpaqueNoise(1200, 1100, seed: 11);
        var img = original.Clone();
        var tpl = _bank.Get(96);
        int x = img.Width - 64 - 96;
        int y = img.Height - 64 - 96;
        TestHelpers.CompositeSourceOver(img, tpl, x, y, strength: 0.504f);

        var outcome = _cleaner.Clean(img, out var det, out var strat);

        Assert.Equal(CleanOutcome.Cleaned, outcome);
        Assert.NotNull(det);
        Assert.Equal(96, det.Size);
        Assert.InRange(det.X, x - 1, x + 1);
        Assert.InRange(det.Y, y - 1, y + 1);
        Assert.Equal(RemovalStrategyKind.ReverseAlpha, strat);
        Assert.True(TestHelpers.MeanDiffInRect(original, img, x, y, 96, 96) < 2.0);
    }

    [Fact]
    public void Scenario2_OpaqueNewMedium48Margin96_DetectsAndRestores()
    {
        var original = TestHelpers.CreateOpaqueNoise(1600, 1200, seed: 22);
        var img = original.Clone();
        var tpl = _bank.Get(48);
        int x = img.Width - 96 - 48;
        int y = img.Height - 96 - 48;
        TestHelpers.CompositeSourceOver(img, tpl, x, y, strength: 0.302f);

        var outcome = _cleaner.Clean(img, out var det, out var strat);

        Assert.Equal(CleanOutcome.Cleaned, outcome);
        Assert.NotNull(det);
        Assert.Equal(48, det.Size);
        Assert.InRange(det.X, x - 1, x + 1);
        Assert.InRange(det.Y, y - 1, y + 1);
        Assert.Equal(RemovalStrategyKind.ReverseAlpha, strat);
        Assert.True(TestHelpers.MeanDiffInRect(original, img, x, y, 48, 48) < 2.0);
    }

    [Fact]
    public void Scenario3_OpaqueSmallUnder1024_DetectsAndRestores()
    {
        var original = TestHelpers.CreateOpaqueNoise(640, 480, seed: 33);
        var img = original.Clone();
        var tpl = _bank.Get(48);
        int x = img.Width - 32 - 48;
        int y = img.Height - 32 - 48;
        TestHelpers.CompositeSourceOver(img, tpl, x, y, strength: 0.45f);

        var outcome = _cleaner.Clean(img, out var det, out var strat);

        Assert.Equal(CleanOutcome.Cleaned, outcome);
        Assert.NotNull(det);
        Assert.Equal(48, det.Size);
        Assert.Equal(RemovalStrategyKind.ReverseAlpha, strat);
        Assert.True(TestHelpers.MeanDiffInRect(original, img, x, y, 48, 48) < 2.0);
    }

    [Fact]
    public void Scenario4_ResizedArbitraryScale36_DetectsAndRemoves()
    {
        var original = TestHelpers.CreateOpaqueNoise(500, 500, seed: 44);
        var img = original.Clone();
        var tpl = _bank.Get(36);
        int x = img.Width - 40 - 36;
        int y = img.Height - 40 - 36;
        TestHelpers.CompositeSourceOver(img, tpl, x, y, strength: 0.40f);

        var outcome = _cleaner.Clean(img, out var det, out _);

        Assert.Equal(CleanOutcome.Cleaned, outcome);
        Assert.NotNull(det);
        Assert.InRange(det.Size, 32, 40);
        Assert.True(TestHelpers.MeanDiffInRect(original, img, x, y, 36, 36) < 4.0);
    }

    [Fact]
    public void Scenario5_TransparentPngSourceOver_RestoresAlphaToZero()
    {
        var original = TestHelpers.CreateTransparentWithSubject(1200, 1200);
        var img = original.Clone();
        var tpl = _bank.Get(48);
        int x = img.Width - 96 - 48;
        int y = img.Height - 96 - 48;
        TestHelpers.CompositeSourceOver(img, tpl, x, y, strength: 0.302f);

        var outcome = _cleaner.Clean(img, out var det, out _);

        Assert.Equal(CleanOutcome.Cleaned, outcome);
        Assert.NotNull(det);
        Assert.True(det.IsTransparentBackground);
        // 투명 배경에 찍힌 워터마크가 알파 채널까지 완벽히 0으로 제거되었는지 확인
        for (int py = y; py < y + 48; py++)
        {
            for (int px = x; px < x + 48; px++)
            {
                Assert.Equal(0, img.Data[img.OffsetOf(px, py) + 3]);
            }
        }
        // 메인 피사체(중앙)는 무손상 보존
        Assert.Equal(255, img.Data[img.OffsetOf(600, 600) + 3]);
    }

    [Fact]
    public void Scenario6_TransparentCutoutDegradedIsolatedStar_ClearsCompletely()
    {
        var original = TestHelpers.CreateTransparentWithSubject(1000, 1000);
        var img = original.Clone();
        var tpl = _bank.Get(48);
        int x = img.Width - 80 - 48;
        int y = img.Height - 80 - 48;

        // 누끼 도구가 워터마크를 불투명 흰 덩어리(alpha=255)로 남긴 상황 시뮬레이션
        for (int my = 0; my < 48; my++)
        {
            for (int mx = 0; mx < 48; mx++)
            {
                if (tpl[mx, my] < 0.25f) continue;
                int o = img.OffsetOf(x + mx, y + my);
                img.Data[o] = 240;
                img.Data[o + 1] = 240;
                img.Data[o + 2] = 245;
                img.Data[o + 3] = 255;
            }
        }

        var outcome = _cleaner.Clean(img, out var det, out var strat);

        Assert.Equal(CleanOutcome.Cleaned, outcome);
        Assert.NotNull(det);
        Assert.Equal(DetectionMethod.AlphaIsolatedComponent, det.Method);
        Assert.Equal(RemovalStrategyKind.TransparentClear, strat);
        for (int py = y; py < y + 48; py++)
            for (int px = x; px < x + 48; px++)
                Assert.Equal(0, img.Data[img.OffsetOf(px, py) + 3]);
    }

    [Fact]
    public void Scenario7_SolidOpaqueStarInpaintFallback_RestoresBackground()
    {
        var original = TestHelpers.CreateSolid(600, 600, r: 40, g: 120, b: 80, a: 255);
        var img = original.Clone();
        var tpl = _bank.Get(48);
        int x = img.Width - 32 - 48;
        int y = img.Height - 32 - 48;
        // 완전 불투명(α=1.0) 흰색 별 — 역합성 수학적 불가능 → 인페인팅 폴백 기대
        TestHelpers.CompositeSourceOver(img, tpl, x, y, strength: 1.0f);

        var outcome = _cleaner.Clean(img, out var det, out var strat);

        Assert.Equal(CleanOutcome.Cleaned, outcome);
        Assert.NotNull(det);
        Assert.Equal(RemovalStrategyKind.Inpaint, strat);
        Assert.True(TestHelpers.MeanDiffInRect(original, img, x, y, 48, 48) < 3.0);
    }

    [Fact]
    public void Scenario8_AnimatedGifMultiFrameConsensus_CleansAllFrames()
    {
        var tpl = _bank.Get(24);
        int w = 360, h = 640;
        int x = w - 48 - 24;
        int y = h - 48 - 24;

        var originals = new List<Imaging.PixelBuffer>();
        var frames = new List<Imaging.PixelBuffer>();

        for (int i = 0; i < 8; i++)
        {
            // Frame 0만 어두운 배경, Frame 1~7은 매우 밝은 배경(실제 GIF 샘플과 동일 조건)
            byte bg = i == 0 ? (byte)20 : (byte)235;
            var orig = TestHelpers.CreateSolid(w, h, bg, bg, bg, 255);
            originals.Add(orig);

            var f = orig.Clone();
            TestHelpers.CompositeSourceOver(f, tpl, x, y, strength: 0.30f);
            frames.Add(f);
        }

        var outcome = _cleaner.CleanAnimation(frames, out var det, out _);

        Assert.Equal(CleanOutcome.Cleaned, outcome);
        Assert.NotNull(det);
        Assert.Equal(DetectionMethod.MultiFrameConsensus, det.Method);
        Assert.Equal(24, det.Size);
        Assert.InRange(det.X, x - 1, x + 1);
        Assert.InRange(det.Y, y - 1, y + 1);

        for (int i = 0; i < frames.Count; i++)
            Assert.True(TestHelpers.MeanDiffInRect(originals[i], frames[i], x, y, 24, 24) < 3.0);
    }

    [Fact]
    public void Scenario9_NegativeCases_NoFalsePositives()
    {
        // 1) 워터마크 없는 일반 노이즈 이미지
        var noise = TestHelpers.CreateOpaqueNoise(1200, 900, seed: 99, amplitude: 80);
        Assert.Equal(CleanOutcome.NotDetected, _cleaner.Clean(noise, out _, out _));

        // 2) 워터마크 없는 투명 일러스트 (우측 하단에 본체 연결)
        var trans = TestHelpers.CreateTransparentWithSubject(1000, 1000, extendSubjectToCorner: true);
        Assert.Equal(CleanOutcome.NotDetected, _cleaner.Clean(trans, out _, out _));

        // 3) 이미 처리된 불투명 이미지 재실행
        var img = TestHelpers.CreateOpaqueNoise(1200, 1100, seed: 101);
        TestHelpers.CompositeSourceOver(img, _bank.Get(96), img.Width - 64 - 96, img.Height - 64 - 96, 0.50f);
        Assert.Equal(CleanOutcome.Cleaned, _cleaner.Clean(img, out _, out _));
        Assert.Equal(CleanOutcome.NotDetected, _cleaner.Clean(img, out _, out _));
    }

    [Fact]
    public void ManualRemoval_SupportsTransparentClearAndInpaint()
    {
        var trans = TestHelpers.CreateSolid(200, 200, 0, 0, 0, 0);
        // 우측 하단에 임의 텍스트/박스 배치
        for (int y = 150; y < 180; y++)
            for (int x = 140; x < 185; x++)
            {
                int o = trans.OffsetOf(x, y);
                trans.Data[o] = 255; trans.Data[o + 1] = 255; trans.Data[o + 2] = 255; trans.Data[o + 3] = 255;
            }

        var strat = _cleaner.CleanManual([trans], 138, 148, 50, 35, ManualRemoveMode.Auto);
        Assert.Equal(RemovalStrategyKind.TransparentClear, strat);
        Assert.Equal(0, trans.Data[trans.OffsetOf(160, 165) + 3]);

        var opaque = TestHelpers.CreateSolid(200, 200, 60, 100, 140, 255);
        for (int y = 160; y < 176; y++)
            for (int x = 160; x < 176; x++)
            {
                int o = opaque.OffsetOf(x, y);
                opaque.Data[o] = 255; opaque.Data[o + 1] = 255; opaque.Data[o + 2] = 255;
            }

        var strat2 = _cleaner.CleanManual([opaque], 159, 159, 18, 18, ManualRemoveMode.Auto);
        Assert.Equal(RemovalStrategyKind.Inpaint, strat2);
        int center = opaque.OffsetOf(168, 168);
        Assert.InRange(opaque.Data[center + 2], 55, 65);
        Assert.InRange(opaque.Data[center + 1], 95, 105);
        Assert.InRange(opaque.Data[center], 135, 145);
    }
}
