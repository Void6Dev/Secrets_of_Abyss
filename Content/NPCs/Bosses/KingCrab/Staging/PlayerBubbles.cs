using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.Graphics.Shaders;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // Борьба за корону: пока корона на ком-то из игроков, море за них — каждый участник в пузыре.
    // Корону выбили или бросили — пузыри лопаются у всех разом. Только картинка: урон они не держат.
    // Кто владеет короной, присылает сервер (King_crab.SendWar), поэтому своей сети здесь нет
    internal sealed class PlayerBubbles : ModSystem
    {
        private const int GrowTicks = 18;
        private const int PopTicks = 12;
        private const float RadiusX = 38f;
        private const float RadiusY = 40f;
        private const float Lift = 15f;             // низ — у подошв, а не в песке; корона на голове внутри
        private const float QuadMargin = 40f;       // запас на дрожь, наклон и разлёт
        private const float LeanMax = 7f;
        private const float StretchMax = 0.12f;
        private const float RestWobble = 0.012f;
        private const int DropCount = 12;
        private static readonly Color Drop = new(150, 222, 240);

        private struct Bubble
        {
            public bool Up;
            public int Age;                         // тиков с появления или с разрыва
            public Vector2 Center;
            public float HalfHeight;
            public float Lean, LeanVel, Stretch, StretchVel;
        }

        private static readonly Bubble[] _bubbles = new Bubble[Main.maxPlayers];

        public override void Load()
        {
            if (!Main.dedServ)
                On_Main.DrawDust += DrawOverPlayers;
        }

        public override void Unload() => Array.Clear(_bubbles);

        public override void OnWorldUnload() => Array.Clear(_bubbles);

        public override void PostUpdateEverything()
        {
            if (Main.dedServ)
                return;
            King_crab king = King_crab.FindCrownWar();
            for (int i = 0; i < _bubbles.Length; i++)
                Update(ref _bubbles[i], Main.player[i], king != null && king.SeaFavours(Main.player[i]));
        }

        private static void Update(ref Bubble b, Player player, bool wanted)
        {
            if (!wanted && !b.Up)
            {
                b.Age = Math.Min(b.Age + 1, PopTicks);
                return;
            }
            if (wanted)
                b.Center = player.Center + new Vector2(0f, player.gfxOffY - Lift * player.gravDir);

            if (wanted != b.Up)
            {
                if (wanted)
                    b = new Bubble { Up = true, Center = b.Center, StretchVel = 0.03f };
                else
                    Pop(ref b);
                if (player.whoAmI == Main.myPlayer)
                    SoundEngine.PlaySound(CrabSounds.BubblePop with { Pitch = wanted ? 0.5f : -0.1f, Volume = wanted ? 0.35f : 0.6f }, b.Center);
                return;
            }

            b.Age++;
            b.HalfHeight = Math.Max(0f, (player.height - Player.defaultHeight) / 2f); // верхом герой выше
            // Вода догоняет героя с перехлёстом: наклон от бега, вытяжка от прыжка и падения
            float lean = MathHelper.Clamp(-player.velocity.X * 1.1f, -LeanMax, LeanMax);
            float stretch = MathHelper.Clamp(Math.Abs(player.velocity.Y) * 0.012f, 0f, StretchMax);
            b.LeanVel = b.LeanVel * 0.86f + (lean - b.Lean) * 0.06f;
            b.Lean += b.LeanVel;
            b.StretchVel = b.StretchVel * 0.86f + (stretch - b.Stretch) * 0.08f;
            b.Stretch += b.StretchVel;
        }

        private static void Pop(ref Bubble b)
        {
            b.Up = false;
            b.Age = 0;
            for (int i = 0; i < DropCount; i++)
            {
                Vector2 dir = (MathHelper.TwoPi * (i + Main.rand.NextFloat(0.7f)) / DropCount).ToRotationVector2();
                SoAParticles.SpawnDroplet(b.Center + dir * new Vector2(RadiusX, RadiusY), dir * Main.rand.NextFloat(1.2f, 3.2f) - Vector2.UnitY,
                    Drop, life: Main.rand.Next(18, 32));
            }
        }

        // Поверх героев: пузырь перед ними. Батч здесь закрыт
        private static void DrawOverPlayers(On_Main.orig_DrawDust orig, Main self)
        {
            if (AnyVisible())
            {
                Main.spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp,
                    DepthStencilState.None, Main.Rasterizer, null, SoAVfx.WorldTransform);
                DrawAll();
                Main.spriteBatch.End();
            }
            orig(self);
        }

        private static bool Visible(in Bubble b) => b.Up || (b.Age < PopTicks && b.Center != Vector2.Zero);

        private static bool AnyVisible()
        {
            foreach (ref readonly Bubble b in _bubbles.AsSpan())
                if (Visible(b))
                    return true;
            return false;
        }

        private static void DrawAll()
        {
            for (int i = 0; i < _bubbles.Length; i++)
                if (Visible(_bubbles[i]))
                    Draw(_bubbles[i], i);
        }

        private static void Draw(in Bubble b, int seed)
        {
            // Надувается с перехлёстом, как пружина
            float grow = b.Up ? MathHelper.Clamp(b.Age / (float)GrowTicks, 0f, 1f) : 1f;
            float size = 1f + 1.9f * MathF.Pow(grow - 1f, 3f) + 0.9f * MathF.Pow(grow - 1f, 2f);
            Vector2 axes = new Vector2(RadiusX * (1f - b.Stretch), (RadiusY + b.HalfHeight) * (1f + b.Stretch)) * Math.Max(size, 0.15f);
            Vector2 quad = new(RadiusX * 2f + QuadMargin, MathF.Ceiling(RadiusY + b.HalfHeight) * 2f + QuadMargin);
            Vector2 screen = b.Center - Main.screenPosition;
            if (screen.X < -quad.X || screen.Y < -quad.Y || screen.X > Main.screenWidth + quad.X || screen.Y > Main.screenHeight + quad.Y)
                return;

            MiscShaderData shader = GameShaders.Misc["SoADev:CrabPlayerBubble"];
            shader.UseOpacity(1f);
            EffectParameterCollection p = shader.Shader.Parameters;
            p["uSizePx"]?.SetValue(quad);
            p["uAxes"]?.SetValue(axes);
            p["uFlow"]?.SetValue(Main.GameUpdateCount % 36000 / 60f + seed * 1.7f);
            p["uLean"]?.SetValue(b.Lean);
            p["uWobble"]?.SetValue(RestWobble + Math.Min(0.05f, Math.Abs(b.StretchVel) * 1.5f + Math.Abs(b.LeanVel) * 0.03f));
            p["uBurst"]?.SetValue(b.Up ? 0f : (b.Age + 1f) / PopTicks);
            p["uLight"]?.SetValue(MathHelper.Clamp(Lighting.Brightness((int)b.Center.X / 16, (int)b.Center.Y / 16) * 1.1f, 0.6f, 1f));
            WaterDome.DrawQuad(shader, b.Center - quad / 2f, quad);
        }
    }
}
