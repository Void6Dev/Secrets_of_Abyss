using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Systems.PocketRoom;
using SoADev.Content.NPCs.Bosses;

namespace SoADev.Content.Tiles.Trophies
{
    // Реликвия Пустотного скитальца. Космос на ней настоящий, тот же, что у босса (PocketSpace.fx):
    //   в капюшоне — ночь из его мешка (CloakPass по маске VoidWandererRelic_Mask.png) и звезда вместо лица;
    //   за спиной — маленькая галактика (GalaxyPass);
    //   по её диску летят семь звёзд, за статуей и перед ней. По одной загораются и тянут линии; круг
    //   замкнулся — звезда в капюшоне вспыхивает, по галактике расходится волна. Потом линии гаснут, и снова.
    // Исходник — Docs/art_sources/VoidWandererRelic.aseprite: слой Star только на иконке предмета
    public class VoidWandererRelic : BossRelicTile
    {
        // Весь круг, сек
        private const float Cycle = 15f;
        private const float OrbitPeriod = 30f;
        private const float LinkTime = 0.75f;
        private const float ClosedAt = Stars * LinkTime;
        private const float FadeFrom = 12f, FadeTo = 13.2f;
        private const float WaveTime = 1.6f;

        private const int Stars = 7;
        private static readonly float[] StarSpread = { 0f, 0.13f, -0.08f, 0.1f, -0.12f, 0.06f, -0.1f };    // рад, чтобы круг не был ровным
        private static readonly float[] StarReach = { 54f, 47f, 57f, 50f, 58f, 46f, 52f };                  // px

        private const int GalaxyWidth = 132, GalaxyHeight = 76;                 // px, кратно 4: середина — между арт-пикселями
        private static readonly Vector2 GalaxyTilt = new(0.940f, -0.342f);      // как в GalaxyPS
        private const float GalaxyFlat = 0.38f;

        private static readonly Vector2 HoodStar = new(0f, 5f);                 // от центра статуи, px

        protected override string StatuePath => "SoADev/Content/Tiles/Trophies/VoidWandererRelic_Statue";

        private Asset<Texture2D> _mask;

        public override void Load()
        {
            base.Load();
            if (!Main.dedServ)
                _mask = ModContent.Request<Texture2D>("SoADev/Content/Tiles/Trophies/VoidWandererRelic_Mask");
        }

        public override void Unload()
        {
            base.Unload();
            _mask = null;
        }

        public override void SetStaticDefaults()
        {
            base.SetStaticDefaults();
            Main.tileLighted[Type] = true;
        }

        public override void ModifyLight(int i, int j, ref float r, ref float g, ref float b)
        {
            Vector3 light = VoidWanderer.IrisColor(Main.GlobalTimeWrappedHourly / Cycle).ToVector3() * 0.3f;
            (r, g, b) = (light.X, light.Y, light.Z);
        }

        // Точка на диске галактики, от его середины
        private static Vector2 OnDisk(float angle, float reach)
        {
            float x = MathF.Cos(angle) * reach, y = MathF.Sin(angle) * reach * GalaxyFlat;
            return new Vector2(x * GalaxyTilt.X - y * GalaxyTilt.Y, x * GalaxyTilt.Y + y * GalaxyTilt.X);
        }

        protected override void DrawStatue(SpriteBatch sb, Point tile, Pose pose)
        {
            if (!PocketSpace.Ready || !_mask.IsLoaded || !StatueTexture.IsLoaded)
            {
                base.DrawStatue(sb, tile, pose);
                return;
            }

            float shift = Shift(tile, Cycle), time = Main.GlobalTimeWrappedHourly, t = Clock(tile, Cycle);
            float wave = Ramp(t, ClosedAt, ClosedAt + WaveTime);
            Vector2 middle = Middle(tile);

            sb.End();
            DrawGalaxy(sb, middle, shift, wave);

            BeginPixels(sb);
            DrawConstellation(sb, middle, t, time, shift, front: false);
            sb.End();

            DrawFigure(sb, pose, shift);

            BeginPixels(sb);
            float flash = t < ClosedAt ? 0f : 1f - Ramp(t, ClosedAt, ClosedAt + 0.9f);
            VoidWanderer.DrawStar(sb, pose.Center + HoodStar + Main.screenPosition - Vector2.One, 3, false,
                0.5f + 0.5f * MathF.Sin(time * TwoPi / 3f), flash * 0.6f, 1f);
            DrawConstellation(sb, middle, t, time, shift, front: true);
            sb.End();

            BeginTiles(sb);
        }

