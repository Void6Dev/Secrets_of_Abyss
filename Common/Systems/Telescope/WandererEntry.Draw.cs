using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;
using Terraria.UI;
using SoADev.Common.Graphics;
using SoADev.Content.NPCs.Bosses;

namespace SoADev.Common.Systems.Telescope
{
    // Рисунок сцены: звезда падает на левую страницу, от неё растекается ночь (ChecklistNight.fx), загорается
    // созвездие, проступает тело, и ночь стягивается в него, а на его месте уже стоит портрет самой страницы.
    // Точки интерфейса, 1 арт-пиксель = 2 точки, как у книги.
    public partial class WandererEntry
    {
        private const float NightReach = 365f;                      // от портрета до дальнего угла, арт-пиксели
        private const float FallX = 300f, FallY = -330f;            // откуда летит звезда, точки
        private const int TailLength = 26;

        private static Asset<Effect> _effect;
        private static Asset<Texture2D> _noise, _paper;

        public override void Load()
        {
            if (Main.dedServ || !ModLoader.HasMod("BossChecklist"))
                return;
            _effect = Mod.Assets.Request<Effect>("Assets/Effects/ChecklistNight");
            _noise = ModContent.Request<Texture2D>("SoADev/Assets/Textures/Vfx/SwampNoise");
        }

        private static float Ramp(float t, float from, float to) => MathHelper.Clamp((t - from) / (to - from), 0f, 1f);
        private static float Ease(float t) => t * t * (3f - 2f * t);

        private static void Draw(SpriteBatch sb)
        {
            if (_paper == null && ModContent.RequestIfExists("BossChecklist/Resources/LogUI_Paper", out Asset<Texture2D> paper))
                _paper = paper;
            if (_effect is not { IsLoaded: true } || !_noise.IsLoaded || _paper is not { IsLoaded: true })
                return;
            Rectangle book = _book.GetInnerDimensions().ToRectangle();
            DrawScene(sb, book, _leftPage.GetInnerDimensions().ToRectangle().Center.ToVector2(), _time);
        }

        // book — вся книга, center — середина портрета. Батч интерфейса возвращается открытым
        private static void DrawScene(SpriteBatch sb, Rectangle book, Vector2 center, int t)
        {
            float grown = Ramp(t, FallTo, NightTo), gone = Ramp(t, LeaveFrom, LeaveTo - 8);
            float reach = t < LeaveFrom ? (1f - MathF.Pow(1f - grown, 1.4f)) * NightReach : (1f - Ease(gone)) * NightReach;

            sb.End();
            if (reach > 0f)
                DrawNight(sb, book, new Vector3((center - book.TopLeft()) / 2f, reach), Ramp(t, FallTo + 12, NightTo));

            var pose = new VoidWanderer.SkyPose
            {
                Alpha = Ramp(t, LitFrom - 14, LitFrom) * (1f - Ramp(t, LeaveTo - 22, LeaveTo)),
                Lines = Ease(Ramp(t, LinesFrom, LinesTo)),
                Flesh = Ramp(t, FleshFrom, FleshTo),
                Lit = (t - LitFrom) / LitStep,
                Face = MathF.Sin(Ramp(t, FleshTo - 14, LeaveFrom + 10) * MathHelper.Pi),
            };
            VoidWanderer.DrawInSky(sb, center - VoidWanderer.SkySize / 2f, pose, Main.UIScaleMatrix);

            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None,
                RasterizerState.CullCounterClockwise, null, Main.UIScaleMatrix);
            DrawFallingStar(sb, center, t);
            sb.End();
            sb.Begin(SpriteSortMode.Deferred, null, null, null, null, null, Main.UIScaleMatrix);
        }

