using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.Map;
using Terraria.ModLoader;
using Terraria.ObjectData;
using SoADev.Content.Biomes;
using SoADev.Content.Items.Placeables;
using SoADev.Content.NPCs.Town;

namespace SoADev.Content.Tiles.Lighthouse
{
    // Пилон Ничьего берега: работает только в самом биоме, жителей нужно двое, как ванильным.
    // Смотрительница маяка считается за двоих (LighthouseKeeperSystem), поэтому у маяка хватает её одной
    public class NobodysShorePylon_tile : ModPylon
    {
        // Ровно 8: кадр берётся из счётчика ванильных пилонов, рассчитанного на 8 кадров
        private const int CrystalFrames = 8;

        private static readonly Vector3 PylonLight = new(0.85f, 0.7f, 0.65f);
        private static readonly Color CrystalDustColor = new(255, 205, 130);
        private static readonly Vector2 CrystalOffset = new(0f, -12f);

        // Смотрительница одна и счастья у неё нет (NoTownNPCHappiness), поэтому ей довольной быть не нужно
        private static readonly Condition KeeperOrHappySeller = new("Mods.SoADev.Conditions.KeeperOrHappySeller",
            () => Main.LocalPlayer.TalkNPC?.type == ModContent.NPCType<LighthouseKeeper>()
                || Condition.HappyEnoughToSellPylons.IsMet());

        private static readonly Condition InNobodysShore = new("Mods.SoADev.Conditions.InNobodysShore",
            () => Main.LocalPlayer.InModBiome<NobodysShoreBiome>());

        private Asset<Texture2D> _crystal;
        private Asset<Texture2D> _crystalHighlight;
        private Asset<Texture2D> _mapIcon;

        public override void Load()
        {
            _crystal = ModContent.Request<Texture2D>(Texture + "_Crystal");
            _crystalHighlight = ModContent.Request<Texture2D>(Texture + "_CrystalHighlight");
            _mapIcon = ModContent.Request<Texture2D>(Texture + "_MapIcon");
        }

        public override void SetStaticDefaults()
        {
            Main.tileLighted[Type] = true;
            Main.tileFrameImportant[Type] = true;
            TileID.Sets.InteractibleByNPCs[Type] = true;
            TileID.Sets.PreventsSandfall[Type] = true;
            TileID.Sets.AvoidedByMeteorLanding[Type] = true;
            AddToArray(ref TileID.Sets.CountsAsPylon);

            NobodysShorePylonEntity entity = ModContent.GetInstance<NobodysShorePylonEntity>();
            TileObjectData.newTile.CopyFrom(TileObjectData.Style3x4);
            TileObjectData.newTile.LavaDeath = false;
            TileObjectData.newTile.DrawYOffset = 2;
            TileObjectData.newTile.StyleHorizontal = true;
            TileObjectData.newTile.HookCheckIfCanPlace = new PlacementHook(entity.PlacementPreviewHook_CheckIfCanPlace, 1, 0, true);
            TileObjectData.newTile.HookPostPlaceMyPlayer = new PlacementHook(entity.Hook_AfterPlacement, -1, 0, false);
            TileObjectData.addTile(Type);

            DustType = DustID.Stone;
            AddMapEntry(new Color(234, 148, 48), CreateMapEntryName());
        }

        // Запись попадает в лавки всех жителей: смотрительнице хватает условий места, остальным нужно и счастье
        public override NPCShop.Entry GetNPCShopEntry()
            => new(ModContent.ItemType<NobodysShorePylon>(), KeeperOrHappySeller,
                Condition.AnotherTownNPCNearby, Condition.NotInEvilBiome, InNobodysShore);

        public override bool ValidTeleportCheck_BiomeRequirements(TeleportPylonInfo pylonInfo, SceneMetrics sceneData)
            => NobodysShoreBiome.IsInBiome(pylonInfo.PositionInTiles.X, pylonInfo.PositionInTiles.Y,
                sceneData.GetTileCount((ushort)ModContent.TileType<Nature.Tidesand_tile>())
                + Nature.ZoneStones.All.Sum(stone => sceneData.GetTileCount((ushort)stone)));

        public override void KillMultiTile(int i, int j, int frameX, int frameY)
            => ModContent.GetInstance<NobodysShorePylonEntity>().Kill(i, j);

        public override void MouseOver(int i, int j)
        {
            Main.LocalPlayer.cursorItemIconEnabled = true;
            Main.LocalPlayer.cursorItemIconID = ModContent.ItemType<NobodysShorePylon>();
        }

        public override void ModifyLight(int i, int j, ref float r, ref float g, ref float b)
            => (r, g, b) = (PylonLight.X, PylonLight.Y, PylonLight.Z);

        public override void SpecialDraw(int i, int j, SpriteBatch spriteBatch)
            => DefaultDrawPylonCrystal(spriteBatch, i, j, _crystal, _crystalHighlight, CrystalOffset,
                Color.White * 0.1f, CrystalDustColor, 4, CrystalFrames);

        public override void DrawMapIcon(ref MapOverlayDrawContext context, ref string mouseOverText, TeleportPylonInfo pylonInfo,
            bool isNearPylon, Color drawColor, float deselectedScale, float selectedScale)
        {
            Vector2 center = pylonInfo.PositionInTiles.ToVector2() + new Vector2(1.5f, 2f);
            bool hovered = DefaultDrawMapIcon(ref context, _mapIcon, center, drawColor, deselectedScale, selectedScale);
            DefaultMapClickHandle(hovered, pylonInfo, ModContent.GetInstance<NobodysShorePylon>().DisplayName.Key, ref mouseOverText);
        }
    }
}
