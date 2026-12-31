using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;
using SoADev.Common.Config;
using SoADev.Common.Graphics;
using SoADev.Common.Systems.CloakArena;
using SoADev.Common.Utils;
using SoADev.Content.NPCs.Bosses;

namespace SoADev.Content.Projectiles.VoidWandererFight
{
    // Рисунок звезды на дальнем плане, за стенами арены (зовёт VoidWanderer.DrawBackdrop). Диск с языками —
    // Assets/Effects/StolenSun.fx, теми же формулами, что и спрайт; сам спрайт (4 кадра) остался образцом и запасным видом.
    // Луна, корона, дыра — StarDeath.fx. Как звезда освещает подкладку мешка, говорит Mood.
    public partial class StolenSun
    {
        private const float BoilFps = 12f;                  // узор кипит шагами, как кадры пиксель-арта; движение плавное

        private static Asset<Effect> _sunEffect;
        private static Asset<Texture2D> _noise;
        private static bool _warm;

        public override void Load()
        {
            if (Main.dedServ)
                return;
            _sunEffect = Mod.Assets.Request<Effect>("Assets/Effects/StolenSun");
            _noise = ModContent.Request<Texture2D>("SoADev/Assets/Textures/Vfx/SwampNoise");
        }

        public override void Unload()
        {
            _sunEffect = null;
            _noise = null;
            _warm = false;
            Texture2D map = _reachMap;
            _reachMap = null;
            if (map != null)
                Main.QueueMainThreadAction(map.Dispose);
        }

        // ---------- ПОДКЛАДКА ----------

        // Что звезда делает с изнанкой мешка: Light — её цвет на складках, Reach — докуда светит, Shade — насколько погас
        // космос вокруг, Pull — сколько подкладки втянуто (минус — отброшено), Swirl — закрутка
        internal struct Mood
        {
            public Vector2 At;
            public Vector3 Light;
            public float Reach, Shade, Pull, Swirl;
        }

        internal Mood MoodNow
        {
            get
            {
                float t = Age, flash = SoAClientConfig.FlashScale;
                var mood = new Mood { At = Projectile.Center, Reach = 620f };
                Vector3 gold = new(1.0f, 0.58f, 0.24f), silver = new(0.42f, 0.36f, 0.80f), blood = new(1.0f, 0.20f, 0.08f);
                if (t < BurstAt)
                {
                    float dark = Ramp(Covered, 0.35f, 1f);
                    mood.Light = Vector3.Lerp(gold * (0.6f + 0.55f * Ramp(t, 0f, RiseTicks) + 1.3f * flash * MathF.Exp(-t / 9f)), silver * 0.8f, dark);
                    mood.Shade = 0.72f * dark;
                    mood.Reach = MathHelper.Lerp(620f, 460f, dark);
                    // трещины: сквозь луну снова пробивается тепло
                    float crack = Ramp(t, CrackAt, BurstAt);
                    mood.Light += gold * crack * crack * 0.9f;
                }
                else if (t < NovaAt)
                {
                    float fall = Ramp(t, FallAt, HoleAt), burst = 1f - Ramp(t, BurstAt, BurstAt + 16);
                    float beat = MathF.Exp(-(t - BurstAt) % BeatTicks / 8f);
                    mood.Light = Vector3.Lerp(blood * (1.1f + 0.6f * beat), new Vector3(0.55f, 0.22f, 0.30f), fall) + gold * burst * 1.6f * flash;
                    mood.Light *= 1f - Ramp(t, NovaAt - 12, NovaAt - 2);
                    mood.Shade = MathHelper.Lerp(0.30f, 0.78f, fall) + 0.2f * Ramp(t, NovaAt - 14, NovaAt - 4);
                    mood.Reach = MathHelper.Lerp(820f, 300f, fall);
                    mood.Pull = 170f * Ramp(t, FallAt, HoleAt) + 150f * Hunger + 330f * SoAEasing.CubicIn(Ramp(t, HoleAt - 8, NovaAt));
                    mood.Swirl = 0.5f * fall + 3f * Ramp(t, HoleAt, NovaAt);
                }
                else
                {
                    // взрыв отбрасывает подкладку, она возвращается на место
                    float nova = Nova, back = 1f - SoAEasing.CubicOut(Ramp(t, NovaAt, LifeTicks));
                    mood.Light = Vector3.Lerp(new Vector3(1.0f, 0.42f, 0.16f), new Vector3(1.0f, 0.90f, 0.76f), nova) * (nova * (1f + 5f * flash));
                    mood.Reach = 900f + 1400f * nova;
                    mood.Pull = -260f * back * Ramp(t, NovaAt, NovaAt + 5);
                }
                mood.Light *= Alight;
                mood.Shade *= Alight;
                mood.Pull *= Alight;
                mood.Swirl *= Alight;
                return mood;
            }
        }

