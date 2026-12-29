using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;
using SoADev.Content.Buffs;
using SoADev.Content.Items.Consumables.Potions;

namespace SoADev.Common.Players
{
    // Вивида: пьяный бьёт сильнее и быстрее, но держит удар хуже. Экран плывёт — DrunkScreenFx.
    // Время от времени герой икает мёдом, это видят все
    public class VividaPlayer : ModPlayer
    {
        public const int DamagePercent = 15;
        public const int CritChance = 4;
        public const int MovePercent = 10;
        public const int MeleeSpeedPercent = 10;    // хлысты наследуют скорость ближнего боя
        public const float Luck = 0.1f;
        public const int DefenseLoss = 10;

        private const int HiccupMin = 300;
        private const int HiccupMax = 660;
        private const int HiccupDrops = 6;
        private static readonly Color Honey = new(255, 190, 50);

        private int _hiccup = HiccupMin;

        // Зовёт VividaBuff каждый тик
        public void ApplyBonuses()
        {
            Player.GetDamage(DamageClass.Generic) += DamagePercent / 100f;
            Player.GetCritChance(DamageClass.Generic) += CritChance;
            Player.GetAttackSpeed(DamageClass.Melee) += MeleeSpeedPercent / 100f;
            Player.moveSpeed += MovePercent / 100f;
            Player.statDefense -= DefenseLoss;
        }

        public override void ModifyLuck(ref float luck)
        {
            if (Player.HasBuff<VividaBuff>())
                luck += Luck;
        }

        // Пока пьёт, кружка отзеркалена: ручкой к герою. Позу ставит Vivida.UseStyle
        public override void ModifyDrawInfo(ref PlayerDrawSet drawInfo)
        {
            if (Player.itemAnimation > 0 && drawInfo.heldItem?.ModItem is Vivida)
                drawInfo.itemEffect ^= SpriteEffects.FlipHorizontally;
        }

        public override void PostUpdate()
        {
            if (Main.dedServ || Player.dead || !Player.HasBuff<VividaBuff>() || --_hiccup > 0)
                return;

            _hiccup = Main.rand.Next(HiccupMin, HiccupMax);
            Vector2 mouth = Player.MountedCenter + new Vector2(8f * Player.direction, -10f * Player.gravDir);
            SoAParticles.SpawnGlow(mouth, Player.velocity, Honey * 0.7f, 40f, 14f, 12);
            for (int i = 0; i < HiccupDrops; i++)
            {
                Vector2 velocity = new Vector2(Player.direction * Main.rand.NextFloat(0.4f, 2f), -Main.rand.NextFloat(0.8f, 2.2f) * Player.gravDir);
                SoAParticles.SpawnBloodDrop(mouth, velocity + Player.velocity * 0.5f, Honey, i % 3 == 0 ? 4f : 2f, Main.rand.Next(22, 34), 0.12f * Player.gravDir);
            }
        }
    }
}
