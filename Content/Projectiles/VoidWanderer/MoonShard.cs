using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Systems.CloakArena;
using SoADev.Common.Utils;
using SoADev.Content.NPCs.Bosses;

namespace SoADev.Content.Projectiles.VoidWandererFight
{
    // Осколок луны, которой скиталец закрывал солнце (StolenSun). Вылетает в арену, виснет — и вместе со всем остальным
    // падает в чёрную дыру. Сквозь блоки проходит, тень от него не спасает: уклоняться и под крышей.
    // ai[0] — куда летит (рад), ai[1] — зерно, ai[2] — возраст. Место считается по возрасту, одинаково у всех
    public class MoonShard : ModProjectile
    {
        private const int Cell = 30, Kinds = 3;
        private const int FlyTicks = 74;
        private const int FallFrom = StolenSun.FallAt - StolenSun.BurstAt, FallTicks = 44;
        private const int Tail = 7;
        private const float NearReach = 300f, FarReach = 900f;

        private ref float Age => ref Projectile.ai[2];
        private Vector2 _from;
        private float _reach;

        private float Roll(int i, float from, float to) => MathHelper.Lerp(from, to, VoidWanderer.HashOf((int)Projectile.ai[1], 60 + i));

        public override string Texture => "SoADev/Content/Projectiles/VoidWanderer/MoonShard";     // папка и пространство имён не совпадают

        public override void SetStaticDefaults()
        {
            ProjectileID.Sets.TrailCacheLength[Type] = Tail;
            ProjectileID.Sets.TrailingMode[Type] = 2;
        }

        public override void SetDefaults()
        {
            Projectile.width = 34;
            Projectile.height = 34;
            Projectile.hostile = true;
            Projectile.tileCollide = false;
            Projectile.penetrate = -1;
            Projectile.timeLeft = FallFrom + FallTicks + 2;
        }

        // Повиснув, почти не опасен: бьёт тот, что летит
        public override bool CanHitPlayer(Player target) => Age > 4f && (Age < FlyTicks * 0.8f || Age > FallFrom + 6);

        public override void AI()
        {
            if (Age == 0f || _reach == 0f)
            {
                _from = Projectile.Center - Projectile.ai[0].ToRotationVector2() * 60f;
                _reach = Roll(0, NearReach, FarReach);
                // за стенку мешка не улетает
                while (_reach > 160f && CloakArenaSystem.Standing && !CloakArenaSystem.Inside(_from + Projectile.ai[0].ToRotationVector2() * (_reach + 40f)))
                    _reach -= 20f;
            }
            Age++;
            Projectile.velocity = Vector2.Zero;
            float fall = MathHelper.Clamp((Age - FallFrom) / FallTicks, 0f, 1f);
            float far = MathHelper.Lerp(60f, _reach, SoAEasing.CubicOut(MathHelper.Clamp(Age / FlyTicks, 0f, 1f))) * (1f - fall * fall * fall);
            if (fall > 0f && far < StolenSun.HoleRadius)
            {
                Projectile.Kill();      // за горизонтом
                return;
            }
            float angle = Projectile.ai[0] + 1.3f * fall * fall;
            Projectile.Center = _from + angle.ToRotationVector2() * far + new Vector2(0f, 6f * MathF.Sin(Age * 0.07f + Projectile.ai[1]) * (1f - fall));
            Projectile.rotation = Projectile.ai[1] + Age * Roll(1, -0.03f, 0.03f) + fall * fall * 5f;
            Projectile.scale = 1f - 0.75f * fall * fall * fall;
            Lighting.AddLight(Projectile.Center, 0.6f, 0.34f, 0.2f);
            if (!Main.dedServ && far > 130f && Main.rand.NextBool(fall > 0f ? 1 : 4))
                Dust.NewDustPerfect(Projectile.Center + Main.rand.NextVector2Circular(14f, 14f), DustID.Torch, Vector2.Zero, 0, default, 1.1f).noGravity = true;
        }

        public override bool PreDraw(ref Color lightColor)
        {
            SpriteBatch sb = Main.spriteBatch;
            Texture2D sheet = TextureAssets.Projectile[Type].Value;
            var frame = new Rectangle((int)Roll(2, 0f, Kinds - 0.01f) * Cell, 0, Cell, Cell);
            SoAVfx.BeginPixelDeferred(sb);
            for (int i = Tail - 1; i > 0; i--)
            {
                if (Projectile.oldPos[i] == Vector2.Zero || Vector2.DistanceSquared(Projectile.oldPos[i], Projectile.position) < 16f)
                    continue;
                float left = 1f - i / (float)Tail;
                int side = 2 + (int)(left * 8f) * 2;
                VoidWanderer.Pixels(sb, VoidWanderer.Snap(Projectile.oldPos[i] + Projectile.Size / 2f) - new Vector2(side / 4 * 2), side, side, new Color(255, 120, 50, 0) * (left * 0.5f));
            }
            SoAVfx.EndPixelBatch(sb);
            sb.Draw(sheet, Projectile.Center - Main.screenPosition, frame, Color.White, Projectile.rotation, new Vector2(Cell) / 2f, 2f * Projectile.scale, SpriteEffects.None, 0f);
            return false;
        }
    }
}
