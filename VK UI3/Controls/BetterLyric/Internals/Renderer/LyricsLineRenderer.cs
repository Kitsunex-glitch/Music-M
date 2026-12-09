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

internal partial class LyricsLineRenderer
{
    public bool IsPlaying { get; set; }

    public int StrokeWidth { get; set; }
    public double CurrentProgressMs { get; set; }

    public double LyricsWidth { get; set; }
    public double LyricsHeight { get; set; }

    public RenderLyricsLine Line { get; set; }
    public bool AutoWrap { get; set; }
    public LyricsWordByWordEffectMode WordByWordEffectMode { get; set; }
    public bool IsLyricsFloatAnimationEnabled { get; set; }
    public bool IsLyricsGlowEffectEnabled { get; set; }

    /// <summary>Цвет свечения. Если Alpha = 0 — берётся цвет текущего символа.</summary>
    public Color LyricsGlowColor { get; set; } = Colors.White;
    public bool IsLyricsScaleEffectEnabled { get; set; }
    public bool IsRightToLeft { get; set; }

    // ---- Новые эффекты ----

    /// <summary>Текущая фаза бега волны (радианы), рассчитывается в аниматоре.</summary>
    public double WavePhase { get; set; }
    /// <summary>Амплитуда волны, px.</summary>
    public double WaveAmplitude { get; set; }
    /// <summary>Длина волны, px.</summary>
    public double WaveLength { get; set; } = 220;

    /// <summary>Степень изгиба дуги (0..100).</summary>
    public double CurveAmount { get; set; }
    /// <summary>Радиус дуги, px.</summary>
    public double CurveRadius { get; set; } = 600;

    /// <summary>Искажение раскладки (волна / дуга).</summary>
    public LyricsDistortionMode DistortionMode { get; set; } = LyricsDistortionMode.None;

    /// <summary>Шлейф: количество копий.</summary>
    public bool IsTrailEnabled { get; set; }
    public int TrailLength { get; set; } = 3;
    public double TrailOffset { get; set; } = 6;
    public double TrailOpacity { get; set; } = 0.3;

    /// <summary>Караоке-волна по символам.</summary>
    public bool IsKaraokeWaveEnabled { get; set; }
    public double KaraokeWaveWidth { get; set; } = 0.35;
    public double KaraokeWaveBoost { get; set; } = 1.35;

    /// <summary>Тень текста.</summary>
    public bool IsShadowEnabled { get; set; }
    public double ShadowBlur { get; set; } = 4;
    public double ShadowOffsetX { get; set; }
    public double ShadowOffsetY { get; set; } = 2;
    public Color ShadowColor { get; set; } = Color.FromArgb(160, 0, 0, 0);

    public void Draw(ICanvasResourceCreator resourceCreator, CanvasDrawingSession ds)
    {
        DrawTertiaryText(ds);
        DrawPrimaryText(resourceCreator, ds);
        DrawSecondaryText(ds);
    }

    /// <summary>
    /// Смещение символа по Y для эффектов «волна» и «дуга».
    /// X-координата берётся относительно центра строки, чтобы волна/дуга
    /// симметрично расходились от середины.
    /// </summary>
    private double GetDistortionYOffset(double charCenterX)
    {
        if (DistortionMode == LyricsDistortionMode.Wave)
        {
            double length = Math.Max(1.0, WaveLength);
            return Math.Sin((charCenterX / length) * Math.PI * 2 + WavePhase) * WaveAmplitude;
        }

        if (DistortionMode == LyricsDistortionMode.Curve)
        {
            double radius = Math.Max(1.0, CurveRadius);
            double halfWidth = Math.Max(1.0, LyricsWidth / 2);
            // Нормируем X в диапазон [-1..1] относительно центра строки.
            double nx = Math.Clamp((charCenterX - halfWidth) / halfWidth, -1.0, 1.0);
            // Параболическая аппроксимация дуги: поднимаем края на CurveAmount.
            double amount = CurveAmount / 100.0 * radius * 0.15;
            return (1.0 - nx * nx) * amount - amount * 0.5;
        }

        return 0;
    }