        // ---------- ЗВЕЗДА ----------

        // Батч мира открыт и открытым остаётся
        internal void DrawBody(SpriteBatch sb)
        {
            if (!_placed)
                return;
            float t = Age, size = Size * Alight, dark = Ramp(Covered, 0.5f, 1f), crack = Ramp(t, CrackAt, BurstAt), nova = Nova;
            Vector2 at = VoidWanderer.Snap(Projectile.Center);
            sb.End();

            if (size > 0f)
            {
                float bright = (1f - 0.75f * dark) * (1f + 0.4f * Giant);
                Halo(sb, at, 1500f * size, new Color(210, 70, 40) * (0.35f * bright));
                Halo(sb, at, 900f * size, new Color(255, 130, 50) * (0.5f * bright));
                if (dark > 0f)
                    StarShader.DrawRound(sb, "CrownPass", SoAVfx.GlowBlend, at, MoonRadius, 4.4f, t / 60f, dark * (0.92f + 0.08f * MathF.Sin(t * 0.09f)));
                DrawSun(sb, at, size, dark);
                if (dark < 1f)
                    Halo(sb, at, 420f * size, new Color(255, 214, 140) * (0.22f * (1f - dark) * (1f - 0.6f * Giant)));
            }
            if (MoonThere)
                DrawMoon(sb, dark, crack);
            if (t >= FallAt && t < NovaAt)
                DrawHole(sb, at, t);
            if (nova > 0f)
                DrawNova(sb, at, t, nova);
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState, DepthStencilState.None, Main.Rasterizer, null, Main.Transform);
        }

        private static void Halo(SpriteBatch sb, Vector2 at, float wide, Color color)
        {
            Texture2D glow = SoAVfx.SoftGlow;
            float pulse = 1f + 0.03f * MathF.Sin(Main.GlobalTimeWrappedHourly * 3f);
            sb.Begin(SpriteSortMode.Deferred, SoAVfx.GlowBlend, SamplerState.LinearClamp, DepthStencilState.None, Main.Rasterizer, null, Main.Transform);
            sb.Draw(glow, at - Main.screenPosition, null, color, 0f, glow.Size() / 2f, wide * pulse / glow.Width, SpriteEffects.None, 0f);
            sb.End();
        }

        private static void OpenPixels(SpriteBatch sb, BlendState blend)
            => sb.Begin(SpriteSortMode.Deferred, blend, SamplerState.PointClamp, DepthStencilState.None, Main.Rasterizer, null, Main.Transform);

        private void DrawSun(SpriteBatch sb, Vector2 at, float size, float dark)
        {
            if (!ShaderReady)
            {
                Texture2D sheet = TextureAssets.Projectile[Type].Value;
                Rectangle frame = sheet.Frame(1, Frames, 0, (int)(Age / 9f) % Frames);
                OpenPixels(sb, BlendState.AlphaBlend);
                sb.Draw(sheet, at - Main.screenPosition, frame, Color.White, 0f, frame.Size() / 2f, 2f * size, SpriteEffects.None, 0f);
                sb.End();
                return;
            }
            float fall = Ramp(Age, FallAt, HoleAt), heat = 0.35f * Ramp(Age, CrackAt, BurstAt) * (1f - Giant) + fall * fall;
            float reach = 1f + 0.25f * dark + 0.9f * fall;
            DrawDisc(sb, at, Radius / 2f, MathF.Floor(Age / 60f * BoilFps) / BoilFps, reach, heat, fall * 2.6f, Giant * (1f - 0.6f * fall), 1f);
        }

        private static bool ShaderReady => _sunEffect is { IsLoaded: true } && _noise is { IsLoaded: true };

