using Terraria;
using Terraria.DataStructures;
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
        // Ванильная проверка пишет в общий TileObject.objectPreview. Хардмод перестраивает мир фоновым потоком и на каждом
        // чужом многотайле зовёт её же, пока главный поток рисует предпросмотр в руке: потоки портили друг другу размер, проверка
        // падала, и полоса порчи обрывалась на середине. Поэтому проверки идут по одной, а фоновая предпросмотр не трогает
        private static readonly object _checkLock = new();

        public override void Load() => On_TileObject.CanPlace += CanPlace;

        private static bool CanPlace(On_TileObject.orig_CanPlace orig, int x, int y, int type, int style, int dir,
            out TileObject objectData, bool onlyCheck, int? forcedRandom, bool checkStay)
        {
            bool preview = onlyCheck && Program.IsMainThread;
            bool ok;
            lock (_checkLock)
                ok = orig(x, y, type, style, dir, out objectData, preview, forcedRandom, checkStay);
            // checkStay — проверка уже стоящего объекта: построенное раньше не сносим
            if (!ok || checkStay || Allowed(type))
                return ok;

            // Предпросмотр objectData не заполняет: место и стиль лежат в самом предпросмотре
            TileObjectPreviewData shown = TileObject.objectPreview;
            int left = preview ? shown.Coordinates.X + shown.ObjectStart.X : objectData.xCoord;
            int top = preview ? shown.Coordinates.Y + shown.ObjectStart.Y : objectData.yCoord;
            TileObjectData data = preview
                ? TileObjectData.GetTileData(type, shown.Style, shown.Alternate)
                : TileObjectData.GetTileData(type, objectData.style, objectData.alternate);
            if (data == null || data.AnchorBottom.tileCount == 0)
                return ok; // висит или ни на что не опирается

            int below = top + data.Height;
            for (int k = 0; k < data.AnchorBottom.tileCount; k++)
            {
                if (!CaskTiles.IsBetween(left + data.AnchorBottom.checkStart + k, below))
                    continue;
                if (preview)
                    shown.AllInvalid();
                return false;
            }
            return ok;
        }

        private static bool Allowed(int type) => type == TileID.PiggyBank
            || type == ModContent.TileType<OakCask_tile>() || type == ModContent.TileType<WineCask_tile>();
    }
}
