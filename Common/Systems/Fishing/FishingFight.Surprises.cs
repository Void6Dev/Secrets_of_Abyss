using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Players;
using SoADev.Common.Systems.JungleLake;
using SoADev.Content.Biomes;
using SoADev.Content.NPCs.Enemies;

namespace SoADev.Common.Systems.Fishing
{
    // Сюрпризы: в части схваток, не больше одного за раз, решается на подсечке.
    //  - Хищник приходит, когда рыба первый раз выдохлась: крупная тень плывёт к ней с открытой
    //    воды. Рвануть вверх, пока он раскрывает пасть, — свою рыбу спас и подтянул. Не рвануть —
    //    он её глотает, и на крючке теперь он сам: добыча реже, но и сил у него больше.
    //    Кто он, решает честный бросок из того же водоёма; никого крупнее нет — не приходит.
    //  - Сундучок: выдыхаясь, рыба цепляет леской ящик на дне. Три рывка вверх, пока он не
    //    соскользнул, — и он поедет к берегу вместе с рыбой.
    //  - Враг вцепился в улов и приезжает на берег вместе с ним. Рыба при этом не пропадает
    public partial class FishingFight
    {
        private enum Surprise : byte
        {
            None,
            Predator,
            Snag,
            Clinger,
        }

        private const float PredatorChance = 0.14f;
        private const float SnagChance = 0.11f;
        private const float ClingerChance = 0.06f;

        // Хищник доплывает за PredatorBiteStart тиков, потом PredatorBiteEnd - PredatorBiteStart
        // тиков раскрывает пасть
        private const int PredatorBiteStart = 85;
        private const int PredatorBiteEnd = 134;
        private const int PredatorRolls = 4;
        private const float PredatorSavedPull = 0.2f;
        private const float PredatorStart = 0.35f;

        private const int SnagTicks = 170;
        public const int SnagJerksNeeded = 3;
        private const float SnagHeat = 0.0015f;
        private const float SnagLostHeat = 0.12f;

        public int PredatorTicks { get; private set; }
        public bool PredatorNear => PredatorTicks > 0;
        public bool PredatorBiting => PredatorTicks >= PredatorBiteStart;
        public float PredatorApproach => MathHelper.Clamp(PredatorTicks / (float)PredatorBiteStart, 0f, 1f);
        public int SnagJerks { get; private set; }

        private Surprise _surprise;
        private int _predatorCatch;
        private FishTier _predatorTier;
        private int _snagRoll;
        private int _snaggedCrate;
        private bool _clingerLanded;
        private int _predatorWait;

        private void PlanSurprise(Projectile bobber)
        {
            PredatorTicks = 0;
            SnagJerks = 0;
            _snaggedCrate = 0;
            _clingerLanded = false;

            float roll = Main.rand.NextFloat();
            _surprise = roll < PredatorChance ? Surprise.Predator
                : roll < PredatorChance + SnagChance ? Surprise.Snag
                : roll < PredatorChance + SnagChance + ClingerChance ? Surprise.Clinger
                : Surprise.None;

            // Квестовую рыбу хищнику не отдаём
            if (_surprise == Surprise.Predator && Array.IndexOf(Main.anglerQuestItemNetIDs, CatchType) >= 0)
                _surprise = Surprise.None;
            if (_surprise == Surprise.Clinger && ClingerFor(Main.player[bobber.owner], bobber.Center) == 0)
                _surprise = Surprise.None;
        }

        // --- Хищник ---

        private void CallPredator(Projectile bobber, Player player)
        {
            if (_surprise != Surprise.Predator || !RollPredator(bobber, player))
                return;

            _surprise = Surprise.None;
            _predatorWait = 0;
            PredatorTicks = 1;
            bobber.netUpdate = true;
            SoundEngine.PlaySound(SoundID.Splash with { Volume = 0.7f, Pitch = -0.8f }, bobber.Center);
        }

        private bool RollPredator(Projectile bobber, Player player)
        {
            for (int i = 0; i < PredatorRolls; i++)
            {
                int type = RollFromSameWater(bobber, player, crate: false);
                if (type <= 0 || _biteTier <= _tier || !IsFishItem(type))
                    continue;
                _predatorCatch = type;
                _predatorTier = _biteTier;
                return true;
            }
            return false;
        }

        // Оружие и мебель из воды не охотятся
        private static bool IsFishItem(int type)
        {
            Item item = ContentSamples.ItemsByType[type];
            return IsFightingCatch(type) && item.maxStack > 1 && item.damage <= 0 && item.createTile < TileID.Dirt && !item.accessory;
        }

