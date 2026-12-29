using System;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Systems;

namespace SoADev.Common.Players
{
    // Болотная вода у деревни вязкая (SwampWater): разгон и ход вдвое тяжелее, без ввода тело
    // быстро встаёт, прыжок из воды ниже, тонет медленно и всплывает с усилием — как
    // ослабленный мёд. Только у владельца: движение считает его клиент
    public class SwampWaterPlayer : ModPlayer
    {
        private const float RunSpeed = 0.6f;           // доли ванильных значений в воде
        private const float RunAcceleration = 0.5f;
        private const float RunSlowdown = 1.6f;        // без ввода вязнет быстрее, чем в воде
        private const float Jump = 0.75f;
        private const float Gravity = 0.7f;
        private const float MaxSink = 3f;              // как в мёде; в воде ванильно 5
        private const float RiseDrag = 0.96f;

        private bool InSwampWater => Player.whoAmI == Main.myPlayer && Player.wet && !Player.lavaWet && !Player.honeyWet
            && !Player.shimmerWet && !Player.ignoreWater && !Player.merman && Player.mount?.Active != true
            && SwampWater.Contains(Player.Center);

        public override void PostUpdateRunSpeeds()
        {
            if (!InSwampWater)
                return;

            Player.maxRunSpeed *= RunSpeed;
            Player.accRunSpeed *= RunSpeed;
            Player.runAcceleration *= RunAcceleration;
            Player.runSlowdown *= RunSlowdown;
            Player.jumpSpeed *= Jump;               // статика, но ванилла сбрасывает её каждому игроку
            Player.gravity *= Gravity;
            Player.maxFallSpeed = Math.Min(Player.maxFallSpeed, MaxSink);
        }

        public override void PreUpdateMovement()
        {
            if (InSwampWater && Player.velocity.Y < 0f)
                Player.velocity.Y *= RiseDrag;
        }
    }
}
