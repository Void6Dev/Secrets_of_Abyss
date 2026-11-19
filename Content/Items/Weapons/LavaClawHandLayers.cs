using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;
using SoA.Common.Graphics;
using SoA.Content.Projectiles;

namespace SoA.Content.Items.Weapons
{
    // Маленькие когти на обеих кистях, пока оружие в руке. Рука, которая прямо сейчас бьёт,
    // рисуется самим ударом (LavaClawSlash), здесь — стойка и свободная рука
    public abstract class LavaClawHandLayer : PlayerDrawLayer
    {
        public const float ClawScale = 0.43f;     // при таком размере большой спрайт совпадает с маленьким
        private const float WristTilt = 0.4f;     // кисть чуть задрана относительно предплечья
        private const float FlareEnd = 0.12f;     // ниже этого большой коготь сменяется маленьким

        protected abstract bool FrontHand { get; } 

        public override bool GetDefaultVisibility(PlayerDrawSet drawInfo)
            => drawInfo.shadow == 0f && !Main.gameMenu && !drawInfo.drawPlayer.dead
                && drawInfo.drawPlayer.HeldItem.type == ModContent.ItemType<ClawsOfLavaShadow>();

        protected override void Draw(ref PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            LavaClawsPlayer claws = player.GetModPlayer<LavaClawsPlayer>();
            if (claws.IsHandBusy(FrontHand))
                return;

            Player.CompositeArmData arm = FrontHand ? player.compositeFrontArm : player.compositeBackArm;
            if (!arm.enabled)
                return;

            Vector2 hand = FrontHand
                ? player.GetFrontHandPosition(arm.stretch, arm.rotation)
                : player.GetBackHandPosition(arm.stretch, arm.rotation);
            hand += drawInfo.Position - player.position;
            if (!FrontHand)
                hand.Y += drawInfo.torsoOffset;   // слой Skin вне TorsoGroup: сдвиг корпуса сам не прибавится

            float angle = arm.rotation + MathHelper.PiOver2 - player.direction * WristTilt;
            Vector2 position = hand - Main.screenPosition;
            float flare = claws.HandFlare(FrontHand);

            // Сразу после удара большой коготь ещё опадает, потом его сменяет маленький
            Texture2D frame, hot;
            float rotation;
            Vector2 origin, scale;
            SpriteEffects effects;
            if (flare > FlareEnd)
            {
                frame = LavaClawSprites.Current;
                hot = LavaClawSprites.HotMask;
                LavaClawFx.ClawPlacement(frame, angle, player.direction, out rotation, out origin, out effects);
                scale = new Vector2(ClawScale * (1f + flare));
            }
            else
            {
                frame = LavaClawSprites.HeldCurrent;
                hot = LavaClawSprites.HeldHotMask;
                LavaClawFx.HeldClawPlacement(frame, angle, player.direction, out rotation, out origin, out effects);
                scale = Vector2.One;
                position = SoAVfx.OnPlayerGrid(position, drawInfo.Position);
            }
            SoAVfx.AddPlayerDraw(ref drawInfo, frame, position, Color.White, rotation, origin, scale, effects);

            // Расплав пульсирует сам по себе: когти светятся и в темноте
            float pulse = 0.14f + 0.08f * MathF.Sin(Main.GlobalTimeWrappedHourly * 3.1f + (FrontHand ? 0f : 1.4f));
            SoAVfx.AddPlayerDraw(ref drawInfo, hot, position, SoAVfx.Additive(LavaClawFx.Gold) * pulse,
                rotation, origin, scale, effects);
        }
    }

    public class LavaClawFrontHand : LavaClawHandLayer
    {
        protected override bool FrontHand => true;
        public override Position GetDefaultPosition() => new AfterParent(PlayerDrawLayers.ArmOverItem);
    }

    public class LavaClawBackHand : LavaClawHandLayer
    {
        protected override bool FrontHand => false;

        // Дальняя рука — за телом и за ногами: Skin рисует их первым из слоёв персонажа
        public override Position GetDefaultPosition() => new BeforeParent(PlayerDrawLayers.Skin);
    }
}
