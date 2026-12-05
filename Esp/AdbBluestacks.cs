using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace AdbBluestacks
{
    // AdbBluestacks: un solo .exe. Abre BlueStacks, conecta por ADB y abre el juego.
    // El paquete del juego va incluido al compilar (ver build.bat -> Config.cs).
    class AdbBluestacks
    {
        static string baseDir = AppDomain.CurrentDomain.BaseDirectory;

        static void Step(bool ok, string msg)
        {
            ConsoleColor old = Console.ForegroundColor;
            Console.ForegroundColor = ok ? ConsoleColor.Green : ConsoleColor.Red;
            Console.WriteLine((ok ? "[OK] " : "[X]  ") + msg);
            Console.ForegroundColor = old;
            Detail((ok ? "OK  " : "ERR ") + msg);
        }
        static void Info(string msg)
        {
            Console.WriteLine("[..] " + msg);
            Detail("INFO " + msg);
        }
        static void Detail(string msg) { }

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
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; // TLS 1.2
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
            catch (Exception ex) { Detail("Descarga ADB fallo: " + ex.Message); return null; }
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
            Detail("adb " + args + " => " + o.Replace("\r", "").Replace("\n", " | "));
            return o;
        }

        static List<int> CandidatePorts()
        {
            List<int> ports = new List<int>();
            string pd = Environment.GetEnvironmentVariable("ProgramData") ?? @"C:\ProgramData";
            foreach (string c in new[] { Path.Combine(pd, @"BlueStacks_nxt\bluestacks.conf"), Path.Combine(pd, @"BlueStacks_nxt_cn\bluestacks.conf"), Path.Combine(pd, @"BlueStacks\bluestacks.conf") })
            {
                if (!File.Exists(c)) continue;
                try
                {
                    string txt;
                    using (FileStream fs = new FileStream(c, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (StreamReader sr = new StreamReader(fs)) txt = sr.ReadToEnd();
                    foreach (Match m in Regex.Matches(txt, @"bst\.instance\.[^.\r\n]+\.adb_port=""(\d+)"""))
                    {
                        int p = int.Parse(m.Groups[1].Value);
                        if (!ports.Contains(p)) ports.Add(p);
                    }
                }
                catch { }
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

        static int Finish(int code)
        {
            Console.WriteLine();
            Console.WriteLine("Pulsa una tecla para salir...");
            try { Console.ReadKey(true); } catch { }
            return code;
        }

        static int Main(string[] args)
        {
            Console.Title = "AdbBluestacks";

            string package = global::Config.Package;
            if (args.Length > 0) package = args[0];
            if (string.IsNullOrEmpty(package))
            {
                Console.Write("Paquete del juego (ej. com.empresa.juego): ");
                package = (Console.ReadLine() ?? "").Trim();
            }
            if (string.IsNullOrEmpty(package)) { Step(false, "Falta el paquete del juego."); return Finish(1); }
            Detail("Paquete: " + package);

            // 1. BlueStacks
            string bsDir = FindBlueStacksDir();
            if (Process.GetProcessesByName("HD-Player").Length > 0)
            {
                Step(true, "BlueStacks abierto");
            }
            else
            {
                string player = bsDir == null ? null : Path.Combine(bsDir, "HD-Player.exe");
                if (player == null || !File.Exists(player)) { Step(false, "No encontre BlueStacks instalado."); return Finish(1); }
                Info("Abriendo BlueStacks...");
                try { Process.Start(new ProcessStartInfo(player) { UseShellExecute = false, WorkingDirectory = bsDir }); }
                catch (Exception ex) { Detail(ex.ToString()); Step(false, "No pude abrir BlueStacks."); return Finish(1); }
                Step(true, "BlueStacks abierto");
            }

            // 2. ADB (si falta, se descarga solo)
            string adb = FindAdb(bsDir);
            if (adb == null) adb = DownloadAdb();
            if (adb == null) { Step(false, "ADB no disponible y no se pudo descargar (revisa internet)."); return Finish(1); }
            Detail("ADB: " + adb);
            Adb(adb, "start-server", 15000);

            // 3. Conectar con reintentos
            List<int> ports = CandidatePorts();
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

            // 4. Esperar arranque de Android
            for (int i = 0; i < 90; i++)
            {
                string o;
                Run(adb, "-s " + serial + " shell getprop sys.boot_completed", 8000, out o);
                if (o.Trim() == "1") break;
                Thread.Sleep(2000);
            }

            // 5. Juego instalado + lanzar
            string pk = Adb(adb, "-s " + serial + " shell pm list packages " + package, 15000);
            if (pk.IndexOf("package:" + package, StringComparison.Ordinal) < 0)
            { Step(false, "El juego (" + package + ") no esta instalado en BlueStacks."); return Finish(1); }

            string res = Adb(adb, "-s " + serial + " shell monkey -p " + package + " -c android.intent.category.LAUNCHER 1", 20000);
            if (res.IndexOf("No activities found", StringComparison.OrdinalIgnoreCase) >= 0 ||
                res.IndexOf("Error", StringComparison.OrdinalIgnoreCase) >= 0)
            { Step(false, "No se pudo abrir el juego."); return Finish(1); }
            Step(true, "Juego abierto");

            Thread.Sleep(2500);
            Esp.EspModule.Run();
            return 0;
        }
    }
}