using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.Utilities;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Content.NPCs.Enemies;

namespace SoADev.Content.Projectiles
{
    // Ток между двумя медузами-тенями стайки (ai0, ai1). Бьёт всех, кто пересекает дугу.
    // Живёт, пока обе проводят ток, видят друг друга и не разошлись дальше BreakRange
    // (в строю вокруг игрока — RingBreakRange и только между соседками по кругу или парой с неводом).
    // Первые FadeInTicks дуга разгорается и не бьёт — появление сети видно заранее
    public class ShadowJellyTether : ModProjectile
    {
        // Своего спрайта нет — всё рисуется в PreDraw
        public override string Texture => "SoADev/Content/NPCs/Enemies/ShadowJelly";

        private const int FadeInTicks = 30;
        private const float HitWidth = 8f;
        private const int FlickTicks = 4;

        private static readonly Color CoreColor = new(235, 255, 245);
        private static readonly Color EdgeColor = new(170, 70, 225);
        private static readonly Color HaloColor = new(180, 80, 230);

        // Треск в момент, когда дуга начинает бить; клетка из нескольких дуг — один треск
        private static readonly SoundStyle IgniteSound = new("SoADev/Assets/Sounds/Tide/ShadowJellyTether")
        {
            Volume = 0.35f, PitchVariance = 0.15f, MaxInstances = 1,
        };

        private ref float Age => ref Projectile.localAI[0];

        private float FadeIn => Math.Min(1f, Age / FadeInTicks);

        public override void SetDefaults()
        {
            Projectile.width = 16;
            Projectile.height = 16;
            Projectile.hostile = true;
            Projectile.friendly = false;
            Projectile.tileCollide = false;
            Projectile.penetrate = -1;
            Projectile.timeLeft = 2;
        }

        public static int LinksOf(int npc)
        {
            int count = 0;
            int type = ModContent.ProjectileType<ShadowJellyTether>();
            foreach (Projectile p in Main.ActiveProjectiles)
            {
                if (p.type == type && ((int)p.ai[0] == npc || (int)p.ai[1] == npc))
                    count++;
            }
            return count;
        }

        public static bool Linked(int a, int b)
        {
            int type = ModContent.ProjectileType<ShadowJellyTether>();
            foreach (Projectile p in Main.ActiveProjectiles)
            {
                if (p.type == type && (int)p.ai[0] == a && (int)p.ai[1] == b)
                    return true;
            }
            return false;
        }

        private bool TryGetEnds(out NPC a, out NPC b)
        {
            a = Main.npc[(int)Projectile.ai[0]];
            b = Main.npc[(int)Projectile.ai[1]];
            if (!Conducts(a) || !Conducts(b))
                return false;
            float range = ShadowJelly.BreakRange;
            if (ShadowJelly.SameFormation(a, b, out bool neighbors))
            {
                if (!neighbors)
                    return false;
                range = ShadowJelly.RingBreakRange;
            }
            return Vector2.Distance(a.Center, b.Center) <= range
                && Collision.CanHitLine(a.Center, 1, 1, b.Center, 1, 1);
        }

        private static bool Conducts(NPC npc) => npc.active && npc.ModNPC is ShadowJelly { CanTether: true };

        private static bool IsJelly(NPC npc) => npc.active && npc.ModNPC is ShadowJelly;

        public override bool CanHitPlayer(Player target) => FadeIn >= 1f;

        public override bool? Colliding(Rectangle projHitbox, Rectangle targetHitbox)
        {
            if (!TryGetEnds(out NPC a, out NPC b))
                return false;
            float point = 0f;
            return Collision.CheckAABBvLineCollision(targetHitbox.TopLeft(), targetHitbox.Size(), a.Center, b.Center, HitWidth, ref point);
        }

        public override void OnHitPlayer(Player target, Player.HurtInfo info)
        {
            target.AddBuff(BuffID.Electrified, 45);
        }

        public override void AI()
        {
            if (!TryGetEnds(out NPC a, out NPC b))
            {
                // У клиента медузы на миг расходятся с сервером: дугу рвёт только сервер, его Kill придёт пакетом
                if (Main.netMode == NetmodeID.MultiplayerClient && IsJelly(a) && IsJelly(b))
                    Projectile.timeLeft = 2;
                else
                    Projectile.Kill();
                return;
            }

            Age++;
            if (Age == FadeInTicks && Main.netMode != NetmodeID.Server)
            {
                SoundEngine.PlaySound(IgniteSound, Projectile.Center);
                SoAParticles.SpawnGlint(a.Center, CoreColor, 14f, 12, () => a.Center);
                SoAParticles.SpawnGlint(b.Center, CoreColor, 14f, 12, () => b.Center);
            }
            Projectile.timeLeft = 2;
            Projectile.Center = (a.Center + b.Center) / 2f;

            // Подсветка вдоль дуги — в чёрной воде видно и саму сеть, и что вокруг неё
            Vector3 light = HaloColor.ToVector3() * (0.25f * FadeIn);
            for (int i = 1; i <= 3; i++)
                Lighting.AddLight(Vector2.Lerp(a.Center, b.Center, i / 4f), light);

            if (Main.netMode != NetmodeID.Server && FadeIn >= 1f && Main.rand.NextBool(12))
            {
                Dust spark = Dust.NewDustPerfect(Vector2.Lerp(a.Center, b.Center, Main.rand.NextFloat()),
                    DustID.Electric, Main.rand.NextVector2Circular(1f, 1f));
                spark.noGravity = true;
                spark.scale = 0.5f;
            }
        }

        // Дугу разорвали — она осыпается искрами вдоль всей длины
        public override void OnKill(int timeLeft)
        {
            NPC a = Main.npc[(int)Projectile.ai[0]], b = Main.npc[(int)Projectile.ai[1]];
            if (Main.netMode == NetmodeID.Server || FadeIn < 1f || !IsJelly(a) && !IsJelly(b))
                return;
            for (int i = 0; i < 12; i++)
            {
                SoAParticles.SpawnStreak(Vector2.Lerp(a.Center, b.Center, Main.rand.NextFloat(0.05f, 0.95f)), Main.rand.NextVector2Circular(2.5f, 2.5f),
                    i % 3 == 0 ? CoreColor : HaloColor, 2f, gravity: 0.03f, life: Main.rand.Next(12, 24), lengthPerSpeed: 2.5f);
            }
        }

        // Пиксельная молния, форма перескакивает каждые FlickTicks. Разгораясь — бледная и
        // через раз пропадает; горит — изредка гаснет на один перескок, как трещащий контакт
        public override bool PreDraw(ref Color lightColor)
        {
            if (!TryGetEnds(out NPC a, out NPC b))
                return false;

            int seed = Projectile.identity * 7919 + (int)Age / FlickTicks;
            var rand = new UnifiedRandom(seed);
            float opacity = 1f;
            if (FadeIn < 1f)
            {
                if (rand.NextBool(2))
                    return false;
                opacity = 0.35f + 0.4f * FadeIn;
            }
            else if (rand.NextBool(8))
                return false;

            PixelLightning.Draw(a.Center, b.Center, seed, CoreColor * opacity, EdgeColor * opacity);
            return false;
        }
    }
}
