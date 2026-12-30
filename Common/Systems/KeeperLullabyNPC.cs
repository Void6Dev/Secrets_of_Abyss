using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Players;
using SoADev.Content.NPCs.Bosses.KingCrab;

namespace SoADev.Common.Systems
{
    // Что делает колыбельная с тварями (круг — KeeperLullabySystem):
    //   - внутри круга никто не появляется;
    //   - войти можно, но внутри тварь растворяется: за секунду с небольшим вязнет, бледнеет,
    //     рассыпается сиреневыми искрами и исчезает — без добычи (песня не убивает, она развеивает:
    //     маяк не ферма). Чем глубже зашла, тем быстрее; пока тает, бьёт слабее;
    //   - где тварь пересекла кромку, по барьеру идёт волна, а у кромки он проявляется вокруг неё;
    //   - вражеские снаряды внутри круга гаснут через несколько тиков.
    // Не трогает: боссов, жителей и прочих дружелюбных, бессмертных (манекен), части червей,
    // и тех, кого игрок сам вытащил удочкой в кровавую луну — рыбалку у маяка песня не отменяет
    // (и их снаряды тоже, пока такой улов жив)
    public class KeeperLullabyNPC : GlobalNPC
    {
        private const float MeltTicks = 60f;      // у самой кромки; глубже — быстрее
        private const float DeepMeltPx = 160f;    // на этой глубине тает вдвое быстрее
        private const float RecoverTicks = 150f;  // вышла, не успев растаять, — оттаивает
        private const float CommitMelt = 0.25f;   // дальше — уже не спастись
        private const float SpotRangePx = 96f;    // с какого расстояния до кромки барьер проявляется у твари

        public override bool InstancePerEntity => true;

        public float Melt;
        private bool _inside;
        private bool _gone;   // клиент: растаяла у нас, ждём, пока сервер её уберёт

        private static readonly HashSet<int> Fished = new()
        {
            NPCID.ZombieMerman, NPCID.EyeballFlyingFish, NPCID.BloodNautilus, NPCID.GoblinShark,
            NPCID.BloodEelHead, NPCID.BloodEelBody, NPCID.BloodEelTail, NPCID.BloodSquid,
        };

        public static bool IsFishedCatch(int type) => Fished.Contains(type);

        // Части боссов и свита короля крабов флага boss не носят
        private static bool BossOrPart(NPC npc) =>
            npc.boss || NPCID.Sets.ShouldBeCountedAsBoss[npc.type] || RespawnSkipPlayer.BossParts.Contains(npc.type)
            || npc.ModNPC is CrabKnight or CrabMage;

        private static bool Affected(NPC npc) =>
            !npc.friendly && !npc.townNPC && !BossOrPart(npc) && !npc.immortal && npc.lifeMax > 5
            && !NPCID.Sets.CountsAsCritter[npc.type] && !Fished.Contains(npc.type)
            && (npc.realLife < 0 || npc.realLife == npc.whoAmI);

        public override void EditSpawnPool(IDictionary<int, float> pool, NPCSpawnInfo spawnInfo)
        {
            if (!KeeperLullabySystem.Active)
                return;
            var at = new Vector2(spawnInfo.SpawnTileX * 16f + 8f, spawnInfo.SpawnTileY * 16f);
            float r = KeeperLullabySystem.Radius + 4f * 16f;
            if (Vector2.DistanceSquared(at, KeeperLullabySystem.Center) < r * r)
                pool.Clear();
        }

        public override void PostAI(NPC npc)
        {
            float r = KeeperLullabySystem.CurrentRadius;
            if (r <= 0f || !Affected(npc))
            {
                Recover();
                return;
            }

            Vector2 off = npc.Center - KeeperLullabySystem.Center;
            float d = off.Length();
            Vector2 dir = d > 1f ? off / d : -Vector2.UnitY;
            bool inside = d < r;

            if (inside && !_inside && !Main.dedServ)
                KeeperLullabySystem.AddRipple(KeeperLullabySystem.Center + dir * r, 1f);
            _inside = inside;

            if (!Main.dedServ && d - r < SpotRangePx && r - d < KeeperLullabySystem.BarrierBandPx + 32f)
            {
                float strength = inside ? 0.55f + 0.45f * Melt : 0.85f * (1f - (d - r) / SpotRangePx);
                KeeperLullabySystem.AddSpot(npc.Center, 40f + 0.6f * System.Math.Max(npc.width, npc.height), strength);
            }

            // Кто растаял на четверть, тот дотаивает и снаружи: иначе тварь, развернувшись
            // у кромки, висела бы на ней полупрозрачной
            if (!inside && Melt < CommitMelt)
            {
                Recover();
                return;
            }

            float depth = System.Math.Max(0f, r - d);
            Melt += (1f + depth / DeepMeltPx) / MeltTicks;
            // вязнет: чем дальше растаяла, тем медленнее движется
            npc.velocity *= 1f - 0.08f * Melt;

            if (!Main.dedServ && !_gone)
                MeltDust(npc);

            if (Melt >= 1f)
                Dissolve(npc);
        }

