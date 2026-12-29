using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;

namespace SoADev.Content.Tiles.Trophies
{
    // Реликвия Короля-краба (общее для реликвий — BossRelicTile).
    // Корона — отдельная текстура: она сидит на панцире и покачивается сама по себе.
    // Исходник — Docs/art_sources/KingCrabRelicStatue.aseprite: слои Statue и Crown стоят как в игре,
    // каждый экспортируется отдельно x2 в KingCrabRelic_Statue.png и KingCrabRelic_Crown.png.
    public class KingCrabRelic : KingCrabRelicTile
    {
        protected override string StatuePath => "SoADev/Content/Tiles/Trophies/KingCrabRelic_Statue";
        protected override string CrownPath => "SoADev/Content/Tiles/Trophies/KingCrabRelic_Crown";
    }

    // Альтернативная реликвия (из обычной в мерцании и обратно): статуя цельная, корона нарисована на ней,
    // поэтому отдельной качающейся короны нет. Иконка предмета (Content/Items/Placeables/KingCrabRelic_alt.png) —
    // та же статуя, но с пьедесталом: перерисуешь статую — обнови и иконку.
    public class KingCrabRelicAlt : KingCrabRelicTile
    {
        protected override string StatuePath => "SoADev/Content/Tiles/Trophies/KingCrabRelicAlt_Statue";
    }

    // Вокруг обеих — прилив: кольцо воды (RelicFx.fx, TidePass) кружит и прибывает от пьедестала до панциря,
    // из него поднимаются пузыри. На полной воде бьёт всплеск, корона подпрыгивает и садится обратно,
    // вода уходит, и всё сначала
    public abstract class KingCrabRelicTile : BossRelicTile
    {
        // Низ-центр короны относительно центра статуи (мировые px): корона садится на макушку панциря.
        // X = -1: корона нечётной ширины (11 арт-px) на статуе чётной (26), без сдвига она встала бы
        // между арт-пикселями. При отражении X меняет знак. Перерисуешь статую другой высоты — подвинь Y.
        private static readonly Vector2 CrownAnchor = new(-1f, -6f);
        private const float CrownSwayRadians = 0.09f; // ±5° — корона чуть велика королю
        private const float CrownSwayPeriod = 3.2f;   // сек; не кратно 5 с подъёма статуи, чтобы не повторялось в такт

        private const float Cycle = 15f;              // весь круг, сек
        private const float FullAt = 8f;              // полная вода: всплеск
        private const float EbbTime = 2.2f;
        private const float SplashTime = 1.5f;
        private static readonly Vector2 SplashSize = new(116f, 88f);
        private const float HopFrom = 0.12f, HopTime = 0.6f, HopHeight = 18f;
        private const float BounceTime = 0.26f, BounceHeight = 4f;
        private static readonly Vector2 RingQuad = new(124f, 72f);

        private const int Bubbles = 6;
        private static readonly float[] BubbleX = { -44f, 38f, -26f, 52f, -56f, 24f };
        private static readonly float[] BubblePeriod = { 5f, 3.75f, 7.5f, 5f, 3.75f, 5f };
        private const float BubbleFrom = 24f, BubbleRise = 70f;

        protected virtual string CrownPath => null; // null — корона нарисована на самой статуе

        private Asset<Texture2D> crownTexture;
        private Asset<Effect> ringEffect;
        private Asset<Effect> splashEffect;

        public override void Load()
        {
            base.Load();
            if (Main.dedServ)
                return;
            if (CrownPath != null)
                crownTexture = ModContent.Request<Texture2D>(CrownPath);
            ringEffect = ModContent.Request<Effect>("SoADev/Assets/Effects/RelicFx");
            splashEffect = ModContent.Request<Effect>("SoADev/Assets/Effects/BloodWater");
        }

        public override void Unload()
        {
            base.Unload();
            crownTexture = null;
            ringEffect = splashEffect = null;
        }

        public override void SetStaticDefaults()
        {
            base.SetStaticDefaults();
            Main.tileLighted[Type] = true;
        }

        public override void ModifyLight(int i, int j, ref float r, ref float g, ref float b)
            => (r, g, b) = (0.05f, 0.2f, 0.26f);

        // Вода: 0 — отлив, 1 — полная
        private static float Tide(float t) => Smooth(Ramp(t, 1f, FullAt)) * (1f - Smooth(Ramp(t, FullAt, FullAt + EbbTime)));

        protected override void DrawStatue(SpriteBatch sb, Point tile, Pose pose)
        {
            if (!ringEffect.IsLoaded || !splashEffect.IsLoaded || !StatueTexture.IsLoaded)
            {
                base.DrawStatue(sb, tile, pose);
                return;
            }
            float t = Clock(tile, Cycle);
            Vector2 middle = Middle(tile) - Main.screenPosition;
            Vector3 light = Color.Lerp(pose.Light, Color.White, 0.25f).ToVector3();

            sb.End();
            BeginPixels(sb, SpriteSortMode.Immediate);
            DrawSplash(sb, middle, t, light);
            DrawRing(sb, middle, t, light, -1f);
            sb.End();

            BeginPixels(sb);
            DrawBubbles(sb, middle, t, light, 0);
            Texture2D statue = StatueTexture.Value;
            sb.Draw(statue, pose.Center, null, pose.Light, 0f, statue.Size() / 2f, 1f, pose.Effects, 0f);
            DrawCrown(sb, pose, t);
            sb.End();

            BeginPixels(sb, SpriteSortMode.Immediate);
            DrawRing(sb, middle, t, light, 1f);
            sb.End();

            BeginPixels(sb);
            DrawBubbles(sb, middle, t, light, 1);
            sb.End();
            BeginTiles(sb);
        }

