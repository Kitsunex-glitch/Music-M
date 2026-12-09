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

public partial class BetterLyric
{
    internal LyricsWordByWordEffectMode wordByWordEffectMode = LyricsWordByWordEffectMode.Auto;
    internal bool isLyricsBlurEffectEnabled = true;
    internal bool isLyricsFadeOutEffectEnabled = true;
    internal bool isLyricsOutOfSightEffectEnabled = true;
    internal bool isLyricsGlowEffectEnabled = true;
    internal LyricEffectScope lyricsGlowEffectScope = LyricEffectScope.LongDurationSyllable;
    internal int lyricsGlowEffectLongSyllableDuration = 700;
    internal bool isLyricsGlowEffectAmountAutoAdjust = true;
    internal int lyricsGlowEffectAmount = 8;
    internal bool isLyricsShadowEffectEnabled = false;
    internal bool isLyricsScaleEffectEnabled = true;
    internal int lyricsScaleEffectLongSyllableDuration = 700;
    internal bool isLyricsScaleEffectAmountAutoAdjust = true;
    internal int lyricsScaleEffectAmount = 115;
    internal bool isLyricsFloatAnimationEnabled = true;
    internal bool isLyricsFloatAnimationAmountAutoAdjust = true;
    internal int lyricsFloatAnimationAmount = 8;
    internal int lyricsFloatAnimationDuration = 450;
    internal AnimationEasingType lyricsScrollEasingType = AnimationEasingType.Quad;
    internal AnimationEaseMode lyricsScrollEasingMode = AnimationEaseMode.Out;
    internal int lyricsScrollDuration = 500;
    internal int lyricsScrollTopDuration = 500;
    internal int lyricsScrollBottomDuration = 500;
    internal int lyricsScrollTopDelay = 0;
    internal int lyricsScrollBottomDelay = 0;
    internal bool isFanLyricsEnabled = false;
    internal int fanLyricsAngle = 30;
    internal bool is3DLyricsEnabled = false;
    internal int lyrics3DXAngle = 30;
    internal int lyrics3DYAngle = 0;
    internal int lyrics3DZAngle = 0;
    internal bool lyrics3DAutoFitLayout = false;
    internal int lyrics3DDepth = 1000;
    internal bool isLyricsBrethingEffectEnabled = false;
    internal int lyricsBreathingIntensity = 80;
    internal LyricsDistortionMode lyricsDistortionMode = LyricsDistortionMode.None;
    internal double lyricsWaveAmplitude = 12;
    internal double lyricsWaveLength = 220;
    internal double lyricsWaveSpeed = 60;
    internal double lyricsCurveAmount = 30;
    internal double lyricsCurveRadius = 600;
    internal bool isLyricsMirrorEnabled = false;
    internal bool isLyricsTrailEffectEnabled = false;
    internal int lyricsTrailLength = 3;
    internal double lyricsTrailOffset = 6;
    internal double lyricsTrailOpacity = 30;
    internal bool isLyricsKaraokeWaveEnabled = false;
    internal double lyricsKaraokeWaveWidth = 0.35;
    internal double lyricsKaraokeWaveBoost = 1.35;
    internal double lyricsShadowBlur = 4;
    internal double lyricsShadowOffsetX = 0;
    internal double lyricsShadowOffsetY = 2;
    internal Color lyricsShadowColor = Color.FromArgb(160, 0, 0, 0);
    // ---- Оптимизации/качество ----
    internal bool isMotionBlurEnabled = false;
    internal double motionBlurAmount = 6;
    internal bool is3DSupersamplingEnabled = false;
    internal int lyrics3DSupersamplingScale = 2;
    internal bool isMouseHitCacheEnabled = true;
    public LyricsWordByWordEffectMode WordByWordEffectMode
    {
        get { return (LyricsWordByWordEffectMode)GetValue(WordByWordEffectModeProperty); }
        set { SetValue(WordByWordEffectModeProperty, value); }
    }

    public static readonly DependencyProperty WordByWordEffectModeProperty =
        DependencyProperty.Register(nameof(WordByWordEffectMode), typeof(LyricsWordByWordEffectMode), typeof(BetterLyric), new PropertyMetadata(LyricsWordByWordEffectMode.Auto, OnWordByWordEffectModeChanged));

