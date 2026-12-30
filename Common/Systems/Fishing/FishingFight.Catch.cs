using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Players;

namespace SoADev.Common.Systems.Fishing
{
    // Чем кончилась чистая схватка: добавочный улов, оценка, серия
    public partial class FishingFight
    {
        // Мастерский вылов: ящик этого водоёма с шансом от редкости рыбы. Бросков
        // FishingCheck несколько — ванильный клёв может и не случиться с первого раза
        private const float MasterCrateBase = 0.15f;
        private const float MasterCratePerTier = 0.05f;
        private const int ExtraRollAttempts = 8;

        private static readonly Color CleanColor = new(130, 235, 150);
        private static readonly Color MasterColor = new(255, 220, 90);

        private List<int> _extraCatches;

        // Над головой — оценка и длина серии без слов: чистая схватка — зелёные искры,
        // мастерская — золотой всплеск со звоном, а дугой над головой горит по звёздочке
        // на каждую чистую рыбу серии подряд (до десяти)
        private static void AnnounceGrade(Player player, bool clean, bool master, int streak)
        {
            if (!clean || Main.dedServ)
                return;

            Color color = master ? MasterColor : CleanColor;
            Vector2 head = player.Top - new Vector2(0f, 14f);
            int burst = master ? 14 : 7;
            for (int k = 0; k < burst; k++)
                SoAParticles.SpawnGlint(head + Main.rand.NextVector2Circular(18f, 10f), color,
                    Main.rand.NextFloat(master ? 4f : 3f, master ? 8f : 5f), Main.rand.Next(14, 26));

            int stars = Math.Min(streak, 10);
            for (int k = 0; k < stars && streak > 1; k++)
            {
                float a = MathHelper.Pi + MathHelper.Pi * (k + 1f) / (stars + 1f);   // дуга над головой
                Vector2 at = head - new Vector2(0f, 6f) + a.ToRotationVector2() * new Vector2(34f, 22f);
                SoAParticles.SpawnGlint(at, color, 5f, 40 + k * 3);
            }

            if (master)
                SoundEngine.PlaySound(SoundID.Item4 with { Volume = 0.5f, Pitch = 0.3f }, player.Center);
            else
                SoundEngine.PlaySound(SoundID.Item35 with { Volume = 0.4f, Pitch = 0.4f }, player.Center);
        }

        // Чем чище шла схватка, тем больше шансов на добавку: ещё одна такая же рыба
        // из косяка (только если она складывается в стопку) и попутный улов — честный
        // ванильный бросок FishingCheck из того же водоёма. Мастерская схватка добавку
        // приносит всегда, а иногда и ящик этого водоёма
        private void RollExtraCatches(Projectile bobber, Player player, float grade, bool master)
        {
            FishProfile fish = _fish;
            _extraCatches = new List<int>();
            if (_snaggedCrate > 0)
                _extraCatches.Add(_snaggedCrate);
            _clingerLanded = _surprise == Surprise.Clinger;
            bool schools = ContentSamples.ItemsByType[CatchType].maxStack > 1;

            if (schools)
            {
                for (int i = 0; i < fish.SchoolRolls; i++)
                {
                    if (Main.rand.NextFloat() < grade * fish.SchoolChance)
                        _extraCatches.Add(CatchType);
                }
            }

            // Рыбу выдёргивают из воздуха, а водоём ванилла меряет от тайла поплавка: на время бросков он снова на воде
            Vector2 inAir = bobber.position;
            bobber.Center = new Vector2(bobber.Center.X, WaterLineAt(new Vector2(bobber.Center.X, PullAnchor.Y)) + 4f);

            if (Main.rand.NextFloat() < grade * fish.ByCatchChance)
            {
                int byCatch = RollFromSameWater(bobber, player, crate: false);
                if (byCatch > 0)
                    _extraCatches.Add(byCatch);
            }

            if (master)
            {
                int bonus = schools ? CatchType : RollFromSameWater(bobber, player, crate: false);
                if (bonus > 0)
                    _extraCatches.Add(bonus);

                float crateChance = MasterCrateBase + MasterCratePerTier * ((int)_tier - (int)FishTier.Common);
                if (Main.rand.NextFloat() < crateChance)
                {
                    int crate = RollFromSameWater(bobber, player, crate: true);
                    if (crate > 0)
                        _extraCatches.Add(crate);
                }
            }

            bobber.position = inAir;
            Mod.Logger.Debug($"Fishing fight grade {grade:0.00}, master {master}, extra catches: {string.Join(", ", _extraCatches)}");
        }

        // FishingCheck пишет поклёвку в ai[1] и улов в localAI[1]; сохраняем и возвращаем
        // поля поплавка как были. Пустой бросок, враги, квестовая рыба и лавовая
        // «прибавка» к таймеру (тоже в localAI[1]) добавкой не считаются. Ванильный клёв
        // случается не каждый раз, поэтому бросаем несколько раз. Сонар на время бросков
        // гасим, иначе над водой всплыла бы подсказка о добавке.
        // crate — бросок обязан дать ящик (FishingFightPlayer.ForceCrate): ванилла сама
        // выберет ящик по биому и редкости, а прилив — свой
        private static int RollFromSameWater(Projectile bobber, Player player, bool crate)
        {
            if (player.GetFishingConditions().BaitItemType == ItemID.TruffleWorm)
                return 0;

            var fisher = player.GetModPlayer<FishingFightPlayer>();
            float ai1 = bobber.ai[1];
            float local1 = bobber.localAI[1];
            float local2 = bobber.localAI[2];
            bool sonar = player.sonarPotion;
            player.sonarPotion = false;
            fisher.ForceCrate = crate;

            int result = 0;
            for (int attempt = 0; attempt < ExtraRollAttempts && result == 0; attempt++)
            {
                bobber.ai[1] = 0f;
                bobber.localAI[1] = 0f;
                bobber.FishingCheck();
                int rolled = (int)bobber.localAI[1];
                bool bit = bobber.ai[1] < 0f && rolled > 0;
                if (!bit || Array.IndexOf(Main.anglerQuestItemNetIDs, rolled) >= 0)
                    continue;
                if (!crate || ItemID.Sets.IsFishingCrate[rolled])
                    result = rolled;
            }

            fisher.ForceCrate = false;
            player.sonarPotion = sonar;
            bobber.ai[1] = ai1;
            bobber.localAI[1] = local1;
            bobber.localAI[2] = local2;
            return result;
        }

        // Ванилла выдаёт основной улов в Kill поплавка, добавку — следом
        public override void OnKill(Projectile projectile, int timeLeft)
        {
            if (projectile.owner != Main.myPlayer)
                return;

            Player player = Main.player[projectile.owner];
            ReleaseClinger(player);
            if (_extraCatches == null)
                return;
            var fisher = player.GetModPlayer<FishingFightPlayer>();
            fisher.ReceivingExtras = true;
            foreach (int type in _extraCatches)
            {
                if (GiveCaughtItem != null)
                    GiveCaughtItem(projectile, player, type);
                else
                    player.QuickSpawnItem(projectile.GetSource_FromThis(), type);
            }
            fisher.ReceivingExtras = false;
            _extraCatches = null;
        }
    }
}
