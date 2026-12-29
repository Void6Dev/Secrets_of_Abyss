using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Utils;
using SoADev.Content.NPCs.Bosses;

namespace SoADev.Content.Projectiles.VoidWandererFight
{
    // Заплатка с мешка: летит рядом с игроком, как бы быстро он ни бежал, и из неё вылетает посох скитальца.
    // Живёт по часам его атаки (PatchBeats); после каждого удара — новое место. ai[0] — босс, ai[1] — которая.
    // Перед ударом встаёт, вспыхивает своим цветом — тем же, что дыра в мешке, куда он колет, — и
    // высовывает кончик посоха туда, куда ударит: дальше прицел не меняется.
    // Спрайт — 6 кадров: рыжая, зелёная, лиловая; у каждой закрытая и распоротая
    public class WandererPatch : ModProjectile
    {
        private const float Reach = 580f;
        private const float Peek = 30f;             // высунутый кончик
        private const int Thrust = 4, Hold = 9;     // вылет и задержка, дальше прячется
        private const float Near = 205f, Far = 265f;

        private float _aim;

        private int Order => (int)Projectile.ai[1];

        private VoidWanderer Boss => VoidWanderer.Of(Projectile.ai[0]) is { PatchesUp: true } boss ? boss : null;

        public override string Texture => "SoADev/Content/Projectiles/VoidWanderer/WandererPatch";

        public override void SetStaticDefaults() => Main.projFrames[Type] = 6;

        public override void SetDefaults()
        {
            Projectile.width = 40;
            Projectile.height = 36;
            Projectile.hostile = true;
            Projectile.penetrate = -1;
            Projectile.tileCollide = false;
            Projectile.timeLeft = 400;
        }

        public override void SendExtraAI(BinaryWriter writer) => writer.Write(_aim);
        public override void ReceiveExtraAI(BinaryReader reader) => _aim = reader.ReadSingle();

        // Тики от её ближайшего удара: минус — до него; beat — какой он. Отработала всё — PositiveInfinity
        private float Since(float clock, out int beat)
        {
            for (beat = 0; beat < VoidWanderer.PatchBeats.Length; beat++)
            {
                (int at, int who) = VoidWanderer.PatchBeats[beat];
                if ((who & 1 << Order) != 0 && clock < at + VoidWanderer.PatchJab)
                    return clock - at;
            }
            return float.PositiveInfinity;
        }

        // Место у игрока: после каждого удара, чей бы он ни был, все три переезжают — и всегда врозь, через треть круга
        private Vector2 Spot(VoidWanderer boss)
        {
            int beat = 0;
            while (beat < VoidWanderer.PatchBeats.Length - 1 && boss.Clock >= VoidWanderer.PatchBeats[beat].At + 6)
                beat++;
            float angle = (VoidWanderer.HashOf(boss.Seed, beat * 3 + 70) + (Order + 0.6f * (VoidWanderer.HashOf(boss.Seed, beat * 7 + Order + 90) - 0.5f)) / VoidWanderer.PatchCount)
                * MathHelper.TwoPi;
            return angle.ToRotationVector2() * MathHelper.Lerp(Near, Far, VoidWanderer.HashOf(boss.Seed, beat * 5 + Order + 110));
        }

        // Насколько посох высунут, px
        private static float Length(float since)
        {
            if (since < -VoidWanderer.PatchWarn || since >= VoidWanderer.PatchJab)
                return 0f;
            if (since < 0f)
                return Peek * MathHelper.Clamp((since + VoidWanderer.PatchWarn) / 6f, 0f, 1f) - (since > -5f ? 12f : 0f);     // втянулся — сейчас ударит
            if (since < Thrust)
                return MathHelper.Lerp(Peek, Reach, SoAEasing.CubicOut((since + 1f) / Thrust));
            return since < Thrust + Hold ? Reach
                : Reach * (1f - SoAEasing.QuadIn((since - Thrust - Hold) / (VoidWanderer.PatchJab - Thrust - Hold)));
        }

        public override bool CanHitPlayer(Player target) => Boss is { } boss && Since(boss.Clock, out _) is >= 0f and < Thrust + Hold;

        public override bool? Colliding(Rectangle projHitbox, Rectangle targetHitbox)
        {
            if (Boss is not { } boss)
                return false;
            float at = 0f;
            Vector2 end = Projectile.Center + _aim.ToRotationVector2() * Length(Since(boss.Clock, out _));
            return Collision.CheckAABBvLineCollision(targetHitbox.TopLeft(), targetHitbox.Size(), Projectile.Center, end, 14f, ref at);
        }

