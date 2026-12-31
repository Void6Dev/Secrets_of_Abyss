using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;
using SoADev.Common.Players;

namespace SoADev.Content.Items.Armor
{
    // Детали костюма ныряльщика, которым тесно в ванильных листах брони: баллоны за спиной, ласты в гребке,
    // горящая лампа с лучом. Каждая живёт со своей частью комплекта и красится её краской.
    // Листы — в клетке героя 40×56 или в её полосе, поэтому встают по её углу
    internal static class DiverParts
    {
        public const int FrameWidth = 40, FrameHeight = 56;

        public static Asset<Texture2D> Load(string name) => ModContent.Request<Texture2D>("SoADev/Content/Items/Armor/" + name);

        public static bool Wears<T>(Player player, EquipType type) where T : ModItem
        {
            int slot = EquipLoader.GetEquipSlot(ModContent.GetInstance<T>().Mod, typeof(T).Name, type);
            return type switch
            {
                EquipType.Head => player.head == slot,
                EquipType.Body => player.body == slot,
                _ => player.legs == slot
            };
        }

        // top — с какой строки клетки начинается полоса высотой height
        public static Vector2 Corner(in PlayerDrawSet drawInfo, int top, int height)
        {
            Player player = drawInfo.drawPlayer;
            Vector2 corner = drawInfo.Position - Main.screenPosition + new Vector2((player.width - FrameWidth) / 2, player.height - FrameHeight + 4);
            corner.Y += player.gravDir > 0f ? top : FrameHeight - top - height;
            return corner.Floor();
        }

        // На шаге туловище приподнимается вместе с головой
        public static Vector2 Bob(in PlayerDrawSet drawInfo)
        {
            int frame = drawInfo.drawPlayer.bodyFrame.Y / FrameHeight;
            return frame is >= 7 and <= 9 or >= 14 and <= 16 ? new Vector2(0f, -2f * drawInfo.drawPlayer.gravDir) : Vector2.Zero;
        }
    }

    // Баллоны, вентиль и шланг к шлему
    public class DiverTankLayer : PlayerDrawLayer
    {
        private static Asset<Texture2D> _texture;

        public override void Load() => _texture = DiverParts.Load("DiverSuit_Tank");

        public override void Unload() => _texture = null;

        public override Position GetDefaultPosition() => new Between(PlayerDrawLayers.BackAcc, PlayerDrawLayers.HeadBack);

        public override bool GetDefaultVisibility(PlayerDrawSet drawInfo)
            => !drawInfo.headOnlyRender && !drawInfo.hideEntirePlayer && DiverParts.Wears<DiverSuit>(drawInfo.drawPlayer, EquipType.Body);

        protected override void Draw(ref PlayerDrawSet drawInfo)
        {
            Vector2 at = DiverParts.Corner(drawInfo, 0, DiverParts.FrameHeight) + DiverParts.Bob(drawInfo) + drawInfo.drawPlayer.bodyPosition;
            drawInfo.DrawDataCache.Add(new DrawData(_texture.Value, at + drawInfo.bodyVect, null, drawInfo.colorArmorBody,
                drawInfo.drawPlayer.bodyRotation, drawInfo.bodyVect, 1f, drawInfo.playerEffect) { shader = drawInfo.cBody });
        }
    }

    // Ноги в воде: вытянуты и бьют ластами попеременно. На дне и на суше рисует ванильный лист
    public class DiverLegsLayer : PlayerDrawLayer
    {
        private const int Frames = 8;
        private const int Top = 40;         // строка клетки, с которой начинается кадр

        private static Asset<Texture2D> _texture;

        public override void Load() => _texture = DiverParts.Load("DiverFins_Swim");

        public override void Unload() => _texture = null;

        internal static bool Draws(Player player) => !Main.gameMenu && !player.dead && player.GetModPlayer<DivingSuitPlayer>().Afloat
            && DiverParts.Wears<DiverFins>(player, EquipType.Legs);

        public override Position GetDefaultPosition() => new Between(PlayerDrawLayers.Skin, PlayerDrawLayers.Leggings);

        public override bool GetDefaultVisibility(PlayerDrawSet drawInfo)
            => !drawInfo.headOnlyRender && !drawInfo.hideEntirePlayer && Draws(drawInfo.drawPlayer);

        protected override void Draw(ref PlayerDrawSet drawInfo)
        {
            Texture2D texture = _texture.Value;
            int height = texture.Height / Frames;
            int frame = (int)(drawInfo.drawPlayer.GetModPlayer<DivingSuitPlayer>().Kick * Frames) % Frames;
            drawInfo.DrawDataCache.Add(new DrawData(texture, DiverParts.Corner(drawInfo, Top, height), new Rectangle(0, frame * height, texture.Width, height),
                drawInfo.colorArmorLegs, 0f, Vector2.Zero, 1f, drawInfo.playerEffect) { shader = drawInfo.cLegs });
        }
    }

