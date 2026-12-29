using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.GameContent;
using Terraria.GameInput;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Atmosphere;
using SoADev.Content.NPCs.Bosses;

namespace SoADev.Common.Systems.Telescope
{
    // Рисунок окуляра. Порядок: небо (TelescopeSky.fx, SkyPass) — звёзды и созвездия кодом — стекло и обод
    // (RimPass). Всё на одной сетке арт-пикселя; на больших экранах он крупнее.
    public partial class TelescopeView
    {
        private const int RimWidth = 17, RimMargin = 9;

        private static Asset<Effect> _effect;
        private static Asset<Texture2D> _noise, _lanternSheet;

        private static readonly Color LinkColor = new(112, 138, 214);
        private static readonly Color MarkColor = new(206, 232, 255);
        private static readonly Color BeadLight = new(255, 250, 226), BeadDark = new(58, 24, 30);

        // Раскладка кадра, арт-пиксели
        private static int _px;
        private static Vector2 _grid, _middle;
        private static float _lens;
        private static Vector2 _look;           // _aim на сетке

        public override void Load()
        {
            if (Main.dedServ)
                return;
            _effect = Mod.Assets.Request<Effect>("Assets/Effects/TelescopeSky");
            _noise = ModContent.Request<Texture2D>("SoADev/Assets/Textures/Vfx/SwampNoise");
            _lanternSheet = ModContent.Request<Texture2D>("SoADev/Assets/Textures/Vfx/SkyLantern");
        }

        public override void Unload()
        {
            _effect = null;
            _noise = _lanternSheet = null;
            _stars = null;
            _lanterns = null;
        }

        private static void Layout()
        {
            int width = PlayerInput.RealScreenWidth, height = PlayerInput.RealScreenHeight;
            _px = Math.Max(2, height / 500);
            _grid = new Vector2(MathF.Ceiling(width / (float)_px), MathF.Ceiling(height / (float)_px));
            _middle = new Vector2(MathF.Floor(_grid.X / 2f), MathF.Floor(_grid.Y / 2f));
            _lens = MathF.Floor(MathF.Min(_grid.X, _grid.Y) / 2f) - RimWidth - RimMargin;
            _look = new Vector2(MathF.Round(_aim.X), MathF.Round(_aim.Y));
        }

        private static Vector2 ToScreen(Vector2 sky) => new Vector2(MathF.Round(sky.X), MathF.Round(sky.Y)) - _look + _middle;

        // Точка, вокруг которой растёт дыра, и её радиус
        private static Vector4 Hole
        {
            get
            {
                if (HoleShare <= 0f)
                    return Vector4.Zero;
                Vector2 mouth = ToScreen(WandererAt) + (VoidWanderer.SkyMouth - VoidWanderer.SkyAnchor) * SceneScale;
                float far = 0f;
                foreach (Vector2 corner in new[] { Vector2.Zero, new Vector2(_grid.X, 0f), new Vector2(0f, _grid.Y), _grid })
                    far = MathF.Max(far, Vector2.Distance(corner, mouth));
                return new Vector4(mouth, MathF.Pow(HoleShare, 1.7f) * (far + 120f), 0f);
            }
        }

        private static void Draw(SpriteBatch sb)
        {
            if (_effect == null || !_effect.IsLoaded || !_noise.IsLoaded)
                return;
            Layout();
            Matrix arts = Matrix.CreateScale(_px / 2f);         // 1 арт-пиксель = 2 точки, как в мире
            float picture = Ease(Ramp(_show, 0.6f, 1f));      // сперва внутри темно, потом проступает небо
            Vector4 hole = Hole;

            sb.End();
            SetSky(picture, hole);
            DrawPass(sb, "SkyPass");
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None,
                RasterizerState.CullCounterClockwise, null, arts);
            if (hole.Z <= 0f)
                DrawStars(sb, picture * StarsShown);
            sb.End();

            // Из раскрытого мешка он уже стоит перед картинкой, а не в ней
            if (hole.Z <= 0f)
            {
                DrawWanderer(sb, picture);
                sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None,
                    RasterizerState.CullCounterClockwise, null, arts);
                DrawLanterns(sb, picture);
                sb.End();
            }
            DrawPass(sb, "RimPass");
            if (hole.Z > 0f)
                DrawWanderer(sb, picture);

