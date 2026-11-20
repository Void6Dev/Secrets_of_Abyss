using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.Enums;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ObjectData;
using SoA.Content.Items.Placeables;

namespace SoA.Content.Tiles.Lighthouse
{
    // Лампа маяка 2x2, ставится на пол или вешается под потолок. Сама только светит
    // и хранит состояние (LighthouseLampEntity); луч рисует LighthouseBeamRenderer,
    // поворачивают его маячной цепью, соединённой с лампой проводом.
    // ПКМ по лампе или сигнал по проводу — зажечь или погасить.
    public class LighthouseLamp_tile : ModTile
    {
        private static readonly Vector3 LampLight = new(1.15f, 0.95f, 0.6f);

        public override void SetStaticDefaults()
        {
            Main.tileFrameImportant[Type] = true;
            Main.tileLighted[Type] = true;
            Main.tileNoAttach[Type] = true;
            Main.tileLavaDeath[Type] = true;
            TileID.Sets.HasOutlines[Type] = false;
            TileID.Sets.DisableSmartCursor[Type] = true;

            TileObjectData.newTile.CopyFrom(TileObjectData.Style2x2);
            TileObjectData.newTile.CoordinateHeights = new[] { 16, 16 };
            TileObjectData.newTile.LavaDeath = true;
            TileObjectData.newTile.WaterPlacement = LiquidPlacement.Allowed;
            TileObjectData.newTile.HookPostPlaceMyPlayer =
                ModContent.GetInstance<LighthouseLampEntity>().Generic_HookPostPlaceMyPlayer;

            // Вторая установка — под потолок. Стиль тот же, поэтому кадры те же:
            // сущность и поиск лампы по тайлам не знают, на чём она висит
            TileObjectData.newAlternate.CopyFrom(TileObjectData.newTile);
            TileObjectData.newAlternate.Origin = new Point16(0, 0);
            TileObjectData.newAlternate.AnchorBottom = AnchorData.Empty;
            TileObjectData.newAlternate.AnchorTop = new AnchorData(
                AnchorType.SolidTile | AnchorType.SolidBottom, TileObjectData.newTile.Width, 0);
            TileObjectData.addAlternate(0);

            TileObjectData.addTile(Type);

            DustType = DustID.Glass;
            AddMapEntry(new Color(255, 225, 150), CreateMapEntryName());
        }

        public override void KillMultiTile(int i, int j, int frameX, int frameY)
            => ModContent.GetInstance<LighthouseLampEntity>().Kill(i, j);

        public override void ModifyLight(int i, int j, ref float r, ref float g, ref float b)
        {
            if (!LighthouseLampEntity.TryGetAt(i, j, out LighthouseLampEntity lamp) || !lamp.Lit)
                return;

            r = LampLight.X;
            g = LampLight.Y;
            b = LampLight.Z;
        }

        // Лист 36x72: сверху погашенная лампа, снизу горящая.
        // Меняется только отрисовка, кадры в мире остаются верхними — по ним ищется сущность
        public override void AnimateIndividualTile(int type, int i, int j, ref int frameXOffset, ref int frameYOffset)
        {
            if (LighthouseLampEntity.TryGetAt(i, j, out LighthouseLampEntity lamp) && lamp.Lit)
                frameYOffset = 36;
        }

        public override void MouseOver(int i, int j)
        {
            Player player = Main.LocalPlayer;
            player.noThrow = 2;
            player.cursorItemIconEnabled = true;
            player.cursorItemIconID = ModContent.ItemType<LighthouseLamp>();
        }

        public override bool RightClick(int i, int j)
        {
            if (!LighthouseLampEntity.TryGetAt(i, j, out LighthouseLampEntity lamp))
                return false;

            lamp.Lit = !lamp.Lit;
            lamp.SendState();
            SoundEngine.PlaySound(SoundID.MenuTick, lamp.Center);
            return true;
        }

        // Сигнал по проводу зажигает или гасит, как ванильные лампы.
        // Проводка считается на сервере (или в одиночной), оттуда состояние и раздаётся
        public override void HitWire(int i, int j)
        {
            if (!LighthouseLampEntity.TryGetAt(i, j, out LighthouseLampEntity lamp))
                return;

            // Один сигнал — одно переключение, даже если провод задел несколько ячеек
            for (int x = lamp.Position.X; x < lamp.Position.X + LighthouseLampEntity.SizeInTiles; x++)
                for (int y = lamp.Position.Y; y < lamp.Position.Y + LighthouseLampEntity.SizeInTiles; y++)
                    Wiring.SkipWire(x, y);

            lamp.Lit = !lamp.Lit;
            if (Main.netMode == NetmodeID.Server)
                NetMessage.SendData(MessageID.TileEntitySharing, -1, -1, null, lamp.ID, lamp.Position.X, lamp.Position.Y);
        }
    }
}
