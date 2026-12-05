using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace AdbBluestacks
{
    class AdbBluestacks
    {
        static string baseDir = AppDomain.CurrentDomain.BaseDirectory;

        static void Log(string msg)
        {
            try { File.AppendAllText(Path.Combine(baseDir, "log.txt"), DateTime.Now.ToString("HH:mm:ss.fff") + "  " + msg + Environment.NewLine); }
            catch { }
        }

        static void Step(bool ok, string msg)
        {
            ConsoleColor old = Console.ForegroundColor;
            Console.ForegroundColor = ok ? ConsoleColor.Green : ConsoleColor.Red;
            Console.WriteLine((ok ? "[OK] " : "[X]  ") + msg);
            Console.ForegroundColor = old;
            Log((ok ? "OK   " : "ERR  ") + msg);
        }
        static void Info(string msg) { Console.WriteLine("[..] " + msg); Log("INFO " + msg); }

        static bool IsAdmin()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                    return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        static bool Elevate(string[] args)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = System.Reflection.Assembly.GetExecutingAssembly().Location;
                psi.Verb = "runas";
                psi.UseShellExecute = true;
                psi.WorkingDirectory = baseDir;
                if (args != null && args.Length > 0)
                {
                    StringBuilder ab = new StringBuilder();
                    foreach (string a in args) ab.Append('"').Append(a).Append("\" ");
                    psi.Arguments = ab.ToString().Trim();
                }
                Process.Start(psi);
                return true;
            }
            catch { return false; }
        }

        static string FindBlueStacksDir()
        {
            string[] keys = { @"SOFTWARE\BlueStacks_nxt", @"SOFTWARE\BlueStacks_nxt_cn", @"SOFTWARE\BlueStacks", @"SOFTWARE\BlueStacks_msi5" };
            foreach (RegistryView view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                foreach (string k in keys)
                {
                    try
                    {
                        using (RegistryKey bas = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                        using (RegistryKey rk = bas.OpenSubKey(k))
                        {
                            if (rk == null) continue;
                            string dir = rk.GetValue("InstallDir") as string;
                            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) return dir;
                        }
                    }
                    catch { }
                }
            string pf = Environment.GetEnvironmentVariable("ProgramFiles") ?? @"C:\Program Files";
            foreach (string g in new[] { Path.Combine(pf, "BlueStacks_nxt"), Path.Combine(pf, "BlueStacks") })
                if (Directory.Exists(g)) return g;
            return null;
        }

        static string FindAdb(string bsDir)
        {
            string local = Path.Combine(baseDir, "adb.exe");
            if (File.Exists(local)) return local;
            string cached = Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? baseDir, @"AdbBluestacks\platform-tools\adb.exe");
            if (File.Exists(cached)) return cached;
            if (bsDir != null)
            {
                string hd = Path.Combine(bsDir, "HD-Adb.exe");
                if (File.Exists(hd)) return hd;
            }
            foreach (string p in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                try { string c = Path.Combine(p.Trim(), "adb.exe"); if (File.Exists(c)) return c; } catch { }
            }
            return null;
        }

        static string DownloadAdb()
        {
            try
            {
                string root = Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? baseDir, "AdbBluestacks");
                Directory.CreateDirectory(root);
                string zip = Path.Combine(root, "platform-tools.zip");
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
                Info("Descargando ADB (platform-tools de Google)...");
                using (WebClient wc = new WebClient())
                    wc.DownloadFile("https://dl.google.com/android/repository/platform-tools-latest-windows.zip", zip);
                string target = Path.Combine(root, "platform-tools");
                if (Directory.Exists(target)) Directory.Delete(target, true);
                ZipFile.ExtractToDirectory(zip, root);
                File.Delete(zip);
                string adb = Path.Combine(target, "adb.exe");
                return File.Exists(adb) ? adb : null;
            }
            catch { return null; }
        }

        static int Run(string exe, string args, int timeoutMs, out string output)
        {
            ProcessStartInfo psi = new ProcessStartInfo(exe, args);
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
                try { p.Start(); } catch (Exception ex) { output = ex.Message; return -1; }
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } output = sb.ToString().Trim(); return -2; }
                p.WaitForExit();
                output = sb.ToString().Trim();
                return p.ExitCode;
            }
        }

        static string Adb(string adb, string args, int timeoutMs)
        {
            string o;
            Run(adb, args, timeoutMs, out o);
            return o;
        }

        static string ConfText()
        {
            string pd = Environment.GetEnvironmentVariable("ProgramData") ?? @"C:\ProgramData";
            foreach (string c in new[] { Path.Combine(pd, @"BlueStacks_nxt\bluestacks.conf"), Path.Combine(pd, @"BlueStacks_nxt_cn\bluestacks.conf"), Path.Combine(pd, @"BlueStacks\bluestacks.conf") })
            {
                if (!File.Exists(c)) continue;
                try
                {
                    using (FileStream fs = new FileStream(c, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (StreamReader sr = new StreamReader(fs)) return sr.ReadToEnd();
                }
                catch { }
            }
            return "";
        }

        static int PortForInstance(string name)
        {
            if (string.IsNullOrEmpty(name)) return 0;
            Match m = Regex.Match(ConfText(), @"bst\.instance\." + Regex.Escape(name) + @"\.adb_port=""(\d+)""");
            return m.Success ? int.Parse(m.Groups[1].Value) : 0;
        }

        static List<int> CandidatePorts(int forced)
        {
            if (forced > 0) return new List<int> { forced };
            List<int> ports = new List<int>();
            foreach (Match m in Regex.Matches(ConfText(), @"bst\.instance\.[^.\r\n]+\.adb_port=""(\d+)"""))
            {
                int p = int.Parse(m.Groups[1].Value);
                if (!ports.Contains(p)) ports.Add(p);
            }
            foreach (int p in new[] { 5555, 5565, 5575, 5585, 5595 }) if (!ports.Contains(p)) ports.Add(p);
            return ports;
        }

        static string TryConnect(string adb, List<int> ports)
        {
            foreach (int p in ports)
            {
                string target = "127.0.0.1:" + p;
                string o = Adb(adb, "connect " + target, 10000);
                if (o.IndexOf("connected to", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    o.IndexOf("cannot", StringComparison.OrdinalIgnoreCase) < 0 &&
                    o.IndexOf("failed", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    string state;
                    Run(adb, "-s " + target + " get-state", 5000, out state);
                    if (state.Trim() == "device") return target;
                }
            }
            return null;
        }

        // Reengancha el serial tras reiniciarse adbd. Devuelve null si no hay forma.
        static string EnsureSerial(string adb, List<int> ports, string current)
        {
            for (int i = 0; i < 15; i++)
            {
                if (!string.IsNullOrEmpty(current))
                {
                    string state;
                    Run(adb, "-s " + current + " get-state", 5000, out state);
                    if (state.Trim() == "device") return current;
                }
                string s2 = TryConnect(adb, ports);
                if (s2 != null) return s2;
                Thread.Sleep(2000);
            }
            return null;
        }

        static bool IsRoot(string adb, string serial)
        {
            string id = Adb(adb, "-s " + serial + " shell id", 8000);
            return id.IndexOf("uid=0", StringComparison.Ordinal) >= 0;
        }

        static int Finish(int code)
        {
            Console.WriteLine();
            Console.WriteLine("Pulsa una tecla para salir...");
            try { Console.ReadKey(true); } catch { }
            return code;
        }

        static string GamePid(string adb, string serial, string package)
        {
            string pid = Regex.Match(Adb(adb, "-s " + serial + " shell pidof " + package, 8000), @"\d+").Value;
            if (pid.Length > 0) return pid;

            string ps = Adb(adb, "-s " + serial + " shell ps -A", 15000);
            foreach (string ln in ps.Split('\n'))
            {
                if (ln.IndexOf(package, StringComparison.Ordinal) < 0) continue;
                Match m = Regex.Match(ln, @"^\S+\s+(\d+)");
                if (m.Success) return m.Groups[1].Value;
            }
            return "";
        }

        static string ShellCat(string adb, string serial, string path, int timeoutMs)
        {
            string cmd = "cat " + path;
            return Esp.EspConfig.SuMode
                ? Adb(adb, "-s " + serial + " shell su -c \"" + cmd + "\"", timeoutMs)
                : Adb(adb, "-s " + serial + " shell " + cmd, timeoutMs);
        }

        static ulong LibFromMaps(string adb, string serial, string pid, out string path)
        {
            path = "";
            ulong best = 0;
            string maps = ShellCat(adb, serial, "/proc/" + pid + "/maps", 20000);
            if (maps.Length < 200) { path = maps.Trim(); return 0; }

            foreach (string ln in maps.Split('\n'))
            {
                if (ln.IndexOf("libil2cpp.so", StringComparison.Ordinal) < 0) continue;
                int sp = ln.IndexOf(' ');
                if (sp < 0) continue;
                string hs = ln.Substring(0, sp);
                int dash = hs.IndexOf('-');
                if (dash <= 0) continue;
                ulong s;
                if (!ulong.TryParse(hs.Substring(0, dash), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out s)) continue;
                if (best == 0 || s < best)
                {
                    best = s;
                    int slash = ln.LastIndexOf('/');
                    path = slash > 0 ? ln.Substring(ln.LastIndexOf(' ', slash) + 1).Trim() : ln.Trim();
                }
            }
            return best;
        }

        static int ElfClass(string adb, string serial, string pid, ulong baseAddr)
        {
            string inner = "dd if=/proc/" + pid + "/mem bs=1 skip=" + baseAddr.ToString(CultureInfo.InvariantCulture)
                         + " count=16 2>/dev/null | od -An -tx1";
            string o = Esp.EspConfig.SuMode
                ? Adb(adb, "-s " + serial + " shell su -c \"" + inner + "\"", 10000)
                : Adb(adb, "-s " + serial + " shell \"" + inner + "\"", 10000);
            List<string> hex = new List<string>();
            foreach (string tok in Regex.Split(o.Trim(), @"\s+"))
                if (tok.Length == 2) hex.Add(tok.ToLowerInvariant());
            if (hex.Count < 5) return 0;
            if (hex[0] != "7f" || hex[1] != "45" || hex[2] != "4c" || hex[3] != "46") return 0;
            if (hex[4] == "01") return 1;
            if (hex[4] == "02") return 2;
            return 0;
        }

        static int Main(string[] args)
        {
            Console.Title = "AdbBluestacks";
            Log("=== inicio ===");

            if (!IsAdmin())
            {
                Info("Sin privilegios de administrador. Reintentando elevado...");
                if (Elevate(args)) return 0;
                Step(false, "No pude elevar. Ejecuta el .exe como administrador.");
                return Finish(1);
            }

            string package = global::Config.Package;
            if (args.Length > 0) package = args[0];
            if (string.IsNullOrEmpty(package))
            {
                Console.Write("Paquete del juego (ej. com.empresa.juego): ");
                package = (Console.ReadLine() ?? "").Trim();
            }
            if (string.IsNullOrEmpty(package)) { Step(false, "Falta el paquete del juego."); return Finish(1); }

            string instance = args.Length > 1 ? args[1] : "";
            int forcedPort = PortForInstance(instance);
            if (instance.Length > 0 && forcedPort == 0)
            {
                Step(false, "La instancia '" + instance + "' no existe o no tiene adb_port en bluestacks.conf");
                return Finish(1);
            }
            if (instance.Length > 0) Info("Instancia: " + instance + " (puerto ADB " + forcedPort + ")");

            string bsDir = FindBlueStacksDir();
            string player = bsDir == null ? null : Path.Combine(bsDir, "HD-Player.exe");

            if (instance.Length > 0)
            {
                if (player == null || !File.Exists(player)) { Step(false, "No encontre BlueStacks instalado."); return Finish(1); }
                Info("Abriendo instancia " + instance + "...");
                try { Process.Start(new ProcessStartInfo(player, "--instance \"" + instance + "\"") { UseShellExecute = false, WorkingDirectory = bsDir }); }
                catch { Step(false, "No pude abrir la instancia."); return Finish(1); }
                Step(true, "Instancia " + instance + " lanzada");
            }
            else if (Process.GetProcessesByName("HD-Player").Length > 0)
            {
                Step(true, "BlueStacks abierto (instancia por defecto)");
            }
            else
            {
                if (player == null || !File.Exists(player)) { Step(false, "No encontre BlueStacks instalado."); return Finish(1); }
                Info("Abriendo BlueStacks...");
                try { Process.Start(new ProcessStartInfo(player) { UseShellExecute = false, WorkingDirectory = bsDir }); }
                catch { Step(false, "No pude abrir BlueStacks."); return Finish(1); }
                Step(true, "BlueStacks abierto");
            }

            string adb = FindAdb(bsDir);
            if (adb == null) adb = DownloadAdb();
            if (adb == null) { Step(false, "ADB no disponible y no se pudo descargar (revisa internet)."); return Finish(1); }
            Adb(adb, "start-server", 15000);

            List<int> ports = CandidatePorts(forcedPort);
            string serial = null;
            Info("Conectando por ADB...");
            for (int i = 1; i <= 40 && serial == null; i++)
            {
                serial = TryConnect(adb, ports);
                if (serial == null)
                {
                    Thread.Sleep(3000);
                    if (i % 10 == 0) { Adb(adb, "kill-server", 8000); Adb(adb, "start-server", 15000); }
                }
            }
            if (serial == null) { Step(false, "ADB no conectado. Activa 'Depuracion ADB' en BlueStacks > Ajustes > Avanzado."); return Finish(1); }
            Step(true, "ADB conectado (" + serial + ")");

            for (int i = 0; i < 90; i++)
            {
                string o;
                Run(adb, "-s " + serial + " shell getprop sys.boot_completed", 8000, out o);
                if (o.Trim() == "1") break;
                Thread.Sleep(2000);
            }

            string pk = Adb(adb, "-s " + serial + " shell pm list packages " + package, 15000);
            if (pk.IndexOf("package:" + package, StringComparison.Ordinal) < 0)
            { Step(false, "El juego (" + package + ") no esta instalado en esta instancia."); return Finish(1); }

            string res = Adb(adb, "-s " + serial + " shell monkey -p " + package + " -c android.intent.category.LAUNCHER 1", 20000);
            if (res.IndexOf("No activities found", StringComparison.OrdinalIgnoreCase) >= 0 ||
                res.IndexOf("Error", StringComparison.OrdinalIgnoreCase) >= 0)
            { Step(false, "No se pudo abrir el juego."); return Finish(1); }
            Step(true, "Juego abierto");

            Thread.Sleep(20000);

            Esp.EspConfig.Load();
            Esp.EspConfig.ModuleBase = 0;
            Esp.EspConfig.AdbPath = adb;
            Esp.EspConfig.Serial = serial;
            Esp.EspConfig.SuMode = false;

            // ---- root ----
            string rootOut = Adb(adb, "-s " + serial + " root", 10000);
            Info("adb root: " + rootOut.Replace("\r", " ").Replace("\n", " "));

            bool root = rootOut.IndexOf("already running as root", StringComparison.OrdinalIgnoreCase) >= 0;

            if (!root)
            {
                serial = EnsureSerial(adb, ports, serial);
                if (serial == null) { Step(false, "Se perdio la conexion ADB al reiniciar adbd. Vuelve a ejecutar el programa."); return Finish(1); }
                Esp.EspConfig.Serial = serial;

                for (int i = 0; i < 12 && !root; i++)
                {
                    root = IsRoot(adb, serial);
                    if (root) break;

                    serial = EnsureSerial(adb, ports, serial);
                    if (serial == null) break;
                    Esp.EspConfig.Serial = serial;

                    Adb(adb, "-s " + serial + " root", 8000);
                    Thread.Sleep(2500);
                    root = IsRoot(adb, serial);
                }
            }

            if (!root)
            {
                string suId = Adb(adb, "-s " + serial + " shell su -c id", 8000).Trim();
                if (suId.IndexOf("uid=0", StringComparison.Ordinal) >= 0)
                {
                    Esp.EspConfig.SuMode = true;
                    root = true;
                    Step(true, "root via su (lectura mas lenta)");
                }
            }

            if (!root)
            {
                string idOut = Adb(adb, "-s " + serial + " shell id", 8000).Trim();
                Step(false, "ADB sin root (" + idOut + "). Activa Android Root access en Ajustes > Avanzado y REINICIA la instancia entera.");
                return Finish(1);
            }
            Step(true, "ADB como root");

            serial = EnsureSerial(adb, ports, serial);
            if (serial == null) { Step(false, "Se perdio la conexion ADB."); return Finish(1); }
            Esp.EspConfig.Serial = serial;

            string pid = "";
            for (int i = 0; i < 20 && pid.Length == 0; i++)
            {
                pid = GamePid(adb, serial, package);
                if (pid.Length == 0) Thread.Sleep(2000);
            }
            if (pid.Length == 0) { Step(false, "No pude obtener el pid del juego"); return Finish(1); }
            Info("PID " + pid);
            Esp.EspConfig.GuestPid = int.Parse(pid);

            string libPath = "";
            ulong libBase = 0;
            for (int i = 0; i < 60 && libBase == 0; i++)
            {
                libBase = LibFromMaps(adb, serial, pid, out libPath);
                if (libBase == 0) Thread.Sleep(2000);
            }
            if (libBase == 0)
            {
                string sos = Esp.EspConfig.SuMode
                    ? Adb(adb, "-s " + serial + " shell su -c \"cat /proc/" + pid + "/maps | grep -i '\\.so' | head -40\"", 20000)
                    : Adb(adb, "-s " + serial + " shell \"cat /proc/" + pid + "/maps | grep -i '\\.so' | head -40\"", 20000);
                Step(false, "sin libil2cpp.so en /proc/" + pid + "/maps. Detalle: " + libPath);
                Info(".so visibles:\n" + sos);
                return Finish(1);
            }
            Info("Base detectada: 0x" + libBase.ToString("X") + "  ruta: " + libPath);

            int elf = ElfClass(adb, serial, pid, libBase);
            bool is64;
            if (elf == 1) is64 = false;
            else if (elf == 2) is64 = true;
            else
            {
                is64 = libPath.IndexOf("arm64", StringComparison.OrdinalIgnoreCase) >= 0
                    || libPath.IndexOf("x86_64", StringComparison.OrdinalIgnoreCase) >= 0;
                Info("No pude leer la cabecera ELF; deduzco la arquitectura por la ruta");
            }

            Esp.EspConfig.Arch64 = is64;
            Esp.EspConfig.SaveKey("Arch64", is64 ? "1" : "0");
            if (is64)
                Step(false, "Proceso de 64 bits: punteros de 8 bytes. Los offsets del dump son de 32 bits y no cuadraran.");
            else
                Step(true, "Proceso de 32 bits: valido para estos offsets");

            Esp.EspConfig.ModuleBase = libBase;
            Esp.EspConfig.SaveBase(libBase);
            Step(true, "Base libil2cpp.so = 0x" + libBase.ToString("X"));

            Esp.EspModule.Run();
            return 0;
        }
    }
}