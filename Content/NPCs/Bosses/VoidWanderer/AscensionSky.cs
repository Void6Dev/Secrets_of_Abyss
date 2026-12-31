using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Graphics;

namespace SoADev.Content.NPCs.Bosses
{
    // Небо вознесения, врата и звёздный круг под ногами (Assets/Effects/Ascension.fx), у каждого клиента свои; тем же
    // шейдером рисуются столбы света; всё остальное, что горит в атаках, — AscentBlaze. Небо закрывает ванильное до стен и блоков: тайлы остаются как
    // есть. Чем ближе врата, тем дальше от земли: облака, сияние, туманность, край мира внизу. Ход задаёт босс
    // каждый тик (Show); нет вызова — небо гаснет само, и круг тает под ногами.
    public class AscensionSky : ModSystem
    {
        private const int LostTicks = 2;
        private const float FadeIn = 1f / 50f, FadeOut = 1f / 150f, DiscOut = 1f / 70f;
        private const int DiscTop = 8, DiscLight = 560;     // px: поля над кругом и свет под ним
        private const int GateWide = 340, GateTall = 640;

        internal struct View
        {
            public Vector2 Center, Gate;
            public float Rise;          // 0 — земля, 1 — у врат
            public float Open, Flash;   // врата
            public float Shut;          // захлопнулись и погасли, 0..1
            public float Seam;          // щель на их месте ещё видна, 0..1
            public float Rush;
            public float Disc;          // раскрыт круг
            public float Speed;         // как быстро небо летит вниз, px/тик; меньше нуля — вверх: падаем
            public Vector3 RippleA, RippleB;    // кольца по кругу: x — где, y — радиус, z — сила
            public bool Hidden;         // экран закрыт пустотой: проявляться незачем, небо уже на месте
        }

        private static Asset<Effect> _effect;
        private static Asset<Texture2D> _noise, _home;
        private static View _now;
        private static float _fade, _flow, _rise;
        private static int _since = 999;
        internal static readonly float[] Heat = new float[VoidWanderer.Keys];

        public override void Load()
        {
            if (Main.dedServ)
                return;
            _effect = Mod.Assets.Request<Effect>("Assets/Effects/Ascension");
            _noise = ModContent.Request<Texture2D>("SoADev/Assets/Textures/Vfx/SwampNoise");
            _home = ModContent.Request<Texture2D>("SoADev/Content/NPCs/Bosses/VoidWanderer/AscentHome");
            On_Main.DoDraw_WallsAndBlacks += DrawBehindWalls;
        }

        public override void Unload()
        {
            _effect = null;
            _noise = _home = null;
        }

        public override void ClearWorld()
        {
            _now = default;
            _fade = _flow = _rise = 0f;
            _since = 999;
        }

        internal static void Show(in View view)
        {
            if (_fade <= 0f)
                _rise = view.Rise;
            _now = view;
            _since = 0;
            if (view.Hidden)
                _fade = 1f;
        }

        public override void PostUpdateEverything()
        {
            if (Main.dedServ)
                return;
            bool held = ++_since <= LostTicks;
            _fade = MathHelper.Clamp(_fade + (held ? FadeIn : -FadeOut), 0f, 1f);
            if (_fade <= 0f && !held && _now.Disc <= 0f)
                return;
            _rise = MathHelper.Lerp(_rise, _now.Rise, 0.05f);
            if (!held)
            {
                _now.Speed *= 0.97f;
                _now.Rush *= 0.95f;
                _now.Flash *= 0.94f;
                _now.Open *= 0.97f;
                _now.Seam *= 0.95f;
                _now.RippleA.Z = _now.RippleB.Z = 0f;
                _now.Disc = MathF.Max(0f, _now.Disc - DiscOut);
                for (int i = 0; i < Heat.Length; i++)
                    Heat[i] = MathF.Max(0f, Heat[i] - 0.1f);        // столбы над долями тают столько же
            }
            _flow += _now.Speed;
        }

        private static readonly string[] WarmPasses = { "DiscPass", "GatePass", "PillarPass" };
        private static int _warm;

        private static bool Ready => _effect != null && _effect.IsLoaded && _noise.IsLoaded && _home.IsLoaded;

        private static void DrawBehindWalls(On_Main.orig_DoDraw_WallsAndBlacks orig, Main self)
        {
            bool orphan = _since > 1 && _now.Disc > 0f;         // босса уже нет, а круг ещё тает. Show зовут каждый тик: 1 — обычное значение
            if ((_fade > 0f || orphan) && Ready && !Main.gameMenu)
            {
                SpriteBatch sb = Main.spriteBatch;
                sb.End();
                if (_fade > 0f)
                {
                    DrawSky(sb);
                    WarmUp(sb);
                }
                if (orphan)
                    DrawDisc(sb);
                sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState, DepthStencilState.None,
                    Main.Rasterizer, null, Main.Transform);
            }
            orig(self);
        }

