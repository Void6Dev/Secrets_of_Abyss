using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;

namespace SoADev.Common.Systems.Fishing
{
    // Рыба на крючке как тело: плывёт к месту, куда её тянет ход, с разгоном и заносом, рывок
    // удочки её дёргает. Хвост бьёт тем чаще, чем быстрее она идёт
    public class HookedFish
    {
        // Брюхо лавовой рыбы — остывающий уголь
        private static readonly Color MoltenBelly = new(255, 186, 132);

        private const float TurnSpeed = 0.16f;
        private const float MaxTilt = 0.7f;
        private const int FlashTicks = 5;

        public Vector2 Position;
        public Vector2 Velocity;
        public float Facing = 1f;
        public float Tilt;
        public float Beat;

        private int _flash;

        public void Place(Vector2 at, int facing)
        {
            Position = at;
            Velocity = Vector2.Zero;
            Facing = facing;
            Tilt = 0f;
        }

        public void Kick(Vector2 push, bool flash)
        {
            Velocity += push;
            if (flash)
                _flash = FlashTicks;
        }

        // pull — жёсткость, с которой тело идёт к цели; diveTilt — уклон носом вниз сверх хода
        public void Swim(Vector2 target, int heading, float pull, float drag, float diveTilt, float beats)
        {
            Velocity = (Velocity + (target - Position) * pull) * drag;
            Position += Velocity;
            Facing = MathHelper.Clamp(Facing + Math.Sign(heading - Facing) * TurnSpeed, -1f, 1f);
            float nose = MathHelper.Clamp(Velocity.Y * 0.12f + diveTilt, -MaxTilt, MaxTilt);
            Tilt += (nose - Tilt) * 0.2f;
            Beat += beats + 0.05f * Velocity.Length();
            if (_flash > 0)
                _flash--;
        }

        public Vector2 Mouth(int length) => Position + new Vector2(length * 0.46f * Facing, Tilt * length * 0.46f);

        public void Draw(SpriteBatch sb, Vector2 origin, FishTier tier, bool tired, bool molten, Color color, FishingArt.Round? glass = null)
        {
            Rectangle frame = FishingArt.FishFrame(tier, tired, molten);
            if (_flash > 0 && !tired)
                frame.Y = FishingArt.FishFrame(tier, true, molten).Y;
            if (molten && tired)
                color = color.MultiplyRGB(MoltenBelly);
            float sway = tired ? 1.5f : 3f + frame.Width * 0.03f;
            FishingArt.DrawFish(sb, FishingArt.Shadows, frame, origin + Position, Facing, Tilt, Beat, sway, color, tired, glass);
        }
    }
}
