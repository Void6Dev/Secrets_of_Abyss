using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using Microsoft.Xna.Framework;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Systems;
using SoADev.Content.Items.Accessories;

namespace SoADev.Common.Players
{
    // Венок Русалки. Под водой дышится без конца, вокруг носителя мягкий золотистый свет. Ниже первой
    // печати Ничьего берега обычный воздух не годится (PlayerAir), там венок только светит. Плавать не учит.
    public class MermaidsWreathPlayer : AccessoryPlayer
    {
        private const int BreathPerTick = 3;           // как у ванильного вдоха над водой
        private const float FadeSpeed = 0.05f;
        private const int FrameTicks = 6;

        private static readonly Color HaloGold = new(255, 225, 140);
        private static readonly Color BubbleColor = new(210, 235, 255);

        public int haloFrame;
        public int haloFrameCounter;

        // Голова под водой
        public bool Submerged { get; private set; }

        // 0..1 — нимб плавно разгорается под водой и гаснет вне её
        public float Glow { get; private set; }

        // Воздуха меньше трети — нимб пульсирует чаще
        public bool LowBreath => Submerged && Player.breath < Player.breathMax / 3;

        public override void PostUpdate()
        {
            if (!Equipped)
            {
                Submerged = false;
                Glow = 0f;
                return;
            }

            // Дыхание — забота владельца персонажа
            if (Player.whoAmI == Main.myPlayer && PlayerAir.Ordinary(Player))
                PlayerAir.Give(Player, BreathPerTick);

            Submerged = Player.wet && !Player.lavaWet && Collision.DrownCollision(Player.position, Player.width, Player.height, Player.gravDir);
            // Качаясь на волнах, голова ныряет снова и снова: вспышка только у погасшего нимба
            if (Submerged && Glow <= 0f && ShowVisual && !Main.dedServ)
                PlayActivationEffect();

            Glow = MathHelper.Clamp(Glow + (Submerged ? FadeSpeed : -FadeSpeed), 0f, 1f);
            if (Glow <= 0f)
                return;

            if (!Main.dedServ)
                AmbientEffects();

            if (++haloFrameCounter >= FrameTicks)
            {
                haloFrameCounter = 0;
                haloFrame = (haloFrame + 1) % MermaidsWreathDrawLayer.FrameCount;
            }
        }

        // PostUpdate мёртвому не зовётся: нимб горел бы до возрождения
        public override void UpdateDead()
        {
            Submerged = false;
            Glow = MathHelper.Max(0f, Glow - FadeSpeed);
        }

        public Vector2 HaloWorldPosition => (Player.gravDir < 0f ? Player.Bottom : Player.Top) + new Vector2(0f, -8f * Player.gravDir + Player.gfxOffY);

        private void AmbientEffects()
        {
            float pulse = LowBreath ? 0.8f + 0.2f * (float)System.Math.Sin(Main.GameUpdateCount * 0.3f) : 1f;
            Lighting.AddLight(Player.Center, HaloGold.ToVector3() * (0.65f * Glow * pulse));
            if (!ShowVisual)
                return; // свет — польза предмета, остальное — вид

            Vector2 halo = HaloWorldPosition;
            if (Main.rand.NextBool(12))
            {
                SoAParticles.SpawnGlow(halo + new Vector2(Main.rand.NextFloat(-10f, 10f), 0f),
                    new Vector2(Main.rand.NextFloatDirection() * 0.2f, -Main.rand.NextFloat(0.3f, 0.8f) * Player.gravDir),
                    HaloGold * (0.6f * Glow), 6f, 2f, Main.rand.Next(40, 70));
            }
            if (Main.rand.NextBool(LowBreath ? 5 : 14))
            {
                SoAParticles.SpawnBubble(Player.Center + Main.rand.NextVector2Circular(8f, 12f),
                    new Vector2(0f, -Main.rand.NextFloat(0.3f, 1f)), Main.rand.NextFloat(3f, 6f), BubbleColor, 80);
            }
        }

        // Голова ушла под воду: кольцо золотых искр от нимба, вспышка и перезвон
        private void PlayActivationEffect()
        {
            Vector2 halo = HaloWorldPosition;
            SoundEngine.PlaySound(SoundID.Item29 with { Volume = 0.35f, Pitch = 0.7f }, halo);
            SoAParticles.SpawnGlow(halo, Vector2.Zero, HaloGold * 0.8f, 20f, 90f, 16);
            for (int i = 0; i < 16; i++)
            {
                Vector2 dir = (MathHelper.TwoPi * i / 16f).ToRotationVector2();
                SoAParticles.SpawnStreak(halo + dir * 6f, dir * 3f, HaloGold, 1.6f, gravity: 0f, life: 18, lengthPerSpeed: 2.5f);
            }
            for (int i = 0; i < 10; i++)
            {
                SoAParticles.SpawnBubble(Player.Center + Main.rand.NextVector2Circular(12f, 16f),
                    new Vector2(Main.rand.NextFloatDirection() * 0.8f, -Main.rand.NextFloat(0.5f, 2f)),
                    Main.rand.NextFloat(3f, 8f), BubbleColor, 70);
            }
        }
    }
}
