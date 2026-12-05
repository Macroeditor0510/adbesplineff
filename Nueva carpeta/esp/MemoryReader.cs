using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace AdbBluestacks.Esp
{
    public enum MemBackend { None, Host, Adb }

    public sealed class MemoryReader : IDisposable
    {
        IntPtr _h;
        bool _wow64;
        public int Pid;          // pid del guest (Android)
        public int HostPid;      // pid de HD-Player
        public ulong ModuleBase;
        public ulong ModuleEnd;
        public ulong Delta;
        public MemBackend Backend = MemBackend.None;
        public string LastError = "";

        string _adb = "", _serial = "";

        readonly Dictionary<ulong, byte[]> _cache = new Dictionary<ulong, byte[]>();
        int _cacheStamp;
        const int BlockShift = 14;
        const ulong BlockSize = 1UL << BlockShift;
        const ulong BlockMask = ~(BlockSize - 1);
        const int MaxBlocks = 800;

        public bool Attached { get { return Backend != MemBackend.None; } }

        // ---------------- attach / calibracion ----------------

        public bool Attach(string[] names, ulong guestBase, string adb, string serial, int pid, int pref, ulong cachedDelta)
        {
            _adb = adb; _serial = serial; Pid = pid; Delta = 0; Backend = MemBackend.None;

            if (guestBase == 0) { LastError = "base del modulo desconocida"; return false; }
            if (string.IsNullOrEmpty(_adb) || string.IsNullOrEmpty(_serial) || pid <= 0)
            { LastError = "sin datos de ADB para leer"; return false; }

            ModuleBase = guestBase;

            byte[] sig = new byte[128];
            int g;
            if (!AdbRead(guestBase, sig, sig.Length, out g) || g < sig.Length)
            { LastError = "no pude leer la cabecera del modulo por ADB"; return false; }
            if (sig[0] != 0x7F || sig[1] != 0x45 || sig[2] != 0x4C || sig[3] != 0x46)
            { LastError = "la base 0x" + guestBase.ToString("X") + " no tiene cabecera ELF"; return false; }

            if (pref != 2)
            {
                Process p = Native.FindProcess(names);
                if (p != null)
                {
                    HostPid = p.Id;
                    _h = Native.OpenProcess(Native.PROCESS_VM_READ | Native.PROCESS_QUERY_INFORMATION, false, HostPid);
                    if (_h != IntPtr.Zero)
                    {
                        bool w;
                        Native.IsWow64Process(_h, out w);
                        _wow64 = w && !EspConfig.Arch64;

                        if (cachedDelta != 0 && Validate(cachedDelta, sig))
                        {
                            Delta = cachedDelta;
                            Backend = MemBackend.Host;
                            EspConfig.Log("delta cacheado valido: 0x" + Delta.ToString("X"));
                        }
                        else if (Calibrate(sig))
                        {
                            Backend = MemBackend.Host;
                            EspConfig.SaveKey("HostDelta", Delta.ToString("X"));
                            EspConfig.Log("delta calibrado: 0x" + Delta.ToString("X"));
                        }
                        else EspConfig.Log("no pude calibrar el mapeo host/guest");
                    }
                    else EspConfig.Log("OpenProcess fallo (err " + Marshal.GetLastWin32Error() + ")");
                }
                else EspConfig.Log("proceso host no encontrado");
            }

            if (Backend == MemBackend.None)
            {
                Backend = MemBackend.Adb;
                if (_h != IntPtr.Zero) { Native.CloseHandle(_h); _h = IntPtr.Zero; }
                EspConfig.Log("backend ADB");
            }
            else EspConfig.Log("backend HOST delta=0x" + Delta.ToString("X"));

            ulong end = ComputeEnd();
            if (end <= ModuleBase) end = ModuleBase + 0x20000000UL;
            ModuleEnd = end;
            return true;
        }

        bool Match(byte[] hay, int at, byte[] sig)
        {
            for (int i = 0; i < sig.Length; i++) if (hay[at + i] != sig[i]) return false;
            return true;
        }

        bool Validate(ulong delta, byte[] sig)
        {
            if (_h == IntPtr.Zero) return false;
            byte[] guest = new byte[64];
            byte[] host = new byte[64];
            int g, hh;
            ulong[] probes = { 0x200000UL, 0x800000UL };
            for (int k = 0; k < probes.Length; k++)
            {
                if (!AdbRead(ModuleBase + probes[k], guest, 64, out g) || g < 64) return false;
                if (!HostReadArr(ModuleBase + probes[k] + delta, host, 64, out hh) || hh < 64) return false;
                for (int i = 0; i < 64; i++) if (guest[i] != host[i]) return false;
            }
            return true;
        }

        bool Calibrate(byte[] sig)
        {
            if (_h == IntPtr.Zero) return false;
            int sz = Marshal.SizeOf(typeof(Native.MEMORY_BASIC_INFORMATION));
            Native.MEMORY_BASIC_INFORMATION mbi;
            ulong addr = 0x10000;
            int start = Environment.TickCount;
            ulong scanned = 0;
            byte[] chunk = new byte[0x100000];

            while (addr < 0x7FFFFFFFFFFFUL && Environment.TickCount - start < 25000 && scanned < 0x180000000UL)
            {
                if (Native.VirtualQueryEx(_h, (IntPtr)(long)addr, out mbi, (IntPtr)sz) == IntPtr.Zero) break;
                ulong b = (ulong)mbi.BaseAddress.ToInt64();
                ulong s = (ulong)mbi.RegionSize.ToInt64();
                if (s == 0) break;
                ulong next = b + s;

                if (mbi.State == Native.MEM_COMMIT && Native.Readable(mbi.Protect) && s >= 0x1000)
                {
                    ulong cur = b;
                    ulong regEnd = b + s;
                    while (cur + (ulong)sig.Length <= regEnd)
                    {
                        int want = (int)Math.Min((ulong)chunk.Length, regEnd - cur);
                        int got;
                        if (!HostReadArr(cur, chunk, want, out got) || got < sig.Length) break;
                        for (int i = 0; i + sig.Length <= got; i += 4)
                        {
                            if (Match(chunk, i, sig))
                            {
                                ulong d = (cur + (ulong)i) - ModuleBase;
                                if (Validate(d, sig)) { Delta = d; return true; }
                            }
                        }
                        scanned += (ulong)got;
                        cur += (ulong)got;
                        if (got < want) break;
                    }
                }
                if (next <= addr) break;
                addr = next;
            }
            return false;
        }

        ulong ComputeEnd()
        {
            byte[] hdr = new byte[0x40];
            int got;
            if (!ReadRaw(ModuleBase, hdr, 0x40, out got) || got < 0x40) return ModuleBase + 0x20000000UL;
            uint phoff = BitConverter.ToUInt32(hdr, 0x1C);
            ushort phentsize = BitConverter.ToUInt16(hdr, 0x2A);
            ushort phnum = BitConverter.ToUInt16(hdr, 0x2C);
            if (phentsize < 0x20 || phnum == 0 || phnum > 64) return ModuleBase + 0x20000000UL;

            ulong maxEnd = 0;
            for (int i = 0; i < phnum; i++)
            {
                byte[] ph = new byte[0x20];
                if (!ReadRaw(ModuleBase + phoff + (ulong)(i * phentsize), ph, 0x20, out got) || got < 0x20) continue;
                if (BitConverter.ToUInt32(ph, 0) != 1) continue;
                ulong e = (ulong)BitConverter.ToUInt32(ph, 0x08) + BitConverter.ToUInt32(ph, 0x14);
                if (e > maxEnd) maxEnd = e;
            }
            if (maxEnd < 0x1000 || maxEnd > 0x40000000UL) return ModuleBase + 0x20000000UL;
            maxEnd = (maxEnd + 0xFFF) & ~0xFFFUL;
            return ModuleBase + maxEnd;
        }

        public List<ulong[]> WritableSegments()
        {
            List<ulong[]> list = new List<ulong[]>();
            byte[] hdr = new byte[0x40];
            int got;
            if (!ReadRaw(ModuleBase, hdr, 0x40, out got) || got < 0x40) return list;
            uint phoff = BitConverter.ToUInt32(hdr, 0x1C);
            ushort phentsize = BitConverter.ToUInt16(hdr, 0x2A);
            ushort phnum = BitConverter.ToUInt16(hdr, 0x2C);
            if (phentsize < 0x20 || phnum == 0 || phnum > 64) return list;

            for (int i = 0; i < phnum; i++)
            {
                byte[] ph = new byte[0x20];
                if (!ReadRaw(ModuleBase + phoff + (ulong)(i * phentsize), ph, 0x20, out got) || got < 0x20) continue;
                if (BitConverter.ToUInt32(ph, 0) != 1) continue;
                uint flags = BitConverter.ToUInt32(ph, 0x18);
                if ((flags & 2) == 0) continue;
                ulong vaddr = BitConverter.ToUInt32(ph, 0x08);
                ulong memsz = BitConverter.ToUInt32(ph, 0x14);
                if (memsz < 0x1000) continue;
                list.Add(new ulong[] { ModuleBase + vaddr, memsz });
            }
            return list;
        }

        public bool RvaInModule(ulong rva)
        {
            if (ModuleBase == 0) return false;
            if (rva == 0 || rva >= 0x20000000UL) return false;
            if (ModuleEnd > ModuleBase && ModuleBase + rva >= ModuleEnd) return false;
            return true;
        }

        // ---------------- lectura ----------------

        bool HostReadArr(ulong hostAddr, byte[] buf, int len, out int got)
        {
            got = 0;
            IntPtr tmp = Marshal.AllocHGlobal(len);
            try
            {
                if (!HostRead(hostAddr, tmp, len, out got)) return false;
                Marshal.Copy(tmp, buf, 0, got);
                return true;
            }
            finally { Marshal.FreeHGlobal(tmp); }
        }

        bool HostRead(ulong hostAddr, IntPtr buf, int len, out int got)
        {
            got = 0;
            if (_h == IntPtr.Zero || hostAddr < 0x10000) return false;
            if (_wow64 && IntPtr.Size == 8)
            {
                ulong r;
                int st = Native.NtWow64ReadVirtualMemory64(_h, hostAddr, buf, (ulong)len, out r);
                got = (int)r;
                return st == 0 && got == len;
            }
            IntPtr r2;
            if (!Native.ReadProcessMemory(_h, (IntPtr)(long)hostAddr, buf, (IntPtr)len, out r2)) return false;
            got = (int)r2.ToInt64();
            return got == len;
        }

        byte[] FetchBlock(ulong blockAddr)
        {
            byte[] cached;
            if (_cache.TryGetValue(blockAddr, out cached)) return cached;

            byte[] data = new byte[(int)BlockSize];
            string inner = "dd if=/proc/" + Pid + "/mem bs=4096 skip="
                       + (blockAddr >> 12).ToString(CultureInfo.InvariantCulture)
                       + " count=4 2>/dev/null | od -An -v -tx1";
            string cmd = "-s " + _serial + (EspConfig.SuMode ? " shell su -c \"" : " shell \"") + inner + "\"";
            string o = Adb(cmd, 8000);
            string[] toks = o.Split(new char[] { ' ', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            int w = 0;
            for (int i = 0; i < toks.Length && w < data.Length; i++)
            {
                string t = toks[i];
                if (t.Length == 1 || t.Length == 2)
                {
                    int v;
                    if (int.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v)) data[w++] = (byte)v;
                }
            }
            if (_cache.Count > MaxBlocks) _cache.Clear();
            _cache[blockAddr] = data;
            return data;
        }

        bool AdbRead(ulong addr, byte[] dst, int len, out int got)
        {
            got = 0;
            if (len <= 0) return true;
            if (addr < 0x10000) return false;
            ulong cur = addr;
            while (got < len)
            {
                ulong b = cur & BlockMask;
                byte[] blk = FetchBlock(b);
                int off = (int)(cur - b);
                int n = Math.Min(len - got, (int)BlockSize - off);
                if (n <= 0) break;
                Array.Copy(blk, off, dst, got, n);
                got += n;
                cur += (ulong)n;
            }
            return got == len;
        }

        public bool ReadRaw(ulong addr, byte[] buf, int len, out int got)
        {
            got = 0;
            if (Backend == MemBackend.Adb) return AdbRead(addr, buf, len, out got);
            if (Backend == MemBackend.Host) return HostReadArr(addr + Delta, buf, len, out got);
            return false;
        }

        public bool Read(ulong addr, byte[] buf, int len)
        {
            int got;
            if (!ReadRaw(addr, buf, len, out got)) return false;
            return got == len;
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
            try { return Encoding.Unicode.GetString(b).Trim(); } catch { return ""; }
        }

        public static bool Valid(ulong p)
        {
            if (p <= 0x10000) return false;
            if (EspConfig.Arch64) return p < 0x7FFFFFFFFFFFUL && (p & 7) == 0;
            return p < 0xFFF00000 && (p & 3) == 0;
        }

        public void Tick()
        {
            if (Environment.TickCount - _cacheStamp > 120) { _cache.Clear(); _cacheStamp = Environment.TickCount; }
        }

        public bool Alive()
        {
            if (Backend == MemBackend.Host)
            {
                try { return _h != IntPtr.Zero && !Process.GetProcessById(HostPid).HasExited; }
                catch { return false; }
            }
            return Backend == MemBackend.Adb;
        }

        public void Dispose()
        {
            if (_h != IntPtr.Zero) { Native.CloseHandle(_h); _h = IntPtr.Zero; }
            Backend = MemBackend.None;
            _cache.Clear();
        }

        // ---------------- utilidades ----------------

        public static string Adb(string adb, string args, int timeoutMs)
        {
            ProcessStartInfo psi = new ProcessStartInfo(adb, args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            StringBuilder sb = new StringBuilder();
            using (Process p = new Process())
            {
                p.StartInfo = psi;
                p.OutputDataReceived += delegate (object s, DataReceivedEventArgs e) { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
                p.ErrorDataReceived += delegate (object s, DataReceivedEventArgs e) { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
                try { p.Start(); } catch (Exception ex) { return ex.Message; }
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } }
                p.WaitForExit();
                lock (sb) return sb.ToString().Trim();
            }
        }

        string Adb(string args, int timeoutMs) { return Adb(_adb, args, timeoutMs); }
    }
}