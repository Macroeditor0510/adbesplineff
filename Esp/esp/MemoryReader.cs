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
        public ulong ModuleEnd;
        public string LastError = "";

        public bool Attached { get { return _h != IntPtr.Zero; } }

        public bool Attach(string[] processNames, ulong forcedBase)
        {
            Process p = Native.FindProcess(processNames);
            if (p == null) { LastError = "proceso no encontrado"; return false; }
            Pid = p.Id;
            _h = Native.OpenProcess(Native.PROCESS_VM_READ | Native.PROCESS_QUERY_INFORMATION, false, Pid);
            if (_h == IntPtr.Zero)
            {
                LastError = "OpenProcess fallo (err " + Marshal.GetLastWin32Error() + ")";
                return false;
            }
            bool w;
            Native.IsWow64Process(_h, out w);
            _wow64 = w && !EspConfig.Arch64;

            ulong b = 0;
            if (forcedBase != 0)
            {
                if (IsElf(forcedBase)) b = forcedBase;
                else LastError = "base 0x" + forcedBase.ToString("X") + " sin cabecera ELF";
            }
            if (b == 0)
            {
                if (!ScanForElf(out b))
                {
                    if (LastError.Length == 0) LastError = "no encontre libil2cpp.so en memoria";
                    Dispose();
                    return false;
                }
            }

            ModuleBase = b;
            ModuleEnd = EstimateEnd(b);
            return true;
        }

        public bool IsElf(ulong addr)
        {
            byte[] m = new byte[4];
            if (!Read(addr, m, 4)) return false;
            return m[0] == 0x7F && m[1] == (byte)'E' && m[2] == (byte)'L' && m[3] == (byte)'F';
        }

        bool ScanForElf(out ulong found)
        {
            found = 0;
            ulong addr = 0x10000;
            int sz = Marshal.SizeOf(typeof(Native.MEMORY_BASIC_INFORMATION));
            Native.MEMORY_BASIC_INFORMATION mbi;
            while (addr < 0x100000000UL &&
                   Native.VirtualQueryEx(_h, (IntPtr)(long)addr, out mbi, (IntPtr)sz) != IntPtr.Zero)
            {
                ulong b = (ulong)mbi.BaseAddress.ToInt64();
                ulong s = (ulong)mbi.RegionSize.ToInt64();
                if (s == 0) break;
                if (mbi.State == Native.MEM_COMMIT && IsElf(b)) { found = b; return true; }
                addr = b + s;
                if (addr <= b) break;
            }
            return false;
        }

        // En BlueStacks el invitado va en un mapeo plano: no sirve comparar AllocationBase.
        // Se avanza mientras las regiones esten comprometidas, con techo amplio para cubrir un .so de 167 MB.
        ulong EstimateEnd(ulong baseAddr)
        {
            ulong end = baseAddr + 0x1000;
            ulong addr = baseAddr;
            ulong limit = baseAddr + 0x20000000UL;
            int sz = Marshal.SizeOf(typeof(Native.MEMORY_BASIC_INFORMATION));
            Native.MEMORY_BASIC_INFORMATION mbi;
            while (addr < limit &&
                   Native.VirtualQueryEx(_h, (IntPtr)(long)addr, out mbi, (IntPtr)sz) != IntPtr.Zero)
            {
                if (mbi.State != Native.MEM_COMMIT) break;
                ulong s = (ulong)mbi.RegionSize.ToInt64();
                if (s == 0) break;
                end = addr + s;
                addr = end;
            }
            if (end <= baseAddr) end = baseAddr + 0x10000000UL;
            return end;
        }

        public bool RvaInModule(ulong rva)
        {
            return ModuleBase != 0 && rva < 0x20000000UL && ModuleBase + rva < ModuleEnd;
        }

        public bool ReadRaw(ulong addr, IntPtr buf, int len, out int got)
        {
            got = 0;
            if (_h == IntPtr.Zero || addr < 0x10000) return false;
            if (!EspConfig.Arch64 && addr > 0xFFFFFFFF) return false;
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
            if (!EspConfig.Arch64) return ReadU32(addr);
            byte[] b = new byte[8];
            if (!Read(addr, b, 8)) return 0;
            return BitConverter.ToUInt64(b, 0);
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
            int off = EspConfig.Arch64 ? 0x10 : (int)Offsets.managed_string_data;
            byte[] b = new byte[len * 2];
            if (!Read(obj + (ulong)off, b, b.Length)) return "";
            return Encoding.Unicode.GetString(b).Trim();
        }

        public static bool Valid(ulong p)
        {
            if (p <= 0x10000) return false;
            if (EspConfig.Arch64) return p < 0x7FFFFFFFFFFFUL && (p & 7) == 0;
            return p < 0xFFF00000 && (p & 3) == 0;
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