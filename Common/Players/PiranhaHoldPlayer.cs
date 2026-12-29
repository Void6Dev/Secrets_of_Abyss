using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Systems.JungleLake;

namespace SoADev.Common.Players
{
    // Игрок, в которого вцепилась болотная пиранья: рыба висит мёртвым грузом, не даёт
    // улететь, в воде тянет ко дну. На берегу она не просто грызёт, а тащит в озеро: всё время
    // пятится к воде, а раз в несколько секунд бьётся всем телом — рывок к воде с подскоком
    // (через кочку и бортик). Над водой, на мостках, тянет вниз — сквозь доски.
    // Флаг и рывки ставит сама рыба каждый тик, движение считает клиент владельца
    public class PiranhaHoldPlayer : ModPlayer
    {
        private const float RunSpeed = 0.55f;
        private const float Jump = 0.6f;
        private const float WaterPull = 0.2f;
        private const float WaterMaxSink = 4f;
        private const float AirWeight = 0.12f;
        private const float ShorePull = 0.1f;
        private const float YankSpeed = 5.5f;
        private const float YankHop = 3f;
        private const float YankSink = 6f;              // над водой рывок — вниз
        private const int ShoreInset = 3;               // с краю чаши воды может не оказаться

        private int _holdTicks;
        private bool _yank;

        public bool Held => _holdTicks > 0;

        public void Hold(bool yank = false)
        {
            _holdTicks = 2;
            _yank |= yank;
        }

        private bool Mine => Held && Player.whoAmI == Main.myPlayer;

        // Куда отсюда к воде озера: -1 / 1 по X, 0 — уже над водой (или озера нет)
        public static int ToWater(Vector2 at)
        {
            if (!JungleLakeWorldData.Exists)
                return 0;
            float left = (JungleLakeWorldData.LeftX + ShoreInset) * 16f;
            float right = Math.Max(left, (JungleLakeWorldData.RightX - ShoreInset) * 16f);
            return at.X < left ? 1 : at.X > right ? -1 : 0;
        }

        public override void PostUpdateRunSpeeds()
        {
            if (!Mine)
                return;

            Player.maxRunSpeed *= RunSpeed;
            Player.accRunSpeed *= RunSpeed;
            Player.jumpSpeed *= Jump;
            Player.wingTime = 0f;
            Player.rocketTime = 0;
        }

        // Над водой рыба тянет сквозь мостки: платформы под ногами не держат
        public override void SetControls()
        {
            if (Mine && !Player.wet && ToWater(Player.Center) == 0)
                Player.controlDown = true;
        }

        public override void PreUpdateMovement()
        {
            if (!Mine)
                return;

            bool yank = _yank;
            _yank = false;

            if (Player.wet)
            {
                Player.velocity.Y = Math.Min(Player.velocity.Y + WaterPull, WaterMaxSink);
                return;
            }

            Player.velocity.Y += AirWeight;
            int toWater = ToWater(Player.Center);
            if (toWater != 0)
                Player.velocity.X += toWater * ShorePull;

            if (!yank)
                return;

            if (toWater == 0)
            {
                Player.velocity.Y = Math.Max(Player.velocity.Y, YankSink);
                return;
            }

            Player.velocity.X = toWater * Math.Max(YankSpeed, toWater * Player.velocity.X);
            if (Player.velocity.Y == 0f)
                Player.velocity.Y = -YankHop;
        }

        public override void PostUpdate()
        {
            if (_holdTicks > 0)
                _holdTicks--;
            else
                _yank = false;
        }
    }
}
