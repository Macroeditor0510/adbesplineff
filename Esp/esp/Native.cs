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

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    public struct MODULEENTRY32
    {
        public uint dwSize, th32ModuleID, th32ProcessID, GlblcntUsage, ProccntUsage;
        public IntPtr modBaseAddr;
        public uint modBaseSize;
        public IntPtr hModule;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szModule;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExePath;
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

        public const uint TH32CS_SNAPMODULE = 0x00000008;
        public const uint TH32CS_SNAPMODULE32 = 0x00000010;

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
        [DllImport("kernel32.dll")]
        public static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
        public static extern bool Module32First(IntPtr snap, ref MODULEENTRY32 me);
        [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
        public static extern bool Module32Next(IntPtr snap, ref MODULEENTRY32 me);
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

        public static bool IsAdmin()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                    return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        public static Process FindProcess(string[] names)
        {
            foreach (string n in names)
            {
                Process[] all = Process.GetProcessesByName(n);
                if (all.Length > 0) return all[0];
            }
            return null;
        }

        public static List<MODULEENTRY32> Modules(int pid)
        {
            List<MODULEENTRY32> list = new List<MODULEENTRY32>();
            IntPtr snap = CreateToolhelp32Snapshot(TH32CS_SNAPMODULE | TH32CS_SNAPMODULE32, (uint)pid);
            if (snap == new IntPtr(-1)) return list;
            MODULEENTRY32 me = new MODULEENTRY32();
            me.dwSize = (uint)Marshal.SizeOf(typeof(MODULEENTRY32));
            if (Module32First(snap, ref me))
            {
                do
                {
                    list.Add(me);
                    me = new MODULEENTRY32();
                    me.dwSize = (uint)Marshal.SizeOf(typeof(MODULEENTRY32));
                }
                while (Module32Next(snap, ref me));
            }
            CloseHandle(snap);
            return list;
        }

        public static IntPtr FindMainWindow(int pid)
        {
            IntPtr found = IntPtr.Zero;
            EnumWindows(delegate (IntPtr h, IntPtr l)
            {
                uint p;
                GetWindowThreadProcessId(h, out p);
                if (p != (uint)pid) return true;
                if (!IsWindowVisible(h)) return true;
                RECT r;
                if (!GetClientRect(h, out r)) return true;
                if (r.Right - r.Left < 200 || r.Bottom - r.Top < 200) return true;
                found = h;
                return false;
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