using System;
using System.Collections.Generic;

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
        public int Team;          // 0 = enemigo, 1 = companero (color)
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

        // Ojo: el campo no puede llamarse igual que la clase, de ahi CurrentGame.
        public ulong GameClass, CurrentGame, Match, Local;

        public Game(MemoryReader mem) { _mem = mem; }

        public bool Resolve()
        {
            GameClass = _mem.ReadPtr(_mem.ModuleBase + EspConfig.GameClassRva);
            if (!MemoryReader.Valid(GameClass)) return false;

            CurrentGame = _mem.ReadPtr(GameClass + Offsets.game_current_game);
            if (!MemoryReader.Valid(CurrentGame)) return false;

            Match = _mem.ReadPtr(CurrentGame + Offsets.game_match);
            if (!MemoryReader.Valid(Match)) return false;

            Local = _mem.ReadPtr(Match + Offsets.match_local_player);
            if (!MemoryReader.Valid(Local)) return false;

            return true;
        }

        // Recorre la jerarquia de Transform hasta la raiz componiendo rotacion y escala.
        // Devuelve la posicion mundial real del nodo (hueso).
        public bool WorldPosition(ulong node, out Vector3 pos, out Quat rot)
        {
            pos = Vector3.Zero;
            rot = Quat.Identity;

            ulong tr = _mem.ReadPtr(node + Offsets.transform_node_transform);
            if (!MemoryReader.Valid(tr)) return false;

            Vector3 accum = Vector3.Zero;
            Quat r = Quat.Identity;
            Vector3 s = Vector3.One;

            for (int i = 0; i < 24; i++)
            {
                Vector3 lp = _mem.ReadVec3(tr + Offsets.transform_local_position);
                Quat lr = _mem.ReadQuat(tr + Offsets.transform_local_rotation);
                Vector3 ls = _mem.ReadVec3(tr + Offsets.transform_local_scale);

                accum = accum + Quat.Rotate(r, new Vector3(lp.X * s.X, lp.Y * s.Y, lp.Z * s.Z));
                r = Quat.Mul(r, lr);
                r.Normalize();
                s = new Vector3(s.X * SafeScale(ls.X), s.Y * SafeScale(ls.Y), s.Z * SafeScale(ls.Z));

                ulong father = _mem.ReadPtr(tr + Offsets.transform_father);
                if (!MemoryReader.Valid(father)) break;
                tr = father;
            }

            pos = accum;
            rot = r;
            return pos.Sane();
        }

        static float SafeScale(float v) { return (v > 0.001f && v < 100f) ? v : 1f; }

        public bool TryProject(Vector3 world, Matrix4x4 vp, float w, float h, out Vector2 screen)
        {
            screen = new Vector2(0, 0);
            Vector4 c = vp.Transform(new Vector4(world.X, world.Y, world.Z, 1f));
            if (c.W < 0.001f) return false;

            float nx = c.X / c.W, ny = c.Y / c.W;
            screen.X = (nx * 0.5f + 0.5f) * w;
            screen.Y = (1f - (ny * 0.5f + 0.5f)) * h;
            return nx > -1.6f && nx < 1.6f && ny > -1.6f && ny < 1.6f;
        }

        // Devuelve la lista de enemigos ya proyectada y la matriz vista*proyeccion.
        public List<EspPlayer> Collect(float width, float height, out Matrix4x4 vp)
        {
            List<EspPlayer> result = new List<EspPlayer>();
            vp = new Matrix4x4();

            ulong camNode = _mem.ReadPtr(Local + Offsets.player_follow_camera);
            if (!MemoryReader.Valid(camNode)) return result;

            Vector3 cp; Quat cr;
            if (!WorldPosition(camNode, out cp, out cr)) return result;

            Vector3 fwd = cr.Forward();
            Vector3 up = cr.Up();
            Matrix4x4 view = Matrix4x4.LookAt(cp, cp + fwd, up);
            Matrix4x4 proj = Matrix4x4.Perspective(EspConfig.Fov, width / Math.Max(1f, height), 0.05f, 20000f);
            vp = Matrix4x4.Mul(view, proj);

            ulong list = _mem.ReadPtr(Match + Offsets.match_entities);
            if (!MemoryReader.Valid(list)) return result;

            ulong items = _mem.ReadPtr(list + Offsets.list_items);
            int count = _mem.ReadI32(list + Offsets.list_count);
            if (!MemoryReader.Valid(items) || count <= 0 || count > 512) return result;

            int localTeam = _mem.ReadI32(Local + Offsets.player_team);
            ulong[] ids = new ulong[count];
            for (int i = 0; i < count; i++) ids[i] = _mem.ReadPtr(items + (ulong)(0x10 + i * 4));

            for (int i = 0; i < count; i++)
            {
                ulong ptr = ids[i];
                if (!MemoryReader.Valid(ptr) || ptr == Local) continue;
                if (_mem.ReadI32(ptr + Offsets.player_team) == localTeam) continue;

                Vector3 hw; Quat hq;
                if (!WorldPosition(ptr + Offsets.bone_head, out hw, out hq)) continue;

                Vector3 rw; Quat rq;
                if (!WorldPosition(ptr + Offsets.bone_root, out rw, out rq))
                {
                    if (!WorldPosition(ptr + Offsets.bone_hip, out rw, out rq)) continue;
                }

                float dist = (hw - cp).Length();
                if (dist > EspConfig.MaxDistance) continue;

                Vector2 hs, rs;
                bool hOn = TryProject(hw, vp, width, height, out hs);
                bool rOn = TryProject(rw, vp, width, height, out rs);
                if (!hOn && !rOn) continue;

                EspPlayer pl = new EspPlayer();
                pl.Ptr = ptr;
                pl.Team = 0; // todo lo recogido es enemigo
                pl.Name = _mem.ReadManagedString(ptr + Offsets.player_nick_name, 32);
                pl.Distance = dist;
                pl.HeadWorld = hw;
                pl.RootWorld = rw;
                pl.HeadScreen = hs;
                pl.RootScreen = rs;
                pl.HeadOnScreen = hOn;
                pl.RootOnScreen = rOn;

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

                result.Add(pl);
            }
            return result;
        }

        void AddBone(Dictionary<string, Vector3> dict, ulong ptr, string key, ulong off)
        {
            Vector3 v; Quat q;
            if (WorldPosition(ptr + off, out v, out q)) dict[key] = v;
        }
    }
}