        public override void AI()
        {
            if (Boss is not { } boss)
            {
                Projectile.Kill();
                return;
            }
            float since = Since(boss.Clock, out int beat);
            if (float.IsPositiveInfinity(since))
            {
                Projectile.Kill();
                return;
            }
            Player target = boss.Target;
            Lighting.AddLight(Projectile.Center, 0.3f, 0.28f, 0.35f);

            if (since < -VoidWanderer.PatchWarn)
            {
                // Ещё не её черёд: держится у игрока, с его же скоростью — убежать от неё нельзя
                Vector2 way = target.Center + Spot(boss) - Projectile.Center;
                Vector2 want = way * 0.14f;
                if (want.Length() > 24f)
                    want = Vector2.Normalize(want) * 24f;
                Projectile.velocity = Vector2.Lerp(Projectile.velocity, want + target.velocity, 0.3f);
            }
            else
                Projectile.velocity *= since < 0f ? 0.8f : 0.5f;

            if (since == -VoidWanderer.PatchWarn)
            {
                // Бьёт с упреждением: побежал — сам набежишь. В паре и тройке остальные целят ближе к самому игроку
                float lead = VoidWanderer.PatchWarn * (beat < 3 || Order == 0 ? 0.95f : Order == 1 ? 0.25f : 0.55f);
                _aim = (target.Center + target.velocity * lead - Projectile.Center - Projectile.velocity * 4f).ToRotation();
                Projectile.netUpdate = true;
                Ring(0.1f + Order * 0.2f, 0.9f);
            }
            if (since == 0f)
            {
                if (!Main.dedServ)
                    SoundEngine.PlaySound(SoundID.DD2_GhastlyGlaivePierce with { Pitch = 0.15f, Volume = 0.9f, MaxInstances = 3 }, Projectile.Center);
                for (int i = 0; i < 14 && !Main.dedServ; i++)
                    VoidWanderer.Spark(Projectile.Center, (_aim + Main.rand.NextFloat(-0.4f, 0.4f)).ToRotationVector2() * Main.rand.NextFloat(3f, 11f), 1.2f);
            }
        }

        // Каждая звенит своей нотой
        private void Ring(float pitch, float volume)
        {
            if (!Main.dedServ)
                SoundEngine.PlaySound(SoundID.Item29 with { Pitch = pitch, Volume = volume, MaxInstances = 3 }, Projectile.Center);
        }

        public override void OnKill(int timeLeft)
        {
            for (int i = 0; i < 12 && !Main.dedServ; i++)
                VoidWanderer.Spark(Projectile.Center, Main.rand.NextVector2Circular(3f, 3f));
        }

        public override bool PreDraw(ref Color lightColor)
        {
            if (Boss is not { } boss)
                return false;
            SpriteBatch sb = Main.spriteBatch;
            float clock = boss.Clock, since = Since(clock, out _);
            float length = Length(since);
            int paint = boss.PatchPaint(Order);
            Color tone = VoidWanderer.PatchTone(paint);
            float warn = since is >= -VoidWanderer.PatchWarn and < 0f ? (since + VoidWanderer.PatchWarn) / VoidWanderer.PatchWarn : 0f;

            SoAVfx.BeginPixelDeferred(sb);
            Texture2D sheet = TextureAssets.Projectile[Type].Value;
            int height = sheet.Height / 6;
            var frame = new Rectangle(0, (paint * 2 + (length > 0f ? 1 : 0)) * height, sheet.Width, height);
            Vector2 at = VoidWanderer.Snap(Projectile.Center + new Vector2(0f, MathF.Sin(clock * 0.09f + Order * 2f) * 3f));
            Vector2 corner = (VoidWanderer.Snap(at - new Vector2(sheet.Width, height) / 2f) - Main.screenPosition).Floor();
            // светлая кайма своего цвета: заплатка не теряется ни на лесе, ни на ночном небе
            Texture2D shape = SilhouetteCache.Get(sheet);
            for (int i = 0; i < 4; i++)
                sb.Draw(shape, corner + (i * MathHelper.PiOver2).ToRotationVector2() * 2f, frame, Color.Lerp(tone, Color.White, warn) * (0.65f + 0.35f * warn));
            sb.Draw(sheet, corner, frame, Color.Lerp(lightColor, Color.White, 0.75f));
            if (warn > 0f)
            {
                VoidWanderer.DrawArc(sb, at, 24f + 46f * (1f - warn), 0f, MathHelper.TwoPi, tone * warn, 2);
                VoidWanderer.DrawArc(sb, at, 24f + 46f * (1f - warn), 0f, MathHelper.TwoPi, Color.White * warn, 0);
            }
            if (length > 4f)
            {
                Vector2 tip = VoidWanderer.Snap(at + _aim.ToRotationVector2() * length);
                if (since is >= 0f and < Thrust + Hold)
                {
                    // ударная линия толще посоха и с тенью вокруг: по ней видно, где больно
                    VoidWanderer.DrawLink(sb, at, tip, 1f, tone * 0.55f, 6);
                    VoidWanderer.DrawLink(sb, at, tip, 1f, VoidWanderer.RayColor, 2);
                }
                VoidWanderer.DrawLink(sb, at, tip, 1f, Color.White, 0);
                VoidWanderer.DrawStar(sb, tip, 4, false, 1f, since < 0f ? 0.5f + 0.5f * warn : 0.9f, 1f);
            }
            SoAVfx.EndPixelBatch(sb);
            return false;
        }
    }
}
