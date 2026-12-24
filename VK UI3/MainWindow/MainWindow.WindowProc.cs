using System;
using System.IO;
using System.Runtime.InteropServices;
using VK_UI3.Services;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.WindowsAndMessaging;
using WinRT.Interop;

namespace VK_UI3
{
    /// <summary>
    /// Низкоуровневая интеграция с Win32: подмена оконной процедуры (subclassing),
    /// обработка системных сообщений (горячие клавиши, медиа-клавиши, минимальный размер)
    /// и загрузка иконки окна.
    /// Часть partial-класса <see cref="MainWindow"/>.
    /// </summary>
    public sealed partial class MainWindow
    {
        #region System Integration
        private void LoadIcon(string aIconName)
        {
            string iconPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, aIconName);
            var hwnd = new HWND(WindowNative.GetWindowHandle(this));
            iIcon = PInvoke.LoadImage(null, iconPath, GDI_IMAGE_TYPE.IMAGE_ICON, 128, 128, IMAGE_FLAGS.LR_LOADFROMFILE);
            PInvoke.SendMessage(hwnd, PInvoke.WM_SETICON, new WPARAM(0), new LPARAM(iIcon.DangerousGetHandle()));
        }

        private void SubClassing()
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            if (hwnd == IntPtr.Zero)
            {
                int error = Marshal.GetLastWin32Error();
                throw new InvalidOperationException($"Failed to get window handler: error code {error}");
            }

            newWndProc = new(NewWindowProc);
            oldWndProc = SetWindowLong((HWND)hwnd, WINDOW_LONG_PTR_INDEX.GWL_WNDPROC, Marshal.GetFunctionPointerForDelegate(newWndProc));

            if (oldWndProc == IntPtr.Zero)
            {
                int error = Marshal.GetLastWin32Error();
                throw new InvalidOperationException($"Failed to set GWL_WNDPROC: error code {error}");
            }
        }

        private const uint WM_HOTKEY = 0x0312;
        private const uint WM_APPCOMMAND = 0x0319;

        private IntPtr NewWindowProc(HWND hWnd, uint Msg, WPARAM wParam, IntPtr lParam)
        {
            if (Msg == WM_HOTKEY)
            {
                int hotkeyId = (int)(wParam.Value);

                // Передаём в HotkeyService (пользовательские горячие клавиши)
                HotkeyService.Instance?.HandleHotkeyPressed(hotkeyId);
                return IntPtr.Zero;
            }

            if (Msg == WM_APPCOMMAND)
            {
                // Медиа-клавиши обрабатываются через MediaPlayerService.
                // WM_APPCOMMAND приходит, когда окно в фокусе.
                // Когда окно свёрнуто - SystemMediaTransportControls обрабатывает глобально.
                const int APPCOMMAND_MASK = 0xF000;
                int cmd = (int)((lParam.ToInt64() >> 16) & 0xFFFF) & ~APPCOMMAND_MASK;
                MediaPlayerService.HandleAppCommand(cmd);
                return IntPtr.Zero;
            }

            if (Msg == WM_GETMINMAXINFO)
            {
                var dpi = PInvoke.GetDpiForWindow(hWnd);
                float scalingFactor = (float)dpi / 96;

                var minMaxInfo = Marshal.PtrToStructure<MINMAXINFO>(lParam);
                minMaxInfo.ptMinTrackSize.x = (int)(700 * scalingFactor);
                minMaxInfo.ptMinTrackSize.y = (int)(500 * scalingFactor);
                Marshal.StructureToPtr(minMaxInfo, lParam, true);
            }

            WNDPROC oldWndProcDelegate = (WNDPROC)Marshal.GetDelegateForFunctionPointer(oldWndProc, typeof(WNDPROC));
            return PInvoke.CallWindowProc(oldWndProcDelegate, hWnd, Msg, wParam, lParam);
        }

        private static IntPtr SetWindowLong(HWND hWnd, WINDOW_LONG_PTR_INDEX nIndex, IntPtr newProc)
        {
            if (Environment.Is64BitOperatingSystem)
            {
#if X64
                return PInvoke.SetWindowLongPtr(hWnd, nIndex, newProc);
#endif
            }
            return new IntPtr(PInvoke.SetWindowLong(hWnd, nIndex, newProc.ToInt32()));
        }
        #endregion

        #region Structs for Window Processing
        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int x;
            public int y;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MINMAXINFO
        {
            public POINT ptReserved;
            public POINT ptMaxSize;
            public POINT ptMaxPosition;
            public POINT ptMinTrackSize;
            public POINT ptMaxTrackSize;
        }
        #endregion
    }
}
