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

/// <summary>
/// Дополнительные виды искажения раскладки строки (в пару к вееру/3D).
/// Работают поверх уже существующих переходов (AngleTransition/YOffsetTransition)
/// и переиспользуют <c>GetTransformedLineCorners</c> в хит-тесте мыши.
/// </summary>
public enum LyricsDistortionMode
{
    /// <summary>Без дополнительного искажения.</summary>
    None,

    /// <summary>Волна: строка смещается по Y синусоидой вдоль X (per-char).</summary>
    Wave,

    /// <summary>Арка/дуга: строки изгибаются по окружности (per-char).</summary>
    Curve,

    /// <summary>Зеркало: отражение текста по горизонтали, как «водоём».</summary>
    Mirror,
}