        // Батч закрыт и закрытым остаётся. radius — в арт-пикселях
        private static void DrawDisc(SpriteBatch sb, Vector2 world, float radius, float time, float reach, float heat, float twist, float giant, float alpha)
        {
            // самый длинный язык — половина радиуса, с запасом
            float side = 2f * MathF.Ceiling(radius * (1f + 0.54f * reach) + 2f);
            sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, Main.Rasterizer, null, Main.Transform);
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            device.Textures[1] = _noise.Value;
            device.SamplerStates[1] = SamplerState.LinearWrap;
            EffectParameterCollection p = _sunEffect.Value.Parameters;
            p["uSide"]?.SetValue(side);
            p["uRadius"]?.SetValue(radius);
            p["uTime"]?.SetValue(time);
            p["uReach"]?.SetValue(reach);
            p["uHeat"]?.SetValue(heat);
            p["uTwist"]?.SetValue(twist);
            p["uGiant"]?.SetValue(giant);
            p["uFade"]?.SetValue(alpha);
            _sunEffect.Value.CurrentTechnique.Passes[0].Apply();
            Texture2D quad = SoAVfx.Quad;
            sb.Draw(quad, world - new Vector2(side) - Main.screenPosition, null, Color.White, 0f, Vector2.Zero, 2f * side / quad.Width, SpriteEffects.None, 0f);
            sb.End();
        }

        // ---------- ЛУНА ----------

        private void DrawMoon(SpriteBatch sb, float dark, float crack)
        {
            Vector2 moon = VoidWanderer.Snap(MoonAt), toSun = Projectile.Center - MoonAt;
            StarShader.DrawRound(sb, "MoonPass", BlendState.AlphaBlend, moon, MoonRadius, 1.02f, Age / 60f, 1f,
                p => p["uMoon"]?.SetValue(new Vector4(toSun / MoonRadius, crack, dark)));

            // «Кольцо с бриллиантом»: последний луч там, где край солнца закрылся последним
            float gem = Alight * MathF.Sin(MathHelper.Pi * Ramp(Age, TotalAt - 20, TotalAt + 18));
            if (gem > 0f)
            {
                Vector2 edge = Projectile.Center + new Vector2(-_moonSide, 0.28f).SafeNormalize(Vector2.UnitX) * MoonRadius;
                Halo(sb, edge, 420f * gem, new Color(255, 240, 220) * gem);
                OpenPixels(sb, BlendState.AlphaBlend);
                VoidWanderer.DrawStar(sb, VoidWanderer.Snap(edge), 10, true, 1f, gem, gem);
                VoidWanderer.Pixels(sb, VoidWanderer.Snap(edge) - new Vector2(130f * gem, 0f), (int)(130f * gem) * 2, 2, new Color(255, 250, 235, 0) * (0.8f * gem));
                sb.End();
            }

            // Бусины: откуда бьют лучи
            if (!BeamsShown)
                return;
            float ripe = Ramp(Age, BeamsAt, BeamsFire), power = BeamPower, fade = Alight * (1f - Ramp(Age, BeamsEnd, BeamsEnd + 8));
            for (int i = 0; i < Beams; i++)
            {
                Vector2 bead = VoidWanderer.Snap(Projectile.Center + BeamAngle(i).ToRotationVector2() * (MoonRadius - 2f));
                Halo(sb, bead, (90f + 190f * power) * ripe, new Color(255, 190, 110) * (0.8f * ripe * fade));
                OpenPixels(sb, BlendState.AlphaBlend);
                VoidWanderer.DrawStar(sb, bead, 3 + (int)(3f * power), true, 1f, power, ripe * fade);
                sb.End();
            }
        }

        // ---------- ДЫРА И ВЗРЫВ ----------

        private void DrawHole(SpriteBatch sb, Vector2 at, float t)
        {
            float flash = Alight * MathF.Sin(MathHelper.Pi * Ramp(t, HoleAt - 8, HoleAt + 10));
            if (flash > 0f)
                Halo(sb, at, 700f * flash, new Color(255, 190, 150) * (0.8f * flash));
            StarShader.DrawRound(sb, "HolePass", BlendState.AlphaBlend, at, HoleNow * HoleSize, 4.6f, t / 60f, 1f);
            if (t < NovaAt - 13)
                return;
            OpenPixels(sb, BlendState.AlphaBlend);
            VoidWanderer.DrawStar(sb, at, 4, true, 1f, Ramp(t, NovaAt - 8, NovaAt), Alight * Ramp(t, NovaAt - 11, NovaAt - 6));
            sb.End();
        }

        // Всё, что она тянет, видно как падающий свет: нити по спирали, ближе к горизонту — быстрее и горячее.
        // Поверх мира: откуда и как сильно тянет, видно и там, где самой дыры в кадре нет
        private void DrawInfall(SpriteBatch sb)
        {
            float power = Alight * Grip * (1f - Ramp(Age, NovaAt - 18, NovaAt - 6));
            if (power <= 0f)
                return;
            const int streams = 84, links = 6;
            float hunger = Hunger, late = MathF.Max(0f, Age - HoleAt), clock = Age - FallAt + late * late / HoleTicks;     // к концу втрое быстрее
            float horizon = MathF.Max(HoleNow * HoleSize, 20f), reach = MathHelper.Lerp(PullReach, PullFar, hunger);
            var seen = new Rectangle((int)Main.screenPosition.X - 160, (int)Main.screenPosition.Y - 160, Main.screenWidth + 320, Main.screenHeight + 320);
            SoAVfx.BeginPixelDeferred(sb);
            for (int i = 0; i < streams * (0.45f + 0.55f * hunger); i++)
            {
                float run = clock / MathHelper.Lerp(70f, 120f, VoidWanderer.HashOf(i, 1)) + VoidWanderer.HashOf(i, 2), u = run % 1f;
                int lap = (int)run;
                float angle = VoidWanderer.HashOf(i, 10 + lap) * MathHelper.TwoPi, from = reach * MathHelper.Lerp(0.45f, 1f, VoidWanderer.HashOf(i, 40 + lap));
                Vector2 At(float w) => Projectile.Center + (angle + 1.5f * w * w).ToRotationVector2() * MathHelper.Lerp(from, horizon, w * w);
                Vector2 last = At(u);
                if (!seen.Contains((int)last.X, (int)last.Y) || !CloakArenaSystem.Inside(last))
                    continue;
                float shown = power * MathF.Min(1f, u * 5f) * (0.35f + 0.65f * u);
                for (int k = 1; k <= links; k++)
                {
                    float w = u - k * 0.022f;
                    if (w <= 0f)
                        break;
                    Vector2 was = At(w);
                    if (!CloakArenaSystem.Inside(was))
                        break;          // за стенкой мешка тянуть нечего
                    float left = 1f - (k - 1f) / links;
                    Color tone = Color.Lerp(new Color(140, 104, 230), new Color(255, 176, 96), u * u);
                    if (k <= 2 && u > 0.5f)
                        VoidWanderer.Stroke(sb, last, was, tone * (0.35f * left * shown), 2);
                    VoidWanderer.Stroke(sb, last, was, Color.Lerp(tone, Color.White, 0.6f * left * u) * (left * shown), 0);
                    last = was;
                }
            }
            SoAVfx.EndPixelBatch(sb);
        }

        private void DrawNova(SpriteBatch sb, Vector2 at, float t, float nova)
        {
            float run = t - NovaAt, flash = SoAClientConfig.FlashScale;
            Halo(sb, at, 2600f * nova, new Color(255, 214, 170) * ((0.3f + 0.7f * flash) * nova));
            Halo(sb, at, 900f * nova, Color.White * nova);
            OpenPixels(sb, SoAVfx.GlowBlend);
            // ударная волна: кольцо бежит до границы взрыва и гаснет на ней, за ним второе, тоньше
            for (int i = 0; i < 2; i++)
            {
                float ring = NovaFront - i * 90f * (1f - Ramp(run, 0f, NovaTicks + 12));
                if (ring <= 0f)
                    continue;
                Color color = Color.Lerp(new Color(255, 150, 80), Color.White, nova) * (nova * (i == 0 ? 0.9f : 0.5f));
                VoidWanderer.DrawArc(sb, at, ring, 0f, MathHelper.TwoPi, color * 0.35f, i == 0 ? 10 : 4);
                VoidWanderer.DrawArc(sb, at, ring, 0f, MathHelper.TwoPi, color, i == 0 ? 4 : 0);
            }
            sb.End();
            OpenPixels(sb, BlendState.AlphaBlend);
            VoidWanderer.DrawStar(sb, at, 12, true, 1f, nova, nova);
            sb.End();
        }

        // Видеокарта собирает шейдер на первом рисунке: пусть это случится, едва арена открылась, — экран ещё накрыт пустотой, рывка не видно.
        // Батч мира открыт и открытым остаётся
        internal static void WarmUp(SpriteBatch sb)
        {
            if (_warm || !ShaderReady || !StarShader.Ready)
                return;
            _warm = true;
            sb.End();
            DrawDisc(sb, Main.screenPosition, 1f, 0f, 1f, 0f, 0f, 0f, 0f);
            TraceAll(Main.LocalPlayer.Center);
            foreach (string pass in (ReadOnlySpan<string>)["LightPass", "CrownPass", "MoonPass", "HolePass", "RemnantPass"])
            {
                EffectPass ready = StarShader.Begin(sb, pass, SoAVfx.GlowBlend, Main.screenPosition, 0f, 0f);
                StarShader.Parameters["uRadius"]?.SetValue(1f);
                StarShader.Draw(sb, ready, new Rectangle((int)Main.screenPosition.X, (int)Main.screenPosition.Y, 2, 2));
                sb.End();
            }
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState, DepthStencilState.None, Main.Rasterizer, null, Main.Transform);
        }
    }
}