    private void DrawTertiaryText(CanvasDrawingSession ds)
    {
        if (Line == null) return;
        if (Line.TertiaryTextLayout == null) return;

        var opacity = Line.TertiaryOpacityTransition.Value;
        var blur = Line.BlurAmountTransition.Value;
        var bounds = Line.TertiaryTextLayout.LayoutBounds.Extend(StrokeWidth / 2f);

        if (double.IsNaN(opacity) || opacity <= 0) return;

        var srcRect = new Rect(
            bounds.X + Line.TertiaryPosition.X,
            bounds.Y + Line.TertiaryPosition.Y,
            bounds.Width,
            bounds.Height
        );

        var destRect = srcRect;

        if (!AutoWrap)
        {
            destRect = destRect.AddX(Line.TertiaryXOffsetTransition.Value);
        }

        using var cropEffect = new CropEffect { Source = Line.UnplayedComposite, BorderMode = EffectBorderMode.Hard, SourceRectangle = srcRect };
        using var blurEffect = new GaussianBlurEffect { BlurAmount = (float)blur, Source = cropEffect, BorderMode = EffectBorderMode.Soft };
        using var opacityEffect = new OpacityEffect { Source = blurEffect, Opacity = (float)opacity };
        ds.DrawImage(opacityEffect, destRect, srcRect);
    }

    private void DrawSecondaryText(CanvasDrawingSession ds)
    {
        if (Line == null) return;
        if (Line.SecondaryTextLayout == null) return;

        var opacity = Line.SecondaryOpacityTransition.Value;
        var blur = Line.BlurAmountTransition.Value;
        var bounds = Line.SecondaryTextLayout.LayoutBounds.Extend(StrokeWidth / 2f);

        if (double.IsNaN(opacity) || opacity <= 0) return;

        var srcRect = new Rect(
            bounds.X + Line.SecondaryPosition.X,
            bounds.Y + Line.SecondaryPosition.Y,
            bounds.Width,
            bounds.Height
        );

        var destRect = srcRect;

        if (!AutoWrap)
        {
            destRect = destRect.AddX(Line.SecondaryXOffsetTransition.Value);
        }

        using var cropEffect = new CropEffect { Source = Line.UnplayedComposite, BorderMode = EffectBorderMode.Hard, SourceRectangle = srcRect };
        using var blurEffect = new GaussianBlurEffect { BlurAmount = (float)blur, Source = cropEffect, BorderMode = EffectBorderMode.Soft };
        using var opacityEffect = new OpacityEffect { Source = blurEffect, Opacity = (float)opacity };
        ds.DrawImage(opacityEffect, destRect, srcRect);
    }

    private void DrawPrimaryText(ICanvasResourceCreator resourceCreator, CanvasDrawingSession ds)
    {
        if (Line == null) return;

        if (Line.PrimaryTextLayout == null || Line.PrimaryTextRegions == null) return;

        var bounds = Line.PrimaryTextLayout.LayoutBounds.Extend(StrokeWidth / 2f);
        var srcRect = new Rect(bounds.X + Line.PrimaryPosition.X, bounds.Y + Line.PrimaryPosition.Y, bounds.Width, bounds.Height);
        var destRect = srcRect;

        if (!AutoWrap)
        {
            destRect = destRect.AddX(Line.PrimaryXOffsetTransition.Value);
        }

        if (IsPlaying)
        {
            for (int i = 0; i < Line.PrimaryTextRegions.Length; i++)
            {
                DrawSubLineRegion(resourceCreator, ds, i);
            }
        }
        else
        {
            var opacity = MathF.Max((float)Line.PlayedPrimaryOpacityTransition.Value, (float)Line.UnplayedPrimaryOpacityTransition.Value);
            var blur = Line.BlurAmountTransition.Value;

            if (double.IsNaN(opacity)) return;

            using var cropEffect = new CropEffect { Source = Line.UnplayedComposite, BorderMode = EffectBorderMode.Hard, SourceRectangle = srcRect };
            using var blurEffect = new GaussianBlurEffect { BlurAmount = (float)blur, Source = cropEffect, BorderMode = EffectBorderMode.Soft };
            using var opacityEffect = new OpacityEffect { Source = blurEffect, Opacity = opacity };
            ds.DrawImage(opacityEffect, destRect, srcRect);
        }
    }