    // Лампа и стекло светятся сами, от лампы идёт луч
    public class DiverLampLayer : PlayerDrawLayer
    {
        private const float BeamAlpha = 0.5f;
        private const float FullBeam = 176f;     // длина луча на рисунке

        private static readonly Color WarmBeam = new(255, 236, 178, 0), BerryBeam = new(150, 224, 255, 0), BerryGlow = new(150, 222, 255);

        private static Asset<Texture2D> _glow, _beam;

        public override void Load()
        {
            _glow = DiverParts.Load("DiverHelmet_Glow");
            _beam = DiverParts.Load("DiverHelmet_Beam");
        }

        public override void Unload() => _glow = _beam = null;

        public override Position GetDefaultPosition() => new AfterParent(PlayerDrawLayers.Head);

        public override bool GetDefaultVisibility(PlayerDrawSet drawInfo) => drawInfo.shadow == 0f && !drawInfo.hideEntirePlayer
            && !drawInfo.drawPlayer.dead && (HelmetOn(drawInfo.drawPlayer) || drawInfo.drawPlayer.GetModPlayer<DivingSuitPlayer>().Bright);

        private static bool HelmetOn(Player player) => DiverParts.Wears<DiverHelmet>(player, EquipType.Head);

        protected override void Draw(ref PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            var suit = player.GetModPlayer<DivingSuitPlayer>();
            float seen = 1f - player.immuneAlpha / 255f;
            if (HelmetOn(player))
            {
                Vector2 at = DiverParts.Corner(drawInfo, 0, DiverParts.FrameHeight) + DiverParts.Bob(drawInfo) + player.headPosition;
                drawInfo.DrawDataCache.Add(new DrawData(_glow.Value, at + drawInfo.headVect, null, (suit.Bright ? BerryGlow : Color.White) * seen, player.headRotation,
                    drawInfo.headVect, 1f, drawInfo.playerEffect));
            }
            if (drawInfo.headOnlyRender || Main.gameMenu || suit.BeamLength <= 0f)
                return;
            // В воде луч виден, на воздухе — нет; днём у поверхности его съедает свет
            float dark = 1f - Math.Clamp(Lighting.Brightness((int)(player.Center.X / 16f), (int)(player.Center.Y / 16f)) - 0.75f, 0f, 0.25f) * 2f;
            float strength = BeamAlpha * seen * dark * (player.wet ? 1f : 0.2f) * suit.LampShare;
            Texture2D beam = _beam.Value;
            // Под мотыльками луч ужимается целиком, а об стену обрезается
            float stretch = suit.BeamReachPx / FullBeam;
            int length = (int)Math.Min(beam.Width, beam.Width * suit.BeamLength / suit.BeamReachPx);
            drawInfo.DrawDataCache.Add(new DrawData(beam, suit.LampPoint + drawInfo.Position - player.position - Main.screenPosition,
                new Rectangle(0, 0, length, beam.Height), (suit.Bright ? BerryBeam : WarmBeam) * strength, suit.BeamAngle,
                new Vector2(0f, beam.Height * 0.5f), new Vector2(stretch, 1f), SpriteEffects.None) { ignorePlayerRotation = true });
        }
    }

    // Налобник (Headlamp) на голой голове. Под шлемом его место занимает лампа шлема
    public class HeadlampLayer : PlayerDrawLayer
    {
        private const string Path = "SoADev/Content/Items/Accessories/BlackForest/Headlamp_Worn";
        private static Asset<Texture2D> _texture, _glow;

        public override void Load() => (_texture, _glow) = (ModContent.Request<Texture2D>(Path), ModContent.Request<Texture2D>(Path + "_Glow"));

        public override void Unload() => _texture = _glow = null;

        public override Position GetDefaultPosition() => new AfterParent(PlayerDrawLayers.Head);

        public override bool GetDefaultVisibility(PlayerDrawSet drawInfo) => !drawInfo.hideEntirePlayer && !drawInfo.drawPlayer.dead
            && drawInfo.drawPlayer.GetModPlayer<DivingSuitPlayer>().ShowsHeadlamp && !DiverParts.Wears<DiverHelmet>(drawInfo.drawPlayer, EquipType.Head);

        protected override void Draw(ref PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            Vector2 at = DiverParts.Corner(drawInfo, 0, DiverParts.FrameHeight) + DiverParts.Bob(drawInfo) + player.headPosition + drawInfo.headVect;
            foreach ((Asset<Texture2D> sheet, Color color) in new[] { (_texture, drawInfo.colorArmorHead), (_glow, Color.White * (1f - player.immuneAlpha / 255f)) })
                drawInfo.DrawDataCache.Add(new DrawData(sheet.Value, at, null, color, player.headRotation, drawInfo.headVect, 1f, drawInfo.playerEffect));
        }
    }
}
