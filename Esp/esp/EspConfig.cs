using System;
using System.Globalization;
using System.IO;

namespace AdbBluestacks.Esp
{
    public static class EspConfig
    {
        public static bool Enabled = true;
        public static string[] Processes = { "HD-Player" };
        public static string ModulePattern = "libil2cpp.so";
        public static ulong GameClassRva = 0xA342EFC;

        public static bool Lines = true, Boxes = true, Names = true, Distance = true, Skeleton = false;
        public static int LineOrigin = 0;
        public static float Fov = 60f, MaxDistance = 300f, Thickness = 1.4f;
        public static int ColorEnemy = unchecked((int)0xFF3C3CFF);
        public static int ColorTeam = unchecked((int)0xFF3CFF3C);
        public static int ColorLocal = unchecked((int)0xFF00FFFF);

        static string PathFile { get { return System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "esp.ini"); } }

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
                        case "module": ModulePattern = v; break;
                        case "gameclassrva": GameClassRva = ulong.Parse(v, NumberStyles.HexNumber); break;
                        case "lines": Lines = B(v); break;
                        case "boxes": Boxes = B(v); break;
                        case "names": Names = B(v); break;
                        case "distance": Distance = B(v); break;
                        case "skeleton": Skeleton = B(v); break;
                        case "lineorigin": LineOrigin = int.Parse(v); break;
                        case "fov": Fov = float.Parse(v, CultureInfo.InvariantCulture); break;
                        case "maxdistance": MaxDistance = float.Parse(v, CultureInfo.InvariantCulture); break;
                        case "thickness": Thickness = float.Parse(v, CultureInfo.InvariantCulture); break;
                    }
                }
                catch { }
            }
        }

        static bool B(string v)
        {
            return v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase) || v.Equals("si", StringComparison.OrdinalIgnoreCase);
        }

        public static void Save()
        {
            string[] lines = {
                "# ESP - AdbBluestacks",
                "Enabled=1",
                "Module=libil2cpp.so",
                "GameClassRva=A342EFC",
                "Lines=1", "Boxes=1", "Names=1", "Distance=1", "Skeleton=0",
                "LineOrigin=0", "Fov=60", "MaxDistance=300", "Thickness=1.4"
            };
            try { File.WriteAllLines(PathFile, lines); } catch { }
        }
    }
}