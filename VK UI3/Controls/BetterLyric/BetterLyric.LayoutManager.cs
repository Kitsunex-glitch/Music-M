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
    /// <summary>
    /// 重排歌词，Y 轴从 0 刻度开始算
    /// </summary>
    /// <param name="resourceCreator"></param>
    /// <param name="lyricsData"></param>
    /// <param name="status"></param>
    /// <param name="appSettings"></param>
    /// <param name="canvasWidth"></param>
    /// <param name="canvasHeight"></param>
    /// <param name="lyricsWidth"></param>
    /// <param name="lyricsHeight"></param>
    internal void MeasureAndArrange(
        ICanvasResourceCreator resourceCreator,
        IList<RenderLyricsLine>? lines,
        double canvasWidth,
        double canvasHeight,
        double lyricsWidth,
        double lyricsHeight)
    {
        if (lines == null || resourceCreator == null)
        {
            BetterLyricDebugLog.Write(
                BetterLyricLogCategory.Layout,
                $"MeasureAndArrange: пропуск (lines={(lines == null ? "null" : "ok")}, creator={(resourceCreator == null ? "null" : "ok")})");
            return;
        }

        bool isLogLayout = BetterLyricDebugLog.IsEnabled(BetterLyricLogCategory.Layout);

        // 计算字体大小
        int originalFontSize, phoneticFontSize, translatedFontSize;

        if (isDynamicLyricsFontSize)
        {
            var lyricsLayoutMetrics = LyricsLayoutHelper.CalculateLayout(canvasWidth, canvasHeight);

            phoneticFontSize = (int)lyricsLayoutMetrics.TransliterationSize;
            originalFontSize = (int)lyricsLayoutMetrics.MainLyricsSize;
            translatedFontSize = (int)lyricsLayoutMetrics.TranslationSize;
        }
        else
        {
            phoneticFontSize = phoneticLyricsFontSize;
            originalFontSize = originalLyricsFontSize;
            translatedFontSize = translatedLyricsFontSize;
        }

        // Общий масштаб текста (множитель размера шрифта).
        double fontScale = Math.Clamp(lyricsFontSizeScale, 0.1, 4.0);
        if (Math.Abs(fontScale - 1.0) > 0.001)
        {
            originalFontSize = Math.Max(1, (int)Math.Round(originalFontSize * fontScale));
            translatedFontSize = Math.Max(1, (int)Math.Round(translatedFontSize * fontScale));
            phoneticFontSize = Math.Max(1, (int)Math.Round(phoneticFontSize * fontScale));
        }

        var fontWeight = lyricsFontWeight;

        if (isLogLayout)
        {
            BetterLyricDebugLog.Write(
                BetterLyricLogCategory.Layout,
                $"MeasureAndArrange: canvas={canvasWidth:0.#}x{canvasHeight:0.#}, area={lyricsWidth:0.#}x{lyricsHeight:0.#}, " +
                $"font={originalFontSize}/{translatedFontSize}/{phoneticFontSize}, weight={fontWeight}, " +
                $"phonetic={isPhoneticEnabled}, translation={isTranslationEnabled}, wrap={autoWrap}, align={lyricsAlignmentType}, orient={lyricsLineContentOrientation}");
        }

        // 排版
        double currentX = 0;
        double currentY = 0;

        int emptyLayouts = 0;

        foreach (var line in lines)
        {
            if (line == null) continue;

            double actualWidth = 0;

            line.RecreateTextLayout(
                resourceCreator,
                isPhoneticEnabled,
                isTranslationEnabled,
                phoneticFontSize, originalFontSize, translatedFontSize,
                fontWeight,
                lyricsCJKFontFamily, lyricsWesternFontFamily,
                lyricsWidth, lyricsHeight,
                lyricsAlignmentType, autoWrap, lyricsLineContentOrientation
            );

            line.RecreateTextGeometry();

            line.DisposeCaches();

            // 左上角坐标
            line.TopLeftPosition = new Vector2((float)currentX, (float)currentY);
            // 注音层
            line.TertiaryPosition = line.TopLeftPosition;
            if (line.TertiaryTextLayout != null)
            {
                currentY += line.TertiaryTextLayout.LayoutBounds.Height;
                currentY += (line.TertiaryTextLayout.LayoutBounds.Height / Math.Max(1, line.TertiaryTextLayout.LineCount)) * lyricsLineInnerSpacingFactor; // 间距
                actualWidth = Math.Max(actualWidth, line.TertiaryTextLayout.LayoutBounds.Width);
            }

            // 原文层
            line.PrimaryPosition = new Vector2((float)currentX, (float)currentY);
            if (line.PrimaryTextLayout != null)
            {
                currentY += line.PrimaryTextLayout.LayoutBounds.Height;
                actualWidth = Math.Max(actualWidth, line.PrimaryTextLayout.LayoutBounds.Width);
            }

            switch (lyricsLineContentOrientation)
            {
                case LyricsContentOrientation.Horizontal:
                    // 翻译层
                    line.SecondaryPosition = new Vector2(
                        (float)(currentX + lyricsWidth / 2),
                        (float)(line.TertiaryPosition.Y + (currentY - line.TertiaryPosition.Y) / 2 - (line.SecondaryTextLayout?.LayoutBounds.Height ?? 0) / 2));
                    if (line.SecondaryTextLayout != null)
                    {
                        currentY = Math.Max(line.SecondaryPosition.Y + line.SecondaryTextLayout.LayoutBounds.Height, currentY);
                        actualWidth += line.SecondaryTextLayout.LayoutBounds.Width;
                    }
                    break;
                case LyricsContentOrientation.Vertical:
                    // 翻译层
                    currentY += (line.SecondaryTextLayout?.LayoutBounds.Height ?? 0) / Math.Max(1, line.SecondaryTextLayout?.LineCount ?? 1) * lyricsLineInnerSpacingFactor; // 间距
                    line.SecondaryPosition = new Vector2((float)currentX, (float)currentY);
                    if (line.SecondaryTextLayout != null)
                    {
                        currentY += line.SecondaryTextLayout.LayoutBounds.Height;
                        actualWidth = Math.Max(actualWidth, line.SecondaryTextLayout.LayoutBounds.Width);
                    }
                    break;
                default:
                    break;
            }

            // 右下角坐标
            line.BottomRightPosition = new Vector2((float)currentX + (float)actualWidth, (float)currentY);

            // 行间距
            if (line.PrimaryTextLayout != null)
            {
                // LineCount может быть 0 для пустого текста — защита от деления на ноль,
                // из-за которой межстрочный интервал не добавлялся вовсе.
                int lineCount = Math.Max(1, line.PrimaryTextLayout.LineCount);
                currentY += (line.PrimaryTextLayout.LayoutBounds.Height / lineCount) * lyricsLineOverallSpacingFactor;
            }

            line.TopLeftPosition = line.PrimaryTextLayout?.HorizontalAlignment switch
            {
                CanvasHorizontalAlignment.Left => line.TopLeftPosition,
                CanvasHorizontalAlignment.Center => line.TopLeftPosition.AddX((float)((lyricsWidth - actualWidth) / 2)),
                CanvasHorizontalAlignment.Right => line.TopLeftPosition.AddX((float)(lyricsWidth - actualWidth)),
                _ => line.TopLeftPosition
            };

            line.BottomRightPosition = line.PrimaryTextLayout?.HorizontalAlignment switch
            {
                CanvasHorizontalAlignment.Left => line.BottomRightPosition,
                CanvasHorizontalAlignment.Center => line.BottomRightPosition.AddX((float)((lyricsWidth - actualWidth) / 2)),
                CanvasHorizontalAlignment.Right => line.BottomRightPosition.AddX((float)(lyricsWidth - actualWidth)),
                _ => line.BottomRightPosition
            };

            // 更新中心点
            double centerY = (line.TopLeftPosition.Y + line.BottomRightPosition.Y) / 2;

            line.CenterPosition = line.PrimaryTextLayout?.HorizontalAlignment switch
            {
                CanvasHorizontalAlignment.Left => new Vector2(0, (float)centerY),
                CanvasHorizontalAlignment.Center => new Vector2((float)(lyricsWidth / 2), (float)centerY),
                CanvasHorizontalAlignment.Right => new Vector2((float)(lyricsWidth), (float)centerY),
                _ => line.CenterPosition,
            };

            line.RecreateRenderChars(lyricsFontStrokeWidth);

            if (line.PrimaryTextLayout == null || line.PrimaryTextLayout.LayoutBounds.Width <= 0)
            {
                emptyLayouts++;

                if (isLogLayout)
                {
                    BetterLyricDebugLog.Write(
                        BetterLyricLogCategory.Layout,
                        $"  Строка '{TruncateForLog(line.PrimaryText, 30)}' (lane={line.LaneIndex}) не имеет валидного Layout: " +
                        $"layout={(line.PrimaryTextLayout == null ? "null" : $"{line.PrimaryTextLayout.LayoutBounds.Width:0.##}x{line.PrimaryTextLayout.LayoutBounds.Height:0.##}")}, " +
                        $"chars={line.PrimaryRenderChars.Count}, syllables={line.PrimaryRenderSyllables.Count}");
                }
            }
        }

        if (isLogLayout)
        {
            // Проверка монотонности: центр каждой строки должен быть ниже предыдущего.
            // Нарушение означает, что CenterPosition рассинхронизирован с раскладкой —
            // тогда CalculateTargetScrollOffset даёт неверную цель и прилипание «прыгает».
            int monotonicBreaks = 0;
            double previousCenter = double.NegativeInfinity;
            int firstBreakIndex = -1;

            for (int i = 0; i < lines.Count; i++)
            {
                var l = lines[i];
                if (l?.PrimaryTextLayout == null) continue;

                if (l.CenterPosition.Y <= previousCenter)
                {
                    if (firstBreakIndex < 0) firstBreakIndex = i;
                    monotonicBreaks++;
                }

                previousCenter = l.CenterPosition.Y;
            }

            BetterLyricDebugLog.WriteAlways(
                BetterLyricLogCategory.Layout,
                $"MeasureAndArrange готово: строк={lines.Count}, высота={currentY:0.##}, пустых Layout={emptyLayouts}, " +
                $"нарушений порядка CenterPosition={monotonicBreaks}" +
                (firstBreakIndex >= 0 ? $" (первое на строке {firstBreakIndex})" : ""));

            if (monotonicBreaks > 0)
            {
                for (int i = 0; i < Math.Min(lines.Count, 8); i++)
                {
                    var l = lines[i];
                    BetterLyricDebugLog.Write(
                        BetterLyricLogCategory.Layout,
                        $"  [{i}] top={l.TopLeftPosition.Y:0.#} bottom={l.BottomRightPosition.Y:0.#} " +
                        $"center={l.CenterPosition.Y:0.#} h={(l.PrimaryTextLayout?.LayoutBounds.Height ?? 0):0.#} " +
                        $"lines={l.PrimaryTextLayout?.LineCount ?? 0} lane={l.LaneIndex}");
                }
            }
        }
    }

    private static string TruncateForLog(string? text, int maxLength)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        return text.Length <= maxLength ? text : text.Substring(0, maxLength) + "…";
    }

    /// <summary>
    /// 计算为了让当前歌词行的竖直几何中心点对齐到 0（原点），画布应该移动的距离（从画布最初始状态计算的值）
    /// </summary>
    internal static double? CalculateTargetScrollOffset(
        IList<RenderLyricsLine>? lines,
        int playingLineIndex)
    {
        if (lines == null || lines.Count == 0) return null;

        var currentLine = lines.ElementAtOrDefault(playingLineIndex);

        if (currentLine?.PrimaryTextLayout == null) return null;

        return -currentLine.CenterPosition.Y;
    }

    /// <summary>
    /// 计算当前屏幕可见的行范围
    /// 返回值: (StartVisibleIndex, EndVisibleIndex)
    /// </summary>
    internal static (int Start, int End) CalculateVisibleRange(
        IList<RenderLyricsLine>? lines,
        double currentScrollOffset,
        double lyricsY,
        double lyricsHeight,
        double canvasHeight,
        double playingLineTopOffsetFactor
    )
    {
        if (lines == null || lines.Count == 0) return (-1, -1);

        double offset = currentScrollOffset + lyricsY + lyricsHeight * playingLineTopOffsetFactor;

        int start = FindFirstVisibleLine(lines, offset, lyricsY);
        int end = FindLastVisibleLine(lines, offset, lyricsY, lyricsHeight, canvasHeight);

        // 修正边界情况
        if (start != -1 && end == -1)
        {
            end = lines.Count - 1;
        }

        return (start, end);
    }

    internal static (int Start, int End) CalculateMaxRange(IList<RenderLyricsLine>? lines)
    {
        if (lines == null || lines.Count == 0) return (-1, -1);

        return (0, lines.Count - 1);
    }

    internal static double CalculateActualHeight(IList<RenderLyricsLine>? lines)
    {
        if (lines == null || lines.Count == 0) return 0;

        return lines.Last().BottomRightPosition.Y;
    }

    internal static void CalculateLanes(IList<RenderLyricsLine>? lines, int toleranceMs = 50)
    {
        if (lines == null) return;
        var lanesEndMs = new List<int> { 0 };

        foreach (var line in lines)
        {
            var start = line.StartMs;
            var end = line.EndMs;

            int assignedLane = -1;
            for (int i = 0; i < lanesEndMs.Count; i++)
            {
                if (lanesEndMs[i] <= start + toleranceMs)
                {
                    assignedLane = i;
                    break;
                }
            }

            if (assignedLane == -1)
            {
                assignedLane = lanesEndMs.Count;
                lanesEndMs.Add(0);
            }

            lanesEndMs[assignedLane] = end ?? 0;
            line.LaneIndex = assignedLane;
        }
    }

    /// <summary>
    /// Параметры трансформаций, которые рендерер применяет к строкам при отрисовке
    /// (масштаб, веер/fan, 3D). Хит-тест должен использовать те же трансформации,
    /// иначе область наведения мыши не совпадает с видимым текстом.
    /// </summary>
    internal readonly struct MouseHitTransformParams
    {
        public bool IsFanEnabled { get; init; }
        public float FanLyricsAngle { get; init; }
        public bool Is3DEnabled { get; init; }
        public Matrix4x4 ThreeDimMatrix { get; init; }
        public double LyricsX { get; init; }
        public double LyricsWidth { get; init; }

        /// <summary>Зеркало текста по горизонтали — влияет на видимые углы строки.</summary>
        public bool IsMirrorEnabled { get; init; }

        /// <summary>Искажение раскладки (волна / дуга) — сдвигает строку по Y по X.</summary>
        public LyricsDistortionMode DistortionMode { get; init; }
        public double WavePhase { get; init; }
        public double WaveAmplitude { get; init; }
        public double WaveLength { get; init; }
        public double CurveAmount { get; init; }
        public double CurveRadius { get; init; }

        /// <summary>
        /// Ограничить перебор строк видимым диапазоном (оптимизация хит-теста).
        /// -1 — перебирать все строки.
        /// </summary>
        public int VisibleStart { get; init; }
        public int VisibleEnd { get; init; }
    }

    internal static int FindMouseHoverLineIndex(
        IList<RenderLyricsLine>? lines,
        bool isMouseInLyricsArea,
        Point mousePosition,
        double currentScrollOffset,
        double lyricsHeight,
        double playingLineTopOffsetFactor
    )
        => FindMouseHoverLineIndex(
            lines,
            isMouseInLyricsArea,
            mousePosition,
            currentScrollOffset,
            lyricsHeight,
            playingLineTopOffsetFactor,
            default);

    internal static int FindMouseHoverLineIndex(
        IList<RenderLyricsLine>? lines,
        bool isMouseInLyricsArea,
        Point mousePosition,
        double currentScrollOffset,
        double lyricsHeight,
        double playingLineTopOffsetFactor,
        MouseHitTransformParams transform
    )
    {
        if (!isMouseInLyricsArea) return -1;

        if (lines == null || lines.Count == 0) return -1;

        double yOffsetBase = currentScrollOffset + lyricsHeight * playingLineTopOffsetFactor;

        // Трансформации не заданы (fan/3D/зеркало/искажение выключены): поведение прежнее —
        // бинарный поиск по «сырому» Y и проверка «сырого» прямоугольника.
        bool hasTransform = transform.IsFanEnabled
            || transform.Is3DEnabled
            || transform.IsMirrorEnabled
            || transform.DistortionMode is LyricsDistortionMode.Wave or LyricsDistortionMode.Curve;
        if (!hasTransform)
        {
            int left = 0, right = lines.Count - 1, result = -1;
            while (left <= right)
            {
                int mid = (left + right) / 2;
                var line = lines[mid];
                if (line.PrimaryTextLayout == null) break;
                double lineBottomY = yOffsetBase + line.BottomRightPosition.Y;
                if (lineBottomY >= mousePosition.Y)
                {
                    result = mid;
                    right = mid - 1;
                }
                else { left = mid + 1; }
            }

            if (result != -1)
            {
                var line = lines[result];
                double lineLeftX = line.TopLeftPosition.X;
                double lineRightX = line.BottomRightPosition.X;
                double lineTopY = yOffsetBase + line.TopLeftPosition.Y;
                if (mousePosition.X < lineLeftX || mousePosition.X > lineRightX || mousePosition.Y < lineTopY)
                {
                    result = -1;
                }
            }

            return result;
        }

        // Есть трансформации: экранный Y строки больше не монотонен относительно
        // «сырого», поэтому бинарный поиск неприменим — идём линейно и проверяем
        // трансформированный (видимый) прямоугольник каждой строки.
        //
        // Оптимизация: если задан видимый диапазон, перебираем только его
        // (плюс запас ±2 строки на случай частично видимых строк на границе).
        // Раньше перебирались ВСЕ строки каждый кадр — при большом тексте это
        // заметно нагружало наведение мыши.
        int scanStart = 0;
        int scanEnd = lines.Count - 1;
        if (transform.VisibleStart >= 0 && transform.VisibleEnd >= transform.VisibleStart)
        {
            scanStart = Math.Max(0, transform.VisibleStart - 2);
            scanEnd = Math.Min(lines.Count - 1, transform.VisibleEnd + 2);
        }

        int bestIndex = -1;
        // Для выбора при наложении используем площадь наклонного четырёхугольника.
        double bestArea = double.MaxValue;

        Span<Vector2> quad = stackalloc Vector2[4];

        for (int i = scanStart; i <= scanEnd; i++)
        {
            var line = lines[i];
            if (line == null || line.PrimaryTextLayout == null) continue;
            if (line.PrimaryTextLayout.LayoutBounds.Width <= 0) continue;

            // 4 трансформированных (видимых) угла строки.
            GetTransformedLineCorners(line, yOffsetBase, transform, quad);

            // Проверяем попадание в САМ наклонный четырёхугольник, а не в его
            // прямоугольную оболочку (AABB). Иначе при веере/3D наведение
            // срабатывало бы в «мёртвых» углах вокруг текста.
            if (IsPointInQuad(mousePosition.X, mousePosition.Y, quad))
            {
                double area = QuadArea(quad);
                if (area < bestArea)
                {
                    bestArea = area;
                    bestIndex = i;
                }
            }
        }

        return bestIndex;
    }

    /// <summary>
    /// Вычисляет 4 экранных угла строки (TL, TR, BR, BL), повторяя ту же цепочку
    /// трансформаций, что и <c>LyricsRenderer.DrawLyrics</c>:
    /// масштаб вокруг центра → поворот веера → сдвиг → (опционально) 3D-матрица
    /// с перспективным делением. Именно эти углы образуют видимый наклонный
    /// четырёхугольник строки, по которому и надо проверять наведение мыши.
    /// </summary>
    private static void GetTransformedLineCorners(
        RenderLyricsLine line, double yOffsetBase, MouseHitTransformParams transform, Span<Vector2> result)
    {
        var topLeft = line.TopLeftPosition;
        var bottomRight = line.BottomRightPosition;
        var center = line.CenterPosition;

        // 4 угла «сырого» прямоугольника строки (в координатах раскладки).
        Span<Vector2> corners =
        [
            new Vector2(topLeft.X, topLeft.Y),
            new Vector2(bottomRight.X, topLeft.Y),
            new Vector2(bottomRight.X, bottomRight.Y),
            new Vector2(topLeft.X, bottomRight.Y),
        ];

        double xOffset = transform.LyricsX;
        // yOffsetBase = currentScrollOffset + lyricsHeight * playingLineTopOffsetFactor
        // (та же модель, что у «сырого» хит-теста: сырая позиция + скролл).
        double yOffset = yOffsetBase;

        // rotationX и добавка к xOffset для веера — точно как в рендерере.
        double rotationX = transform.FanLyricsAngle < 0 ? transform.LyricsWidth : 0;
        rotationX += transform.LyricsWidth / 2 * (transform.FanLyricsAngle < 0 ? 1 : -1);

        if (transform.IsFanEnabled)
        {
            xOffset += Math.Abs(line.AngleTransition.Value) / (Math.PI / 2) * transform.LyricsWidth / 2
                * (transform.FanLyricsAngle < 0 ? 1 : -1);
        }

        // Искажение раскладки (волна / дуга): наклонный четырёхугольник строки —
        // верхние углы смещаются по Y по X. Для волны/дуги используем среднюю фазу
        // по X верхних углов (упрощение — линия как целое).
        if (transform.DistortionMode is LyricsDistortionMode.Wave or LyricsDistortionMode.Curve)
        {
            for (int c = 0; c < corners.Length; c++)
            {
                double nx = (corners[c].X - center.X);
                double dy;
                if (transform.DistortionMode == LyricsDistortionMode.Wave)
                {
                    double length = Math.Max(1.0, transform.WaveLength);
                    dy = Math.Sin((nx / length) * Math.PI * 2 + transform.WavePhase) * transform.WaveAmplitude;
                }
                else
                {
                    double radius = Math.Max(1.0, transform.CurveRadius);
                    double halfWidth = Math.Max(1.0, transform.LyricsWidth / 2);
                    double norm = Math.Clamp(nx / halfWidth, -1.0, 1.0);
                    double amount = transform.CurveAmount / 100.0 * radius * 0.15;
                    dy = (1.0 - norm * norm) * amount - amount * 0.5;
                }
                corners[c] = new Vector2(corners[c].X, corners[c].Y + (float)dy);
            }
        }

        // Матрица 2D-трансформации: масштаб вокруг центра → поворот веера → зеркало → сдвиг.
        var m = Matrix3x2.CreateScale((float)line.ScaleTransition.Value, center);
        if (transform.IsFanEnabled)
        {
            m *= Matrix3x2.CreateRotation((float)line.AngleTransition.Value, new Vector2((float)rotationX, center.Y));
        }
        if (transform.IsMirrorEnabled)
        {
            m *= Matrix3x2.CreateScale(-1f, 1f, center);
        }
        m *= Matrix3x2.CreateTranslation((float)xOffset, (float)yOffset);

        for (int c = 0; c < corners.Length; c++)
        {
            var p = Vector2.Transform(corners[c], m);

            if (transform.Is3DEnabled)
            {
                p = TransformPoint3D(p, transform.ThreeDimMatrix);
            }

            result[c] = p;
        }
    }

    /// <summary>
    /// Проверка попадания точки в четырёхугольник (в порядке TL, TR, BR, BL).
    /// Разбиваем на два треугольника и проверяем поочерёдно — устойчиво как к
    /// выпуклым, так и к слегка невыпуклым (при перспективе) четырёхугольникам.
    /// </summary>
    private static bool IsPointInQuad(double x, double y, ReadOnlySpan<Vector2> quad)
    {
        return IsPointInTriangle(x, y, quad[0], quad[1], quad[2])
            || IsPointInTriangle(x, y, quad[0], quad[2], quad[3]);
    }

    private static bool IsPointInTriangle(double x, double y, Vector2 a, Vector2 b, Vector2 c)
    {
        double d1 = Sign(x, y, a, b);
        double d2 = Sign(x, y, b, c);
        double d3 = Sign(x, y, c, a);

        bool hasNeg = d1 < 0 || d2 < 0 || d3 < 0;
        bool hasPos = d1 > 0 || d2 > 0 || d3 > 0;

        return !(hasNeg && hasPos);
    }

    private static double Sign(double x, double y, Vector2 p1, Vector2 p2)
    {
        return (x - p2.X) * (p1.Y - p2.Y) - (p1.X - p2.X) * (y - p2.Y);
    }

    /// <summary>
    /// Площадь четырёхугольника (сумма площадей двух треугольников).
    /// </summary>
    private static double QuadArea(ReadOnlySpan<Vector2> quad)
    {
        return Math.Abs(TriangleArea(quad[0], quad[1], quad[2]))
            + Math.Abs(TriangleArea(quad[0], quad[2], quad[3]));
    }

    private static double TriangleArea(Vector2 a, Vector2 b, Vector2 c)
    {
        return 0.5 * ((b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y));
    }

    /// <summary>
    /// Применяет 3D-матрицу (с перспективой) к 2D-точке и проецирует обратно в 2D.
    /// Повторяет эффект <c>Transform3DEffect</c> из рендерера: точка (x, y, 0)
    /// умножается на матрицу, результат делится на w.
    /// </summary>
    private static Vector2 TransformPoint3D(Vector2 point, Matrix4x4 matrix)
    {
        var v = new Vector4(point.X, point.Y, 0f, 1f);
        var r = Vector4.Transform(v, matrix);

        // Перспективное деление. При w <= 0 точка за камерой — считаем её далеко,
        // чтобы не давать ложных попаданий.
        if (Math.Abs(r.W) < 1e-6f)
        {
            return new Vector2(float.MaxValue, float.MaxValue);
        }

        return new Vector2(r.X / r.W, r.Y / r.W);
    }

    /// <summary>
    /// Первая строка, которая ещё не полностью ушла выше экрана
    /// (её низ ниже верхней границы видимой области).
    /// </summary>
    private static int FindFirstVisibleLine(IList<RenderLyricsLine> lines, double offset, double lyricsY)
    {
        int left = 0, right = lines.Count - 1, result = -1;

        while (left <= right)
        {
            int mid = (left + right) / 2;
            var line = lines[mid];
            if (line.PrimaryTextLayout == null) break;

            // Экранная Y нижней границы строки.
            double bottomOnScreen = offset + line.BottomRightPosition.Y;

            if (bottomOnScreen >= 0)
            {
                result = mid;
                right = mid - 1;
            }
            else
            {
                left = mid + 1;
            }
        }

        return result;
    }

    /// <summary>
    /// Последняя строка, которая ещё не полностью ушла ниже экрана
    /// (её верх выше нижней границы видимой области).
    /// <para>
    /// Раньше здесь искалась ПЕРВАЯ строка за нижней границей — из-за этого диапазон
    /// обрывался на первой же невидимой строке и часть текста не рисовалась.
    /// </para>
    /// </summary>
    private static int FindLastVisibleLine(IList<RenderLyricsLine> lines, double offset, double lyricsY, double lyricsHeight, double canvasHeight)
    {
        int left = 0, right = lines.Count - 1, result = -1;

        while (left <= right)
        {
            int mid = (left + right) / 2;
            var line = lines[mid];
            if (line.PrimaryTextLayout == null) break;

            // Экранная Y верхней границы строки.
            double topOnScreen = offset + line.TopLeftPosition.Y;

            if (topOnScreen <= canvasHeight)
            {
                result = mid;
                left = mid + 1;
            }
            else
            {
                right = mid - 1;
            }
        }

        return result;
    }
}