        private void DrawCrown(SpriteBatch sb, Pose pose, float t)
        {
            Texture2D crown = crownTexture?.Value;
            if (crown == null)
                return;
            float sway = MathF.Sin(Main.GlobalTimeWrappedHourly * TwoPi / CrownSwayPeriod) * CrownSwayRadians;
            float hop = Ramp(t, FullAt + HopFrom, FullAt + HopFrom + HopTime);
            float bounce = Ramp(t, FullAt + HopFrom + HopTime, FullAt + HopFrom + HopTime + BounceTime);
            float lift = MathF.Sin(hop * MathHelper.Pi) * HopHeight + MathF.Sin(bounce * MathHelper.Pi) * BounceHeight;
            sway += MathF.Sin(hop * TwoPi) * 0.3f;
            Vector2 at = pose.Center + new Vector2(pose.Flip ? -CrownAnchor.X : CrownAnchor.X, CrownAnchor.Y - lift);
            sb.Draw(crown, at, null, pose.Light, sway, new Vector2(crown.Width / 2f, crown.Height), 1f, pose.Effects, 0f);
        }

        // Кольцо: радиусы и высота воды в арт-пикселях; ringY — его середина от середины статуи, px
        private static Vector3 Ring(float tide, out float ringY)
        {
            ringY = MathF.Round(MathHelper.Lerp(24f, 4f, tide) / 2f) * 2f;
            return new Vector3(MathHelper.Lerp(28f, 26f, tide), MathHelper.Lerp(5f, 8f, tide), MathHelper.Lerp(4.4f, 8.5f, tide));
        }

        // side: 1 — ближняя половина, -1 — дальняя
        private void DrawRing(SpriteBatch sb, Vector2 middle, float t, Vector3 light, float side)
        {
            Vector3 ring = Ring(Tide(t), out float ringY);
            Effect effect = ringEffect.Value;
            effect.Parameters["uSizePx"]?.SetValue(RingQuad);
            effect.Parameters["uSpin"]?.SetValue(t / Cycle * TwoPi);
            effect.Parameters["uRing"]?.SetValue(ring);
            effect.Parameters["uFront"]?.SetValue(side);
            effect.Parameters["uLight"]?.SetValue(light);
            effect.Parameters["uOpacity"]?.SetValue(1f);
            effect.CurrentTechnique.Passes["TidePass"].Apply();
            DrawQuad(sb, middle + new Vector2(0f, ringY), RingQuad);
        }

        // Тот же всплеск, что у причальной сваи (BloodWater.fx), но чистой водой
        private void DrawSplash(SpriteBatch sb, Vector2 middle, float t, Vector3 light)
        {
            float p = (t - FullAt) / SplashTime;
            if (p is <= 0f or >= 1f)
                return;
            Effect effect = splashEffect.Value;
            effect.Parameters["uSizePx"]?.SetValue(SplashSize);
            effect.Parameters["uProgress"]?.SetValue(p);
            effect.Parameters["uSeed"]?.SetValue(3.7f);
            effect.Parameters["uDir"]?.SetValue(0f);
            effect.Parameters["uClear"]?.SetValue(1f);
            effect.Parameters["uSpan"]?.SetValue(new Vector2(0f, 1f));
            effect.Parameters["uColor"]?.SetValue(light);
            effect.Parameters["uOpacity"]?.SetValue(0.9f);
            effect.CurrentTechnique.Passes["CrownPass"].Apply();
            // Стоит на воде: низ прячется за ближним гребнем кольца
            Vector3 ring = Ring(Tide(t), out float ringY);
            float foot = ringY + MathF.Round(ring.Y * 0.4f) * 2f;
            DrawQuad(sb, middle + new Vector2(0f, foot - SplashSize.Y / 2f), SplashSize);
        }

        // layer: 0 — за статуей, 1 — перед ней
        private static void DrawBubbles(SpriteBatch sb, Vector2 middle, float t, Vector3 light, int layer)
        {
            var lit = new Color(light);
            Color shell = new Color(120, 205, 228).MultiplyRGB(lit), shade = new Color(44, 122, 160).MultiplyRGB(lit);
            for (int k = layer; k < Bubbles; k += 2)
            {
                float p = (t / BubblePeriod[k] + k * 0.29f) % 1f;
                float sway = MathF.Sin(p * TwoPi * 2f + k * 1.7f) * 5f;
                Vector2 at = middle + new Vector2(BubbleX[k] + sway, BubbleFrom - p * BubbleRise);
                at = new Vector2(MathF.Round(at.X / 2f), MathF.Round(at.Y / 2f)) * 2f;
                float size = k % 3 == 0 ? 6f : 4f;                    // просвет внутри оболочки
                float alpha = 0.9f * Ramp(p, 0f, 0.08f);
                if (p > 0.93f)
                {
                    // Лопнул: четыре капли врозь
                    float off = 4f + MathF.Floor((p - 0.93f) / 0.07f * 3f) * 2f;
                    foreach (Vector2 way in (ReadOnlySpan<Vector2>)[new(-1f, -1f), new(1f, -1f), new(-1f, 1f), new(1f, 1f)])
                        Spot(sb, at + way * off, 2f, 2f, shell * alpha);
                    continue;
                }
                Spot(sb, at, size, size, shade * (alpha * 0.35f));
                Spot(sb, at + new Vector2(0f, -2f), size, 2f, shell * alpha);
                Spot(sb, at + new Vector2(-2f, 0f), 2f, size, shell * alpha);
                Spot(sb, at + new Vector2(0f, size), size, 2f, shade * alpha);
                Spot(sb, at + new Vector2(size, 0f), 2f, size, shade * alpha);
                Spot(sb, at, 2f, 2f, lit * alpha);
            }
        }
    }
}
