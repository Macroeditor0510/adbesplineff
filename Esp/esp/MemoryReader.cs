using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace AdbBluestacks.Esp
{
    public sealed class MemoryReader : IDisposable
    {
        IntPtr _h;
        bool _wow64;
        public int Pid;
        public ulong ModuleBase;
        public uint ModuleSize;

        public bool Attached { get { return _h != IntPtr.Zero; } }

        public bool Attach(string[] processNames, string modulePattern)
        {
            Process p = Native.FindProcess(processNames);
            if (p == null) return false;
            Pid = p.Id;
            _h = Native.OpenProcess(Native.PROCESS_VM_READ | Native.PROCESS_QUERY_INFORMATION, false, Pid);
            if (_h == IntPtr.Zero) return false;
            bool w;
            Native.IsWow64Process(_h, out w);
            _wow64 = w;
            if (!ResolveModule(modulePattern)) { Dispose(); return false; }
            return true;
        }

        bool ResolveModule(string pattern)
        {
            List<MODULEENTRY32> mods = Native.Modules(Pid);
            MODULEENTRY32 best = default(MODULEENTRY32);
            bool have = false;
            foreach (MODULEENTRY32 m in mods)
            {
                if (m.szModule == null) continue;
                if (pattern.Length > 0 && m.szModule.IndexOf(pattern, StringComparison.OrdinalIgnoreCase) >= 0)
                { best = m; have = true; break; }
                if (m.modBaseSize > best.modBaseSize) { best = m; have = true; }
            }
            if (!have || best.modBaseAddr == IntPtr.Zero) return false;
            ModuleBase = (ulong)best.modBaseAddr.ToInt64();
            ModuleSize = best.modBaseSize;
            return ModuleBase >= 0x10000;
        }

        public bool ReadRaw(ulong addr, IntPtr buf, int len, out int got)
        {
            got = 0;
            if (_h == IntPtr.Zero || addr < 0x10000 || addr > 0xFFFFFFFF) return false;
            if (_wow64 && IntPtr.Size == 8)
            {
                ulong r;
                int st = Native.NtWow64ReadVirtualMemory64(_h, addr, buf, (ulong)len, out r);
                got = (int)r;
                return st == 0 && got == len;
            }
            IntPtr r2;
            if (!Native.ReadProcessMemory(_h, (IntPtr)(long)addr, buf, (IntPtr)len, out r2)) return false;
            got = (int)r2.ToInt64();
            return got == len;
        }

        public bool Read(ulong addr, byte[] buf, int len)
        {
            IntPtr tmp = Marshal.AllocHGlobal(len);
            try
            {
                int got;
                if (!ReadRaw(addr, tmp, len, out got)) return false;
                Marshal.Copy(tmp, buf, 0, len);
                return true;
            }
            finally { Marshal.FreeHGlobal(tmp); }
        }

        public uint ReadU32(ulong addr)
        {
            byte[] b = new byte[4];
            if (!Read(addr, b, 4)) return 0;
            return BitConverter.ToUInt32(b, 0);
        }

        public int ReadI32(ulong addr)
        {
            byte[] b = new byte[4];
            if (!Read(addr, b, 4)) return 0;
            return BitConverter.ToInt32(b, 0);
        }

        public float ReadF32(ulong addr)
        {
            byte[] b = new byte[4];
            if (!Read(addr, b, 4)) return 0f;
            return BitConverter.ToSingle(b, 0);
        }

        public ulong ReadPtr(ulong addr)
        {
            return ReadU32(addr);
        }

        public Vector3 ReadVec3(ulong addr)
        {
            byte[] b = new byte[12];
            if (!Read(addr, b, 12)) return Vector3.Zero;
            return new Vector3(BitConverter.ToSingle(b, 0), BitConverter.ToSingle(b, 4), BitConverter.ToSingle(b, 8));
        }

        public Quat ReadQuat(ulong addr)
        {
            byte[] b = new byte[16];
            if (!Read(addr, b, 16)) return Quat.Identity;
            return new Quat(BitConverter.ToSingle(b, 0), BitConverter.ToSingle(b, 4), BitConverter.ToSingle(b, 8), BitConverter.ToSingle(b, 12));
        }

        public string ReadManagedString(ulong obj, int max)
        {
            if (!Valid(obj)) return "";
            int len = ReadI32(obj + Offsets.managed_string_length);
            if (len <= 0 || len > max) return "";
            byte[] b = new byte[len * 2];
            if (!Read(obj + Offsets.managed_string_data, b, b.Length)) return "";
            return Encoding.Unicode.GetString(b).Trim();
        }

        public static bool Valid(ulong p)
        {
            return p > 0x10000 && p < 0x7FFF0000 && (p & 3) == 0;
        }

        public bool Alive()
        {
            try { return _h != IntPtr.Zero && !Process.GetProcessById(Pid).HasExited; }
            catch { return false; }
        }

        public void Dispose()
        {
            if (_h != IntPtr.Zero) { Native.CloseHandle(_h); _h = IntPtr.Zero; }
        }
    }
}