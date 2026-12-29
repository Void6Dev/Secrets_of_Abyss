using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.Graphics.Shaders;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Content.NPCs.Bosses.KingCrab;

namespace SoADev.Content.Projectiles
{
    // Пузырь Короля-краба. Режимы через ai[0]:
    //   0 — медленный дрейф со всплытием (лопается об тайлы)
    //   1 — слабое самонаведение первые 60 тиков (фаза 2)
    //   2 — «прилив»: летит по прямой сквозь тайлы
    //   3 — «взвод» от рёва короля: замирает, вспыхивает, тянет луч к цели — и летит в режиме 1.
    //       Раньше рёв разворачивал все пузыри разом и мгновенно, без предупреждения
    //   4 — сбит оружием: режим приходит с сервера, клиенты доигрывают лопание
    //   5 — «дождь» (королевский взлёт): веер с вершины падает вниз по пологой дуге, лопается о грунт
    // Любой пузырь лопается от любого попадания игрока: снаряда или взмаха (BubbleBreakPlayer)
    public class KingCrabBubble : ModProjectile
    {
        public const float ModeArm = 3f;
        public const float ModePopped = 4f;
        public const float ModeRain = 5f;
        private const float RainGravity = 0.07f;
        private const float RainMaxFall = 8f;
        private const int ArmTicks = 14;
        private const float ArmLaunchSpeed = 8f;

        // Картинка не меняется, а хитбокс ближе к видимой оболочке (~34 px): раньше 18 px —
        // вдвое меньше, и игрок проходил сквозь видимый пузырь
        private const float VisualWidth = 18f;
        // Спрайт лежит рядом с кодом в папке контента, а не по пути пространства имён
        public override string Texture => "SoADev/Content/Projectiles/KingCrab/KingCrabBubble";

        private const int HomingTicks = 60;
        private const int PopTicks = 14; // длительность анимации лопания (шейдер PopPass)

        private float Mode => Projectile.ai[0];
        private ref float HomingTimer => ref Projectile.ai[1];

        // Таймер лопания — локальная косметика, по сети не шлём:
        // условия старта (тайл/конец жизни) детерминированы на всех клиентах
        private ref float PopTimer => ref Projectile.localAI[0];
        private bool Popping => PopTimer > 0f;

        public override void SetStaticDefaults()
        {
            ProjectileID.Sets.TrailingMode[Type] = 2;
            ProjectileID.Sets.TrailCacheLength[Type] = 12;
        }

        public override void SetDefaults()
        {
            Projectile.width = 28;
            Projectile.height = 28;
            Projectile.hostile = true;
            Projectile.friendly = false;
            Projectile.tileCollide = true;
            Projectile.penetrate = -1;
            Projectile.timeLeft = 300;
            Projectile.alpha = 60;
        }

        public override void AI()
        {
            if (Popping)
            {
                PopTimer++;
                Projectile.velocity *= 0.85f;
                if (PopTimer > PopTicks)
                    Projectile.Kill();
                return;
            }

            if (Mode == ModePopped)
            {
                StartPop();
                return;
            }

            // Снаряд игрока попал в пузырь: каждый клиент проверяет только свои снаряды
            if (!Main.dedServ && TouchedByLocalShot())
            {
                Break();
                return;
            }

            // Жизнь кончается — лопаемся заранее, чтобы успеть проиграть анимацию
            if (Projectile.timeLeft <= PopTicks)
            {
                StartPop();
                return;
            }

            if (Mode == 2f)
            {
                Projectile.tileCollide = false;
            }
            else if (Mode == ModeArm)
            {
                ArmTick();
            }
            else if (Mode == 1f && HomingTimer < HomingTicks)
            {
                HomingTimer++;
                Player target = Main.player[Player.FindClosest(Projectile.position, Projectile.width, Projectile.height)];
                if (target.active && !target.dead)
                {
                    Vector2 desired = (target.Center - Projectile.Center).SafeNormalize(Vector2.UnitX)
                        * Projectile.velocity.Length();
                    Projectile.velocity = Vector2.Lerp(Projectile.velocity, desired, 0.03f);
                }
            }
            else if (Mode == ModeRain)
            {
                Projectile.velocity.X *= 0.992f;
                Projectile.velocity.Y = Math.Min(Projectile.velocity.Y + RainGravity, RainMaxFall);
            }
            else if (Mode == 0f)
            {
                Projectile.velocity.Y -= 0.015f; // пузырь медленно всплывает
                Projectile.velocity.X += (float)Math.Sin(Projectile.timeLeft * 0.08f) * 0.02f;
            }

            Projectile.rotation += 0.04f * Math.Sign(Projectile.velocity.X == 0f ? 1f : Projectile.velocity.X);
            Lighting.AddLight(Projectile.Center, 0.1f, 0.25f, 0.4f);

            if (Main.netMode != NetmodeID.Server && Main.rand.NextBool(12))
            {
                Dust d = Dust.NewDustDirect(Projectile.position, Projectile.width, Projectile.height, DustID.Water);
                d.noGravity = true;
                d.velocity *= 0.3f;
                d.scale = 0.9f;
            }
        }