        private static void DrawNight(SpriteBatch sb, Rectangle book, Vector3 front, float stars)
        {
            EffectParameterCollection p = _effect.Value.Parameters;
            p["uGrid"]?.SetValue(new Vector2(book.Width, book.Height) / 2f);
            p["uFront"]?.SetValue(front);
            p["uTime"]?.SetValue(Main.GlobalTimeWrappedHourly);
            p["uStars"]?.SetValue(stars);

            sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None,
                RasterizerState.CullCounterClockwise, null, Main.UIScaleMatrix);
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            device.Textures[1] = _paper.Value;
            device.SamplerStates[1] = SamplerState.PointClamp;
            device.Textures[2] = _noise.Value;
            device.SamplerStates[2] = SamplerState.LinearWrap;
            _effect.Value.CurrentTechnique.Passes["NightPass"].Apply();
            sb.Draw(SoAVfx.Quad, book, Color.White);
            sb.End();
        }

        // Падает с разгоном, хвост редеет; удар — крест, который тут же съедает ночь
        private static void DrawFallingStar(SpriteBatch sb, Vector2 center, int t)
        {
            static void Dot(SpriteBatch batch, Vector2 at, int width, int height, Color color)
                => batch.Draw(TextureAssets.MagicPixel.Value, new Rectangle((int)MathF.Floor(at.X / 2f) * 2 - width / 2 * 2, (int)MathF.Floor(at.Y / 2f) * 2 - height / 2 * 2, width * 2, height * 2), color);

            if (t is >= FallFrom and < FallTo)
            {
                float share = Ramp(t, FallFrom, FallTo);
                Vector2 from = center + new Vector2(FallX, FallY), way = Vector2.Normalize(center - from);
                Vector2 at = Vector2.Lerp(from, center, share * share);
                for (int k = TailLength; k > 0; k--)
                {
                    float fade = 1f - k / (float)TailLength;
                    int size = k < 7 ? 3 : k < 16 ? 2 : 1;
                    Color tail = Color.Lerp(new Color(96, 70, 214), new Color(120, 196, 255), fade);
                    Dot(sb, at - way * (k * 7f * MathF.Min(1f, share * 2f)), size, size, tail * (0.25f + 0.75f * fade));
                }
                Dot(sb, at, 9, 1, new Color(150, 210, 255));
                Dot(sb, at, 1, 9, new Color(150, 210, 255));
                Dot(sb, at, 5, 3, Color.White);
                Dot(sb, at, 3, 5, Color.White);
            }
            else if (t is >= FallTo and < FallTo + 14)
            {
                float left = 1f - Ramp(t, FallTo, FallTo + 14);
                int arm = (int)(left * 26f);
                Color light = new Color(190, 226, 255) * left;
                Dot(sb, center, arm * 2 + 1, 1, light);
                Dot(sb, center, 1, arm * 2 + 1, light);
                Dot(sb, center, arm / 2 * 2 + 1, 3, light);
                Dot(sb, center, 3, arm / 2 * 2 + 1, light);
            }
        }
    }

    // Уведомление внизу экрана, где и достижения: лоскут ночи, его голова, имя и строка о новой записи.
    // Видно и сквозь окуляр (TelescopeView.ModifyInterfaceLayers); пока он сходит с неба — ждёт
    internal class WandererNotice : IInGameNotification
    {
        private const int Ticks = 420, InTicks = 18, OutTicks = 26;
        private const int Pad = 14, HeadBox = 40, Stars = 26;

        private int _left = Ticks;

        public bool ShouldBeRemoved => _left <= 0;

        private float Shown
        {
            get
            {
                float t = Math.Min((Ticks - _left) / (float)InTicks, _left / (float)OutTicks);
                t = MathHelper.Clamp(t, 0f, 1f);
                return t * t * (3f - 2f * t);
            }
        }

        public void Update()
        {
            if (!TelescopeView.SceneHush)
                _left--;
        }

        public void PushAnchor(ref Vector2 anchor) => anchor.Y -= 72f * Shown;

        public void DrawInGame(SpriteBatch sb, Vector2 anchor)
        {
            float shown = Shown;
            if (shown <= 0f)
                return;
            string name = Lang.GetNPCNameValue(ModContent.NPCType<VoidWanderer>());
            string line = Terraria.Localization.Language.GetTextValue("Mods.SoADev.BossChecklist.VoidWanderer.Found");
            Texture2D head = ModContent.Request<Texture2D>("SoADev/Content/NPCs/Bosses/VoidWanderer/VoidWanderer_Head_Boss", AssetRequestMode.ImmediateLoad).Value;
            DrawPanel(sb, anchor, shown, name, line, head);
        }

        private static void DrawPanel(SpriteBatch sb, Vector2 anchor, float shown, string name, string line, Texture2D head)
        {
            const float nameScale = 1.05f, lineScale = 0.8f;
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            float text = MathF.Max(FontAssets.MouseText.Value.MeasureString(name).X * nameScale, FontAssets.MouseText.Value.MeasureString(line).X * lineScale);
            int width = ((int)text + HeadBox + Pad * 3) / 2 * 2, height = 60;
            // Выезжает снизу
            int x = (int)(anchor.X - width / 2f) / 2 * 2, y = (int)(anchor.Y - height + (1f - shown) * 40f) / 2 * 2;
            void Box(int left, int top, int w, int h, Color color) => sb.Draw(pixel, new Rectangle(x + left, y + top, w, h), color * shown);

            // Углы срезаны на арт-пиксель, внутри рамки — ночь
            Color dark = new(14, 10, 38), frame = new(98, 92, 214), night = new(20, 20, 58);
            Box(2, -2, width - 4, height + 4, dark);
            Box(-2, 2, width + 4, height - 4, dark);
            Box(0, 0, width, height, dark);
            Box(2, 0, width - 4, height, frame);
            Box(0, 2, width, height - 4, frame);
            Box(2, 2, width - 4, height - 4, night);
            Box(2, height / 2, width - 4, height / 2 - 2, new Color(28, 25, 76));
            float time = Main.GlobalTimeWrappedHourly;
            for (int i = 0; i < Stars; i++)
            {
                float a = i * 0.618034f % 1f, b = i * 0.754878f % 1f;
                float twinkle = 0.5f + 0.5f * MathF.Sin(time * (1.3f + b * 2f) + i * 2.4f);
                Box(4 + (int)(a * (width - 10)) / 2 * 2, 4 + (int)(b * (height - 10)) / 2 * 2, 2, 2, new Color(150, 176, 255) * (0.15f + 0.5f * twinkle));
            }

            Vector2 middle = new(x + Pad + HeadBox / 2, y + height / 2);
            sb.Draw(head, middle, null, Color.White * shown, 0f, head.Size() / 2f, 1f, SpriteEffects.None, 0f);
            float at = x + Pad * 2 + HeadBox;
            Terraria.Utils.DrawBorderString(sb, name, new Vector2(at, y + 7), new Color(214, 226, 255) * shown, nameScale);
            Terraria.Utils.DrawBorderString(sb, line, new Vector2(at, y + 34), new Color(156, 164, 226) * shown, lineScale);
        }

        public void DrawInNotificationsArea(SpriteBatch sb, Rectangle area, ref int gamepadPointLocalIndexTouse) { }
    }
}
