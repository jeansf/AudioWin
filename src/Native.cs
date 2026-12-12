using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace AudioWin
{
    internal static class Native
    {
        const int GWL_EXSTYLE = -20;
        const long WS_EX_TOOLWINDOW = 0x00000080;
        const long WS_EX_APPWINDOW = 0x00040000;
        const long WS_EX_NOACTIVATE = 0x08000000;

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
        static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
        static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        [DllImport("user32.dll")]
        static extern bool SetForegroundWindow(IntPtr hWnd);

        /// <summary>Tira a janela do Alt+Tab (e, se pedido, impede que ela roube o foco).</summary>
        public static void MakeToolWindow(IntPtr hwnd, bool noActivate)
        {
            long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
            ex = (ex | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW;
            if (noActivate) ex |= WS_EX_NOACTIVATE;
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex));
        }

        public static void ForceForeground(IntPtr hwnd)
        {
            try { SetForegroundWindow(hwnd); } catch { /* ignore */ }
        }

        public static void OpenUri(string uri)
        {
            try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); }
            catch (Exception ex) { Log.Error(ex); }
        }

        public static void Run(string file, string args)
        {
            try { Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = true }); }
            catch (Exception ex) { Log.Error(ex); }
        }
    }

    /// <summary>Iniciar com o Windows (HKCU\...\Run).</summary>
    internal static class AutoStart
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "AudioWin";

        public static bool IsEnabled()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey, false);
                return key?.GetValue(RunName) != null;
            }
            catch { return false; }
        }

        /// <summary>Apaga um valor antigo do Run. Retorna true se ele existia.</summary>
        public static bool RemoveLegacy(string name)
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey, true);
                if (key?.GetValue(name) == null) return false;
                key.DeleteValue(name, false);
                return true;
            }
            catch (Exception ex) { Log.Error(ex); return false; }
        }

        public static void Set(bool enable)
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey, true) ?? Registry.CurrentUser.CreateSubKey(RunKey);
                if (enable && Environment.ProcessPath != null)
                    key.SetValue(RunName, "\"" + Environment.ProcessPath + "\"");
                else
                    key.DeleteValue(RunName, false);
            }
            catch (Exception ex) { Log.Error(ex); }
        }
    }
}