        private static EffectParameterCollection Begin(SpriteBatch sb)
        {
            sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, Main.Rasterizer, null, Main.Transform);
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            device.Textures[1] = _noise.Value;
            device.SamplerStates[1] = SamplerState.LinearWrap;
            EffectParameterCollection p = _effect.Value.Parameters;
            p["uTime"]?.SetValue(Main.GlobalTimeWrappedHourly);
            p["uFlow"]?.SetValue(_flow);
            return p;
        }

        private static void Quad(SpriteBatch sb, string pass, Vector2 world, Vector2 size)
        {
            _effect.Value.CurrentTechnique.Passes[pass].Apply();
            Texture2D quad = SoAVfx.Quad;
            sb.Draw(quad, world - Main.screenPosition, null, Color.White, 0f, Vector2.Zero, size / quad.Size(), SpriteEffects.None, 0f);
            sb.End();
        }

        // Все рисунки ниже: батч закрыт и закрытым остаётся
        private static void DrawSky(SpriteBatch sb)
        {
            float fade = _fade * _fade * (3f - 2f * _fade);
            EffectParameterCollection p = Begin(sb);
            Vector2 size = new(Main.screenWidth, Main.screenHeight);
            p["uSize"]?.SetValue(size);
            p["uShift"]?.SetValue(new Vector2((Main.screenPosition.X - _now.Center.X) * 0.12f, 0f));
            p["uRise"]?.SetValue(_rise);
            p["uRush"]?.SetValue(_now.Rush);
            p["uFade"]?.SetValue(fade);
            p["uShut"]?.SetValue(_now.Shut);
            p["uGate"]?.SetValue(new Vector4(_now.Gate - Main.screenPosition, _now.Open * (1f - _now.Shut), _now.Flash));
            Quad(sb, "SkyPass", Main.screenPosition, size);

            if (_now.Open <= 0.01f || _now.Seam <= 0f)
                return;
            p = Begin(sb);
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            device.Textures[2] = _home.Value;
            device.SamplerStates[2] = SamplerState.PointClamp;
            size = new Vector2(GateWide, GateTall);
            Vector2 corner = VoidWanderer.Snap(_now.Gate - size / 2f);
            Vector2 look = Main.screenPosition + new Vector2(Main.screenWidth, Main.screenHeight) / 2f - _now.Gate;     // за вратами даль: она едет вместе со взглядом
            p["uSize"]?.SetValue(size);
            p["uShift"]?.SetValue(new Vector2(MathHelper.Clamp(look.X * 0.03f, -14f, 14f), 0f));
            p["uFade"]?.SetValue(fade * _now.Seam);
            p["uShut"]?.SetValue(_now.Shut);
            p["uGate"]?.SetValue(new Vector4(_now.Gate - corner, _now.Open, _now.Flash));
            Quad(sb, "GatePass", corner, size);
        }

        internal static void DrawDisc(SpriteBatch sb)
        {
            if (!Ready || _now.Disc <= 0f)
                return;
            EffectParameterCollection p = Begin(sb);
            const float half = VoidWanderer.DiscHalf, deep = VoidWanderer.DiscDeep;
            var size = new Vector2(half * 2f + 16f, deep * 2f + DiscLight);
            bool orphan = _since > 1;
            p["uSize"]?.SetValue(size);
            p["uFade"]?.SetValue(orphan ? _now.Disc : 1f);
            p["uDisc"]?.SetValue(new Vector4(half, deep, orphan ? 1f : _now.Disc, Main.GlobalTimeWrappedHourly * 0.012f % 1f));
            p["uKeysA"]?.SetValue(new Vector4(Heat[0], Heat[1], Heat[2], Heat[3]));
            p["uKeysB"]?.SetValue(new Vector4(Heat[4], Heat[5], Heat[6], Heat[7]));
            p["uRippleA"]?.SetValue(new Vector4(_now.RippleA, 0f));
            p["uRippleB"]?.SetValue(new Vector4(_now.RippleB, 0f));
            Quad(sb, "DiscPass", VoidWanderer.Snap(_now.Center - new Vector2(size.X / 2f, deep + DiscTop)), size);
        }

        // Первый рисунок прохода собирает его шейдер — десятки миллисекунд. Пусть это случится в самом начале заставки,
        // по одному за кадр и невидимо, а не на взлёте и не посреди боя
        private static void WarmUp(SpriteBatch sb)
        {
            if (_warm >= WarmPasses.Length)
            {
                if (AscentBlaze.WarmUp(sb))
                    SkyBeast.WarmUp(sb);
                return;
            }
            EffectParameterCollection p = Begin(sb);
            p["uSize"]?.SetValue(new Vector2(2f));
            p["uFade"]?.SetValue(0f);
            Quad(sb, WarmPasses[_warm++], Main.screenPosition, new Vector2(2f));
        }

        // Столб над долей круга: foot — середина подножия, heat — как у доли (0..2)
        internal static void DrawPillar(SpriteBatch sb, Vector2 foot, float wide, float high, float heat, float seed)
        {
            if (!Ready || heat <= 0f)
                return;
            EffectParameterCollection p = Begin(sb);
            var size = new Vector2(wide + 80f, high + 40f);
            p["uSize"]?.SetValue(size);
            p["uFade"]?.SetValue(1f);
            p["uPillar"]?.SetValue(new Vector4(heat, wide, seed, 0f));
            Quad(sb, "PillarPass", VoidWanderer.Snap(foot - new Vector2(size.X / 2f, high)), size);
        }

    }
}
