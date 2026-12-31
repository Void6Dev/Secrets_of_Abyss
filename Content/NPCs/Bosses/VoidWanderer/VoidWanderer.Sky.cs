using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;
using SoADev.Common.Systems.PocketRoom;

namespace SoADev.Content.NPCs.Bosses
{
    // Скиталец на небе: созвездие, которое видно в телескоп, и он же, пока сходит с неба
    // (Common/Systems/Telescope). Босса ещё нет — рисуется из тех же листов и той же таблицы звёзд,
    // но в точках экрана, а не мира: 1 арт-пиксель = 2 точки, масштаб задаёт матрица.
    public partial class VoidWanderer
    {
        internal const int SkyWalkFrames = WalkFrames;
        internal const int SkyTurnFirst = OpenFirst, SkyFaceUs = OpenTurn, SkyOpenWide = WideFirst;
        internal const int SkyHat = SkidFirst + 1, SkyBow = BowFirst;
        // Свойства, а не поля: порядок инициализации статических полей между файлами класса не определён
        internal static Vector2 SkyAnchor => Anchor;
        internal static Vector2 SkyMouth => CloakMouth;
        internal static Vector2 SkySize => new(FrameW, FrameH);

        private static bool _inSky;

        internal struct SkyPose
        {
            public int Frame;
            public float Alpha;         // звёзды
            public float Lines;         // линии между ними
            public float Flesh;         // тело и мешок, 0..1
            public float Lit;           // сколько звёзд вспыхнуло по очереди: 0..StarCount, вспышка гаснет сама
            public float Face;          // звезда-лицо горит ярче
            public float Fall;          // звёзды сорвались вниз, 0..1
            public bool Bare;           // без мешка: внутри арены мешок — всё вокруг
            public float Flare;         // вспышка звезды на посохе
            public float Spread;        // приближение телескопа: созвездие шире, а звёзды того же размера; тело так не растянуть
        }

        internal static int SkyStars => StarCount;

        // Всё, что нарисует draw (звёзды, линии, точки), встанет в точках экрана, а не мира
        internal static void OnScreen(Action draw)
        {
            _inSky = true;
            try
            {
                draw();
            }
            finally
            {
                _inSky = false;
            }
        }

        // corner — угол кадра. Батч вызывающего должен быть закрыт; закрытым и останется
        internal static void DrawInSky(SpriteBatch sb, Vector2 corner, in SkyPose pose, Matrix transform)
        {
            if (pose.Alpha <= 0f)
                return;
            _inSky = true;
            try
            {
                if (pose.Flesh > 0f)
                    DrawSkyBody(sb, corner, pose, transform);

                sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None,
                    RasterizerState.CullNone, null, transform);
                if (pose.Lines > 0f)
                {
                    Color line = LineColor * (0.8f * pose.Alpha * MathF.Min(1f, pose.Lines * 1.5f) * (1f - 0.6f * pose.Flesh));
                    line.A = (byte)(line.A * (1f - pose.Flesh));
                    for (int link = 0; link < Links.Length; link++)
                    {
                        if (LinkIn(pose.Frame, link, out Star a, out Star b))
                            DrawLink(sb, SkyPoint(corner, pose, (int)a), SkyPoint(corner, pose, (int)b), pose.Lines, line, 0);
                    }
                }
                float time = Main.GlobalTimeWrappedHourly;
                for (int i = 0; i < StarCount; i++)
                {
                    Vector2 at = SkyPoint(corner, pose, i);
                    float twinkle = 0.5f + 0.5f * MathF.Sin(time * (1.8f + i % 5 * 0.55f) + i * 2.4f);
                    float since = pose.Lit - StarOrder[i];
                    float flare = since > 0f ? MathF.Max(0f, 1f - since / 4f) : 0f;
                    if (i == (int)Star.Face)
                        flare = MathF.Max(flare, pose.Face);
                    if (i == (int)Star.StaffTop)
                        flare = MathF.Max(flare, pose.Flare);
                    float fall = SkyFall(pose, i);
                    if (fall > 0f)
                    {
                        for (int k = 18; k > 0; k--)
                            Pixels(sb, at - new Vector2(0f, k * 4f * MathF.Min(1f, fall * 5f)), 2, 4, IrisColor(i * 0.13f + k * 0.03f) * (pose.Alpha * (1f - k / 19f)));
                    }
                    DrawStar(sb, at, StarSize[i], Warm(i), twinkle, flare, pose.Alpha);
                }
                sb.End();
            }
            finally
            {
                _inSky = false;
            }
        }

        // Портрет для Boss Checklist: мешок и тело без шейдеров — чёрный color даёт ровный силуэт
        internal static void DrawPortrait(SpriteBatch sb, Vector2 center, Color color)
        {
            Rectangle frame = FrameRect(0);
            Asset<Texture2D> sack = ModContent.Request<Texture2D>("SoADev/Content/NPCs/Bosses/VoidWanderer/VoidWanderer");
            foreach (Asset<Texture2D> sheet in new[] { sack, _bodySheet })
                sb.Draw(sheet.Value, center, frame, color, 0f, frame.Size() / 2f, 2f, SpriteEffects.None, 0f);
        }

        private static float SkyFall(in SkyPose pose, int star) => Ramp(pose.Fall, Hash(star + 3) * 0.4f, Hash(star + 3) * 0.4f + 0.6f);

        private static Vector2 SkyPoint(Vector2 corner, in SkyPose pose, int star)
        {
            float fall = SkyFall(pose, star);
            return Snap(corner + StarAt(pose.Frame, star) * 2f * MathF.Max(pose.Spread, 1f) + new Vector2((Hash(star + 5) - 0.5f) * -60f, 900f) * fall * fall);
        }

        private static void DrawSkyBody(SpriteBatch sb, Vector2 corner, in SkyPose pose, Matrix transform)
        {
            Asset<Texture2D> sack = pose.Bare ? null : ModContent.Request<Texture2D>("SoADev/Content/NPCs/Bosses/VoidWanderer/VoidWanderer");
            if (!PocketSpace.Ready || !_maskSheet.IsLoaded || !_bodySheet.IsLoaded || !_bareSheet.IsLoaded || sack is { IsLoaded: false })
                return;
            EffectPass cloth = PocketSpace.Begin(sb, "CloakPass", transform), gas = PocketSpace.Pass("GasPass");
            PocketSpace.SetMask(_maskSheet.Value);
            PocketSpace.SetArea(new Rectangle((int)(corner.X + Main.screenPosition.X), (int)(corner.Y + Main.screenPosition.Y), FrameW, FrameH));
            EffectParameterCollection p = PocketSpace.Parameters;
            p["uFrameUv"]?.SetValue(FrameUv(pose.Frame));
            p["uSeed"]?.SetValue(0.17f);
            p["uCloak"]?.SetValue(new Vector4(0f, pose.Bare ? 1f : 0f, 0f, pose.Flesh));
            Color light = Color.White * pose.Alpha;
            if (!pose.Bare)
            {
                cloth.Apply();
                DrawSheet(sb, sack.Value, corner, pose.Frame, 1, light);
            }
            gas.Apply();
            DrawSheet(sb, (pose.Bare ? _bareSheet : _bodySheet).Value, corner, pose.Frame, 1, light);
            sb.End();
        }
    }
}