    private static void OnWordByWordEffectModeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.wordByWordEffectMode = (LyricsWordByWordEffectMode)e.NewValue;
    }


    public bool IsLyricsBlurEffectEnabled
    {
        get { return (bool)GetValue(IsLyricsBlurEffectEnabledProperty); }
        set { SetValue(IsLyricsBlurEffectEnabledProperty, value); }
    }

    public static readonly DependencyProperty IsLyricsBlurEffectEnabledProperty =
        DependencyProperty.Register(nameof(IsLyricsBlurEffectEnabled), typeof(bool), typeof(BetterLyric), new PropertyMetadata(true, OnIsLyricsBlurEffectEnabledChanged));

    private static void OnIsLyricsBlurEffectEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.isLyricsBlurEffectEnabled = (bool)e.NewValue;
        ctl.RequestRelayout();
    }


    public bool IsLyricsFadeOutEffectEnabled
    {
        get { return (bool)GetValue(IsLyricsFadeOutEffectEnabledProperty); }
        set { SetValue(IsLyricsFadeOutEffectEnabledProperty, value); }
    }

    public static readonly DependencyProperty IsLyricsFadeOutEffectEnabledProperty =
        DependencyProperty.Register(nameof(IsLyricsFadeOutEffectEnabled), typeof(bool), typeof(BetterLyric), new PropertyMetadata(true, OnIsLyricsFadeOutEffectEnabledChanged));

    private static void OnIsLyricsFadeOutEffectEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.isLyricsFadeOutEffectEnabled = (bool)e.NewValue;
        ctl.RequestRelayout();
    }


    public bool IsLyricsOutOfSightEffectEnabled
    {
        get { return (bool)GetValue(IsLyricsOutOfSightEffectEnabledProperty); }
        set { SetValue(IsLyricsOutOfSightEffectEnabledProperty, value); }
    }

    public static readonly DependencyProperty IsLyricsOutOfSightEffectEnabledProperty =
        DependencyProperty.Register(nameof(IsLyricsOutOfSightEffectEnabled), typeof(bool), typeof(BetterLyric), new PropertyMetadata(true, OnIsLyricsOutOfSightEffectEnabledChanged));

    private static void OnIsLyricsOutOfSightEffectEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.isLyricsOutOfSightEffectEnabled = (bool)e.NewValue;
        ctl.RequestRelayout();
    }


    public bool IsLyricsGlowEffectEnabled
    {
        get { return (bool)GetValue(IsLyricsGlowEffectEnabledProperty); }
        set { SetValue(IsLyricsGlowEffectEnabledProperty, value); }
    }

    public static readonly DependencyProperty IsLyricsGlowEffectEnabledProperty =
        DependencyProperty.Register(nameof(IsLyricsGlowEffectEnabled), typeof(bool), typeof(BetterLyric), new PropertyMetadata(true, OnIsLyricsGlowEffectEnabledChanged));

    private static void OnIsLyricsGlowEffectEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.isLyricsGlowEffectEnabled = (bool)e.NewValue;
        ctl.RequestAnimationRefresh();
    }


    public LyricEffectScope LyricsGlowEffectScope
    {
        get { return (LyricEffectScope)GetValue(LyricsGlowEffectScopeProperty); }
        set { SetValue(LyricsGlowEffectScopeProperty, value); }
    }

    public static readonly DependencyProperty LyricsGlowEffectScopeProperty =
        DependencyProperty.Register(nameof(LyricsGlowEffectScope), typeof(LyricEffectScope), typeof(BetterLyric), new PropertyMetadata(LyricEffectScope.LongDurationSyllable, OnLyricsGlowEffectScopeChanged));

    private static void OnLyricsGlowEffectScopeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.lyricsGlowEffectScope = (LyricEffectScope)e.NewValue;
    }


    public int LyricsGlowEffectLongSyllableDuration
    {
        get { return (int)GetValue(LyricsGlowEffectLongSyllableDurationProperty); }
        set { SetValue(LyricsGlowEffectLongSyllableDurationProperty, value); }
    }

    public static readonly DependencyProperty LyricsGlowEffectLongSyllableDurationProperty =
        DependencyProperty.Register(nameof(LyricsGlowEffectLongSyllableDuration), typeof(int), typeof(BetterLyric), new PropertyMetadata(700, OnLyricsGlowEffectLongSyllableDurationChanged));

    private static void OnLyricsGlowEffectLongSyllableDurationChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.lyricsGlowEffectLongSyllableDuration = (int)e.NewValue;
        ctl.RequestAnimationRefresh();
    }


    public bool IsLyricsGlowEffectAmountAutoAdjust
    {
        get { return (bool)GetValue(IsLyricsGlowEffectAmountAutoAdjustProperty); }
        set { SetValue(IsLyricsGlowEffectAmountAutoAdjustProperty, value); }
    }

    public static readonly DependencyProperty IsLyricsGlowEffectAmountAutoAdjustProperty =
        DependencyProperty.Register(nameof(IsLyricsGlowEffectAmountAutoAdjust), typeof(bool), typeof(BetterLyric), new PropertyMetadata(true, OnIsLyricsGlowEffectAmountAutoAdjustChanged));

    private static void OnIsLyricsGlowEffectAmountAutoAdjustChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.isLyricsGlowEffectAmountAutoAdjust = (bool)e.NewValue;
    }


    public int LyricsGlowEffectAmount
    {
        get { return (int)GetValue(LyricsGlowEffectAmountProperty); }
        set { SetValue(LyricsGlowEffectAmountProperty, value); }
    }

    public static readonly DependencyProperty LyricsGlowEffectAmountProperty =
        DependencyProperty.Register(nameof(LyricsGlowEffectAmount), typeof(int), typeof(BetterLyric), new PropertyMetadata(8, OnLyricsGlowEffectAmountChanged));

    private static void OnLyricsGlowEffectAmountChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.lyricsGlowEffectAmount = (int)e.NewValue;
    }


    public bool IsLyricsShadowEffectEnabled
    {
        get { return (bool)GetValue(IsLyricsShadowEffectEnabledProperty); }
        set { SetValue(IsLyricsShadowEffectEnabledProperty, value); }
    }

    public static readonly DependencyProperty IsLyricsShadowEffectEnabledProperty =
        DependencyProperty.Register(nameof(IsLyricsShadowEffectEnabled), typeof(bool), typeof(BetterLyric), new PropertyMetadata(false, OnIsLyricsShadowEffectEnabledChanged));

    private static void OnIsLyricsShadowEffectEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.isLyricsShadowEffectEnabled = (bool)e.NewValue;
    }


    public bool IsLyricsScaleEffectEnabled
    {
        get { return (bool)GetValue(IsLyricsScaleEffectEnabledProperty); }
        set { SetValue(IsLyricsScaleEffectEnabledProperty, value); }
    }

    public static readonly DependencyProperty IsLyricsScaleEffectEnabledProperty =
        DependencyProperty.Register(nameof(IsLyricsScaleEffectEnabled), typeof(bool), typeof(BetterLyric), new PropertyMetadata(true, OnIsLyricsScaleEffectEnabledChanged));

    private static void OnIsLyricsScaleEffectEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.isLyricsScaleEffectEnabled = (bool)e.NewValue;
        ctl.RequestAnimationRefresh();
    }


    public int LyricsScaleEffectLongSyllableDuration
    {
        get { return (int)GetValue(LyricsScaleEffectLongSyllableDurationProperty); }
        set { SetValue(LyricsScaleEffectLongSyllableDurationProperty, value); }
    }

    public static readonly DependencyProperty LyricsScaleEffectLongSyllableDurationProperty =
        DependencyProperty.Register(nameof(LyricsScaleEffectLongSyllableDuration), typeof(int), typeof(BetterLyric), new PropertyMetadata(700, OnLyricsScaleEffectLongSyllableDurationChanged));

    private static void OnLyricsScaleEffectLongSyllableDurationChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.lyricsScaleEffectLongSyllableDuration = (int)e.NewValue;
        ctl.RequestAnimationRefresh();
    }


    public bool IsLyricsScaleEffectAmountAutoAdjust
    {
        get { return (bool)GetValue(IsLyricsScaleEffectAmountAutoAdjustProperty); }
        set { SetValue(IsLyricsScaleEffectAmountAutoAdjustProperty, value); }
    }

    public static readonly DependencyProperty IsLyricsScaleEffectAmountAutoAdjustProperty =
        DependencyProperty.Register(nameof(IsLyricsScaleEffectAmountAutoAdjust), typeof(bool), typeof(BetterLyric), new PropertyMetadata(true, OnIsLyricsScaleEffectAmountAutoAdjustChanged));

    private static void OnIsLyricsScaleEffectAmountAutoAdjustChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.isLyricsScaleEffectAmountAutoAdjust = (bool)e.NewValue;
    }


    public int LyricsScaleEffectAmount
    {
        get { return (int)GetValue(LyricsScaleEffectAmountProperty); }
        set { SetValue(LyricsScaleEffectAmountProperty, value); }
    }

    public static readonly DependencyProperty LyricsScaleEffectAmountProperty =
        DependencyProperty.Register(nameof(LyricsScaleEffectAmount), typeof(int), typeof(BetterLyric), new PropertyMetadata(115, OnLyricsScaleEffectAmountChanged));

    private static void OnLyricsScaleEffectAmountChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.lyricsScaleEffectAmount = (int)e.NewValue;
    }


    public bool IsLyricsFloatAnimationEnabled
    {
        get { return (bool)GetValue(IsLyricsFloatAnimationEnabledProperty); }
        set { SetValue(IsLyricsFloatAnimationEnabledProperty, value); }
    }

    public static readonly DependencyProperty IsLyricsFloatAnimationEnabledProperty =
        DependencyProperty.Register(nameof(IsLyricsFloatAnimationEnabled), typeof(bool), typeof(BetterLyric), new PropertyMetadata(true, OnIsLyricsFloatAnimationEnabledChanged));

    private static void OnIsLyricsFloatAnimationEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.isLyricsFloatAnimationEnabled = (bool)e.NewValue;
        ctl.RequestAnimationRefresh();
    }


    public bool IsLyricsFloatAnimationAmountAutoAdjust
    {
        get { return (bool)GetValue(IsLyricsFloatAnimationAmountAutoAdjustProperty); }
        set { SetValue(IsLyricsFloatAnimationAmountAutoAdjustProperty, value); }
    }

    public static readonly DependencyProperty IsLyricsFloatAnimationAmountAutoAdjustProperty =
        DependencyProperty.Register(nameof(IsLyricsFloatAnimationAmountAutoAdjust), typeof(bool), typeof(BetterLyric), new PropertyMetadata(true, OnIsLyricsFloatAnimationAmountAutoAdjustChanged));

    private static void OnIsLyricsFloatAnimationAmountAutoAdjustChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.isLyricsFloatAnimationAmountAutoAdjust = (bool)e.NewValue;
    }


    public int LyricsFloatAnimationAmount
    {
        get { return (int)GetValue(LyricsFloatAnimationAmountProperty); }
        set { SetValue(LyricsFloatAnimationAmountProperty, value); }
    }

    public static readonly DependencyProperty LyricsFloatAnimationAmountProperty =
        DependencyProperty.Register(nameof(LyricsFloatAnimationAmount), typeof(int), typeof(BetterLyric), new PropertyMetadata(8, OnLyricsFloatAnimationAmountChanged));

    private static void OnLyricsFloatAnimationAmountChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.lyricsFloatAnimationAmount = (int)e.NewValue;
    }


    public int LyricsFloatAnimationDuration
    {
        get { return (int)GetValue(LyricsFloatAnimationDurationProperty); }
        set { SetValue(LyricsFloatAnimationDurationProperty, value); }
    }

    public static readonly DependencyProperty LyricsFloatAnimationDurationProperty =
        DependencyProperty.Register(nameof(LyricsFloatAnimationDuration), typeof(int), typeof(BetterLyric), new PropertyMetadata(450, OnLyricsFloatAnimationDurationChanged));

    private static void OnLyricsFloatAnimationDurationChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.lyricsFloatAnimationDuration = (int)e.NewValue;
    }

    public AnimationEasingType LyricsScrollEasingType
    {
        get { return (AnimationEasingType)GetValue(LyricsScrollEasingTypeProperty); }
        set { SetValue(LyricsScrollEasingTypeProperty, value); }
    }

    public static readonly DependencyProperty LyricsScrollEasingTypeProperty =
        DependencyProperty.Register(nameof(LyricsScrollEasingType), typeof(AnimationEasingType), typeof(BetterLyric), new PropertyMetadata(AnimationEasingType.Quad, OnLyricsScrollEasingTypeChanged));

    private static void OnLyricsScrollEasingTypeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.lyricsScrollEasingType = (AnimationEasingType)e.NewValue;
    }


    public AnimationEaseMode LyricsScrollEasingMode
    {
        get { return (AnimationEaseMode)GetValue(LyricsScrollEasingModeProperty); }
        set { SetValue(LyricsScrollEasingModeProperty, value); }
    }

    public static readonly DependencyProperty LyricsScrollEasingModeProperty =
        DependencyProperty.Register(nameof(LyricsScrollEasingMode), typeof(AnimationEaseMode), typeof(BetterLyric), new PropertyMetadata(AnimationEaseMode.Out, OnLyricsScrollEasingModeChanged));

    private static void OnLyricsScrollEasingModeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.lyricsScrollEasingMode = (AnimationEaseMode)e.NewValue;
    }


    public int LyricsScrollDuration
    {
        get { return (int)GetValue(LyricsScrollDurationProperty); }
        set { SetValue(LyricsScrollDurationProperty, value); }
    }

    public static readonly DependencyProperty LyricsScrollDurationProperty =
        DependencyProperty.Register(nameof(LyricsScrollDuration), typeof(int), typeof(BetterLyric), new PropertyMetadata(500, OnLyricsScrollDurationChanged));

    private static void OnLyricsScrollDurationChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.lyricsScrollDuration = (int)e.NewValue;
        ctl.RequestAnimationRefresh();
    }


    public int LyricsScrollTopDuration
    {
        get { return (int)GetValue(LyricsScrollTopDurationProperty); }
        set { SetValue(LyricsScrollTopDurationProperty, value); }
    }

    public static readonly DependencyProperty LyricsScrollTopDurationProperty =
        DependencyProperty.Register(nameof(LyricsScrollTopDuration), typeof(int), typeof(BetterLyric), new PropertyMetadata(500, OnLyricsScrollTopDurationChanged));

    private static void OnLyricsScrollTopDurationChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.lyricsScrollTopDuration = (int)e.NewValue;
        ctl.RequestAnimationRefresh();
    }


    public int LyricsScrollBottomDuration
    {
        get { return (int)GetValue(LyricsScrollBottomDurationProperty); }
        set { SetValue(LyricsScrollBottomDurationProperty, value); }
    }

    public static readonly DependencyProperty LyricsScrollBottomDurationProperty =
        DependencyProperty.Register(nameof(LyricsScrollBottomDuration), typeof(int), typeof(BetterLyric), new PropertyMetadata(500, OnLyricsScrollBottomDurationChanged));

    private static void OnLyricsScrollBottomDurationChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.lyricsScrollBottomDuration = (int)e.NewValue;
        ctl.RequestAnimationRefresh();
    }


    public int LyricsScrollTopDelay
    {
        get { return (int)GetValue(LyricsScrollTopDelayProperty); }
        set { SetValue(LyricsScrollTopDelayProperty, value); }
    }

    public static readonly DependencyProperty LyricsScrollTopDelayProperty =
        DependencyProperty.Register(nameof(LyricsScrollTopDelay), typeof(int), typeof(BetterLyric), new PropertyMetadata(0, OnLyricsScrollTopDelayChanged));

    private static void OnLyricsScrollTopDelayChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.lyricsScrollTopDelay = (int)e.NewValue;
        ctl.RequestAnimationRefresh();
    }


    public int LyricsScrollBottomDelay
    {
        get { return (int)GetValue(LyricsScrollBottomDelayProperty); }
        set { SetValue(LyricsScrollBottomDelayProperty, value); }
    }

    public static readonly DependencyProperty LyricsScrollBottomDelayProperty =
        DependencyProperty.Register(nameof(LyricsScrollBottomDelay), typeof(int), typeof(BetterLyric), new PropertyMetadata(0, OnLyricsScrollBottomDelayChanged));

    private static void OnLyricsScrollBottomDelayChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.lyricsScrollBottomDelay = (int)e.NewValue;
        ctl.RequestAnimationRefresh();
    }


    public bool IsFanLyricsEnabled
    {
        get { return (bool)GetValue(IsFanLyricsEnabledProperty); }
        set { SetValue(IsFanLyricsEnabledProperty, value); }
    }

    public static readonly DependencyProperty IsFanLyricsEnabledProperty =
        DependencyProperty.Register(nameof(IsFanLyricsEnabled), typeof(bool), typeof(BetterLyric), new PropertyMetadata(false, OnIsFanLyricsEnabledChanged));

    private static void OnIsFanLyricsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.isFanLyricsEnabled = (bool)e.NewValue;
        ctl.RequestAnimationRefresh();
    }


    public int FanLyricsAngle
    {
        get { return (int)GetValue(FanLyricsAngleProperty); }
        set { SetValue(FanLyricsAngleProperty, value); }
    }

    public static readonly DependencyProperty FanLyricsAngleProperty =
        DependencyProperty.Register(nameof(FanLyricsAngle), typeof(int), typeof(BetterLyric), new PropertyMetadata(30, OnFanLyricsAngleChanged));

    private static void OnFanLyricsAngleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.fanLyricsAngle = (int)e.NewValue;
        ctl.RequestAnimationRefresh();
    }


    public bool Is3DLyricsEnabled
    {
        get { return (bool)GetValue(Is3DLyricsEnabledProperty); }
        set { SetValue(Is3DLyricsEnabledProperty, value); }
    }

    public static readonly DependencyProperty Is3DLyricsEnabledProperty =
        DependencyProperty.Register(nameof(Is3DLyricsEnabled), typeof(bool), typeof(BetterLyric), new PropertyMetadata(false, OnIs3DLyricsEnabledChanged));

    private static void OnIs3DLyricsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.is3DLyricsEnabled = (bool)e.NewValue;

        BetterLyricDebugLog.Write(
            BetterLyricLogCategory.Anim,
            $"Is3DLyricsEnabled -> {ctl.is3DLyricsEnabled}");

        // Матрица 3D пересчитывается только при isLayoutChanged — без этого
        // включение 3D оставляло единичную матрицу до следующего relayout.
        ctl.RequestAnimationRefresh();
    }


    public int Lyrics3DXAngle
    {
        get { return (int)GetValue(Lyrics3DXAngleProperty); }
        set { SetValue(Lyrics3DXAngleProperty, value); }
    }

    public static readonly DependencyProperty Lyrics3DXAngleProperty =
        DependencyProperty.Register(nameof(Lyrics3DXAngle), typeof(int), typeof(BetterLyric), new PropertyMetadata(30, OnLyrics3DXAngleChanged));

    private static void OnLyrics3DXAngleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.lyrics3DXAngle = (int)e.NewValue;
        ctl.RequestAnimationRefresh();
    }


    public int Lyrics3DYAngle
    {
        get { return (int)GetValue(Lyrics3DYAngleProperty); }
        set { SetValue(Lyrics3DYAngleProperty, value); }
    }

    public static readonly DependencyProperty Lyrics3DYAngleProperty =
        DependencyProperty.Register(nameof(Lyrics3DYAngle), typeof(int), typeof(BetterLyric), new PropertyMetadata(0, OnLyrics3DYAngleChanged));

    private static void OnLyrics3DYAngleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.lyrics3DYAngle = (int)e.NewValue;
        ctl.RequestAnimationRefresh();
    }


    public int Lyrics3DZAngle
    {
        get { return (int)GetValue(Lyrics3DZAngleProperty); }
        set { SetValue(Lyrics3DZAngleProperty, value); }
    }

    public static readonly DependencyProperty Lyrics3DZAngleProperty =
        DependencyProperty.Register(nameof(Lyrics3DZAngle), typeof(int), typeof(BetterLyric), new PropertyMetadata(0, OnLyrics3DZAngleChanged));

    private static void OnLyrics3DZAngleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.lyrics3DZAngle = (int)e.NewValue;
        ctl.RequestAnimationRefresh();
    }


    public bool Lyrics3DAutoFitLayout
    {
        get { return (bool)GetValue(Lyrics3DAutoFitLayoutProperty); }
        set { SetValue(Lyrics3DAutoFitLayoutProperty, value); }
    }

    public static readonly DependencyProperty Lyrics3DAutoFitLayoutProperty =
        DependencyProperty.Register(nameof(Lyrics3DAutoFitLayout), typeof(bool), typeof(BetterLyric), new PropertyMetadata(false, OnLyrics3DAutoFitLayoutChanged));

    private static void OnLyrics3DAutoFitLayoutChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.lyrics3DAutoFitLayout = (bool)e.NewValue;

        // Режим подгонки меняет renderLyricsStartX/Y и меняет местами ширину/высоту,
        // поэтому нужен полноценный пересчёт раскладки.
        ctl.RequestRelayout();
    }

    public int Lyrics3DDepth
    {
        get { return (int)GetValue(Lyrics3DDepthProperty); }
        set { SetValue(Lyrics3DDepthProperty, value); }
    }

    public static readonly DependencyProperty Lyrics3DDepthProperty =
        DependencyProperty.Register(nameof(Lyrics3DDepth), typeof(int), typeof(BetterLyric), new PropertyMetadata(1000, OnLyrics3DDepthChanged));

    private static void OnLyrics3DDepthChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.lyrics3DDepth = (int)e.NewValue;
        ctl.RequestAnimationRefresh();
    }


    public bool IsLyricsBrethingEffectEnabled
    {
        get { return (bool)GetValue(IsLyricsBrethingEffectEnabledProperty); }
        set { SetValue(IsLyricsBrethingEffectEnabledProperty, value); }
    }

    public static readonly DependencyProperty IsLyricsBrethingEffectEnabledProperty =
        DependencyProperty.Register(nameof(IsLyricsBrethingEffectEnabled), typeof(bool), typeof(BetterLyric), new PropertyMetadata(false, OnIsLyricsBrethingEffectEnabledChanged));

    private static void OnIsLyricsBrethingEffectEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.isLyricsBrethingEffectEnabled = (bool)e.NewValue;
        ctl.RequestAnimationRefresh();
    }


    public int LyricsBreathingIntensity
    {
        get { return (int)GetValue(LyricsBreathingIntensityProperty); }
        set { SetValue(LyricsBreathingIntensityProperty, value); }
    }

    public static readonly DependencyProperty LyricsBreathingIntensityProperty =
        DependencyProperty.Register(nameof(LyricsBreathingIntensity), typeof(int), typeof(BetterLyric), new PropertyMetadata(80, OnLyricsBreathingIntensityChanged));

    private static void OnLyricsBreathingIntensityChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.lyricsBreathingIntensity = (int)e.NewValue;
    }

    #region Новые эффекты (искажение раскладки, шлейф, караоке-волна, тень)

    /// <summary>
    /// Дополнительное искажение раскладки строки (волна / дуга / зеркало).
    /// Работает поверх веера и 3D и переиспользует хит-тест через
    /// <c>GetTransformedLineCorners</c>.
    /// </summary>
    public LyricsDistortionMode LyricsDistortionMode
    {
        get { return (LyricsDistortionMode)GetValue(LyricsDistortionModeProperty); }
        set { SetValue(LyricsDistortionModeProperty, value); }
    }

    public static readonly DependencyProperty LyricsDistortionModeProperty =
        DependencyProperty.Register(nameof(LyricsDistortionMode), typeof(LyricsDistortionMode), typeof(BetterLyric), new PropertyMetadata(LyricsDistortionMode.None, OnLyricsDistortionModeChanged));

    private static void OnLyricsDistortionModeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.lyricsDistortionMode = (LyricsDistortionMode)e.NewValue;
        ctl.RequestRelayout();
    }

    /// <summary>Амплитуда волны (высота подъёма/спада), px.</summary>
    public double LyricsWaveAmplitude
    {
        get { return (double)GetValue(LyricsWaveAmplitudeProperty); }
        set { SetValue(LyricsWaveAmplitudeProperty, value); }
    }

    public static readonly DependencyProperty LyricsWaveAmplitudeProperty =
        DependencyProperty.Register(nameof(LyricsWaveAmplitude), typeof(double), typeof(BetterLyric), new PropertyMetadata(12.0, OnLyricsWaveAmplitudeChanged));

    private static void OnLyricsWaveAmplitudeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.lyricsWaveAmplitude = (double)e.NewValue;
        ctl.RequestAnimationRefresh();
    }

    /// <summary>Длина волны (расстояние между гребнями), px.</summary>
    public double LyricsWaveLength
    {
        get { return (double)GetValue(LyricsWaveLengthProperty); }
        set { SetValue(LyricsWaveLengthProperty, value); }
    }

    public static readonly DependencyProperty LyricsWaveLengthProperty =
        DependencyProperty.Register(nameof(LyricsWaveLength), typeof(double), typeof(BetterLyric), new PropertyMetadata(220.0, OnLyricsWaveLengthChanged));

    private static void OnLyricsWaveLengthChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.lyricsWaveLength = (double)e.NewValue;
        ctl.RequestAnimationRefresh();
    }

    /// <summary>Скорость бега волны, px/с.</summary>
    public double LyricsWaveSpeed
    {
        get { return (double)GetValue(LyricsWaveSpeedProperty); }
        set { SetValue(LyricsWaveSpeedProperty, value); }
    }

    public static readonly DependencyProperty LyricsWaveSpeedProperty =
        DependencyProperty.Register(nameof(LyricsWaveSpeed), typeof(double), typeof(BetterLyric), new PropertyMetadata(60.0, OnLyricsWaveSpeedChanged));

    private static void OnLyricsWaveSpeedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.lyricsWaveSpeed = (double)e.NewValue;
        ctl.RequestAnimationRefresh();
    }

    /// <summary>Степень изгиба дуги (0 — плоско, 100 — сильный изгиб).</summary>
    public double LyricsCurveAmount
    {
        get { return (double)GetValue(LyricsCurveAmountProperty); }
        set { SetValue(LyricsCurveAmountProperty, value); }
    }

    public static readonly DependencyProperty LyricsCurveAmountProperty =
        DependencyProperty.Register(nameof(LyricsCurveAmount), typeof(double), typeof(BetterLyric), new PropertyMetadata(30.0, OnLyricsCurveAmountChanged));

    private static void OnLyricsCurveAmountChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.lyricsCurveAmount = (double)e.NewValue;
        ctl.RequestAnimationRefresh();
    }

    /// <summary>Радиус дуги, px (больше — положе изгиб).</summary>
    public double LyricsCurveRadius
    {
        get { return (double)GetValue(LyricsCurveRadiusProperty); }
        set { SetValue(LyricsCurveRadiusProperty, value); }
    }

    public static readonly DependencyProperty LyricsCurveRadiusProperty =
        DependencyProperty.Register(nameof(LyricsCurveRadius), typeof(double), typeof(BetterLyric), new PropertyMetadata(600.0, OnLyricsCurveRadiusChanged));

    private static void OnLyricsCurveRadiusChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.lyricsCurveRadius = (double)e.NewValue;
        ctl.RequestAnimationRefresh();
    }

    /// <summary>Зеркало: отражение текста по горизонтали (как «водоём»).</summary>
    public bool IsLyricsMirrorEnabled
    {
        get { return (bool)GetValue(IsLyricsMirrorEnabledProperty); }
        set { SetValue(IsLyricsMirrorEnabledProperty, value); }
    }

    public static readonly DependencyProperty IsLyricsMirrorEnabledProperty =
        DependencyProperty.Register(nameof(IsLyricsMirrorEnabled), typeof(bool), typeof(BetterLyric), new PropertyMetadata(false, OnIsLyricsMirrorEnabledChanged));

    private static void OnIsLyricsMirrorEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.isLyricsMirrorEnabled = (bool)e.NewValue;
        ctl.RequestAnimationRefresh();
    }

    /// <summary>Шлейф: полупрозрачные копии предыдущих кадров строки.</summary>
    public bool IsLyricsTrailEffectEnabled
    {
        get { return (bool)GetValue(IsLyricsTrailEffectEnabledProperty); }
        set { SetValue(IsLyricsTrailEffectEnabledProperty, value); }
    }

    public static readonly DependencyProperty IsLyricsTrailEffectEnabledProperty =
        DependencyProperty.Register(nameof(IsLyricsTrailEffectEnabled), typeof(bool), typeof(BetterLyric), new PropertyMetadata(false, OnIsLyricsTrailEffectEnabledChanged));

    private static void OnIsLyricsTrailEffectEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.isLyricsTrailEffectEnabled = (bool)e.NewValue;
        ctl.RequestAnimationRefresh();
    }

    /// <summary>Количество копий шлейфа.</summary>
    public int LyricsTrailLength
    {
        get { return (int)GetValue(LyricsTrailLengthProperty); }
        set { SetValue(LyricsTrailLengthProperty, value); }
    }

    public static readonly DependencyProperty LyricsTrailLengthProperty =
        DependencyProperty.Register(nameof(LyricsTrailLength), typeof(int), typeof(BetterLyric), new PropertyMetadata(3, OnLyricsTrailLengthChanged));

    private static void OnLyricsTrailLengthChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.lyricsTrailLength = (int)e.NewValue;
        ctl.RequestAnimationRefresh();
    }

    /// <summary>Смещение каждой копии шлейфа, px.</summary>
    public double LyricsTrailOffset
    {
        get { return (double)GetValue(LyricsTrailOffsetProperty); }
        set { SetValue(LyricsTrailOffsetProperty, value); }
    }

    public static readonly DependencyProperty LyricsTrailOffsetProperty =
        DependencyProperty.Register(nameof(LyricsTrailOffset), typeof(double), typeof(BetterLyric), new PropertyMetadata(6.0, OnLyricsTrailOffsetChanged));

    private static void OnLyricsTrailOffsetChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.lyricsTrailOffset = (double)e.NewValue;
        ctl.RequestAnimationRefresh();
    }

    /// <summary>Непрозрачность первой копии шлейфа, %.</summary>
    public double LyricsTrailOpacity
    {
        get { return (double)GetValue(LyricsTrailOpacityProperty); }
        set { SetValue(LyricsTrailOpacityProperty, value); }
    }

    public static readonly DependencyProperty LyricsTrailOpacityProperty =
        DependencyProperty.Register(nameof(LyricsTrailOpacity), typeof(double), typeof(BetterLyric), new PropertyMetadata(30.0, OnLyricsTrailOpacityChanged));

    private static void OnLyricsTrailOpacityChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.lyricsTrailOpacity = (double)e.NewValue;
        ctl.RequestAnimationRefresh();
    }

    /// <summary>Караоке-волна: бегущая волна яркости/масштаба по символам.</summary>
    public bool IsLyricsKaraokeWaveEnabled
    {
        get { return (bool)GetValue(IsLyricsKaraokeWaveEnabledProperty); }
        set { SetValue(IsLyricsKaraokeWaveEnabledProperty, value); }
    }

    public static readonly DependencyProperty IsLyricsKaraokeWaveEnabledProperty =
        DependencyProperty.Register(nameof(IsLyricsKaraokeWaveEnabled), typeof(bool), typeof(BetterLyric), new PropertyMetadata(false, OnIsLyricsKaraokeWaveEnabledChanged));

    private static void OnIsLyricsKaraokeWaveEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.isLyricsKaraokeWaveEnabled = (bool)e.NewValue;
        ctl.RequestAnimationRefresh();
    }

    /// <summary>Ширина караоке-волны в долях от строки (0..1).</summary>
    public double LyricsKaraokeWaveWidth
    {
        get { return (double)GetValue(LyricsKaraokeWaveWidthProperty); }
        set { SetValue(LyricsKaraokeWaveWidthProperty, value); }
    }

    public static readonly DependencyProperty LyricsKaraokeWaveWidthProperty =
        DependencyProperty.Register(nameof(LyricsKaraokeWaveWidth), typeof(double), typeof(BetterLyric), new PropertyMetadata(0.35, OnLyricsKaraokeWaveWidthChanged));

    private static void OnLyricsKaraokeWaveWidthChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.lyricsKaraokeWaveWidth = (double)e.NewValue;
        ctl.RequestAnimationRefresh();
    }

    /// <summary>Во сколько раз волна усиливает масштаб символа.</summary>
    public double LyricsKaraokeWaveBoost
    {
        get { return (double)GetValue(LyricsKaraokeWaveBoostProperty); }
        set { SetValue(LyricsKaraokeWaveBoostProperty, value); }
    }

    public static readonly DependencyProperty LyricsKaraokeWaveBoostProperty =
        DependencyProperty.Register(nameof(LyricsKaraokeWaveBoost), typeof(double), typeof(BetterLyric), new PropertyMetadata(1.35, OnLyricsKaraokeWaveBoostChanged));

    private static void OnLyricsKaraokeWaveBoostChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.lyricsKaraokeWaveBoost = (double)e.NewValue;
        ctl.RequestAnimationRefresh();
    }

    /// <summary>Размытие тени текста, px.</summary>
    public double LyricsShadowBlur
    {
        get { return (double)GetValue(LyricsShadowBlurProperty); }
        set { SetValue(LyricsShadowBlurProperty, value); }
    }

    public static readonly DependencyProperty LyricsShadowBlurProperty =
        DependencyProperty.Register(nameof(LyricsShadowBlur), typeof(double), typeof(BetterLyric), new PropertyMetadata(4.0, OnLyricsShadowBlurChanged));

    private static void OnLyricsShadowBlurChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.lyricsShadowBlur = (double)e.NewValue;
        ctl.RequestAnimationRefresh();
    }

    /// <summary>Смещение тени по X, px.</summary>
    public double LyricsShadowOffsetX
    {
        get { return (double)GetValue(LyricsShadowOffsetXProperty); }
        set { SetValue(LyricsShadowOffsetXProperty, value); }
    }

    public static readonly DependencyProperty LyricsShadowOffsetXProperty =
        DependencyProperty.Register(nameof(LyricsShadowOffsetX), typeof(double), typeof(BetterLyric), new PropertyMetadata(0.0, OnLyricsShadowOffsetXChanged));

    private static void OnLyricsShadowOffsetXChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.lyricsShadowOffsetX = (double)e.NewValue;
        ctl.RequestAnimationRefresh();
    }

    /// <summary>Смещение тени по Y, px.</summary>
    public double LyricsShadowOffsetY
    {
        get { return (double)GetValue(LyricsShadowOffsetYProperty); }
        set { SetValue(LyricsShadowOffsetYProperty, value); }
    }

    public static readonly DependencyProperty LyricsShadowOffsetYProperty =
        DependencyProperty.Register(nameof(LyricsShadowOffsetY), typeof(double), typeof(BetterLyric), new PropertyMetadata(2.0, OnLyricsShadowOffsetYChanged));

    private static void OnLyricsShadowOffsetYChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.lyricsShadowOffsetY = (double)e.NewValue;
        ctl.RequestAnimationRefresh();
    }

    /// <summary>Цвет тени текста.</summary>
    public Color LyricsShadowColor
    {
        get { return (Color)GetValue(LyricsShadowColorProperty); }
        set { SetValue(LyricsShadowColorProperty, value); }
    }

    public static readonly DependencyProperty LyricsShadowColorProperty =
        DependencyProperty.Register(nameof(LyricsShadowColor), typeof(Color), typeof(BetterLyric),
            new PropertyMetadata(Color.FromArgb(160, 0, 0, 0), OnLyricsShadowColorChanged));

    private static void OnLyricsShadowColorChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.lyricsShadowColor = (Color)e.NewValue;
        ctl.RequestAnimationRefresh();
    }

    /// <summary>
    /// Motion blur: временно усиливать размытие строк на быстром скролле —
    /// имитация смаза при быстром движении полотна.
    /// </summary>
    public bool IsMotionBlurEnabled
    {
        get { return (bool)GetValue(IsMotionBlurEnabledProperty); }
        set { SetValue(IsMotionBlurEnabledProperty, value); }
    }

    public static readonly DependencyProperty IsMotionBlurEnabledProperty =
        DependencyProperty.Register(nameof(IsMotionBlurEnabled), typeof(bool), typeof(BetterLyric), new PropertyMetadata(false, OnIsMotionBlurEnabledChanged));

    private static void OnIsMotionBlurEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.isMotionBlurEnabled = (bool)e.NewValue;
        ctl.RequestAnimationRefresh();
    }

    /// <summary>Величина motion blur на пике скорости скролла.</summary>
    public double MotionBlurAmount
    {
        get { return (double)GetValue(MotionBlurAmountProperty); }
        set { SetValue(MotionBlurAmountProperty, value); }
    }

    public static readonly DependencyProperty MotionBlurAmountProperty =
        DependencyProperty.Register(nameof(MotionBlurAmount), typeof(double), typeof(BetterLyric), new PropertyMetadata(6.0, OnMotionBlurAmountChanged));

    private static void OnMotionBlurAmountChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.motionBlurAmount = (double)e.NewValue;
    }

    /// <summary>
    /// Анти-алиасинг для 3D: рендер слоя в увеличенном масштабе с последующим
    /// уменьшением (supersampling) — сглаживает края текста при перспективе.
    /// </summary>
    public bool Is3DSupersamplingEnabled
    {
        get { return (bool)GetValue(Is3DSupersamplingEnabledProperty); }
        set { SetValue(Is3DSupersamplingEnabledProperty, value); }
    }

    public static readonly DependencyProperty Is3DSupersamplingEnabledProperty =
        DependencyProperty.Register(nameof(Is3DSupersamplingEnabled), typeof(bool), typeof(BetterLyric), new PropertyMetadata(false, OnIs3DSupersamplingEnabledChanged));

    private static void OnIs3DSupersamplingEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.is3DSupersamplingEnabled = (bool)e.NewValue;
        ctl.RequestAnimationRefresh();
    }

    /// <summary>Кратность supersampling для 3D (2 = 2x2, 3 = 3x3).</summary>
    public int Lyrics3DSupersamplingScale
    {
        get { return (int)GetValue(Lyrics3DSupersamplingScaleProperty); }
        set { SetValue(Lyrics3DSupersamplingScaleProperty, value); }
    }

    public static readonly DependencyProperty Lyrics3DSupersamplingScaleProperty =
        DependencyProperty.Register(nameof(Lyrics3DSupersamplingScale), typeof(int), typeof(BetterLyric), new PropertyMetadata(2, OnLyrics3DSupersamplingScaleChanged));

    private static void OnLyrics3DSupersamplingScaleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.lyrics3DSupersamplingScale = (int)e.NewValue;
        ctl.RequestAnimationRefresh();
    }

    /// <summary>
    /// Кэш трансформированных углов для хит-теста: ограничивать перебор строк
    /// видимым диапазоном вместо всех строк (ускоряет наведение при большом тексте).
    /// </summary>
    public bool IsMouseHitCacheEnabled
    {
        get { return (bool)GetValue(IsMouseHitCacheEnabledProperty); }
        set { SetValue(IsMouseHitCacheEnabledProperty, value); }
    }

    public static readonly DependencyProperty IsMouseHitCacheEnabledProperty =
        DependencyProperty.Register(nameof(IsMouseHitCacheEnabled), typeof(bool), typeof(BetterLyric), new PropertyMetadata(true, OnIsMouseHitCacheEnabledChanged));

    private static void OnIsMouseHitCacheEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (BetterLyric)d;
        ctl.isMouseHitCacheEnabled = (bool)e.NewValue;
    }

    #endregion
}
