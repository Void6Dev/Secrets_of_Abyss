using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ObjectData;

namespace SoADev.Content.Tiles.Furniture
{
    // На бочку, стоящую на стыке двух других (верх пирамиды), ничего не ставится — кроме
    // свиньи-копилки и самих бочек, дубовой и с вином: пирамиду можно растить дальше
    // (решение пользователя, 2026-11-30). Верх дубовой бочки — стол, и ванильная
    // проверка опоры смотрит только на тип тайла, поэтому запрет — обёртка над TileObject.CanPlace:
    // через неё идут и предпросмотр (подсвечивается красным), и установка рукой, и WorldGen.PlaceObject
    public class CaskPlacementRules : ModSystem
    {
        public override void Load() => On_TileObject.CanPlace += CanPlace;

        private static bool CanPlace(On_TileObject.orig_CanPlace orig, int x, int y, int type, int style, int dir,
            out TileObject objectData, bool onlyCheck, int? forcedRandom, bool checkStay)
        {
            bool ok = orig(x, y, type, style, dir, out objectData, onlyCheck, forcedRandom, checkStay);
            // checkStay — проверка уже стоящего объекта: построенное раньше не сносим
            if (!ok || checkStay || Allowed(type))
                return ok;

            TileObjectData data = TileObjectData.GetTileData(type, objectData.style, objectData.alternate);
            if (data == null || data.AnchorBottom.tileCount == 0)
                return ok; // висит или ни на что не опирается

            int below = objectData.yCoord + data.Height;
            for (int k = 0; k < data.AnchorBottom.tileCount; k++)
            {
                int i = objectData.xCoord + data.AnchorBottom.checkStart + k;
                if (CaskTiles.IsBetween(i, below))
                    return false;
            }
            return ok;
        }

        private static bool Allowed(int type) => type == TileID.PiggyBank
            || type == ModContent.TileType<OakCask_tile>() || type == ModContent.TileType<WineCask_tile>();
    }
}
