using Terraria.Audio;

namespace SoADev.Content.Projectiles
{
    // Звуки посоха краба-мага (Assets/Sounds/Weapons). Сгенерированы в ElevenLabs по промптам
    // пользователя, дубли выбраны на слух: ~/Programs/sfxgen/out/staff_el1/prompts.txt.
    // Файлы нормализованы, громкость в игре задаётся здесь — посох нарочно тише боя короля
    public static class CrabStaffSounds
    {
        private const string Path = "SoADev/Assets/Sounds/Weapons/";

        // Замах перед залпом: вода втягивается в сферу
        public static readonly SoundStyle Windup = new(Path + "StaffWindup") { Volume = 0.3f, PitchVariance = 0.1f, MaxInstances = 2 };
        // Рывок: пузыри вылетают
        public static readonly SoundStyle Cast = new(Path + "StaffCast") { Volume = 0.35f, PitchVariance = 0.12f, MaxInstances = 3 };
        // Пока зажата ПКМ: гул и бурление, петля
        public static readonly SoundStyle ChargeLoop = new(Path + "StaffChargeLoop") { Volume = 0.3f, IsLooped = true, MaxInstances = 2 };
        // Ступень заряда: звонкая капля, тон поднимается со ступенью
        public static readonly SoundStyle ChargeStep = new(Path + "StaffChargeStep") { Volume = 0.4f, MaxInstances = 2 };
        // Заряд набит
        public static readonly SoundStyle ChargeFull = new(Path + "StaffChargeFull") { Volume = 0.4f, MaxInstances = 1 };
        // Рубящий взмах на отпускании: два варианта
        public static readonly SoundStyle SlamSwing = new(Path + "StaffSlamSwing", 1, 2) { Volume = 0.4f, PitchVariance = 0.08f, MaxInstances = 2 };
        // Водяной хлыст бьёт в лужу
        public static readonly SoundStyle Lash = new(Path + "StaffLash") { Volume = 0.4f, PitchVariance = 0.08f, MaxInstances = 2 };

        // Звук грузится с диска при первом проигрывании — на первом ударе это давало рывок кадра.
        // Грузим заранее, вместе с модом (CrabStaffFx.PostSetupContent)
        internal static void Preload()
        {
            string[] files = { "StaffWindup", "StaffCast", "StaffChargeLoop", "StaffChargeStep", "StaffChargeFull",
                "StaffSlamSwing1", "StaffSlamSwing2", "StaffLash" };
            foreach (string file in files)
                Terraria.ModLoader.ModContent.Request<Microsoft.Xna.Framework.Audio.SoundEffect>(Path + file, ReLogic.Content.AssetRequestMode.ImmediateLoad);
        }
    }
}
