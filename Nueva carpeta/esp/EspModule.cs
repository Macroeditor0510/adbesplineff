using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace AdbBluestacks.Esp
{
    public static class EspModule
    {
        static MemoryReader _mem;
        static OverlayForm _ov;
        static Font _font;
        static Pen _pen;
        static float _penThickness = -1f;
        static volatile bool _hidden;
        static DateTime _nextAttach = DateTime.MinValue;
        static Matrix4x4 _vp;
        static float _vw, _vh;
        static string _lastDump = "";
        static string _loggedStage = "";
        static int _fails;
        static bool _searching;

        public static void Run()
        {
            EspConfig.Load();
            if (!EspConfig.Enabled) return;
            Native.EnableDpiAware();
            EspConfig.Log("ESP iniciado. arch64=" + EspConfig.Arch64 + " base=0x" + EspConfig.ModuleBase.ToString("X")
                          + " reader=" + EspConfig.Reader);

            Thread t = new Thread(delegate ()
            {
                _ov = new OverlayForm();
                _ov.Render = SafeRender;
                _font = new Font("Consolas", 8f, FontStyle.Regular);
                _pen = new Pen(Color.White, Math.Max(0.5f, EspConfig.Thickness));
                _penThickness = EspConfig.Thickness;
                _ov.Start();
                Application.Run(_ov);
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
        }

        public static void Stop()
        {
            try
            {
                if (_ov != null)
                {
                    _ov.Stop();
                    if (_ov.IsHandleCreated) _ov.BeginInvoke(new MethodInvoker(delegate { Application.Exit(); }));
                }
            }
            catch { }
        }

        static void SafeRender(Graphics g, int w, int h)
        {
            try { Render(g, w, h); }
            catch (Exception ex)
            {
                _lastDump = ex.GetType().Name + ": " + ex.Message;
                EspConfig.Log("EXCEPCION render: " + ex);
                if (_mem != null) { _mem.Dispose(); _mem = null; }
                Blank();
            }
        }

        static bool EnsureAttached()
        {
            if (_mem != null && _mem.Alive() && _fails < 90) return true;
            if (_mem != null) { _mem.Dispose(); _mem = null; }
            if (DateTime.UtcNow < _nextAttach) return false;
            _nextAttach = DateTime.UtcNow.AddSeconds(3);

            MemoryReader m = new MemoryReader();
            if (!m.Attach(EspConfig.Processes, EspConfig.ModuleBase, EspConfig.AdbPath, EspConfig.Serial,
                          EspConfig.GuestPid, EspConfig.Reader, EspConfig.HostDelta))
            {
                _lastDump = "attach: " + m.LastError;
                EspConfig.Log("attach fallo: " + m.LastError);
                m.Dispose();
                return false;
            }
            EspConfig.Log("attach ok backend=" + m.Backend + " base=0x" + m.ModuleBase.ToString("X")
                          + " fin=0x" + m.ModuleEnd.ToString("X") + " delta=0x" + m.Delta.ToString("X"));
            EspConfig.ModuleSize = m.ModuleEnd - m.ModuleBase;
            _fails = 0;
            _mem = m;
            return true;
        }

        static void Blank()
        {
            if (_ov == null) return;
            _ov.BeginFrame(1, 1);
            _ov.Push(new Rectangle(0, 0, 1, 1));
        }

        static void Render(Graphics g, int w, int h)
        {
            if (_ov == null) return;

            if (Native.KeyPressed(0x70)) { _hidden = !_hidden; Thread.Sleep(180); }   // F1
            if (Native.KeyPressed(0x71)) { EspConfig.Load(); Thread.Sleep(180); }     // F2
            if (Native.KeyPressed(0x72)) { DoDumpLocal(); Thread.Sleep(400); }        // F3
            if (Native.KeyPressed(0x73)) { DoDumpEntity(); Thread.Sleep(400); }       // F4
            if (Native.KeyPressed(0x74)) { _searching = false; EspConfig.GameClassRva = 0; _fails = 99; Thread.Sleep(300); } // F5

            if (_hidden) { Blank(); return; }
            if (!EnsureAttached()) { Blank(); return; }

            IntPtr hwnd = Native.FindMainWindow(_mem.HostPid > 0 ? _mem.HostPid : 0);
            if (hwnd == IntPtr.Zero) { Blank(); return; }

            RECT rc;
            if (!Native.ClientRectOnScreen(hwnd, out rc)) return;
            int aw = Math.Max(1, rc.Right - rc.Left);
            int ah = Math.Max(1, rc.Bottom - rc.Top);
            Rectangle area = new Rectangle(rc.Left, rc.Top, aw, ah);

            _ov.BeginFrame(aw, ah);
            g = _ov.Frame;
            g.SetClip(new Rectangle(0, 0, aw, ah));

            if (_pen == null || Math.Abs(_penThickness - EspConfig.Thickness) > 0.01f)
            {
                if (_pen != null) _pen.Dispose();
                _pen = new Pen(Color.White, Math.Max(0.5f, EspConfig.Thickness));
                _penThickness = EspConfig.Thickness;
            }

            Game game = new Game(_mem);
            bool ok = game.Resolve();

            if (!ok && EspConfig.GameClassRva == 0 && !_searching)
            {
                _searching = true;
                EspConfig.Log("buscando rva...");
                if (game.FindRva()) EspConfig.Log("rva ok: 0x" + EspConfig.GameClassRva.ToString("X"));
                else EspConfig.Log("rva no encontrado: " + game.Stage);
                _searching = false;
                ok = game.Resolve();
            }
            if (!ok) _fails++; else _fails = 0;

            if (game.Stage != _loggedStage)
            {
                _loggedStage = game.Stage;
                EspConfig.Log("stage: " + game.Stage);
            }

            List<EspPlayer> players = null;
            Matrix4x4 vp = new Matrix4x4();

            if (ok)
            {
                players = game.Collect(aw, ah, out vp);
                _vp = vp; _vw = aw; _vh = ah;
            }

            if (ok && players != null && players.Count > 0)
            {
                Vector2 origin = new Vector2(aw * 0.5f, ah - 1f);
                if (EspConfig.LineOrigin == 1)
                {
                    Vector3 lp; Quat lr;
                    if (game.WorldPosition(game.Local + Offsets.bone_root, out lp, out lr) ||
                        game.WorldPosition(game.Local + Offsets.bone_hip, out lp, out lr))
                        game.TryProject(lp, vp, aw, ah, out origin);
                }

                foreach (EspPlayer p in players)
                {
                    _pen.Color = p.Team == 0
                        ? Color.FromArgb(EspConfig.ColorEnemy)
                        : Color.FromArgb(EspConfig.ColorTeam);

                    if (EspConfig.Lines)
                        g.DrawLine(_pen, origin.X, origin.Y, p.HeadScreen.X, p.HeadScreen.Y);

                    if (EspConfig.Boxes && p.HeadOnScreen && p.RootOnScreen)
                    {
                        float hgt = Math.Abs(p.RootScreen.Y - p.HeadScreen.Y);
                        float wid = hgt * 0.55f;
                        g.DrawRectangle(_pen, p.HeadScreen.X - wid * 0.5f, p.HeadScreen.Y, wid, hgt);
                    }

                    if (EspConfig.Skeleton && p.Bones != null) DrawSkeleton(g, p);

                    if (p.HeadOnScreen && _font != null)
                    {
                        string txt = (EspConfig.Names ? p.Name : "")
                                   + (EspConfig.Distance ? " [" + (int)p.Distance + "m]" : "");
                        if (txt.Length > 0)
                            g.DrawString(txt, _font, Brushes.White, p.HeadScreen.X + 4f, p.HeadScreen.Y - 12f);
                    }
                }
            }

            if (EspConfig.Diag && _font != null)
            {
                string d = "F1 ocultar | F2 recargar | F3 dump local | F4 dump entidad | F5 rebuscar rva\n";
                d += "modo=" + (EspConfig.Arch64 ? "64" : "32") + " lector=" + _mem.Backend
                     + " delta=0x" + _mem.Delta.ToString("X") + " base=0x" + _mem.ModuleBase.ToString("X")
                     + " fin=0x" + _mem.ModuleEnd.ToString("X") + "\n";
                d += "rva=0x" + EspConfig.GameClassRva.ToString("X") + (ok ? "" : " (fallo)") + "\n";
                d += "stage: " + game.Stage + "\n";
                d += "entidades dibujadas: " + (players == null ? -1 : players.Count) + "\n";
                if (_lastDump.Length > 0) d += "ultimo: " + _lastDump;
                g.DrawString(d, _font, Brushes.Yellow, 6f, 6f);
            }

            g.ResetClip();
            _ov.Push(area);
        }

        static void DoDumpLocal()
        {
            if (_mem == null || !_mem.Alive()) { _lastDump = "dump: sin attach"; return; }
            Game g = new Game(_mem);
            if (!g.Resolve()) { _lastDump = "dump: resolve fallo (" + g.Stage + ")"; EspConfig.Log(_lastDump); return; }
            _lastDump = "root -> " + g.DumpNode(g.Local + Offsets.bone_root, "local_root");
            _lastDump += " | head -> " + g.DumpNode(g.Local + Offsets.bone_head, "local_head");
            EspConfig.Log("dump: " + _lastDump);
        }

        static void DoDumpEntity()
        {
            if (_mem == null || !_mem.Alive()) { _lastDump = "dump: sin attach"; return; }
            Game g = new Game(_mem);
            if (!g.Resolve()) { _lastDump = "dump: resolve fallo (" + g.Stage + ")"; EspConfig.Log(_lastDump); return; }
            _lastDump = "lista -> " + g.DumpRaw(g.Match + Offsets.match_entities, 0x80, "entities");
            EspConfig.Log("dump: " + _lastDump);
        }

        static void DrawSkeleton(Graphics g, EspPlayer p)
        {
            string[,] links = {
                { "head", "neck" }, { "neck", "lshoulder" }, { "neck", "rshoulder" },
                { "lshoulder", "lelbow" }, { "lelbow", "lwrist" },
                { "rshoulder", "relbow" }, { "relbow", "rwrist" },
                { "hip", "lankle" }, { "lankle", "lfoot" },
                { "hip", "rankle" }, { "rankle", "rfoot" }
            };
            for (int i = 0; i < links.GetLength(0); i++)
            {
                Vector3 a, b;
                if (!p.Bones.TryGetValue(links[i, 0], out a)) continue;
                if (!p.Bones.TryGetValue(links[i, 1], out b)) continue;
                Vector2 sa, sb;
                if (!Project(a, out sa)) continue;
                if (!Project(b, out sb)) continue;
                g.DrawLine(_pen, sa.X, sa.Y, sb.X, sb.Y);
            }
        }

        static bool Project(Vector3 p, out Vector2 s)
        {
            s = new Vector2();
            Vector4 c = _vp.Transform(new Vector4(p.X, p.Y, p.Z, 1f));
            if (c.W < 0.05f) return false;
            float nx = c.X / c.W, ny = c.Y / c.W;
            if (nx < -1.8f || nx > 1.8f || ny < -1.8f || ny > 1.8f) return false;
            s.X = (nx * 0.5f + 0.5f) * _vw;
            s.Y = (1f - (ny * 0.5f + 0.5f)) * _vh;
            return true;
        }
    }
}