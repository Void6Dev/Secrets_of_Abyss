using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Graphics;

namespace SoADev.Content.NPCs.Bosses
{
    // Огонь вознесения (Assets/Effects/AscentBlaze.fx): удары, хвосты, метки и лучи всех атак на звёздном круге собраны
    // отсюда, поэтому горят одинаково. Рисовать внутри Fire: он закрывает пиксельный батч и открывает снова. Все места —
    // мир, px. cool: 0 — жар, ранит; 1 — звёздный свет, для красоты
    internal class AscentBlaze : ModSystem
    {
        private const float NoFloor = 99999f;

        private static Asset<Effect> _effect;
        private static Asset<Texture2D> _noise;

        private static bool Ready => _effect is { IsLoaded: true } && _noise is { IsLoaded: true };

        public override void Load()
        {
            if (Main.dedServ)
                return;
            _effect = Mod.Assets.Request<Effect>("Assets/Effects/AscentBlaze");
            _noise = ModContent.Request<Texture2D>("SoADev/Assets/Textures/Vfx/SwampNoise");
        }

        public override void Unload()
        {
            _effect = null;
            _noise = null;
        }

        // Батч — пиксельный
        internal static void Fire(SpriteBatch sb, Action draw)
        {
            if (!Ready)
                return;
            VoidWanderer.Shaded(sb, () =>
            {
                Open(sb);
                draw();
                sb.End();
            });
        }

        private static void Open(SpriteBatch sb)
        {
            sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, Main.Rasterizer, null, Main.Transform);
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            device.Textures[1] = _noise.Value;
            device.SamplerStates[1] = SamplerState.LinearWrap;
            _effect.Value.Parameters["uTime"]?.SetValue(Main.GlobalTimeWrappedHourly);
            _effect.Value.Parameters["uFade"]?.SetValue(1f);
        }

        private static void Set(string name, float x, float y, float z, float w) => _effect.Value.Parameters[name]?.SetValue(new Vector4(x, y, z, w));

        // Квад от угла corner; at — опорная точка рисунка
        private static void Quad(SpriteBatch sb, string pass, Vector2 corner, Vector2 size, Vector2 at)
        {
            corner = VoidWanderer.Snap(corner);
            size = VoidWanderer.Snap(size);
            Vector2 screen = corner - Main.screenPosition;
            if (screen.X > Main.screenWidth || screen.Y > Main.screenHeight || screen.X + size.X < 0f || screen.Y + size.Y < 0f)
                return;
            _effect.Value.Parameters["uSize"]?.SetValue(size);
            _effect.Value.Parameters["uAt"]?.SetValue(VoidWanderer.Snap(at) - corner);
            _effect.Value.CurrentTechnique.Passes[pass].Apply();
            Texture2D quad = SoAVfx.Quad;
            sb.Draw(quad, screen, null, Color.White, 0f, Vector2.Zero, size / quad.Size(), SpriteEffects.None, 0f);
        }

        // ---------- ЧТО ГОРИТ ----------

        // Удар о круг: age 0..1, reach — размах, px
        internal static void Burst(SpriteBatch sb, Vector2 at, float age, float reach, float seed, float cool = 0f)
        {
            if (age is < 0f or >= 1f)
                return;
            Set("uBurst", age, reach, seed, cool);
            Quad(sb, "BurstPass", at - new Vector2(reach * 1.9f, reach * 1.95f), new Vector2(reach * 3.8f, reach * 2.45f), at);
        }

        // Вал: foot — передний край у круга, way — куда бежит, high — его рост, px
        internal static void Wave(SpriteBatch sb, Vector2 foot, int way, float power, float high, float seed)
        {
            if (power <= 0f)
                return;
            const float ahead = 90f, behind = 300f;
            Set("uWave", way, power, seed, high);
            Quad(sb, "WavePass", foot - new Vector2(way > 0 ? behind : ahead, high * 1.35f), new Vector2(ahead + behind, high * 1.35f + 26f), foot);
        }

        // Хвост кометы: head — голова, way — куда летит (единичный), wide — половина ширины. shock = 1 — ударная волна вокруг
        // того, кто падает: сам он остаётся виден. Ниже floor не рисуется
        internal static void Tail(SpriteBatch sb, Vector2 head, Vector2 way, float length, float wide, float heat, float seed, float cool = 0f, float shock = 0f, float floor = NoFloor)
        {
            if (heat <= 0f || length < 4f)
                return;
            Vector2 end = head - way * length;
            var spare = new Vector2(wide * (shock > 0f ? 2.3f : 2.1f));
            Vector2 low = Vector2.Min(head, end) - spare, high = Vector2.Max(head, end) + spare;
            Set("uTail", length, wide, cool, shock);
            Set("uTurn", way.X, way.Y, seed, heat);
            _effect.Value.Parameters["uFloor"]?.SetValue(MathF.Min(floor - VoidWanderer.Snap(low).Y, NoFloor));
            Quad(sb, "TailPass", low, high - low, head);
        }