        private bool TouchedByLocalShot()
        {
            Rectangle self = Projectile.Hitbox;
            foreach (Projectile shot in Main.ActiveProjectiles)
            {
                if (shot.friendly && shot.damage > 0 && shot.owner == Main.myPlayer && shot.Colliding(shot.Hitbox, self))
                    return true;
            }
            return false;
        }

        // Лопается сразу у того, кто попал; в сети сервер разносит это остальным
        internal void Break()
        {
            if (Popping)
                return;
            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                ModPacket packet = ModContent.GetInstance<SoADev>().GetPacket();
                packet.Write((byte)SoAPacketType.CrabBubblePop);
                packet.Write(Projectile.identity);
                packet.Send();
            }
            StartPop();
        }

        internal static void ReceivePop(int identity)
        {
            foreach (Projectile proj in Main.ActiveProjectiles)
            {
                if (proj.identity != identity || proj.ModProjectile is not KingCrabBubble bubble)
                    continue;
                proj.ai[0] = ModePopped;
                proj.netUpdate = true;
                bubble.StartPop();
                return;
            }
        }

        // Взвод: стоит, дрожит, к концу — вспышка и выстрел в ближайшего игрока
        private void ArmTick()
        {
            Projectile.velocity *= 0.8f;
            HomingTimer++;
            // Взвод: кольцо стягивается к пузырю — видно, какие из них сейчас сорвутся
            if (HomingTimer == 2f && Main.netMode != NetmodeID.Server)
                SoAImpactFx.Arc(Projectile.Center, 110f, King_crab.RoyalCore, King_crab.FoamRim, ArmTicks - 2, reverse: true);
            if (HomingTimer < ArmTicks)
                return;

            Player target = Main.player[Player.FindClosest(Projectile.position, Projectile.width, Projectile.height)];
            Projectile.velocity = (target.Center - Projectile.Center).SafeNormalize(Vector2.UnitX) * ArmLaunchSpeed;
            Projectile.ai[0] = 1f;  // дальше — слабое самонаведение
            HomingTimer = 0f;
            Projectile.netUpdate = true;
            if (Main.netMode != NetmodeID.Server)
            {
                SoAImpactFx.Burst(Projectile.Center, 60f, King_crab.RoyalCore, King_crab.FoamRim, 7);
                SoAImpactFx.Shock(Projectile.Center, 96f, King_crab.RoyalCore, King_crab.FoamRim, 10);
            }
            if (Main.netMode != NetmodeID.Server)
                SoundEngine.PlaySound(SoundID.Item54 with { Pitch = 0.6f, Volume = 0.35f, MaxInstances = 3 }, Projectile.Center);
        }

        // Столкновение с тайлом = «точка окончания»: не умираем сразу, а лопаемся
        // Достал игрока — атака короля засчитана, оглушения за промах не будет
        public override void OnHitPlayer(Player target, Player.HurtInfo info) => King_crab.ReportAttackLanded((int)Projectile.ai[2]);

