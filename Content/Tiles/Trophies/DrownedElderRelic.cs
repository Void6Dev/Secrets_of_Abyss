using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;

namespace SoADev.Content.Tiles.Trophies
{
    // Реликвия Утонувшего старосты. За шляпой висит луна его ночи (маленькая BloodMoonEye): открывает веко,
    // следит за своим игроком, моргает. Потом трижды бьёт колокол — от статуи идут красные круги (RelicFx.fx,
    // TollPass), и глаз старосты загорается. С мокрой одежды капает.
    // Исходник — Docs/art_sources/DrownedElderRelic.aseprite: слой Statue — картинка статуи,
    // с пьедесталом — иконка предмета. Луна — DrownedElderRelicMoon.aseprite, экспорт x2 в DrownedElderRelic_Moon.png
    // (цвет полупрозрачной тени под веком уже умножен на альфу)
    public class DrownedElderRelic : BossRelicTile
    {
        private const float Cycle = 18f;            // весь круг, сек
        private const float OpenFrom = 3f, OpenTo = 5.5f;
        private const float CloseFrom = 15f, CloseTo = 16.5f;
        private const float Watching = 0.8f;        // на ударах колокола распахивается целиком
        private static readonly float[] Blinks = { 8f, 13.7f, 14.1f };
        private const float BlinkTime = 0.24f;
        private const float FirstToll = 9.4f, TollEvery = 1.1f, TollTime = 1.5f;
        private const int Tolls = 3;

        private static readonly Vector2 MoonAt = new(0f, -34f);         // от середины статуи, px
        private static readonly Vector2 Look = new(12f, 4f);            // ход радужки, px
        private const float LookReach = 260f;
        private const int MoonCell = 60, LidFrames = 7;                 // лист _Moon: белок, радужка, веки от закрытых
        private static readonly Vector2 EyeAt = new(6f, -1f);           // глаз статуи, левый верхний угол
        private const float TollFrom = 14f, TollTo = 38f;               // радиус круга, арт-пиксели
        private const float TollQuad = 164f;

        private const int Drips = 3;
        private static readonly float[] DripX = { -14f, -4f, 14f };     // подол, ступня, кончик бороды
        private static readonly float[] DripPeriod = { 2f, 3f, 2.25f };
        private const float DripFrom = 20f, DripFall = 22f;

        private Asset<Effect> _effect;
        private Asset<Texture2D> _moon;

        protected override string StatuePath => "SoADev/Content/Tiles/Trophies/DrownedElderRelic_Statue";

        public override void Load()
        {
            base.Load();
            if (Main.dedServ)
                return;
            _effect = ModContent.Request<Effect>("SoADev/Assets/Effects/RelicFx");
            _moon = ModContent.Request<Texture2D>("SoADev/Content/Tiles/Trophies/DrownedElderRelic_Moon");
        }

        public override void Unload()
        {
            base.Unload();
            _effect = null;
            _moon = null;
        }

        public override void SetStaticDefaults()
        {
            base.SetStaticDefaults();
            Main.tileLighted[Type] = true;
        }

        public override void ModifyLight(int i, int j, ref float r, ref float g, ref float b)
        {
            Tile tile = Main.tile[i, j];
            var corner = new Point(i - tile.TileFrameX / 18 % 3, j - tile.TileFrameY / 18 % 4);
            float t = Clock(corner, Cycle), glow = 0.14f + 0.22f * Open(t) + 0.2f * Toll(t);
            (r, g, b) = (glow, glow * 0.3f, glow * 0.26f);
        }

        private static float Open(float t) => Smooth(Ramp(t, OpenFrom, OpenTo)) * (1f - Smooth(Ramp(t, CloseFrom, CloseTo)));

        // 1 — только что ударил колокол
        private static float Toll(float t)
        {
            float left = 0f;
            for (int k = 0; k < Tolls; k++)
            {
                float since = t - FirstToll - k * TollEvery;
                if (since >= 0f)
                    left = MathF.Max(left, 1f - since / TollEvery);
            }
            return left;
        }

        private static float Blink(float t)
        {
            float lid = 1f;
            foreach (float at in Blinks)
                lid = MathF.Min(lid, MathHelper.Clamp(MathF.Abs(t - at) / BlinkTime * 2f, 0f, 1f));
            return lid;
        }

