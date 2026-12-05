// ARMv7 (32 bits) | Offsets 58/66
// RVA confirmado relativo: 0xA342EFC (base de prueba 0xA1AA9000 -> 0xB4E4FEFC)
namespace AdbBluestacks.Esp
{
    public static class Offsets
    {
        public const ulong game_current_game = 0x4;
        public const ulong game_match = 0x50;
        public const ulong match_local_player = 0x94;
        public const ulong match_entities = 0xC8;

        public const ulong player_team = 0x2D0;
        public const ulong player_nick_name = 0x31C;
        public const ulong player_original_nick_name = 0x320;
        public const ulong player_follow_camera = 0x494;
        public const ulong player_head = 0x49C;
        public const ulong player_legit_destination = 0x4A0;
        public const ulong player_legit_source = 0x4D0;

        public const ulong camera_managed_camera = 0x18;

        public const ulong transform_node_transform = 0x8;
        public const ulong managed_native_pointer = 0x8;
        public const ulong managed_string_length = 0x8;
        public const ulong managed_string_data = 0xC;

        public const ulong bone_right_hand = 0x498;
        public const ulong bone_head = 0x49C;
        public const ulong bone_hip = 0x4A0;
        public const ulong bone_neck = 0x4A4;
        public const ulong bone_root = 0x4B0;
        public const ulong bone_left_ankle = 0x4B8;
        public const ulong bone_right_ankle = 0x4BC;
        public const ulong bone_left_foot = 0x4C0;
        public const ulong bone_right_foot = 0x4C4;
        public const ulong bone_left_hand = 0x4C8;
        public const ulong bone_left_shoulder = 0x4D0;
        public const ulong bone_right_shoulder = 0x4D4;
        public const ulong bone_right_wrist = 0x4D8;
        public const ulong bone_left_wrist = 0x4DC;
        public const ulong bone_right_elbow = 0x4E0;
        public const ulong bone_left_elbow = 0x4E4;

        public const ulong player_avatar_manager = 0x504;
        public const ulong avatar_instance = 0xA8;
        public const ulong magnet_is_firing = 0x58C;
        public const ulong magnet_is_female = 0x830;
        public const ulong magnet_main_camera_transform = 0x28C;

        // ---------- CALIBRACION ----------
        // Game.cs lee EspConfig.TfFather / TfPos / TfRot / TfScale; aqui quedan como referencia.
        public const ulong transform_father = 0x0C;
        public const ulong transform_local_rotation = 0x14;
        public const ulong transform_local_position = 0x24;
        public const ulong transform_local_scale = 0x30;

        // List<T> y array: cabecera de 32 bits
        public const ulong list_items = 0x8;
        public const ulong list_count = 0xC;
        public const ulong array_data = 0x10;

        // List<T> y array: cabecera de 64 bits (por si el proceso es arm64)
        public const ulong list_items64 = 0x10;
        public const ulong list_count64 = 0x18;
        public const ulong array_data64 = 0x20;
    }
}