        private static void DrawGalaxy(SpriteBatch sb, Vector2 middle, float seed, float wave)
        {
            EffectPass pass = PocketSpace.Begin(sb, "GalaxyPass");
            Vector2 corner = VoidWanderer.Snap(middle - new Vector2(GalaxyWidth, GalaxyHeight) / 2f);
            var area = new Rectangle((int)corner.X, (int)corner.Y, GalaxyWidth, GalaxyHeight);
            PocketSpace.SetArea(area);
            PocketSpace.Parameters["uSeed"]?.SetValue(seed);
            PocketSpace.Parameters["uPulse"]?.SetValue(new Vector4(0f, 0f, wave * GalaxyWidth / 4f, wave is > 0f and < 1f ? 1f - wave * 0.6f : 0f));
            pass.Apply();
            PocketSpace.DrawQuad(sb, area);
            sb.End();
        }

        private void DrawFigure(SpriteBatch sb, Pose pose, float seed)
        {
            Texture2D statue = StatueTexture.Value;
            EffectPass pass = PocketSpace.Begin(sb, "CloakPass");
            PocketSpace.SetMask(_mask.Value);
            // Космос считается по сетке арт-пикселя самой статуи, а не мира: статуя парит плавно
            Vector2 corner = VoidWanderer.Snap(pose.Center - statue.Size() / 2f + Main.screenPosition);
            PocketSpace.SetArea(new Rectangle((int)corner.X, (int)corner.Y, statue.Width, statue.Height));
            EffectParameterCollection p = PocketSpace.Parameters;
            p["uFrameUv"]?.SetValue(new Vector4(0f, 0f, 1f, 1f));
            p["uCloak"]?.SetValue(new Vector4(pose.Flip ? 1f : 0f, 0f, 0f, 1f));
            p["uSeed"]?.SetValue(seed);
            pass.Apply();
            sb.Draw(statue, pose.Center, null, pose.Light, 0f, statue.Size() / 2f, 1f, pose.Effects, 0f);
            sb.End();
        }

        // front — ближняя половина круга, перед статуей
        private static void DrawConstellation(SpriteBatch sb, Vector2 middle, float t, float time, float shift, bool front)
        {
            float turn = (time / OrbitPeriod + shift / Cycle) * TwoPi;
            float Angle(int star) => turn + TwoPi * star / Stars + StarSpread[star];
            bool Near(float angle) => MathF.Sin(angle) > 0f;
            float fade = 1f - Ramp(t, FadeFrom, FadeTo);

            for (int i = 0; i < Stars; i++)
            {
                int next = (i + 1) % Stars;
                float grown = Ramp(t, i * LinkTime + 0.15f, (i + 1) * LinkTime);
                float between = Angle(i) + (TwoPi / Stars + StarSpread[next] - StarSpread[i]) / 2f;
                if (grown <= 0f || fade <= 0f || Near(between) != front)
                    continue;
                Vector2 a = VoidWanderer.Snap(middle + OnDisk(Angle(i), StarReach[i])), b = VoidWanderer.Snap(middle + OnDisk(Angle(next), StarReach[next]));
                VoidWanderer.DrawLink(sb, a, b, grown, VoidWanderer.LineColor * ((front ? 0.45f : 0.6f) * fade), 0);
            }

            for (int i = 0; i < Stars; i++)
            {
                if (Near(Angle(i)) != front)
                    continue;
                float since = t - i * LinkTime;
                float lit = since < 0f ? 0f : fade;
                float flare = since < 0f ? 0f : 0.5f * (1f - Ramp(since, 0f, 0.5f));
                float twinkle = 0.5f + 0.5f * MathF.Sin(time * TwoPi / (1.5f + i % 3) + i * 2.4f);
                VoidWanderer.DrawStar(sb, VoidWanderer.Snap(middle + OnDisk(Angle(i), StarReach[i])), lit > 0.5f ? 2 : 1, i == 2,
                    twinkle, flare, (front ? 0.65f : 0.45f) + 0.35f * lit);
            }
        }
    }
}
