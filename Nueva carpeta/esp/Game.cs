using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace AdbBluestacks.Esp
{
    public struct Vector2
    {
        public float X, Y;
        public Vector2(float x, float y) { X = x; Y = y; }
    }

    public struct EspPlayer
    {
        public ulong Ptr;
        public int Team;
        public string Name;
        public float Distance;
        public Vector3 HeadWorld, RootWorld;
        public Vector2 HeadScreen, RootScreen;
        public bool HeadOnScreen, RootOnScreen;
        public Dictionary<string, Vector3> Bones;
    }

    public sealed class Game
    {
        readonly MemoryReader _mem;

        public ulong GameClass, CurrentGame, Match, Local;
        public string Stage = "";

        public Game(MemoryReader mem) { _mem = mem; }

        public bool Resolve()
        {
            if (_mem.ModuleBase == 0) { Stage = "sin base"; return false; }
            if (EspConfig.GameClassRva == 0) { Stage = "sin rva"; return false; }
            if (!_mem.RvaInModule(EspConfig.GameClassRva))
            {
                Stage = "rva fuera del modulo: 0x" + EspConfig.GameClassRva.ToString("X");
                return false;
            }

            ulong slot = _mem.ModuleBase + EspConfig.GameClassRva;
            GameClass = _mem.ReadPtr(slot);
            Stage = "gc=0x" + GameClass.ToString("X");
            if (!MemoryReader.Valid(GameClass)) return false;

            CurrentGame = _mem.ReadPtr(GameClass + Offsets.game_current_game);
            Stage += " cg=0x" + CurrentGame.ToString("X");
            if (!MemoryReader.Valid(CurrentGame)) return false;

            Match = _mem.ReadPtr(CurrentGame + Offsets.game_match);
            Stage += " mt=0x" + Match.ToString("X");
            if (!MemoryReader.Valid(Match)) return false;

            Local = _mem.ReadPtr(Match + Offsets.match_local_player);
            Stage += " lp=0x" + Local.ToString("X");
            if (!MemoryReader.Valid(Local)) return false;

            Stage += " OK";
            return true;
        }

        // ---------------- busqueda del RVA ----------------

        public bool FindRva()
        {
            List<ulong[]> segs = _mem.WritableSegments();
            if (segs.Count == 0) { Stage = "sin segmentos escribibles"; return false; }

            byte[] buf = new byte[0x100000];
            foreach (ulong[] s in segs)
            {
                ulong start = s[0], size = s[1], end = start + size, cur = start;
                while (cur < end)
                {
                    int want = (int)Math.Min((ulong)buf.Length, end - cur);
                    int got;
                    if (!_mem.ReadRaw(cur, buf, want, out got) || got < 0x20) break;
                    for (int i = 0; i + 4 <= got; i += 4)
                    {
                        if (!MemoryReader.Valid(BitConverter.ToUInt32(buf, i))) continue;
                        ulong rva = (cur + (ulong)i) - _mem.ModuleBase;
                        if (rva == 0) continue;
                        if (ChainOk(rva))
                        {
                            EspConfig.GameClassRva = rva;
                            EspConfig.SaveKey("GameClassRva", rva.ToString("X"));
                            Stage = "rva encontrado: 0x" + rva.ToString("X");
                            return true;
                        }
                    }
                    cur += (ulong)got;
                    if (got < want) break;
                }
            }
            Stage = "rva no encontrado (estas en partida?)";
            return false;
        }

        bool ChainOk(ulong rva)
        {
            ulong gc = _mem.ReadPtr(_mem.ModuleBase + rva);
            if (!MemoryReader.Valid(gc)) return false;
            ulong cg = _mem.ReadPtr(gc + Offsets.game_current_game);
            if (!MemoryReader.Valid(cg)) return false;
            ulong mt = _mem.ReadPtr(cg + Offsets.game_match);
            if (!MemoryReader.Valid(mt)) return false;
            ulong lp = _mem.ReadPtr(mt + Offsets.match_local_player);
            if (!MemoryReader.Valid(lp)) return false;
            ulong list = _mem.ReadPtr(mt + Offsets.match_entities);
            if (!MemoryReader.Valid(list)) return false;
            int n = _mem.ReadI32(list + Offsets.list_count);
            if (n <= 0 || n > 512) n = _mem.ReadI32(list + Offsets.dict_count);
            return n > 0 && n <= 512;
        }

        // ---------------- transform ----------------

        static float SafeScale(float v) { return (v > 0.001f && v < 100f) ? v : 1f; }

        public bool WorldPositionTf(ulong tr, out Vector3 pos, out Quat rot)
        {
            pos = Vector3.Zero;
            rot = Quat.Identity;
            if (!MemoryReader.Valid(tr)) return false;

            Vector3 accum = Vector3.Zero;
            Quat r = Quat.Identity;
            Vector3 s = Vector3.One;
            Vector3 firstPos = Vector3.Zero;
            Quat firstRot = Quat.Identity;
            bool any = false;

            for (int i = 0; i < 24; i++)
            {
                if (!MemoryReader.Valid(tr)) break;
                Vector3 lp = _mem.ReadVec3(tr + EspConfig.TfPos);
                Quat lr = _mem.ReadQuat(tr + EspConfig.TfRot);
                Vector3 ls = _mem.ReadVec3(tr + EspConfig.TfScale);

                if (!lp.Sane() || !lr.Sane()) break;
                if (i == 0) { firstPos = lp; firstRot = lr; }

                accum = accum + Quat.Rotate(r, new Vector3(lp.X * s.X, lp.Y * s.Y, lp.Z * s.Z));
                r = Quat.Mul(r, lr);
                r.Normalize();
                s = new Vector3(s.X * SafeScale(ls.X), s.Y * SafeScale(ls.Y), s.Z * SafeScale(ls.Z));
                any = true;

                ulong father = _mem.ReadPtr(tr + EspConfig.TfFather);
                if (!MemoryReader.Valid(father) || father == tr) break;
                tr = father;
            }

            if (any && accum.Sane()) { pos = accum; rot = r; return true; }
            if (firstPos.Sane()) { pos = firstPos; rot = firstRot; return true; }
            return false;
        }

        public bool WorldPosition(ulong node, out Vector3 pos, out Quat rot)
        {
            pos = Vector3.Zero;
            rot = Quat.Identity;
            ulong tr = _mem.ReadPtr(node + Offsets.transform_node_transform);
            return WorldPositionTf(tr, out pos, out rot);
        }

        public bool TryProject(Vector3 world, Matrix4x4 vp, float w, float h, out Vector2 screen)
        {
            screen = new Vector2(0, 0);
            Vector4 c = vp.Transform(new Vector4(world.X, world.Y, world.Z, 1f));
            if (c.W < 0.05f) return false;
            float nx = c.X / c.W, ny = c.Y / c.W;
            screen.X = (nx * 0.5f + 0.5f) * w;
            screen.Y = (1f - (ny * 0.5f + 0.5f)) * h;
            return nx > -1.8f && nx < 1.8f && ny > -1.8f && ny < 1.8f;
        }

        // ---------------- recoleccion ----------------

        public List<EspPlayer> Collect(float width, float height, out Matrix4x4 vp)
        {
            List<EspPlayer> result = new List<EspPlayer>();
            vp = new Matrix4x4();
            _mem.Tick();

            Vector3 cp;
            Quat cr;
            if (!Camera(out cp, out cr)) return result;

            Vector3 fwd = cr.Forward();
            Vector3 up = cr.Up();
            if (fwd.Length() < 0.5f) return result;
            Matrix4x4 view = Matrix4x4.LookAt(cp, cp + fwd, up);
            Matrix4x4 proj = Matrix4x4.Perspective(EspConfig.Fov, width / Math.Max(1f, height), 0.05f, 20000f);
            vp = Matrix4x4.Mul(view, proj);

            ulong list = _mem.ReadPtr(Match + Offsets.match_entities);
            if (!MemoryReader.Valid(list)) { Stage += " list=null"; return result; }

            List<ulong> ptrs = EntityPointers(list);
            if (ptrs.Count == 0) return result;
            Stage += " n=" + ptrs.Count;

            int localTeam = _mem.ReadI32(Local + Offsets.player_team);

            for (int i = 0; i < ptrs.Count; i++)
            {
                ulong ptr = ptrs[i];
                if (!MemoryReader.Valid(ptr) || ptr == Local) continue;

                int team = _mem.ReadI32(ptr + Offsets.player_team);
                bool enemy = team != localTeam;
                if (!enemy && !EspConfig.ShowTeam) continue;

                Vector3 hw;
                Quat hq;
                if (!WorldPosition(ptr + Offsets.bone_head, out hw, out hq)) continue;

                Vector3 rw;
                Quat rq;
                if (!WorldPosition(ptr + Offsets.bone_root, out rw, out rq))
                    if (!WorldPosition(ptr + Offsets.bone_hip, out rw, out rq)) continue;

                float dist = (hw - cp).Length();
                if (dist > EspConfig.MaxDistance) continue;

                Vector2 hs, rs;
                bool hOn = TryProject(hw, vp, width, height, out hs);
                bool rOn = TryProject(rw, vp, width, height, out rs);
                if (!hOn && !rOn) continue;

                EspPlayer pl = new EspPlayer();
                pl.Ptr = ptr;
                pl.Team = enemy ? 0 : 1;
                pl.Distance = dist;
                pl.HeadWorld = hw;
                pl.RootWorld = rw;
                pl.HeadScreen = hs;
                pl.RootScreen = rs;
                pl.HeadOnScreen = hOn;
                pl.RootOnScreen = rOn;

                if (EspConfig.Names)
                {
                    ulong sObj = _mem.ReadPtr(ptr + Offsets.player_nick_name);
                    pl.Name = _mem.ReadManagedString(sObj, 32);
                }
                else pl.Name = "";

                if (EspConfig.Skeleton)
                {
                    pl.Bones = new Dictionary<string, Vector3>();
                    AddBone(pl.Bones, ptr, "head", Offsets.bone_head);
                    AddBone(pl.Bones, ptr, "neck", Offsets.bone_neck);
                    AddBone(pl.Bones, ptr, "hip", Offsets.bone_hip);
                    AddBone(pl.Bones, ptr, "lshoulder", Offsets.bone_left_shoulder);
                    AddBone(pl.Bones, ptr, "rshoulder", Offsets.bone_right_shoulder);
                    AddBone(pl.Bones, ptr, "lelbow", Offsets.bone_left_elbow);
                    AddBone(pl.Bones, ptr, "relbow", Offsets.bone_right_elbow);
                    AddBone(pl.Bones, ptr, "lwrist", Offsets.bone_left_wrist);
                    AddBone(pl.Bones, ptr, "rwrist", Offsets.bone_right_wrist);
                    AddBone(pl.Bones, ptr, "lankle", Offsets.bone_left_ankle);
                    AddBone(pl.Bones, ptr, "rankle", Offsets.bone_right_ankle);
                    AddBone(pl.Bones, ptr, "lfoot", Offsets.bone_left_foot);
                    AddBone(pl.Bones, ptr, "rfoot", Offsets.bone_right_foot);
                }

                result.Add(pl);
            }
            return result;
        }

        bool Camera(out Vector3 pos, out Quat rot)
        {
            pos = Vector3.Zero;
            rot = Quat.Identity;

            ulong node = _mem.ReadPtr(Local + EspConfig.CamPrimary);
            if (MemoryReader.Valid(node))
            {
                ulong tr = _mem.ReadPtr(node + Offsets.transform_node_transform);
                if (WorldPositionTf(tr, out pos, out rot)) return true;
            }

            ulong tr2 = _mem.ReadPtr(Local + EspConfig.CamFallback);
            if (WorldPositionTf(tr2, out pos, out rot)) return true;

            if (WorldPosition(Local + Offsets.bone_head, out pos, out rot)) { Stage += " cam=head"; return true; }
            Stage += " cam=fail";
            return false;
        }

        List<ulong> EntityPointers(ulong list)
        {
            List<ulong> outList = new List<ulong>();
            bool is64 = EspConfig.Arch64;

            ulong items = _mem.ReadPtr(list + (is64 ? Offsets.list_items64 : Offsets.list_items));
            int n = _mem.ReadI32(list + (is64 ? Offsets.list_count64 : Offsets.list_count));

            if (MemoryReader.Valid(items) && n > 0 && n <= 512)
            {
                ulong data = _mem.ReadPtr(items + (is64 ? Offsets.array_data64 : Offsets.array_data));
                if (!MemoryReader.Valid(data)) return outList;
                int stride = is64 ? 8 : 4;
                byte[] raw = new byte[n * stride];
                if (!_mem.Read(data, raw, raw.Length)) return outList;
                for (int i = 0; i < n; i++)
                    outList.Add(is64 ? BitConverter.ToUInt64(raw, i * 8) : BitConverter.ToUInt32(raw, i * 4));
                return outList;
            }

            // Dictionary
            ulong entries = _mem.ReadPtr(list + Offsets.dict_entries);
            int dn = _mem.ReadI32(list + Offsets.dict_count);
            if (!MemoryReader.Valid(entries) || dn <= 0 || dn > 512) return outList;

            int dstride = (int)Offsets.dict_entry_stride;
            byte[] draw = new byte[dn * dstride];
            if (!_mem.Read(entries + (ulong)(is64 ? 0x10 : 0), draw, draw.Length)) return outList;
            for (int i = 0; i < dn; i++)
            {
                int off = i * dstride + (int)Offsets.dict_entry_value;
                outList.Add(BitConverter.ToUInt32(draw, off));
            }
            return outList;
        }

        void AddBone(Dictionary<string, Vector3> dict, ulong ptr, string key, ulong off)
        {
            Vector3 v;
            Quat q;
            if (WorldPosition(ptr + off, out v, out q)) dict[key] = v;
        }

        // ---------------- dumps ----------------

        public string DumpNode(ulong node, string tag)
        {
            ulong tr = _mem.ReadPtr(node + Offsets.transform_node_transform);
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# tag=" + tag);
            sb.AppendLine("# node=0x" + node.ToString("X") + " transform=0x" + tr.ToString("X"));
            sb.AppendLine("# offsets actuales: pos=" + EspConfig.TfPos.ToString("X") + " rot=" + EspConfig.TfRot.ToString("X")
                        + " scale=" + EspConfig.TfScale.ToString("X") + " father=" + EspConfig.TfFather.ToString("X"));
            sb.AppendLine("# node: " + DumpRaw(node, 0x40, tag + "_node"));
            if (MemoryReader.Valid(tr)) sb.AppendLine("# transform: " + DumpRaw(tr, 0x140, tag + "_transform"));
            else sb.AppendLine("# transform invalido");
            return Save(sb.ToString(), tag);
        }

        public string DumpRaw(ulong addr, int len, string tag)
        {
            byte[] buf = new byte[len];
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("addr=0x" + addr.ToString("X") + " len=0x" + len.ToString("X"));
            if (!_mem.Read(addr, buf, len)) sb.AppendLine("LECTURA FALLIDA");
            else
            {
                for (int i = 0; i < len; i += 0x10)
                {
                    sb.Append(i.ToString("X4")).Append(": ");
                    for (int j = 0; j < 0x10 && i + j < len; j++) sb.Append(buf[i + j].ToString("X2")).Append(' ');
                    sb.Append("| ");
                    for (int j = 0; j + 4 <= 0x10 && i + j + 4 <= len; j += 4)
                        sb.Append(BitConverter.ToSingle(buf, i + j).ToString("0.####", CultureInfo.InvariantCulture)).Append(' ');
                    sb.AppendLine();
                }
            }
            return Save(sb.ToString(), tag);
        }

        string Save(string content, string tag)
        {
            try
            {
                string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dumps");
                Directory.CreateDirectory(dir);
                string file = Path.Combine(dir, tag + "_" + DateTime.Now.ToString("HHmmss_fff") + ".txt");
                File.WriteAllText(file, content);
                return file;
            }
            catch (Exception ex) { return "ERR " + ex.Message; }
        }
    }
}