        public override bool OnTileCollide(Vector2 oldVelocity)
        {
            StartPop();
            return false;
        }

        // Вход в лопание: гасим урон, шейдер PopPass дорисует разлёт оболочки
        private void StartPop()
        {
            if (Popping)
                return;
            PopTimer = 1f;
            Projectile.hostile = false;
            Projectile.velocity *= 0.2f;

            SoundEngine.PlaySound(CrabSounds.BubblePop, Projectile.Center);
            PopFx(Projectile.Center, 1f);
        }

        // Хлопок: пенная искра, кольцо и капли веером — у лопания есть вес.
        // Общий для пузырей короля и посоха краба-мага (scale — размер хлопка)
        internal static void PopFx(Vector2 center, float scale)
        {
            Lighting.AddLight(center, 0.2f * scale, 0.4f * scale, 0.6f * scale);
            if (Main.netMode == NetmodeID.Server)
                return;
            SoAImpactFx.Burst(center, 54f * scale, King_crab.FoamCore, King_crab.FoamRim, 7);
            SoAImpactFx.Shock(center, 84f * scale, King_crab.FoamCore, King_crab.FoamRim, 12);
            int drops = (int)MathF.Round(9 * scale);
            for (int i = 0; i < drops; i++)
            {
                Vector2 velocity = Vector2.UnitX.RotatedBy(MathHelper.TwoPi * i / drops + Main.rand.NextFloat(0.3f)) * Main.rand.NextFloat(2.5f, 5f) * scale;
                SoAParticles.SpawnDroplet(center + velocity * 3f, velocity + new Vector2(0f, -1f),
                    King_crab.FoamRim * Main.rand.NextFloat(0.7f, 1f), i % 3 == 0 ? 4f : 2f, Main.rand.Next(20, 34));
            }
        }

        public override Color? GetAlpha(Color lightColor)
        {
            return new Color(180, 220, 255, 120);
        }

        // Водяной трейл, затем процедурный пузырь (SoADev:CrabBubble) или разлёт (SoADev:BubblePop)
        public override bool PreDraw(ref Color lightColor)
        {
            float seed = Projectile.whoAmI * 0.613f; // пер-снарядная фаза колыхания/перелива

            if (Popping)
            {
                DrawPop(Projectile.Center, PopTimer / PopTicks, seed, VisualWidth);
                return false;
            }

            DrawUnderlay(Projectile.Center, VisualWidth);

            SoAVfx.BeginAdditive(Main.spriteBatch);
            DrawTrail(Projectile, 6f);

            // Взвод: вспышка нарастает, луч к цели показывает, куда пузырь полетит
            if (Mode == ModeArm)
            {
                float arm = MathHelper.Clamp(HomingTimer / ArmTicks, 0f, 1f);
                Player target = Main.player[Player.FindClosest(Projectile.position, Projectile.width, Projectile.height)];
                Vector2 dir = (target.Center - Projectile.Center).SafeNormalize(Vector2.UnitX);
                float length = 30f + 90f * arm;
                Color ray = new Color(170, 230, 255) * (0.25f + 0.45f * arm);
                ray.A = 0;
                SoAVfx.DrawTintedQuad(Main.spriteBatch, Projectile.Center + dir * length * 0.5f,
                    new Vector2(length, 6f), dir.ToRotation(), ray);
                Color flash = new Color(200, 240, 255) * (0.3f + 0.6f * arm);
                flash.A = 0;
                SoAVfx.DrawTintedGlow(Main.spriteBatch, Projectile.Center, new Vector2(VisualWidth * (2f + 2f * arm)), flash);
            }

            SoAVfx.EndAdditive(Main.spriteBatch);

            DrawShell(Projectile.Center, seed, VisualWidth);
            return false;
        }

        // ---------- Отрисовка: общая для пузырей короля и посоха краба-мага ----------

