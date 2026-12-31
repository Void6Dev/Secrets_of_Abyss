using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;
using SoADev.Content.Buffs;
using SoADev.Content.Items.Consumables.Potions;

namespace SoADev.Common.Players
{
    // Рыбий жир (FishOil): лечение порциями за HealTicks. Любой полученный удар обрывает его,
    // урон от дебаффов — нет. Считает только владелец: своё здоровье он рассылает сам.
    // Рыбок вокруг героя (FishOilShoalLayer) видят все: они держатся на самом баффе
    public class FishOilPlayer : ModPlayer
    {
        public const int HealTicks = 360;
        private const int PortionTicks = 30;

        private const float ShoalInStep = 1f / 24f;
        private const float ShoalOutStep = 1f / 14f;
        private const int SparkTicks = 6;
        private static readonly Color Oil = new(255, 176, 52);
        private static readonly Color Scale = new(56, 212, 240);

        // Косяк: 0 — рыбок нет, 1 — плавают в полную силу
        public float Shoal { get; private set; }
        public int ShoalAge { get; private set; }

        private int _healLeft;
        private int _ticksLeft;

        public void Drink(int total)
        {
            if (Player.whoAmI != Main.myPlayer || total <= 0)
                return;

            _healLeft = total;
            _ticksLeft = HealTicks;
            Player.AddBuff(ModContent.BuffType<FishOilBuff>(), HealTicks);
        }

        public override void PostUpdateBuffs()
        {
            if (_ticksLeft <= 0)
                return;

            // Бафф могли снять кликом. Последняя порция приходит на том же тике, когда он кончается сам
            if (!Player.HasBuff<FishOilBuff>() && _ticksLeft > 1)
            {
                Stop();
                return;
            }

            _ticksLeft--;
            if (_ticksLeft % PortionTicks != 0)
                return;

            // Остаток делим на оставшиеся порции: вместе они дают ровно всё число
            int portion = _healLeft / (_ticksLeft / PortionTicks + 1);
            _healLeft -= portion;
            int heal = Math.Min(portion, Player.statLifeMax2 - Player.statLife);
            if (heal > 0)
                Player.Heal(heal);
            SoAParticles.SpawnGlow(Player.Center, Player.velocity, Oil * 0.7f, 70f, 170f, 22);
        }

        public override void PostUpdate()
        {
            if (Main.dedServ)
                return;

            bool swims = Player.HasBuff<FishOilBuff>() && !Player.dead;
            Shoal = MathHelper.Clamp(Shoal + (swims ? ShoalInStep : -ShoalOutStep), 0f, 1f);
            if (Shoal <= 0f)
            {
                ShoalAge = 0;
                return;
            }

            ShoalAge++;
            Lighting.AddLight(Player.Center, Oil.ToVector3() * (0.5f * Shoal));
            if (swims && ShoalAge % SparkTicks == 0)
            {
                int fish = ShoalAge / SparkTicks % FishOilShoalLayer.FishCount;
                SoAParticles.SpawnEmber(Player.Center + FishOilShoalLayer.Orbit(ShoalAge, fish, 1f), Player.velocity * 0.4f, Oil, 2f, 26);
            }
        }

        public override void OnHurt(Player.HurtInfo info)
        {
            if (_ticksLeft <= 0)
                return;

            ScatterFx();
            Stop();
        }

        // Удар распугал косяк: рыбки брызгами летят прочь
        private void ScatterFx()
        {
            SoundEngine.PlaySound(SoundID.SplashWeak with { Pitch = 0.4f, Volume = 0.7f }, Player.Center);
            for (int fish = 0; fish < FishOilShoalLayer.FishCount; fish++)
            {
                Vector2 offset = FishOilShoalLayer.Orbit(ShoalAge, fish, 1f);
                Vector2 away = offset.SafeNormalize(-Vector2.UnitY);
                SoAParticles.SpawnGlow(Player.Center + offset, away * 2f, Scale, 60f, 20f, 14);
                for (int i = 0; i < 5; i++)
                {
                    SoAParticles.SpawnBloodDrop(Player.Center + offset, away.RotatedByRandom(0.7f) * Main.rand.NextFloat(2f, 5f) - Vector2.UnitY,
                        i % 2 == 0 ? Oil : Scale, 2f + i % 2 * 2f, Main.rand.Next(22, 36));
                }
            }
        }

        public override void UpdateDead()
        {
            Stop();
            // PostUpdate мёртвому не зовётся: рыбки застыли бы до возрождения
            if (Shoal <= 0f)
                return;
            Shoal = Math.Max(0f, Shoal - ShoalOutStep);
            ShoalAge++;
        }

        private void Stop()
        {
            if (_ticksLeft > 0)
                Player.ClearBuff(ModContent.BuffType<FishOilBuff>());
            _healLeft = 0;
            _ticksLeft = 0;
        }
    }
}
