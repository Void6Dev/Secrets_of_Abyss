using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Utils;

namespace SoADev.Content.Projectiles
{
    // Причальное кольцо с обрывком верёвки на обруче сваи: двойной маятник, раскачивается от движения самой сваи.
    // На спрайте предмета кольцо нарисовано, в руке и в земле его рисует этот класс поверх DeadweightHeld.
    // Только вид, у каждого клиента свой
    internal sealed class DeadweightTackle
    {
        // Скоба на обруче, точка спрайта 96×96
        public static readonly Vector2 HookPixel = new(73f, 53f);

        private const float RingLength = 12f, RopeLength = 20f;
        private const float Gravity = 0.5f, WetGravity = 0.12f;
        private const float RingDrag = 0.95f, RopeDrag = 0.93f, WetDrag = 0.86f;
        private const float JumpPx = 160f;              // телепорт: не тянем кольцо через полмира
        private const int Passes = 3;

        private static readonly Vector2 RingPivot = new(7f, 3f), RopePivot = new(6f, 4f);
        private static Asset<Texture2D> _ringTexture, _ropeTexture;

        private Vector2 _hook, _ring, _ringPast, _rope, _ropePast;
        private bool _hung;

        // Раз в тик. onGround — кольцо и верёвка ложатся на землю, а не уходят в неё
        public void Step(Vector2 hook, float scale, bool onGround)
        {
            if (!_hung || Vector2.DistanceSquared(hook, _hook) > JumpPx * JumpPx)
            {
                _ring = _ringPast = hook + new Vector2(0f, RingLength * scale);
                _rope = _ropePast = _ring + new Vector2(0f, RopeLength * scale);
                _hung = true;
            }
            _hook = hook;
            Move(ref _ring, ref _ringPast, RingDrag);
            Move(ref _rope, ref _ropePast, RopeDrag);
            for (int pass = 0; pass < Passes; pass++)
            {
                if (onGround)
                {
                    LieOnGround(ref _ring);
                    LieOnGround(ref _rope);
                }
                _ring = Tether(_hook, _ring, RingLength * scale);
                _rope = Tether(_ring, _rope, RopeLength * scale);
            }
        }

        public void Push(Vector2 velocity)
        {
            _ringPast -= velocity;
            _ropePast -= velocity * 0.6f;
        }

        public void Draw(Color light, float scale, Vector2 offset)
        {
            if (!_hung)
                return;
            _ringTexture ??= ModContent.Request<Texture2D>("SoADev/Content/Projectiles/Deadweight/DeadweightRing", AssetRequestMode.ImmediateLoad);
            _ropeTexture ??= ModContent.Request<Texture2D>("SoADev/Content/Projectiles/Deadweight/DeadweightRope", AssetRequestMode.ImmediateLoad);
            Vector2 shift = offset - Main.screenPosition;
            Main.EntitySpriteDraw(_ringTexture.Value, _hook + shift, null, light, Hang(_hook, _ring), RingPivot, scale, SpriteEffects.None);
            Main.EntitySpriteDraw(_ropeTexture.Value, _ring + shift, null, light, Hang(_ring, _rope), RopePivot, scale, SpriteEffects.None);
        }

        private static float Hang(Vector2 from, Vector2 to) => (to - from).ToRotation() - MathHelper.PiOver2;

        private static void Move(ref Vector2 point, ref Vector2 past, float drag)
        {
            bool wet = SoACombat.IsUnderLiquidSurface(point);
            Vector2 velocity = (point - past) * (wet ? WetDrag : drag);
            past = point;
            point += velocity + new Vector2(0f, wet ? WetGravity : Gravity);
        }

        private static Vector2 Tether(Vector2 from, Vector2 to, float length)
        {
            Vector2 link = to - from;
            float now = link.Length();
            return now > 0.01f ? from + link * (length / now) : from + new Vector2(0f, length);
        }

        // Точка ушла в верхний блок земли — кладём на его верх. Глубже не трогаем: там свая машет сквозь стену
        private static void LieOnGround(ref Vector2 point)
        {
            Point tile = point.ToTileCoordinates();
            if (WorldGen.InWorld(tile.X, tile.Y, 2) && WorldGen.SolidTile(tile.X, tile.Y) && !WorldGen.SolidTile(tile.X, tile.Y - 1))
                point.Y = Math.Min(point.Y, tile.Y * 16f - 1f);
        }
    }
}
