using Microsoft.UI;
using System;
using Windows.UI;

namespace VK_UI3.Confetti;

/// <summary>
/// Хелпер для преобразования HEX-строк в Color (аналог DevWinUI.ColorHelper).
/// </summary>
internal static class ColorHelper
{
    public static Color GetColorFromHex(string hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
            return Colors.Transparent;

        var str = hex.TrimStart('#');

        // Дополняем альфой, если её нет.
        if (str.Length == 6)
            str = "FF" + str;
        else if (str.Length == 3)
            str = "FF" + new string([str[0], str[0], str[1], str[1], str[2], str[2]]);

        if (str.Length != 8)
            return Colors.Transparent;

        byte a = Convert.ToByte(str.Substring(0, 2), 16);
        byte r = Convert.ToByte(str.Substring(2, 2), 16);
        byte g = Convert.ToByte(str.Substring(4, 2), 16);
        byte b = Convert.ToByte(str.Substring(6, 2), 16);

        return Color.FromArgb(a, r, g, b);
    }
}
