using System;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Biomes;

namespace SoADev.Common.Systems
{
    // Воздух героя. Ниже первой печати обычный воздух не годится: дышат только тем, что в запасе, под колоколами,
    // у раковин и из пузырей леса. Всё, чем дышат наверху, там молчит: жабры, акваланг, тростник, раковина Нептуна
    // (облик и плавание остаются), черепаха, вещи других модов на тех же полях. Венок Русалки сверяется с Ordinary сам
    public class PlayerAir : ModSystem
    {
        private const int VanillaBreath = 200;

        public override void Load() => On_Player.CheckDrowning += CheckDrowning;

        // Здесь дышится обычным воздухом
        public static bool Ordinary(Player player) => !NobodysShoreWorldData.BelowPort(player.Center);

        // Запас больше на столько процентов от обычного
        public static void AddCapacity(Player player, int percent) => player.breathMax += VanillaBreath * percent / 100;

        // Глоток воздуха. Дыхание ведёт клиент владельца, звать только у него
        public static void Give(Player player, int amount)
        {
            player.breathCD = 0;
            player.breath = Math.Min(player.breathMax, player.breath + amount);
        }

        private static void CheckDrowning(On_Player.orig_CheckDrowning orig, Player player)
        {
            if (Ordinary(player))
            {
                orig(player);
                return;
            }

            // Эти поля собираются заново каждый тик, возвращать их не нужно
            player.gills = player.accDivingHelm = false;
            player.breathEffectiveness = StatModifier.Default;
            if (player.HeldItem.type == ItemID.BreathingReed && player.itemAnimation == 0)
                player.breathEffectiveness -= 1f;       // тростник в руке прибавит столько же

            // А по этим игра в следующем тике решает, русалка ли герой и сидит ли он верхом
            bool merfolk = player.accMerman, mounted = player.mount._active;
            player.accMerman = player.mount._active = false;
            orig(player);
            player.accMerman = merfolk;
            player.mount._active = mounted;
            if (mounted && player.dead)
                player.mount.Dismount(player);
        }
    }
}