        private void Recover()
        {
            _inside = false;
            if (Melt > 0f)
                Melt = System.Math.Max(0f, Melt - 1f / RecoverTicks);
            if (Melt < 0.5f)
                _gone = false;
        }

        private void MeltDust(NPC npc)
        {
            if (Main.rand.NextFloat() > 0.25f + Melt)
                return;
            Vector2 at = npc.position + new Vector2(Main.rand.NextFloat(npc.width), Main.rand.NextFloat(npc.height));
            int type = Main.rand.NextBool(3) ? DustID.PurpleTorch : DustID.GemAmethyst;
            Dust d = Dust.NewDustPerfect(at, type, new Vector2(Main.rand.NextFloat(-0.4f, 0.4f), Main.rand.NextFloat(-2.2f, -0.6f)),
                100, default, Main.rand.NextFloat(0.8f, 1.2f));
            d.noGravity = true;
            d.fadeIn = 0.4f;
        }

        private void Dissolve(NPC npc)
        {
            if (!Main.dedServ && !_gone)
            {
                for (int i = 0; i < 18 + npc.width * npc.height / 120; i++)
                {
                    Vector2 at = npc.position + new Vector2(Main.rand.NextFloat(npc.width), Main.rand.NextFloat(npc.height));
                    int type = Main.rand.NextBool(3) ? DustID.PurpleTorch : DustID.GemAmethyst;
                    Dust d = Dust.NewDustPerfect(at, type, Main.rand.NextVector2Circular(1.6f, 1.6f) + new Vector2(0f, -1.2f),
                        80, default, Main.rand.NextFloat(1f, 1.5f));
                    d.noGravity = true;
                }
                SoundEngine.PlaySound(SoundID.ShimmerWeak1 with { Volume = 0.45f, Pitch = 0.3f, PitchVariance = 0.25f, MaxInstances = 3 }, npc.Center);
                KeeperLullabySystem.AddRipple(npc.Center, 0.7f);
            }
            _gone = true;

            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;
            npc.active = false;
            if (Main.netMode == NetmodeID.Server)
                NetMessage.SendData(MessageID.SyncNPC, -1, -1, null, npc.whoAmI);
        }

        public override bool CanHitPlayer(NPC npc, Player target, ref int cooldownSlot) => !_gone && Melt < 0.85f;

        public override void ModifyHitPlayer(NPC npc, Player target, ref Player.HurtModifiers modifiers)
        {
            if (Melt > 0f)
                modifiers.FinalDamage *= 1f - 0.75f * Melt;
        }

        public override bool PreDraw(NPC npc, Microsoft.Xna.Framework.Graphics.SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor) => !_gone;

        public override void DrawEffects(NPC npc, ref Color drawColor)
        {
            if (Melt <= 0f)
                return;
            // светлеет в сиреневый свет песни (видно и в темноте), прозрачнеет к концу
            Color tint = Color.Lerp(drawColor, KeeperLullabySystem.FieldColor, 0.75f * Melt);
            drawColor = tint * (1f - 0.75f * Melt * Melt);
        }
    }

    // Вражеские снаряды внутри круга гаснут. Снаряды боссов не трогает, и пока жив улов
    // кровавой рыбалки — тоже (у кого из них что, не разобрать)
    public class KeeperLullabyProjectile : GlobalProjectile
    {
        private const int FadeTicks = 8;

        public override bool InstancePerEntity => true;

        private int _inside;

        public override void PostAI(Projectile projectile)
        {
            float r = KeeperLullabySystem.CurrentRadius;
            if (r <= 0f || !projectile.hostile || projectile.friendly || projectile.damage <= 0
                || KeeperLullabySystem.SparesProjectiles
                || Vector2.DistanceSquared(projectile.Center, KeeperLullabySystem.Center) >= r * r)
            {
                _inside = 0;
                return;
            }

            if (++_inside < FadeTicks)
            {
                projectile.alpha = System.Math.Min(255, projectile.alpha + 255 / FadeTicks);
                return;
            }

            if (!Main.dedServ)
            {
                for (int i = 0; i < 8; i++)
                {
                    Dust d = Dust.NewDustPerfect(projectile.Center, DustID.GemAmethyst, Main.rand.NextVector2Circular(1.5f, 1.5f), 100, default, 1f);
                    d.noGravity = true;
                }
                KeeperLullabySystem.AddRipple(projectile.Center, 0.5f);
            }
            projectile.active = false;
        }
    }
}
