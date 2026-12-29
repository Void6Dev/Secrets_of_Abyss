using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Config;
using SoADev.Common.Graphics;
using SoADev.Content.NPCs.Bosses;

namespace SoADev.Content.Projectiles.VoidWandererFight
{
    // Огонь краденых пушек (Assets/Effects/WandererGuns.fx): вспышка из дула, разрыв ядра и метка. Хвост ядра — из
    // AscentBlaze, цвет у них один. Рисовать внутри Fire: он закрывает пиксельный батч и открывает снова. Все места — мир, px
    internal class WandererGunFx : ModSystem
    {
        private static Asset<Effect> _effect;
        private static Asset<Texture2D> _noise;

        private static bool Ready => _effect is { IsLoaded: true } && _noise is { IsLoaded: true };

        public override void Load()
        {
            if (Main.dedServ)
                return;
            _effect = Mod.Assets.Request<Effect>("Assets/Effects/WandererGuns");
            _noise = ModContent.Request<Texture2D>("SoADev/Assets/Textures/Vfx/SwampNoise");
        }

        public override void Unload()
        {
            _effect = null;
            _noise = null;
        }

        // Своё зерно у каждого места: метка у пушки и у ядра — одна и та же
        internal static float SeedOf(Vector2 at) => MathF.Abs(at.X * 0.0137f + at.Y * 0.0311f) % 1f;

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

        // Квадрат вокруг at
        private static void Quad(SpriteBatch sb, string pass, Vector2 at, float half)
        {
            Vector2 corner = VoidWanderer.Snap(at - new Vector2(half)), size = VoidWanderer.Snap(new Vector2(half * 2f));
            Vector2 screen = corner - Main.screenPosition;
            if (screen.X > Main.screenWidth || screen.Y > Main.screenHeight || screen.X + size.X < 0f || screen.Y + size.Y < 0f)
                return;
            _effect.Value.Parameters["uSize"]?.SetValue(size);
            _effect.Value.Parameters["uAt"]?.SetValue(VoidWanderer.Snap(at) - corner);
            _effect.Value.CurrentTechnique.Passes[pass].Apply();
            Texture2D quad = SoAVfx.Quad;
            sb.Draw(quad, screen, null, Color.White, 0f, Vector2.Zero, size / quad.Size(), SpriteEffects.None, 0f);
        }

        // Разрыв: age 0..1, radius — где ранит, px
        internal static void Blast(SpriteBatch sb, Vector2 at, float age, float radius)
        {
            if (age is < 0f or >= 1f)
                return;
            Set("uBlast", age, radius, SeedOf(at), SoAClientConfig.FlashScale);
            Quad(sb, "BlastPass", at, radius * 1.6f);
        }

        // Выстрел: at — срез дула, way — куда смотрит (единичный), length — длина струи, px
        internal static void Muzzle(SpriteBatch sb, Vector2 at, Vector2 way, float age, float length)
        {
            if (age is < 0f or >= 1f)
                return;
            Set("uShot", age, length, SeedOf(at), SoAClientConfig.FlashScale);
            _effect.Value.Parameters["uWay"]?.SetValue(way);
            Quad(sb, "MuzzlePass", at, length * 1.55f);
        }

        // Метка: near — 0..1, сколько прошло до удара
        internal static void Mark(SpriteBatch sb, Vector2 at, float radius, float near, float power)
        {
            if (power <= 0f)
                return;
            Set("uMark", radius, MathHelper.Clamp(near, 0f, 1f), MathF.Min(power, 1f), SeedOf(at));
            Quad(sb, "MarkPass", at, radius * 1.5f + 6f);
        }

        // ---------- ЗАСТАВКА ----------

        private static readonly string[] Passes = { "MarkPass", "MuzzlePass", "BlastPass" };
        private static int _warm;

        // Проходы собираются по одному за кадр и невидимо, пока пушки выезжают: первый выстрел не дёргает. Батч закрыт
        internal static void WarmUp(SpriteBatch sb)
        {
            if (!Ready || _warm >= Passes.Length)
                return;
            Open(sb);
            _effect.Value.Parameters["uFade"]?.SetValue(0f);
            Quad(sb, Passes[_warm++], Main.screenPosition + new Vector2(2f), 2f);
            sb.End();
        }
    }
}