        // Разлёт оболочки (шейдер SoADev:BubblePop), progress 0..1
        internal static void DrawPop(Vector2 center, float progress, float seed, float visualWidth)
        {
            SoAVfx.BeginAdditive(Main.spriteBatch);
            MiscShaderData pop = GameShaders.Misc["SoADev:BubblePop"];
            pop.UseOpacity(1f);
            pop.Shader.Parameters["uProgress"]?.SetValue(progress);
            pop.Shader.Parameters["uSeed"]?.SetValue(seed);
            pop.Shader.Parameters["uSizePx"]?.SetValue(new Vector2(visualWidth * 4f));
            pop.Apply();
            Texture2D blob = SoAVfx.Quad;
            float popSize = visualWidth * 4f;
            Main.EntitySpriteDraw(blob, center - Main.screenPosition, null, Color.White, 0f,
                blob.Size() / 2f, new Vector2(popSize / blob.Width, popSize / blob.Height), SpriteEffects.None, 0);
            SoAVfx.EndAdditive(Main.spriteBatch);
        }

        // Тёмная подложка: аддитивный пузырь на светлом небе выцветал, с ней он читается везде
        internal static void DrawUnderlay(Vector2 center, float visualWidth)
        {
            Texture2D soft = SoAVfx.SoftGlow;
            Main.EntitySpriteDraw(soft, center - Main.screenPosition, null, new Color(8, 34, 78) * 0.62f, 0f,
                soft.Size() / 2f, visualWidth * 2.5f / soft.Width, SpriteEffects.None, 0);
        }

        // Хвост: бусины воды на сетке арта, мельчают к концу. Зовётся внутри аддитивного батча
        internal static void DrawTrail(Projectile projectile, float headBead)
        {
            int len = projectile.oldPos.Length;
            Texture2D quad = SoAVfx.Quad;
            for (int i = len - 1; i >= 2; i -= 2)
            {
                if (projectile.oldPos[i] == Vector2.Zero)
                    continue;
                float p = 1f - i / (float)len; // 1 у головы, 0 у хвоста
                Vector2 pos = projectile.oldPos[i] + projectile.Size / 2f;
                pos = new Vector2(MathF.Floor(pos.X / 2f) * 2f, MathF.Floor(pos.Y / 2f) * 2f);
                float bead = p > 0.6f ? headBead : p > 0.3f ? Math.Max(2f, headBead - 2f) : 2f;
                Color c = new Color(110, 206, 255) * (0.25f + 0.55f * p);
                c.A = 0;
                Main.EntitySpriteDraw(quad, pos - Main.screenPosition, null, c, 0f, quad.Size() / 2f, bead / quad.Width, SpriteEffects.None, 0);
            }
        }

        // Сам пузырь: отдельный Immediate-батч, чтобы Apply не задел трейл
        internal static void DrawShell(Vector2 center, float seed, float visualWidth)
        {
            SoAVfx.BeginAdditive(Main.spriteBatch);
            MiscShaderData bubble = GameShaders.Misc["SoADev:CrabBubble"];
            bubble.UseOpacity(1f);
            float size = MathF.Round(visualWidth * 2.6f / 2f) * 2f;
            bubble.Shader.Parameters["uSeed"]?.SetValue(seed);
            bubble.Shader.Parameters["uSizePx"]?.SetValue(new Vector2(size));
            bubble.Shader.Parameters["uDome"]?.SetValue(0f);
            bubble.Apply();
            Texture2D tex = SoAVfx.Quad;
            Main.EntitySpriteDraw(tex, center - Main.screenPosition, null, Color.White, 0f,
                tex.Size() / 2f, new Vector2(size / tex.Width, size / tex.Height), SpriteEffects.None, 0);
            SoAVfx.EndAdditive(Main.spriteBatch);
        }
    }

    // Взмах оружия снарядом не считается, поэтому ближний бой проверяем по хитбоксу удара
    public class BubbleBreakPlayer : ModPlayer
    {
        public override void MeleeEffects(Item item, Rectangle hitbox)
        {
            if (Player.whoAmI != Main.myPlayer)
                return;
            foreach (Projectile proj in Main.ActiveProjectiles)
            {
                if (proj.ModProjectile is KingCrabBubble bubble && proj.hostile && proj.Hitbox.Intersects(hitbox))
                    bubble.Break();
            }
        }
    }
}
