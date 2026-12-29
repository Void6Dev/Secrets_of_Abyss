using System;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Utils;

namespace SoADev.Common.Systems.JungleLake
{
    // Деревня на озере — одна авторская постройка, Assets/Structures/village.str: дома, дерево,
    // само озеро с берегами и дном. Обмеры снимаются с файла, поэтому деревню можно перестроить
    // в игре и сохранить жезлом структур, не трогая код
    public sealed class VillageBlueprint
    {
        public const string StructureName = "village";

        public readonly StructureData Data;
        public readonly int WaterRow;       // ряд зеркала воды
        public readonly int LeftBankRow;    // уровень земли у левого и правого края
        public readonly int RightBankRow;

        public int Width => Data.Width;
        public int RowsBelowWater => Data.Height - WaterRow;

        private VillageBlueprint(StructureData data, int waterRow)
        {
            Data = data;
            WaterRow = waterRow;
            // Берег не ниже зеркала, иначе озеро вытечет за край постройки
            LeftBankRow = Math.Min(GroundRow(0), waterRow);
            RightBankRow = Math.Min(GroundRow(data.Width - 1), waterRow);
        }

        // null — файла нет, он повреждён или в нём нет озера
        public static VillageBlueprint Load(Mod mod)
        {
            StructureData data = StructureIO.Load(mod, StructureName);
            if (data == null)
                return null;

            // Зеркало — первый ряд, где вода занимает больше половины ширины
            for (int y = 0; y < data.Height; y++)
            {
                int wet = 0;
                for (int x = 0; x < data.Width; x++)
                {
                    if ((data.Liquids[data.Index(x, y)] & 0xFF) > 0)
                        wet++;
                }
                if (wet > data.Width / 2)
                    return new VillageBlueprint(data, y);
            }
            return null;
        }

        // Снизу вверх по сплошному грунту: сверху попалась бы крыша или мостки
        private int GroundRow(int column)
        {
            int row = Data.Height;
            while (row > 0)
            {
                int type = Data.TileTypes[Data.Index(column, row - 1)];
                if (type == StructureData.NoType || !Main.tileSolid[type] || TileID.Sets.Platforms[type])
                    break;
                row--;
            }
            return row;
        }
    }
}