        protected override void DrawStatue(SpriteBatch sb, Point tile, Pose pose)
        {
            if (!_effect.IsLoaded || !_moon.IsLoaded || !StatueTexture.IsLoaded)
            {
                base.DrawStatue(sb, tile, pose);
                return;
            }
            float t = Clock(tile, Cycle), toll = Toll(t);
            Vector2 middle = Middle(tile);

            sb.End();
            BeginPixels(sb);
            float open = Open(t) * MathHelper.Lerp(Watching, 1f, MathHelper.Clamp(toll * 3f, 0f, 1f)) * Blink(t);
            DrawMoon(sb, middle + MoonAt, open);
            sb.End();

            DrawTolls(sb, middle - Main.screenPosition, t);

            BeginPixels(sb);
            Texture2D statue = StatueTexture.Value;
            sb.Draw(statue, pose.Center, null, pose.Light, 0f, statue.Size() / 2f, 1f, pose.Effects, 0f);
            DrawGaze(sb, pose, Open(t) * (0.35f + 0.65f * toll), toll);
            DrawDrips(sb, tile, pose);
            sb.End();
            BeginTiles(sb);
        }

        private void DrawMoon(SpriteBatch sb, Vector2 at, float open)
        {
            Vector2 look = Main.LocalPlayer.Center - at;
            look = look.SafeNormalize(Vector2.Zero) * MathF.Min(look.Length() / LookReach, 1f) * Look;
            look = new Vector2(MathF.Round(look.X / 2f), MathF.Round(look.Y / 2f)) * 2f;
            int lid = (int)MathF.Round(open * (LidFrames - 1));

            void Layer(int cell, Vector2 shift) => sb.Draw(_moon.Value, at - Main.screenPosition + shift, new Rectangle(0, cell * MoonCell, MoonCell, MoonCell),
                Color.White, 0f, new Vector2(MoonCell / 2f), 1f, SpriteEffects.None, 0f);
            if (lid > 0)
            {
                Layer(0, Vector2.Zero);
                Layer(1, look);
            }
            Layer(2 + lid, Vector2.Zero);
        }

        private void DrawTolls(SpriteBatch sb, Vector2 at, float t)
        {
            if (t < FirstToll || t > FirstToll + (Tolls - 1) * TollEvery + TollTime)
                return;
            BeginPixels(sb, SpriteSortMode.Immediate);
            Effect effect = _effect.Value;
            effect.Parameters["uSizePx"]?.SetValue(new Vector2(TollQuad));
            effect.Parameters["uSpin"]?.SetValue(t / Cycle * TwoPi);
            for (int k = 0; k < Tolls; k++)
            {
                float p = (t - FirstToll - k * TollEvery) / TollTime;
                if (p is <= 0f or >= 1f)
                    continue;
                float way = 1f - (1f - p) * (1f - p);
                effect.Parameters["uRing"]?.SetValue(new Vector3(MathHelper.Lerp(TollFrom, TollTo, way), 1f, 0f));
                effect.Parameters["uOpacity"]?.SetValue((1f - p) * 0.9f);
                effect.CurrentTechnique.Passes["TollPass"].Apply();
                DrawQuad(sb, at, new Vector2(TollQuad));
            }
            sb.End();
        }

        // Глаз статуи: угли, а на ударе колокола — вспышка с лучами
        private static void DrawGaze(SpriteBatch sb, Pose pose, float power, float toll)
        {
            if (power <= 0.02f)
                return;
            Vector2 at = pose.Center + new Vector2(pose.Flip ? -EyeAt.X - 4f : EyeAt.X, EyeAt.Y);
            Color red = new(255, 58, 34), hot = new(255, 214, 150);
            int ray = (int)(toll * 4f) * 2;
            Spot(sb, at - new Vector2(2f + ray, 0f), 8f + ray * 2f, 2f, red * (power * 0.8f));
            Spot(sb, at - new Vector2(-1f, 2f + ray * 0.5f), 2f, 6f + ray, red * (power * 0.8f));
            Spot(sb, at, 4f, 2f, Color.Lerp(red, hot, toll) * MathF.Min(power * 1.6f, 1f));
        }

        private static void DrawDrips(SpriteBatch sb, Point tile, Pose pose)
        {
            for (int k = 0; k < Drips; k++)
            {
                float p = (Clock(tile, Cycle) / DripPeriod[k] + k * 0.37f) % 1f;
                float x = pose.Flip ? -DripX[k] - 2f : DripX[k];
                // Сперва набухает на кромке, потом срывается
                float fall = MathF.Max(0f, (p - 0.55f) / 0.45f);
                Vector2 at = pose.Center + new Vector2(x, DripFrom + fall * fall * DripFall);
                float height = p < 0.3f ? 2f : 4f;
                Color water = new Color(176, 44, 54).MultiplyRGB(Color.Lerp(pose.Light, Color.White, 0.3f));
                Spot(sb, at, 2f, height, water * (1f - MathF.Max(0f, fall - 0.75f) * 4f));
                if (height > 2f)
                    Spot(sb, at + new Vector2(0f, 2f), 2f, 2f, new Color(224, 92, 78).MultiplyRGB(pose.Light) * (1f - MathF.Max(0f, fall - 0.75f) * 4f));
            }
        }
    }
}
