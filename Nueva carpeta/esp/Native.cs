using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace AdbBluestacks.Esp
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct SIZE { public int cx, cy; }

    [StructLayout(LayoutKind.Sequential)]
    public struct BLENDFUNCTION
    {
        public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat;
    }

    public static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct MEMORY_BASIC_INFORMATION
        {
            public IntPtr BaseAddress;
            public IntPtr AllocationBase;
            public uint AllocationProtect;
            public IntPtr RegionSize;
            public uint State;
            public uint Protect;
            public uint Type;
        }

        public const int PROCESS_VM_READ = 0x0010;
        public const int PROCESS_QUERY_INFORMATION = 0x0400;

        public const uint MEM_COMMIT = 0x1000;

        public const int WS_EX_LAYERED = 0x00080000;
        public const int WS_EX_TRANSPARENT = 0x00000020;
        public const int WS_EX_TOOLWINDOW = 0x00000080;
        public const int WS_EX_NOACTIVATE = 0x08000000;

        public const uint SWP_NOACTIVATE = 0x0010;
        public const uint SWP_SHOWWINDOW = 0x0040;

        public const byte AC_SRC_OVER = 0x00;
        public const byte AC_SRC_ALPHA = 0x01;
        public const int ULW_ALPHA = 0x02;

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool ReadProcessMemory(IntPtr h, IntPtr addr, IntPtr buf, IntPtr size, out IntPtr read);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool IsWow64Process(IntPtr h, out bool wow64);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr VirtualQueryEx(IntPtr h, IntPtr addr, out MEMORY_BASIC_INFORMATION mbi, IntPtr len);
        [DllImport("user32.dll")]
        public static extern bool GetClientRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")]
        public static extern bool ClientToScreen(IntPtr h, ref POINT p);
        [DllImport("user32.dll")]
        public static extern bool EnumWindows(EnumProc cb, IntPtr l);
        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")]
        public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")]
        public static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref POINT dstPt, ref SIZE size, IntPtr src, ref POINT srcPt, int color, ref BLENDFUNCTION blend, int flags);
        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int vk);
        [DllImport("gdi32.dll")]
        public static extern bool DeleteObject(IntPtr obj);
        [DllImport("ntdll.dll")]
        public static extern int NtWow64ReadVirtualMemory64(IntPtr h, ulong addr, IntPtr buf, ulong size, out ulong read);
        [DllImport("shcore.dll")]
        public static extern int SetProcessDpiAwareness(int level);

        public delegate bool EnumProc(IntPtr h, IntPtr l);
        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);

        public static void EnableDpiAware()
        {
            try { SetProcessDpiAwareness(2); } catch { }
        }

        public static bool Readable(uint protect)
        {
            uint p = protect & 0xFF;
            return p == 0x02 || p == 0x04 || p == 0x08 || p == 0x20 || p == 0x40 || p == 0x80;
        }

        public static Process FindProcess(string[] names)
        {
            if (names == null) return null;
            foreach (string n in names)
            {
                try
                {
                    Process[] all = Process.GetProcessesByName(n);
                    if (all.Length > 0) return all[0];
                }
                catch { }
            }
            return null;
        }

        public static IntPtr FindMainWindow(int pid)
        {
            IntPtr found = IntPtr.Zero;
            long best = 0;
            EnumWindows(delegate (IntPtr h, IntPtr l)
            {
                uint p;
                GetWindowThreadProcessId(h, out p);
                if (p != (uint)pid) return true;
                if (!IsWindowVisible(h)) return true;
                RECT r;
                if (!GetClientRect(h, out r)) return true;
                long a = (long)(r.Right - r.Left) * (r.Bottom - r.Top);
                if (r.Right - r.Left < 200 || r.Bottom - r.Top < 200) return true;
                if (a > best) { best = a; found = h; }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        public static bool ClientRectOnScreen(IntPtr hwnd, out RECT screen)
        {
            screen = new RECT();
            RECT rc;
            if (!GetClientRect(hwnd, out rc)) return false;
            POINT tl = new POINT(); tl.X = rc.Left; tl.Y = rc.Top;
            POINT br = new POINT(); br.X = rc.Right; br.Y = rc.Bottom;
            ClientToScreen(hwnd, ref tl);
            ClientToScreen(hwnd, ref br);
            screen.Left = tl.X; screen.Top = tl.Y; screen.Right = br.X; screen.Bottom = br.Y;
            return true;
        }

        public static bool KeyPressed(int vk)
        {
            return (GetAsyncKeyState(vk) & 0x8000) != 0;
        }
    }
}