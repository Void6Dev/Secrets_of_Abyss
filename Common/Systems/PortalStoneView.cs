using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.Map;
using Terraria.ModLoader;
using Terraria.UI;
using SoADev.Common.Graphics;
using SoADev.Common.Players;
using SoADev.Common.Utils;
using SoADev.Content.Items.Tools;

namespace SoADev.Common.Systems
{
    // Порталы Портального камня в мире, позади игроков. Диск (StonePortal.png, 8 кадров) светится сам,
    // вокруг висят куски каменного кольца (StonePortalRing.png, строка на кусок, каждый на своём месте
    // холста) — их освещает мир. Куски слетаются, когда портал открывается, покачиваются и отскакивают,
    // когда из портала выходит игрок. Чужие порталы бледнее — пройти можно только в свой.
    // Поверх порталов рисуются разрывы телепорта (PortalRiftFx)
    public class PortalStoneView : ModSystem
    {
        private const string DiscPath = "SoADev/Assets/Textures/Vfx/StonePortal";
        private const string RingPath = "SoADev/Assets/Textures/Vfx/StonePortalRing";
        private const int FrameCount = 8;
        private const int FrameTicks = 6;
        private const int GatherStart = 10;        // куски слетаются, пока раскрывается разрыв
        private const int GatherTicks = 22;
        private const float GatherDistance = 34f;
        private const float KickDistance = 12f;
        private const int KickTicks = 40;
        private const float BobTicks = 48f;
        private const float HaloSize = 120f;
        private const float OthersOpacity = 0.4f;

        private static readonly Color HaloColor = new(150, 90, 255);

        // Куда отходит каждый кусок кольца, порядок — строки StonePortalRing.png
        private static readonly Vector2[] PieceDirections =
        {
            new(-0.71f, -0.7f), new(0.08f, -1f), new(0.76f, -0.65f), new(1f, 0.07f),
            new(0.7f, 0.71f), new(-0.73f, 0.69f), new(-1f, 0.09f),
        };

        private static Asset<Texture2D> disc;
        private static Asset<Texture2D> ring;

        public override void Unload() => disc = ring = null;

        public override void PostDrawTiles()
        {
            if (Main.dedServ || Main.gameMenu)
                return;

            bool began = false;
            foreach (Player player in Main.ActivePlayers)
            {
                var portal = player.GetModPlayer<PortalStonePlayer>();
                if (!portal.PortalHere)
                    continue;
                Vector2 center = portal.PortalCenter - Main.screenPosition;
                if (center.X < -HaloSize || center.Y < -HaloSize
                    || center.X > Main.screenWidth + HaloSize || center.Y > Main.screenHeight + HaloSize)
                    continue;

                if (!began)
                {
                    Main.spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                        DepthStencilState.None, Main.Rasterizer, null, Main.GameViewMatrix.TransformationMatrix);
                    began = true;
                }
                DrawPortal(portal, player.whoAmI == Main.myPlayer ? 1f : OthersOpacity);
            }
            if (began)
                Main.spriteBatch.End();
            PortalRiftFx.Draw(Main.spriteBatch);
        }

        private static void DrawPortal(PortalStonePlayer portal, float opacity)
        {
            disc ??= ModContent.Request<Texture2D>(DiscPath, AssetRequestMode.ImmediateLoad);
            ring ??= ModContent.Request<Texture2D>(RingPath, AssetRequestMode.ImmediateLoad);
            SpriteBatch sb = Main.spriteBatch;
            int age = portal.PortalAge;
            // Мир стоит на сетке 2 px, портал тоже
            Vector2 center = (portal.PortalCenter / 2f).Floor() * 2f - Main.screenPosition;

            // Пока разрыв раскрывается, воронку рисует он сам
            if (age >= PortalRiftFx.FullTicks)
            {
                float pulse = 0.85f + 0.15f * MathF.Sin(age * 0.05f);
                Texture2D soft = SoAVfx.SoftGlow;
                sb.Draw(soft, center, null, SoAVfx.Additive(HaloColor) * (0.25f * pulse * opacity),
                    0f, soft.Size() / 2f, HaloSize / soft.Width, SpriteEffects.None, 0f);
                Rectangle frame = disc.Value.Frame(1, FrameCount, 0, age / FrameTicks % FrameCount);
                sb.Draw(disc.Value, center, frame, Color.White * opacity, 0f, frame.Size() / 2f, 1f, SpriteEffects.None, 0f);
            }

            float gather = MathHelper.Clamp((age - GatherStart) / (float)GatherTicks, 0f, 1f);
            if (gather <= 0f)
                return;
            float push = GatherDistance * (1f - SoAEasing.BackOut(gather)) + Kick(portal.KickAge);
            Color light = Lighting.GetColor(portal.PortalCenter.ToTileCoordinates()) * (opacity * Math.Min(1f, gather * 2.5f));
            for (int i = 0; i < PieceDirections.Length; i++)
            {
                float bob = 1f + MathF.Sin(MathHelper.TwoPi * (age / BobTicks + i * 3f / FrameCount));
                Vector2 offset = PieceDirections[i] * ((push + bob) / 2f);
                offset = new Vector2(MathF.Round(offset.X), MathF.Round(offset.Y)) * 2f;
                Rectangle piece = ring.Value.Frame(1, PieceDirections.Length, 0, i);
                sb.Draw(ring.Value, center + offset, piece, light, 0f, piece.Size() / 2f, 1f, SpriteEffects.None, 0f);
            }
        }

        // Отскок кусков, когда из портала вышли: наружу и пружиной на место
        private static float Kick(int age)
        {
            if (age >= KickTicks)
                return 0f;
            return KickDistance * MathF.Exp(-age / 9f) * MathF.Cos(age * 0.3f);
        }
    }

    // Свой портал на карте. С камнем в любом хранилище нажатие переносит к нему,
    // как нажатие на союзника; без камня и пока он перезаряжается значок серый
    public class PortalStoneMapLayer : ModMapLayer
    {
        private const float HoverScale = 1.5f;

        public override void Draw(ref MapOverlayDrawContext context, ref string text)
        {
            Player player = Main.LocalPlayer;
            var portal = player.GetModPlayer<PortalStonePlayer>();
            if (!portal.PortalHere)
                return;

            int stone = ModContent.ItemType<PortalStone>();
            bool ready = !player.dead && portal.TeleportReady && PortalStone.HasStone(player);
            Main.instance.LoadItem(stone);
            var frame = new SpriteFrame(1, PortalStone.FrameCount) { PaddingX = 0, PaddingY = 0 };
            bool hovered = context.Draw(TextureAssets.Item[stone].Value, portal.PortalCenter / 16f,
                ready ? Color.White : Color.Gray * 0.5f, frame, 1f, ready ? HoverScale : 1f, Alignment.Center).IsMouseOver;
            if (!hovered)
                return;

            text = Lang.GetItemNameValue(stone);
            if (!portal.TeleportReady)
                text += "\n" + PortalStone.TeleportCooldownText(portal.TeleportCooldown);
            if (!Main.mapFullscreen || !ready)
                return;
            Main.cancelWormHole = true;
            if (!Main.mouseLeft || !Main.mouseLeftRelease
                || !PlayerLoader.CanUseItem(player, ContentSamples.ItemsByType[stone]))
                return;
            Main.mouseLeftRelease = false;
            Main.mapFullscreen = false;
            PlayerInput.LockGamepadButtons("MouseLeft");
            SoundEngine.PlaySound(SoundID.MenuClose);
            portal.ReturnToPortal();
        }
    }
}