        // Костёр: heat 0..1, wide — половина ширины
        internal static void Hearth(SpriteBatch sb, Vector2 foot, float wide, float high, float heat, float seed)
        {
            if (heat <= 0f)
                return;
            Set("uHearth", heat, wide, high, seed);
            Quad(sb, "HearthPass", foot - new Vector2(wide * 2f, high * 1.45f), new Vector2(wide * 4f, high * 1.45f + 44f), foot);
        }

        // Метка на круге: near — 0..1, сколько осталось до удара; wide — половина ширины, high — свет над ней.
        // cool = 1 — наоборот, проход: звёздный свет стоит ровно, near — насколько ещё не раскрылся
        internal static void Mark(SpriteBatch sb, Vector2 at, float wide, float near, float power, float high, float cool = 0f)
        {
            if (power <= 0f)
                return;
            Set("uMark", wide, near, power, high);
            _effect.Value.Parameters["uCool"]?.SetValue(cool);
            Quad(sb, "MarkPass", at - new Vector2(wide + 6f, high + 6f), new Vector2(wide * 2f + 12f, high + wide * 0.24f + 14f), at);
        }

        // Дуга за раскрученным: angle — где он сейчас, span — сколько дуги за ним, flat — насколько сплющен круг
        internal static void Swirl(SpriteBatch sb, Vector2 center, float reach, float angle, float span, float flat, float heat)
        {
            if (heat <= 0f || span <= 0f)
                return;
            Set("uSwirl", reach, angle, span, flat);
            Set("uTurn", 1f, 0f, 0.2f, heat);
            Vector2 half = new Vector2(1f, flat) * (reach * 1.4f) + new Vector2(4f);
            Quad(sb, "SwirlPass", center - half, half * 2f, center);
        }

        // Трещины в стекле круга: disc — его середина
        internal static void Scar(SpriteBatch sb, Vector2 at, Vector2 disc, float age, float reach, float seed)
        {
            if (age is < 0f or >= 1f)
                return;
            const float deep = VoidWanderer.DiscDeep;
            Vector2 corner = VoidWanderer.Snap(new Vector2(at.X - reach * 1.3f, disc.Y - deep));
            Set("uScar", age, reach, seed, 0f);
            Vector2 middle = disc - corner;
            Set("uDisc", middle.X, middle.Y, VoidWanderer.DiscHalf, deep);
            Quad(sb, "ScarPass", corner, new Vector2(reach * 2.6f, deep * 2f), at);
        }

        // Полоса по кругу от from до to: туда сейчас потащит
        internal static void Lane(SpriteBatch sb, Vector2 from, Vector2 to, float power, float seed)
        {
            float wide = MathF.Abs(to.X - from.X);
            if (power <= 0f || wide < 40f)
                return;
            Set("uLane", to.X > from.X ? 1f : -1f, power, seed, 0f);
            Quad(sb, "LanePass", new Vector2(MathF.Min(from.X, to.X), from.Y - 90f), new Vector2(wide, 120f), from);
        }

        // Веер от врат на весь экран: first — угол первого луча, warn — нити, burn — лучи; disc — круг, в который они упираются
        internal static void Rays(SpriteBatch sb, Vector2 gate, Vector2 disc, float first, float spread, float warn, float burn)
        {
            if (warn <= 0f && burn <= 0f)
                return;
            Set("uRays", first, spread, warn, burn);
            Vector2 middle = disc - VoidWanderer.Snap(Main.screenPosition);
            Set("uDisc", middle.X, middle.Y, VoidWanderer.DiscHalf, VoidWanderer.DiscDeep);
            Quad(sb, "RayPass", Main.screenPosition, new Vector2(Main.screenWidth, Main.screenHeight) + new Vector2(4f), gate);
        }

        // ---------- ЗАСТАВКА ----------

        private static readonly string[] Passes = { "BurstPass", "WavePass", "TailPass", "HearthPass", "MarkPass", "SwirlPass", "ScarPass", "LanePass", "RayPass" };
        private static int _warm;

        // То же, что AscensionSky.WarmUp: проходы собираются по одному за кадр и невидимо. Батч закрыт; true — всё уже собрано
        internal static bool WarmUp(SpriteBatch sb)
        {
            if (!Ready || _warm >= Passes.Length)
                return true;
            Open(sb);
            _effect.Value.Parameters["uFade"]?.SetValue(0f);
            Quad(sb, Passes[_warm++], Main.screenPosition, new Vector2(2f), Main.screenPosition);
            sb.End();
            return false;
        }
    }
}
