using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace AdbBluestacks.Esp
{
    public static class EspConfig
    {
        public static bool Enabled = true;
        public static string[] Processes = { "HD-Player" };

        // 0 = hay que confirmarlo escaneando
        public static ulong GameClassRva = 0xA342EFC;
        public static ulong ModuleBase = 0;
        public static ulong ModuleSize = 0;
        public static bool Arch64 = false;

        // 0 = auto, 1 = solo host, 2 = solo adb
        public static int Reader = 0;
        public static ulong HostDelta = 0;

        // Datos de sesion que rellena el arranque
        public static string AdbPath = "";
        public static string Serial = "";
        public static int GuestPid = 0;
        public static bool SuMode = false;

        public static bool Lines = true, Boxes = true, Names = true, Distance = true, Skeleton = false;
        public static bool ShowTeam = true;
        public static bool Diag = true;
        public static int LineOrigin = 0;
        public static float Fov = 90f, MaxDistance = 400f, Thickness = 1.4f;
        public static int ColorEnemy = unchecked((int)0xFF3C3CFF);
        public static int ColorTeam = unchecked((int)0xFF3CFF3C);

        public static ulong TfFather = 0x0C;
        public static ulong TfPos = 0x24;
        public static ulong TfRot = 0x14;
        public static ulong TfScale = 0x30;

        public static ulong CamPrimary = 0x494;
        public static ulong CamFallback = 0x28C;

        static string PathFile { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "esp.ini"); } }
        public static string LogFile { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "log.txt"); } }

        public static void Log(string msg)
        {
            try { File.AppendAllText(LogFile, DateTime.Now.ToString("HH:mm:ss.fff") + "  " + msg + Environment.NewLine); }
            catch { }
        }

        static ulong H(string v)
        {
            v = v.Trim();
            if (v.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) v = v.Substring(2);
            return ulong.Parse(v, NumberStyles.HexNumber);
        }

        static bool B(string v)
        {
            return v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase) || v.Equals("si", StringComparison.OrdinalIgnoreCase);
        }

        public static void Load()
        {
            if (!File.Exists(PathFile)) { Save(); return; }
            foreach (string raw in File.ReadAllLines(PathFile))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == '#' || line[0] == ';') continue;
                int eq = line.IndexOf('=');
                if (eq < 0) continue;
                string k = line.Substring(0, eq).Trim().ToLowerInvariant();
                string v = line.Substring(eq + 1).Trim();
                try
                {
                    switch (k)
                    {
                        case "enabled": Enabled = B(v); break;
                        case "processes":
                            List<string> ps = new List<string>();
                            foreach (string s in v.Split(',')) if (s.Trim().Length > 0) ps.Add(s.Trim());
                            if (ps.Count > 0) Processes = ps.ToArray();
                            break;
                        case "gameclassrva": GameClassRva = H(v); break;
                        case "modulebase": ModuleBase = H(v); break;
                        case "modulesize": ModuleSize = H(v); break;
                        case "arch64": Arch64 = B(v); break;
                        case "reader": Reader = int.Parse(v); break;
                        case "hostdelta": HostDelta = H(v); break;
                        case "lines": Lines = B(v); break;
                        case "boxes": Boxes = B(v); break;
                        case "names": Names = B(v); break;
                        case "distance": Distance = B(v); break;
                        case "skeleton": Skeleton = B(v); break;
                        case "showteam": ShowTeam = B(v); break;
                        case "diag": Diag = B(v); break;
                        case "lineorigin": LineOrigin = int.Parse(v); break;
                        case "fov": Fov = float.Parse(v, CultureInfo.InvariantCulture); break;
                        case "maxdistance": MaxDistance = float.Parse(v, CultureInfo.InvariantCulture); break;
                        case "thickness": Thickness = float.Parse(v, CultureInfo.InvariantCulture); break;
                        case "tffather": TfFather = H(v); break;
                        case "tfpos": TfPos = H(v); break;
                        case "tfrot": TfRot = H(v); break;
                        case "tfscale": TfScale = H(v); break;
                        case "camprimary": CamPrimary = H(v); break;
                        case "camfallback": CamFallback = H(v); break;
                    }
                }
                catch { }
            }
            if (Fov < 20f || Fov > 140f) Fov = 90f;
        }

        public static void SaveKey(string key, string value)
        {
            List<string> outLines = new List<string>();
            bool put = false;
            if (File.Exists(PathFile))
            {
                foreach (string l in File.ReadAllLines(PathFile))
                {
                    string t = l.TrimStart();
                    int eq = t.IndexOf('=');
                    string k = eq > 0 ? t.Substring(0, eq).Trim() : "";
                    if (k.Equals(key, StringComparison.OrdinalIgnoreCase)) { outLines.Add(key + "=" + value); put = true; }
                    else outLines.Add(l);
                }
            }
            if (!put) outLines.Insert(0, key + "=" + value);
            try { File.WriteAllLines(PathFile, outLines); } catch { }
        }

        public static void SaveBase(ulong b) { SaveKey("ModuleBase", b.ToString("X")); }

        public static void Save()
        {
            string[] lines = {
                "# ESP - AdbBluestacks",
                "# GameClassRva=0 -> se busca solo al arrancar (tiene que estar en partida).",
                "# Reader: 0 auto, 1 solo host, 2 solo adb.",
                "Processes=HD-Player",
                "GameClassRva=0",
                "ModuleBase=0",
                "ModuleSize=0",
                "Arch64=0",
                "Reader=0",
                "HostDelta=0",
                "Enabled=1",
                "Lines=1", "Boxes=1", "Names=1", "Distance=1", "Skeleton=0", "ShowTeam=1",
                "Diag=1", "LineOrigin=0", "Fov=90", "MaxDistance=400", "Thickness=1.4",
                "CamPrimary=494", "CamFallback=28C",
                "# Perfil A (dump). Perfil B a probar: TfFather=10 TfPos=2C TfRot=10 TfScale=38",
                "TfFather=C", "TfPos=24", "TfRot=14", "TfScale=30"
            };
            try { File.WriteAllLines(PathFile, lines); } catch { }
        }
    }
}