        // Возвращает true, если хищник решил исход этого тика
        private bool UpdatePredator(Projectile bobber, Player player, bool jerked, Vector2 jerk)
        {
            if (!PredatorBiting)
                return false;

            if (jerked && Hits(jerk, -Vector2.UnitY))
            {
                PredatorTicks = 0;
                Progress += PredatorSavedPull;
                Judge(1f);
                ShowHit(bobber, player, sharp: true, FightEvent.Saved);
                SoundEngine.PlaySound(SoundID.Splash with { Pitch = -0.5f }, bobber.Center);
                return false;
            }

            if (PredatorTicks < PredatorBiteEnd || Swinging(player, _predatorWait++))
                return false;

            Swallow(bobber, player);
            return true;
        }

        private void Swallow(Projectile bobber, Player player)
        {
            PredatorTicks = 0;
            CatchType = _predatorCatch;
            _tier = _predatorTier;
            _fish = FishProfile.For(_tier, Stage);
            Progress = MathF.Min(Progress, PredatorStart);
            Heat *= 0.5f;
            _round = 0;
            StaminaMax = Stamina = _fish.Stamina;
            PullSide = 0;
            player.GetModPlayer<FishingRodMotion>().HookSet();
            Raise(bobber, FightEvent.Swallowed);
            SoundEngine.PlaySound(SoundID.Item2 with { Pitch = -0.6f }, bobber.Center);
            SoundEngine.PlaySound(SoundID.Splash with { Pitch = -0.6f }, bobber.Center);
            StartTurn(bobber);
            Mod.Logger.Debug($"Fishing fight: predator swallowed the catch, now {CatchType}, tier {_tier}");
        }

        // --- Сундучок ---

        private bool StartSnag(Projectile bobber, Player player)
        {
            if (_surprise != Surprise.Snag)
                return false;

            _surprise = Surprise.None;
            _snagRoll = RollFromSameWater(bobber, player, crate: true);
            if (_snagRoll <= 0)
                return false;

            Stamina = 0;
            SnagJerks = 0;
            PullSide = 0;
            SetMove(bobber, FishMove.Snag, (int)(SnagTicks * _rod.Sensitivity));
            SoundEngine.PlaySound(SoundID.Dig with { Volume = 0.7f, Pitch = -0.4f }, bobber.Center);
            return true;
        }

        private void LiftSnag(Projectile bobber, Player player, bool jerked, Vector2 jerk)
        {
            Warm(SnagHeat);
            if (jerked && Hits(jerk, -Vector2.UnitY))
            {
                SnagJerks++;
                Judge(1f);
                bool lifted = SnagJerks >= SnagJerksNeeded;
                ShowHit(bobber, player, sharp: lifted, lifted ? FightEvent.SnagLifted : FightEvent.SnagHit);
                SoundEngine.PlaySound(SoundID.Dig with { Volume = 0.6f, Pitch = 0.1f * SnagJerks }, bobber.Center);
                if (!lifted)
                    return;

                _snaggedCrate = _snagRoll;
                SoundEngine.PlaySound(SoundID.Unlock, bobber.Center);
                StartTired(bobber, player);
                return;
            }

            if (MoveTicks < MoveLength || Swinging(player, MoveTicks - MoveLength))
                return;

            Warm(SnagLostHeat);
            Raise(bobber, FightEvent.SnagLost);
            SoundEngine.PlaySound(SoundID.Dig with { Volume = 0.6f, Pitch = -0.7f }, bobber.Center);
            StartTired(bobber, player);
        }

        // --- Враг на крючке ---

        // Кто водится в этой воде и может драться на берегу. 0 — некому
        private static int ClingerFor(Player player, Vector2 water)
        {
            Point tile = water.ToTileCoordinates();
            if (NobodysShoreWorldData.BelowPort(water) || NobodysShoreWorldData.BelowPort(player.Center))
                return 0;
            if (player.InModBiome<NobodysShoreBiome>())
                return ModContent.NPCType<TideCrab>();
            if (JungleLakeWorldData.IsNear(tile.X, tile.Y, 0))
                return ModContent.NPCType<MireLeech>();
            return player.ZoneBeach ? NPCID.Crab : 0;
        }

        // Поплавок долетел до рыбака — враг отцепляется в паре шагов от него, со стороны воды.
        // В сети врагов заводит сервер, ванильным пакетом «выловлен враг»
        private void ReleaseClinger(Player player)
        {
            if (!_clingerLanded)
                return;

            _clingerLanded = false;
            int type = ClingerFor(player, PullAnchor);
            if (type == 0)
                return;

            float side = PullAnchor.X >= player.Center.X ? 1f : -1f;
            Vector2 at = player.Center + new Vector2(side * 72f, -24f);
            if (Collision.SolidCollision(at - new Vector2(16f, 16f), 32, 32))
                at = player.Center - new Vector2(0f, 40f);

            SoundEngine.PlaySound(SoundID.Splash with { Pitch = -0.4f }, at);
            if (Main.netMode == NetmodeID.MultiplayerClient)
                NetMessage.SendData(MessageID.FishOutNPC, number: (int)(at.X / 16f), number2: (int)(at.Y / 16f), number3: type);
            else
                NPC.NewNPC(new EntitySource_FishedOut(player), (int)at.X, (int)at.Y, type);
        }
    }
}
