using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Projectiles.DrownedElderFight
{
    // Невод старосты: большая сеть (VillagerNet). Накрыл — староста тянет к себе; упал мимо —
    // остаётся на земле силком на SnareTicks: наступил — в сетях. Перед пропажей мигает.
    // Спрайты — Docs/art_sources/ElderNet.aseprite (0 ком, 1–2 раскрыт), ElderNetSnare.aseprite
    public class ElderNet : VillagerNet
    {
        private const int SnareTicks = 200;
        private const int SnareFade = 30;
        private const int SnareWidth = 84;
        private const int SnareHeight = 18;

        private static Asset<Texture2D> _snare;

        private bool Snare
        {
            get => Projectile.ai[1] != 0f;
            set => Projectile.ai[1] = value ? 1f : 0f;
        }

        // Невод тяжёлый, вода его не держит: долетает и до игрока в воде
        protected override bool SlowedByWater => false;

        public override string Texture => "SoADev/Content/Projectiles/DrownedElder/ElderNet";

        public override void Load() => _snare = ModContent.Request<Texture2D>("SoADev/Content/Projectiles/DrownedElder/ElderNet_Snare");
        public override void Unload() => _snare = null;

        public override void SetStaticDefaults() => Main.projFrames[Type] = 3;

        public override void SetDefaults()
        {
            base.SetDefaults();
            Projectile.width = 60;
            Projectile.height = 40;
        }

        public override bool CanHitPlayer(Player target) => base.CanHitPlayer(target) && (!Snare || Projectile.timeLeft > SnareFade);

        public override void AI()
        {
            if (!Snare)
            {
                base.AI();
                if (Projectile.frame > 0)
                    Projectile.frame = 1 + (int)(Age / 6f) % 2;
                return;
            }
            Projectile.velocity = Vector2.Zero;
            Projectile.rotation = 0f;
            if (Projectile.width != SnareWidth)
                LieDown();
            CheckCaught();
        }

        private void LieDown()
        {
            Vector2 bottom = Projectile.Bottom;
            Projectile.width = SnareWidth;
            Projectile.height = SnareHeight;
            Projectile.Bottom = bottom;
            Projectile.tileCollide = false;
        }

        // Хитбокс в полёте меньше рисунка: о стены бьётся серединой
        public override bool TileCollideStyle(ref int width, ref int height, ref bool fallThrough, ref Vector2 hitboxCenterFrac)
        {
            width = 24;
            height = 24;
            fallThrough = false;
            return true;
        }

        public override bool OnTileCollide(Vector2 oldVelocity)
        {
            if (Projectile.velocity.Y != oldVelocity.Y && oldVelocity.Y > 0f)
            {
                // Низ — по кругу столкновения: он упёрся в пол
                Projectile.position.Y = Projectile.Center.Y + 12f - Projectile.height;
                Snare = true;
                Projectile.timeLeft = SnareTicks;
                Projectile.netUpdate = true;
                LieDown();
                if (Main.netMode != NetmodeID.Server)
                {
                    SoundEngine.PlaySound(SoundID.SplashWeak with { Pitch = -0.6f }, Projectile.Center);
                    for (int i = 0; i < 10; i++)
                        Dust.NewDust(Projectile.position, Projectile.width, Projectile.height, DustID.Water_BloodMoon, 0f, -1.5f);
                }
                return false;
            }
            // В стену — соскальзывает вниз
            if (Projectile.velocity.X != oldVelocity.X)
                Projectile.velocity.X = 0f;
            if (Projectile.velocity.Y != oldVelocity.Y)
                Projectile.velocity.Y = 0f;
            return false;
        }

        public override bool PreDraw(ref Color lightColor)
        {
            if (!Snare)
                return base.PreDraw(ref lightColor);
            if (Hidden || Projectile.timeLeft < SnareFade && Projectile.timeLeft / 4 % 2 == 0)
                return false;
            Texture2D tex = _snare.Value;
            Main.EntitySpriteDraw(tex, (Projectile.Bottom + new Vector2(0f, 2f) - Main.screenPosition).Floor(), null, lightColor, 0f,
                new Vector2(tex.Width / 2f, tex.Height), 1f, SpriteEffects.None, 0);
            return false;
        }
    }
}