            if (hole.Z <= 0f)
            {
                sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None,
                    RasterizerState.CullCounterClockwise, null, arts);
                DrawDial(sb, picture);
                sb.End();
            }
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None,
                RasterizerState.CullCounterClockwise, null, Matrix.Identity);
        }

        // ---------- шейдер ----------

        private static void SetSky(float picture, Vector4 hole)
        {
            EffectParameterCollection p = _effect.Value.Parameters;
            float iris = MathHelper.Lerp(_grid.Length() / 2f + 4f, _lens, Ease(Ramp(_show, 0f, 0.6f)));
            float turn = Turn;
            p["uGrid"]?.SetValue(_grid);
            p["uLens"]?.SetValue(new Vector4(_middle, _lens, RimWidth));
            p["uShow"]?.SetValue(new Vector3(iris, Ease(Ramp(_show, 0.42f, 0.62f)), picture));
            p["uAim"]?.SetValue(_look);
            p["uPole"]?.SetValue(Pole);
            p["uTurn"]?.SetValue(new Vector2(MathF.Cos(turn), MathF.Sin(turn)));
            p["uTime"]?.SetValue(Main.GlobalTimeWrappedHourly);
            p["uSky"]?.SetValue(_sky);
            p["uAir"]?.SetValue(new Vector4(NightShare, _overcast, _blood, Darkness));
            p["uHole"]?.SetValue(hole);

            float day = (float)(Main.time / Main.dayLength);
            Vector2 sun = SunAt;
            p["uSun"]?.SetValue(new Vector4(Snapped(sun), SunRadius, Main.dayTime ? Ramp(MathF.Min(day, 1f - day), 0f, 0.03f) : 0f));
            p["uEclipse"]?.SetValue(Ease(_eclipse));
            SetMeteor(p);
            float glare = Main.dayTime ? Ramp(95f - Vector2.Distance(sun, _aim), 0f, 80f) * (1f - _overcast) * (1f - _eclipse) : 0f;
            p["uGlare"]?.SetValue(glare * glare * 0.92f);

            p["uMoon"]?.SetValue(new Vector4(Snapped(MoonAt), Main.dayTime ? 0f : MoonRadius, -Main.moonPhase * MathHelper.PiOver4));
            p["uMoonShow"]?.SetValue(Ramp(460f - MoonAt.Y, 0f, 18f) * (1f - BloodMoonEye.Share));
            p["uMoonTint"]?.SetValue(_moonNow);
        }

        private static Vector2 Snapped(Vector2 v) => new(MathF.Round(v.X), MathF.Round(v.Y));

        private static void DrawPass(SpriteBatch sb, string pass)
        {
            sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None,
                RasterizerState.CullCounterClockwise, null, Matrix.Identity);
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            device.Textures[2] = _noise.Value;
            device.SamplerStates[2] = SamplerState.LinearWrap;
            _effect.Value.CurrentTechnique.Passes[pass].Apply();
            Texture2D quad = SoAVfx.Quad;
            sb.Draw(quad, Vector2.Zero, null, Color.White, 0f, Vector2.Zero, _grid * _px / quad.Width, SpriteEffects.None, 0f);
            sb.End();
        }

        // ---------- звёзды ----------

        private static void Pixel(SpriteBatch sb, Vector2 at, int width, int height, Color color)
            => sb.Draw(TextureAssets.MagicPixel.Value, new Rectangle((int)at.X * 2, (int)at.Y * 2, width * 2, height * 2), color);

        private static void Cross(SpriteBatch sb, Vector2 at, int arm, Color color)
        {
            Pixel(sb, at - new Vector2(arm, 0f), arm * 2 + 1, 1, color);
            Pixel(sb, at - new Vector2(0f, arm), 1, arm * 2 + 1, color);
        }

        // Гаснет ли уже небо в этой точке: темнота смыкается к Скитальцу, звезда перед концом мигает
        private static float Alive(Vector2 sky, float phase)
        {
            if (_scene < 0)
                return 1f;
            float left = DarkReach - Vector2.Distance(sky, WandererAt);
            return left > 60f ? 1f : left <= 0f ? 0f : MathF.Sin(left * 0.5f + phase) > -0.2f ? 1f : 0.15f;
        }

        private static void DrawStars(SpriteBatch sb, float alpha)
        {
            // Глаз рисуется поверх холмов, поэтому проступает, только поднявшись над ними
            float eye = BloodMoonEye.Share * Ramp(400f - MoonAt.Y, 0f, 90f);
            if (eye > 0f)
                BloodMoonEye.DrawInTelescope(sb, ToScreen(MoonAt) * 2f, 2f, eye * Ease(Ramp(_show, 0.6f, 1f)));
            if (alpha <= 0.01f)
                return;

            float time = Main.GlobalTimeWrappedHourly, turn = Turn;
            float edge = _lens * _lens;
            Vector2 disc = Main.dayTime ? SunAt : MoonAt;
            float hides = (Main.dayTime ? SunRadius : MoonRadius) + 3f;
            foreach (SkyStar star in Stars)
            {
                Vector2 sky = OnArc(star.Angle + turn, star.Arc);
                Vector2 at = ToScreen(sky);
                if (Vector2.DistanceSquared(at, _middle) > edge || Vector2.DistanceSquared(sky, disc) < hides * hides || sky.Y > 330f)
                    continue;
                float alive = Alive(sky, star.Phase);
                if (alive <= 0f)
                    continue;
                float twinkle = 0.5f + 0.5f * MathF.Sin(time * star.Rate + star.Phase);
                Color color = star.Tint * (alpha * alive * (0.62f + 0.38f * twinkle));
                if (star.Size == 2)
                    Cross(sb, at, twinkle > 0.35f ? 2 : 1, color * 0.5f);
                if (star.Size == 1)
                    Cross(sb, at, 1, color * (0.35f * twinkle));
                Pixel(sb, at, 1, 1, color);
            }

            foreach (Figure figure in Figures)
                DrawFigure(sb, figure, alpha, turn);
            DrawMeteor(sb, alpha);
        }

        private static void DrawFigure(SpriteBatch sb, Figure figure, float alpha, float turn)
        {
            Vector2 center = OnArc(figure.Angle + turn, figure.Arc);
            if (Vector2.Distance(center, _look) > _lens + 130f)
                return;
            float angle = figure.Angle + turn, cos = MathF.Cos(angle), sin = MathF.Sin(angle);
            Span<Vector2> sky = stackalloc Vector2[figure.Stars.Length];
            for (int i = 0; i < sky.Length; i++)
            {
                (float x, float y, _) = figure.Stars[i];
                sky[i] = center + new Vector2(x * cos - y * sin, x * sin + y * cos);
            }
            float lines = Ease(figure.Near);
            if (lines > 0f)
            {
                foreach ((int a, int b) in figure.Links)
                    DrawLine(sb, ToScreen(sky[a]), ToScreen(sky[b]), lines, LinkColor * (0.55f * alpha * lines));
            }
            float time = Main.GlobalTimeWrappedHourly;
            for (int i = 0; i < sky.Length; i++)
            {
                Vector2 at = ToScreen(sky[i]);
                float shown = alpha * Alive(sky[i], i);
                if (shown <= 0f || Vector2.Distance(at, _middle) > _lens)
                    continue;
                float twinkle = 0.75f + 0.25f * MathF.Sin(time * (1.1f + i * 0.23f) + i * 2.1f);
                int size = figure.Stars[i].Size;
                if (size > 0)
                    Cross(sb, at, size + 1, LinkColor * (0.7f * shown * twinkle));
                Cross(sb, at, size > 1 ? 1 : 0, Color.White * shown);
            }
        }

        private static void DrawMeteor(SpriteBatch sb, float alpha)
        {
            if (_meteor.Age <= 0)
                return;
            float life = _meteor.Age / 34f;
            for (int k = 0; k < 22; k++)
            {
                Vector2 sky = _meteor.At + _meteor.Way * (_meteor.Age - k * 0.32f);
                if (_meteor.Age - k * 0.32f < 0f || Vector2.Distance(sky, _look) > _lens)
                    continue;
                Pixel(sb, ToScreen(sky), 1, 1, new Color(206, 224, 255) * (alpha * MathF.Sin(life * MathHelper.Pi) * (1f - k / 22f)));
            }
        }

        // Линия по арт-пикселям, с просветом у звёзд; тянется от первой ко второй
        private static void DrawLine(SpriteBatch sb, Vector2 a, Vector2 b, float grown, Color color)
        {
            const float gap = 4f;
            Vector2 d = b - a;
            int steps = (int)MathF.Max(MathF.Abs(d.X), MathF.Abs(d.Y));
            float length = d.Length();
            for (int i = 0; i <= steps; i++)
            {
                float t = i / (float)Math.Max(steps, 1);
                if (t > grown || MathF.Min(t, 1f - t) * length < gap)
                    continue;
                Vector2 at = Snapped(a + d * t);
                if (Vector2.Distance(at, _middle) < _lens)
                    Pixel(sb, at, 1, 1, color);
            }
        }

        // ---------- Скиталец ----------

        private static void DrawWanderer(SpriteBatch sb, float picture)
        {
            VoidWanderer.SkyPose pose;
            float scale = 1f;
            if (_scene >= 0)
            {
                pose = ScenePose();
                scale = SceneScale;
            }
            else
            {
                if (WandererShown <= 0f)
                    return;
                float wait = WandererStands && Main.hardMode ? 0.5f + 0.5f * MathF.Sin(Main.GlobalTimeWrappedHourly * 2.2f) : 0f;
                pose = new VoidWanderer.SkyPose { Alpha = StarsShown * WandererShown, Frame = WandererFrame, Lines = Ease(_near), Lit = -99f, Face = wait * 0.45f };
            }
            pose.Alpha *= picture;
            Vector2 at = ToScreen(WandererAt);
            if (pose.Alpha <= 0f || Vector2.Distance(at, _middle) > _lens + 110f)
                return;
            // Вокруг середины фигуры, чтобы шаг навстречу не уводил её вбок
            Matrix place = Matrix.CreateTranslation(new Vector3(-VoidWanderer.SkyAnchor * 2f, 0f)) * Matrix.CreateScale(_px / 2f * scale)
                * Matrix.CreateTranslation(new Vector3(at * _px, 0f));
            VoidWanderer.DrawInSky(sb, Vector2.Zero, pose, place);
        }

        // ---------- обод ----------

        private static void DrawDial(SpriteBatch sb, float picture)
        {
            float alpha = picture * (1f - Darkness);
            float ring = _lens + RimWidth * 0.54f;

            // Звезда, выцарапанная над двенадцатью
            float noon = 1f - Ramp(MathF.Min(Hour, 24f - Hour), 0.05f, 0.5f);     // около полуночи она отзывается
            float pulse = noon * (0.6f + 0.4f * MathF.Sin(Main.GlobalTimeWrappedHourly * 4f));
            Vector2 mark = Snapped(_middle + new Vector2(0f, -ring));
            Pixel(sb, mark - new Vector2(4f), 9, 9, BeadDark * picture);
            Cross(sb, mark, 4 + (int)MathF.Round(pulse * 2f), Color.Lerp(LinkColor, MarkColor, 0.3f + 0.7f * pulse) * picture);
            Pixel(sb, mark - Vector2.One, 3, 3, MarkColor * picture);

            float angle = Hour % 12f / 12f * MathHelper.TwoPi;
            Vector2 bead = Snapped(_middle + new Vector2(MathF.Sin(angle), -MathF.Cos(angle)) * (_lens + 1f));
            Pixel(sb, bead - new Vector2(3f, 2f), 7, 5, BeadDark * alpha);
            Pixel(sb, bead - new Vector2(2f, 3f), 5, 7, BeadDark * alpha);
            Pixel(sb, bead - new Vector2(2f, 1f), 5, 3, new Color(214, 92, 58) * alpha);
            Pixel(sb, bead - new Vector2(1f, 2f), 3, 5, new Color(214, 92, 58) * alpha);
            Pixel(sb, bead - Vector2.One, 2, 2, BeadLight * alpha);
        }
    }
}
