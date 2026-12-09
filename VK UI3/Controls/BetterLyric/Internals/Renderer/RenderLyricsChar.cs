#nullable enable
using System.Threading;
using System.Threading.Tasks;
using System.Numerics;
using System.Collections.ObjectModel;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.UI;
using Microsoft.Graphics.Canvas.UI.Composition;
using Microsoft.Graphics.DirectX;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Graphics;
using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using Windows.UI;
// https://github.com/jayfunc/BetterLyrics

namespace VK_UI3.Controls.BetterLyric;

internal partial class RenderLyricsChar : BaseRenderLyrics
{
    public Rect LayoutRect { get; private set; }

    public ValueTransition<double> ScaleTransition { get; set; }
    public ValueTransition<double> GlowTransition { get; set; }
    public ValueTransition<double> FloatTransition { get; set; }

    public CropEffect Crop { get; }
    public GaussianBlurEffect Glow { get; }

    /// <summary>Окрашивает размытие свечения в заданный пользователем цвет.</summary>
    public TintEffect GlowTint { get; }

    // ---- Переиспользуемые эффекты тени (создаются один раз, чтобы не
    // аллоцировать 4 эффекта на каждый символ каждый кадр) ----
    public CropEffect ShadowCrop { get; }
    public GaussianBlurEffect ShadowBlur { get; }
    public TintEffect ShadowTint { get; }
    public OpacityEffect ShadowOpacity { get; }

    /// <summary>Переиспользуемый эффект прозрачности для копий шлейфа.</summary>
    public OpacityEffect TrailOpacity { get; }

    public double ProgressPlayed { get; set; } = 0; // 0~1

    public RenderLyricsChar(BaseLyric lyricsChars, Rect layoutRect) : base(lyricsChars)
    {
        ScaleTransition = new(
            initialValue: 1.0,
            AnimationEasingHelper.GetInterpolatorByEasingType<double>(AnimationEasingType.Sine),
            defaultTotalDuration: BetterLyricTimeSpanHelper.AnimationDuration.TotalSeconds
        );
        GlowTransition = new(
            initialValue: 0,
            AnimationEasingHelper.GetInterpolatorByEasingType<double>(AnimationEasingType.Sine),
            defaultTotalDuration: BetterLyricTimeSpanHelper.AnimationDuration.TotalSeconds
        );
        FloatTransition = new(
            initialValue: 0,
            AnimationEasingHelper.GetInterpolatorByEasingType<double>(AnimationEasingType.Sine),
            defaultTotalDuration: BetterLyricTimeSpanHelper.LongAnimationDuration.TotalSeconds
        );
        LayoutRect = layoutRect;
        Crop = new CropEffect { BorderMode = EffectBorderMode.Hard };
        Glow = new GaussianBlurEffect { Source = Crop, BorderMode = EffectBorderMode.Soft };
        GlowTint = new TintEffect { Source = Glow, Color = Colors.White };

        ShadowCrop = new CropEffect { BorderMode = EffectBorderMode.Hard };
        ShadowBlur = new GaussianBlurEffect { Source = ShadowCrop, BorderMode = EffectBorderMode.Soft };
        ShadowTint = new TintEffect { Source = ShadowBlur, Color = Colors.White };
        ShadowOpacity = new OpacityEffect { Source = ShadowTint, Opacity = 1f };
        TrailOpacity = new OpacityEffect { Source = Crop, Opacity = 1f };
    }

    public void Update(TimeSpan elapsedTime)
    {
        ScaleTransition.Update(elapsedTime);
        GlowTransition.Update(elapsedTime);
        FloatTransition.Update(elapsedTime);
    }

    public void DisposeEffects()
    {
        Crop?.Dispose();
        Glow?.Dispose();
        GlowTint?.Dispose();
        ShadowCrop?.Dispose();
        ShadowBlur?.Dispose();
        ShadowTint?.Dispose();
        ShadowOpacity?.Dispose();
        TrailOpacity?.Dispose();
    }

}
