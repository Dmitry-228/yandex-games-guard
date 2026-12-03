using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace YandexGamesGuard
{
    internal sealed class WindowInfo
    {
        public IntPtr Handle;
        public int ProcessId;
        public int SessionId;
        public string ClassName = string.Empty;
        public string Title = string.Empty;
        public bool Visible;
        public bool Minimized;

        public override string ToString()
        {
            return ClassName + " | pid=" + ProcessId + " | " + Title;
        }
    }

    /// <summary>Win32 surface used by the guard: windows, sessions, hotkeys, sound.</summary>
    internal static class Native
    {
        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetWindowTextLength(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        public const uint SWP_NOSIZE = 0x0001;
        public const uint SWP_NOMOVE = 0x0002;
        public const uint SWP_NOACTIVATE = 0x0010;
        public const uint SWP_SHOWWINDOW = 0x0040;

        [DllImport("user32.dll")]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        public const uint MOD_ALT = 0x0001;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_SHIFT = 0x0004;
        public const uint MOD_WIN = 0x0008;
        public const uint MOD_NOREPEAT = 0x4000;
        public const int WM_HOTKEY = 0x0312;

        // ---------- low level keyboard hook ----------
        public delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr GetModuleHandle(string lpModuleName);

        public const int WH_KEYBOARD_LL = 13;
        public const int WM_KEYDOWN = 0x0100;
        public const int WM_SYSKEYDOWN = 0x0104;
        public const int WM_KEYUP = 0x0101;
        public const int WM_SYSKEYUP = 0x0105;

        [StructLayout(LayoutKind.Sequential)]
        public struct KBDLLHOOKSTRUCT
        {
            public uint vkCode;
            public uint scanCode;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        // ---------- sound ----------
        [DllImport("winmm.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool PlaySound(string pszSound, IntPtr hmod, uint fdwSound);

        public const uint SND_ASYNC = 0x0001;
        public const uint SND_FILENAME = 0x00020000;
        public const uint SND_LOOP = 0x0008;
        public const uint SND_NODEFAULT = 0x0002;

        public static bool PlayWaveLoop(string path)
        {
            return PlaySound(path, IntPtr.Zero, SND_FILENAME | SND_ASYNC | SND_LOOP | SND_NODEFAULT);
        }

        public static void StopSound()
        {
            PlaySound(null, IntPtr.Zero, 0);
        }

        // ---------- terminal sessions ----------
        [StructLayout(LayoutKind.Sequential)]
        public struct WTS_SESSION_INFO
        {
            public int SessionId;
            [MarshalAs(UnmanagedType.LPWStr)]
            public string pWinStationName;
            public int State;
        }

        public const int WTS_ACTIVE = 0;
        private const int WTSUserName = 5;

        [DllImport("wtsapi32.dll", SetLastError = true)]
        private static extern int WTSEnumerateSessions(IntPtr hServer, int Reserved, int Version, out IntPtr ppSessionInfo, out int pCount);

        [DllImport("wtsapi32.dll")]
        private static extern void WTSFreeMemory(IntPtr pMemory);

        [DllImport("wtsapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool WTSQuerySessionInformation(IntPtr hServer, int sessionId, int wtsInfoClass, out IntPtr ppBuffer, out int pBytesReturned);

        [DllImport("kernel32.dll")]
        private static extern bool ProcessIdToSessionId(uint dwProcessId, out uint pSessionId);

        public static int GetProcessSessionId(int processId)
        {
            uint sid;
            return ProcessIdToSessionId((uint)processId, out sid) ? (int)sid : -1;
        }

        public static int CurrentSessionId
        {
            get { return GetProcessSessionId(System.Diagnostics.Process.GetCurrentProcess().Id); }
        }

        public static List<int> GetActiveSessionIds()
        {
            var result = new List<int>();
            IntPtr buffer;
            int count;
            if (WTSEnumerateSessions(IntPtr.Zero, 0, 1, out buffer, out count) == 0)
                return result;
            try
            {
                int size = Marshal.SizeOf(typeof(WTS_SESSION_INFO));
                for (int i = 0; i < count; i++)
                {
                    IntPtr item = new IntPtr(buffer.ToInt64() + i * size);
                    var info = (WTS_SESSION_INFO)Marshal.PtrToStructure(item, typeof(WTS_SESSION_INFO));
                    if (info.State == WTS_ACTIVE)
                        result.Add(info.SessionId);
                }
            }
            finally
            {
                WTSFreeMemory(buffer);
            }
            return result;
        }

        public static string GetSessionUserName(int sessionId)
        {
            IntPtr buffer;
            int bytes;
            if (!WTSQuerySessionInformation(IntPtr.Zero, sessionId, WTSUserName, out buffer, out bytes) || buffer == IntPtr.Zero)
                return string.Empty;
            try
            {
                return Marshal.PtrToStringUni(buffer) ?? string.Empty;
            }
            finally
            {
                WTSFreeMemory(buffer);
            }
        }

        /// <summary>All visible top level windows of every logged-on session, grouped by session id.</summary>
        public static Dictionary<int, List<WindowInfo>> GetVisibleWindowsBySession()
        {
            var map = new Dictionary<int, List<WindowInfo>>();
            foreach (int sid in GetActiveSessionIds())
                map[sid] = new List<WindowInfo>();

            EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                uint pid;
                GetWindowThreadProcessId(hWnd, out pid);
                int sessionId = GetProcessSessionId((int)pid);
                List<WindowInfo> list;
                if (!map.TryGetValue(sessionId, out list))
                    return true;
                if (!IsWindowVisible(hWnd))
                    return true;
                if (GetWindowTextLength(hWnd) == 0)
                    return true;

                var cls = new StringBuilder(256);
                GetClassName(hWnd, cls, cls.Capacity);
                var title = new StringBuilder(1024);
                GetWindowText(hWnd, title, title.Capacity);

                list.Add(new WindowInfo
                {
                    Handle = hWnd,
                    ProcessId = (int)pid,
                    SessionId = sessionId,
                    ClassName = cls.ToString(),
                    Title = title.ToString(),
                    Visible = true,
                    Minimized = IsIconic(hWnd)
                });
                return true;
            }, IntPtr.Zero);

            return map;
        }

        public static bool IsBrowserWindowClass(string className)
        {
            // Chromium family (Yandex Browser, Chrome, Edge, Opera, Vivaldi, Brave).
            return className.StartsWith("Chrome_WidgetWin", StringComparison.OrdinalIgnoreCase)
                   || className.Equals("MozillaWindowClass", StringComparison.OrdinalIgnoreCase)
                   || className.IndexOf("Yandex", StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