    private void DrawSubLineRegion(ICanvasResourceCreator resourceCreator, CanvasDrawingSession ds, int regionIndex)
    {
        if (Line == null) return;
        if (Line.PrimaryTextRegions == null) return;

        if (Line.RenderLyricsRegions == null || regionIndex >= Line.RenderLyricsRegions.Length) return;

        var subLineRegion = Line.PrimaryTextRegions[regionIndex];

        var playedOpacity = Line.PlayedPrimaryOpacityTransition.Value;
        var unplayedOpacity = Line.UnplayedPrimaryOpacityTransition.Value;

        var playedFillColor = Line.PlayedFillColorTransition.Value;
        var unplayedFillColor = Line.UnplayedFillColorTransition.Value;
        var playedStrokeColor = Line.PlayedStrokeColorTransition.Value;
        var unplayedStrokeColor = Line.UnplayedStrokeColorTransition.Value;

        var subLineLayoutBounds = subLineRegion.LayoutBounds.Extend(StrokeWidth, StrokeWidth / 2f);
        Rect subLineRect = new(
            subLineLayoutBounds.X + Line.PrimaryPosition.X,
            subLineLayoutBounds.Y + Line.PrimaryPosition.Y,
            subLineLayoutBounds.Width,
            subLineLayoutBounds.Height
        );

        double playedWidth = 0;
        if (WordByWordEffectMode == LyricsWordByWordEffectMode.Never ||
            (WordByWordEffectMode == LyricsWordByWordEffectMode.Auto && !Line.IsPrimaryHasRealSyllableInfo))
        {
            playedWidth = subLineRegion.LayoutBounds.Width;
        }
        else
        {
            for (int i = subLineRegion.CharacterIndex; i < subLineRegion.CharacterIndex + subLineRegion.CharacterCount; i++)
            {
                if (i >= Line.PrimaryRenderChars.Count) return;
                var ch = Line.PrimaryRenderChars[i];
                if (ch.IsPlayingLastFrame)
                {
                    playedWidth += ch.LayoutRect.Width * ch.GetPlayProgress(CurrentProgressMs);
                    break;
                }

                if (ch.GetPlayProgress(CurrentProgressMs) >= 1)
                    playedWidth += ch.LayoutRect.Width;
                else
                    break;
            }
        }

        float progressInRegion = Math.Clamp((float)(playedWidth / subLineRegion.LayoutBounds.Width), 0f, 1f);
        float fadeProgressInRegion = 1f / subLineRegion.CharacterCount * 0.5f;

        if (subLineRegion.CharacterIndex >= Line.PrimaryRenderChars.Count) return;
        float firstCharProgressInRegion = Math.Clamp((float)Line.PrimaryRenderChars[subLineRegion.CharacterIndex].GetPlayProgress(CurrentProgressMs), 0f, 1f);

        // RenderLyricsRegion 缓存
        var region = Line.RenderLyricsRegions[regionIndex];

        var fillStops = region.FillStops;
        fillStops[0].Position = 0; fillStops[0].Color = playedFillColor.WithAlpha((byte)(255 * playedOpacity));
        fillStops[1].Position = progressInRegion; fillStops[1].Color = playedFillColor.WithAlpha((byte)(255 * playedOpacity));
        fillStops[2].Position = progressInRegion + fadeProgressInRegion * firstCharProgressInRegion; fillStops[2].Color = unplayedFillColor.WithAlpha((byte)(255 * unplayedOpacity));
        fillStops[3].Position = Math.Min(1f, fillStops[2].Position + fadeProgressInRegion); fillStops[3].Color = unplayedFillColor.WithAlpha((byte)(255 * unplayedOpacity));

        var strokeStops = region.StrokeStops;
        strokeStops[0].Position = 0; strokeStops[0].Color = playedStrokeColor.WithAlpha((byte)(255 * playedOpacity));
        strokeStops[1].Position = progressInRegion; strokeStops[1].Color = playedStrokeColor.WithAlpha((byte)(255 * playedOpacity));
        strokeStops[2].Position = progressInRegion + fadeProgressInRegion * firstCharProgressInRegion; strokeStops[2].Color = unplayedStrokeColor.WithAlpha((byte)(255 * unplayedOpacity));
        strokeStops[3].Position = Math.Min(1f, strokeStops[2].Position + fadeProgressInRegion); strokeStops[3].Color = unplayedStrokeColor.WithAlpha((byte)(255 * unplayedOpacity));

        using var fillGradientBrush = new CanvasLinearGradientBrush(resourceCreator, fillStops)
        {
            StartPoint = IsRightToLeft
                ? new Vector2((float)(subLineRect.X + subLineRect.Width), (float)subLineRect.Y)
                : new Vector2((float)subLineRect.X, (float)subLineRect.Y),
            EndPoint = IsRightToLeft
                ? new Vector2((float)subLineRect.X, (float)subLineRect.Y)
                : new Vector2((float)(subLineRect.X + subLineRect.Width), (float)subLineRect.Y)
        };
        using var fillGradientLayer = new CanvasCommandList(resourceCreator);
        using (var gds = fillGradientLayer.CreateDrawingSession())
        {
            gds.FillRectangle(subLineRect, fillGradientBrush);
        }

        region.FinalFillEffect.Source = fillGradientLayer;
        ICanvasImage finalOutputImage = region.FinalFillEffect;

        bool hasStroke = Line.CachedStroke != null && region.FinalStrokeEffect != null && region.CombinedEffect != null;

        using var strokeGradientBrush = hasStroke ? new CanvasLinearGradientBrush(resourceCreator, strokeStops)
        {
            StartPoint = IsRightToLeft
                ? new Vector2((float)(subLineRect.X + subLineRect.Width), (float)subLineRect.Y)
                : new Vector2((float)subLineRect.X, (float)subLineRect.Y),
            EndPoint = IsRightToLeft
                ? new Vector2((float)subLineRect.X, (float)subLineRect.Y)
                : new Vector2((float)(subLineRect.X + subLineRect.Width), (float)subLineRect.Y)
        } : null;

        using var strokeGradientLayer = hasStroke ? new CanvasCommandList(resourceCreator) : null;

        if (hasStroke)
        {
            using (var gds = strokeGradientLayer!.CreateDrawingSession())
            {
                gds.FillRectangle(subLineRect, strokeGradientBrush);
            }

            region.FinalStrokeEffect!.Source = strokeGradientLayer;
            finalOutputImage = region.CombinedEffect!;
        }

        // Per-char отрисовка нужна, если включён любой из эффектов, работающих по символам.
        bool needsPerChar =
            IsLyricsFloatAnimationEnabled ||
            IsLyricsGlowEffectEnabled ||
            IsLyricsScaleEffectEnabled ||
            IsKaraokeWaveEnabled ||
            IsTrailEnabled ||
            DistortionMode is LyricsDistortionMode.Wave or LyricsDistortionMode.Curve;

        if (!needsPerChar)
        {
            ds.DrawImage(finalOutputImage);
        }
        else
        {
            int endCharIndex = subLineRegion.CharacterIndex + subLineRegion.CharacterCount;
            for (int i = subLineRegion.CharacterIndex; i < endCharIndex; i++)
            {
                DrawSingleCharacter(ds, i, finalOutputImage);
            }
        }
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="ds"></param>
    /// <param name="line"></param>
    /// <param name="charIndex">遍历的字符索引（相对于整行）</param>
    /// <param name="exactProgressIndex">当前播放字符的索引（相对于整行）</param>
    /// <param name="source"></param>
    /// <param name="state"></param>
    private void DrawSingleCharacter(CanvasDrawingSession ds, int charIndex, ICanvasImage source)
    {
        if (Line == null) return;
        if (Line.PrimaryTextLayout == null) return;
        if (charIndex >= Line.PrimaryRenderChars.Count) return;

        RenderLyricsChar renderChar = Line.PrimaryRenderChars[charIndex];

        var rect = renderChar.LayoutRect;
        var sourceCharRect = new Rect(
            rect.X + Line.PrimaryPosition.X,
            rect.Y + Line.PrimaryPosition.Y,
            rect.Width,
            rect.Height
        );

        double scale = renderChar.ScaleTransition.Value;
        double glow = renderChar.GlowTransition.Value;
        double floatOffset = renderChar.FloatTransition.Value;

        // Искажение раскладки (волна / дуга): смещение символа по Y.
        // Центр символа берём в координатах раскладки (до сдвига строки).
        double distortionY = 0;
        if (DistortionMode is LyricsDistortionMode.Wave or LyricsDistortionMode.Curve)
        {
            distortionY = GetDistortionYOffset(rect.X + rect.Width / 2);
        }

        // Караоке-волна: бегущая волна яркости/масштаба по символам.
        if (IsKaraokeWaveEnabled && Line.PrimaryText.Length > 0)
        {
            double charPos = (double)charIndex / Math.Max(1, Line.PrimaryText.Length - 1);
            double head = (CurrentProgressMs <= 0 || Line.EndMs <= Line.StartMs)
                ? 0
                : Math.Clamp((CurrentProgressMs - Line.StartMs) / (double)(Line.EndMs - Line.StartMs), 0, 1);
            double width = Math.Clamp(KaraokeWaveWidth, 0.01, 1.0);
            double dist = Math.Abs(charPos - head);
            double bump = Math.Max(0.0, 1.0 - dist / width);
            scale *= 1.0 + (KaraokeWaveBoost - 1.0) * bump;
        }

        var destCharRect = sourceCharRect.Scale(scale).AddY(floatOffset + distortionY);

        if (!AutoWrap)
        {
            destCharRect = destCharRect.AddX(Line.PrimaryXOffsetTransition.Value);
        }

        // Тень текста (рисуется под свечением и текстом).
        // Эффекты переиспользуются из renderChar — без аллокации на каждый кадр.
        if (IsShadowEnabled && ShadowColor.A > 0)
        {
            renderChar.ShadowCrop.Source = source;
            renderChar.ShadowCrop.SourceRectangle = sourceCharRect;
            renderChar.ShadowBlur.BlurAmount = (float)Math.Max(0, ShadowBlur);
            renderChar.ShadowTint.Color = ShadowColor;
            renderChar.ShadowOpacity.Opacity = ShadowColor.A / 255f;

            var shadowRect = destCharRect.AddX(ShadowOffsetX).AddY(ShadowOffsetY);
            ds.DrawImage(renderChar.ShadowOpacity, shadowRect.Extend(destCharRect.Height), sourceCharRect.Extend(sourceCharRect.Height));
        }

        // Шлейф: несколько полупрозрачных копий со сдвигом вверх (по движению строки).
        if (IsTrailEnabled && TrailLength > 0 && TrailOpacity > 0)
        {
            int copies = Math.Clamp(TrailLength, 1, 8);
            for (int t = copies; t >= 1; t--)
            {
                double factor = (double)t / copies;
                double offset = TrailOffset * t;
                var trailRect = destCharRect.AddY(offset);
                renderChar.TrailOpacity.Source = source;
                renderChar.TrailOpacity.Opacity = (float)(TrailOpacity * (1.0 - factor) + 0.02);
                ds.DrawImage(renderChar.TrailOpacity, trailRect, sourceCharRect);
            }
        }

        // Draw glow
        if (glow > 0)
        {
            var sourcePlayedCharRect = IsRightToLeft
                ? new Rect(
                    sourceCharRect.X + sourceCharRect.Width * (1 - renderChar.ProgressPlayed),
                    sourceCharRect.Y,
                    sourceCharRect.Width * renderChar.ProgressPlayed,
                    sourceCharRect.Height)
                : new Rect(
                    sourceCharRect.X,
                    sourceCharRect.Y,
                    sourceCharRect.Width * renderChar.ProgressPlayed,
                    sourceCharRect.Height);

            renderChar.Crop.Source = source;
            renderChar.Crop.SourceRectangle = sourcePlayedCharRect;
            renderChar.Glow.BlurAmount = (float)glow;

            // Цвет свечения: заданный пользователем; если он полностью прозрачный —
            // свечение остаётся того же цвета, что и текст (прежнее поведение).
            if (LyricsGlowColor.A > 0)
                renderChar.GlowTint.Color = LyricsGlowColor;

            var glowSource = LyricsGlowColor.A > 0 ? renderChar.GlowTint : (ICanvasImage)renderChar.Glow;
            ds.DrawImage(glowSource, destCharRect.Extend(destCharRect.Height), sourceCharRect.Extend(sourceCharRect.Height));
        }

        // Draw the top layer
        ds.DrawImage(source, destCharRect, sourceCharRect);
    }

}
