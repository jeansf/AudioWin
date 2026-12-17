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

        [StructLayout(LayoutKind.Sequential)]
        struct RECT { public int Left, Top, Right, Bottom; }

        delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

        /// <summary>
        /// Topo (em pixels) da janela mais alta do DockWin que encosta na borda de baixo
        /// (<paramref name="bottomPx"/>) dentro da faixa horizontal [<paramref name="leftPx"/>, <paramref name="rightPx"/>].
        /// Com o DockWin ocultando a barra de tarefas, a área útil vai até o fim da tela e a ilha
        /// dele (sempre por cima) cobriria o painel. null = nada no caminho.
        /// </summary>
        public static int? DockTopAt(int leftPx, int rightPx, int bottomPx)
        {
            try
            {
                var pids = new System.Collections.Generic.HashSet<uint>();
                foreach (var p in Process.GetProcessesByName("DockWin"))
                {
                    pids.Add((uint)p.Id);
                    p.Dispose();
                }
                if (pids.Count == 0) return null;

                int? top = null;
                EnumWindows((h, _) =>
                {
                    GetWindowThreadProcessId(h, out uint pid);
                    if (!pids.Contains(pid) || !IsWindowVisible(h) || !GetWindowRect(h, out var r)) return true;
                    bool overlaps = r.Right > leftPx && r.Left < rightPx;
                    bool atBottom = r.Bottom >= bottomPx - 2 && r.Top < bottomPx;
                    if (overlaps && atBottom && (top == null || r.Top < top)) top = r.Top;
                    return true;
                }, IntPtr.Zero);
                return top;
            }
            catch (Exception ex) { Log.Error(ex); return null; }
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
