using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using SoADev.Common.Graphics.Atmosphere;
using SoADev.Content.Items.Placeables;
using SoADev.Content.Tiles.Nature;
using SoADev.Content.Water;

namespace SoADev.Content.Biomes
{
    // Место будущей печати: узкий проход между зонами, который перекроется,
    // пока не выполнено условие прогресса соответствующей ступени
    public struct TideSealSite
    {
        public int Step;     // 1 — Королевский Краб, 2 — Стена Плоти, 3 — Плантера, 4 — Мунлорд
        public int X, Y, Width, Height;

        // Левый верхний тайл замка 3x3 — он стоит посередине прохода
        public readonly Point LockOrigin => new(X + Width / 2 - 1, Y + Height / 2 - 1);

        public readonly Vector2 LockCenter => (LockOrigin.ToVector2() + new Vector2(1.5f)) * 16f;

        // Низ прохода: туда уходит вода, когда печать снимают
        public readonly Vector2 PassageBottom => new((X + Width / 2f) * 16f, (Y + Height) * 16f);
    }

    // Обмеры биома, снятые при генерации. Границы и глубины зон у каждого мира свои,
    // поэтому их нельзя вычислить на лету — только сохранить и раздать клиентам
    public class NobodysShoreWorldData : ModSystem
    {
        public const int ZoneCount = 5;

        public static int OceanSide;   // -1 — левый океан, 1 — правый, 0 — биома нет
        public static int EdgeX;       // столбец у края мира, от него отсчитываются ширины
        public static int WaterTopY;

        // Нижняя граница и вылет вглубь суши для каждой зоны. Вылет растёт с глубиной:
        // чаша завалена под сушу, и прямоугольником биом описать нельзя
        public static readonly int[] ZoneBottomY = new int[ZoneCount];
        public static readonly int[] ZoneWidth = new int[ZoneCount];

        public static List<TideSealSite> SealSites = new();

        // Точная граница следа со стороны суши, по строке: сдвиг от EdgeX вглубь суши.
        // ZoneAt режет зону прямоугольником по самой широкой её строке, и в верх зоны
        // попадают ванильные пещеры за стенкой чаши. Где это важно (давление),
        // смотрим сюда. В мирах до таблицы она пустая
        public static int InlandEdgeTopY;
        public static int[] InlandEdge = Array.Empty<int>();

        public static bool HasExactFootprint => InlandEdge.Length > 0;

        // Направление вглубь суши от края мира
        public static int InlandDir => OceanSide == -1 ? 1 : -1;

        public static bool HasBounds => OceanSide != 0 && ZoneBottomY[ZoneCount - 1] > WaterTopY;

        public static bool Contains(Vector2 worldPosition)
        {
            Point tile = worldPosition.ToTileCoordinates();
            return ZoneAt(tile.X, tile.Y) != 0;
        }

        // В какой зоне точка: 0 — вне биома, 1..5 по возрастанию глубины
        public static int ZoneAt(int tileX, int tileY)
        {
            if (!HasBounds)
                return 0;

            int offset = (tileX - EdgeX) * InlandDir;
            if (offset < 0 || tileY > ZoneBottomY[ZoneCount - 1] + 24)
                return 0;

            for (int zone = 0; zone < ZoneCount; zone++)
            {
                if (tileY <= ZoneBottomY[zone])
                    return offset <= ZoneWidth[zone] ? zone + 1 : 0;
            }
            return 0;
        }

        // Внутри ли точка самого биома, а не просто в прямоугольнике его зоны
        public static bool InsideFootprint(int tileX, int tileY)
        {
            if (ZoneAt(tileX, tileY) == 0)
                return false;
            if (InlandEdge.Length == 0)
                return true;

            int row = Math.Clamp(tileY - InlandEdgeTopY, 0, InlandEdge.Length - 1);
            return (tileX - EdgeX) * InlandDir <= InlandEdge[row];
        }

        // Внутри моря ниже порта, в зонах II–V. Там никто не появляется (DeepSeaSpawns)
        public static bool BelowPort(int tileX, int tileY)
            => ZoneAt(tileX, tileY) > 1 && InsideFootprint(tileX, tileY);

        public static bool BelowPort(Vector2 worldPosition)
        {
            Point tile = worldPosition.ToTileCoordinates();
            return BelowPort(tile.X, tile.Y);
        }

        // Непрерывная глубина: 0 — зеркало воды, 1 — дно зоны I, ... 5 — дно Бездны.
        // Дробная часть — доля пройденной зоны, по ней атмосфера перетекает между зонами
        // без скачка на границе. Над водой 0, вне биома -1
        public static float DepthLevelAt(int tileX, int tileY)
        {
            int zone = ZoneAt(tileX, tileY);
            if (zone == 0)
                return -1f;

            int zoneTop = zone == 1 ? WaterTopY : ZoneBottomY[zone - 2];
            int zoneBottom = ZoneBottomY[zone - 1];
            float fraction = (tileY - zoneTop) / (float)Math.Max(1, zoneBottom - zoneTop);
            return zone - 1 + Math.Clamp(fraction, 0f, 1f);
        }

        public override void ClearWorld()
        {
            OceanSide = 0;
            EdgeX = 0;
            WaterTopY = 0;
            Array.Clear(ZoneBottomY);
            Array.Clear(ZoneWidth);
            SealSites = new List<TideSealSite>();
            InlandEdgeTopY = 0;
            InlandEdge = Array.Empty<int>();
        }

        public override void SaveWorldData(TagCompound tag)
        {
            if (OceanSide == 0)
                return;

            tag["tideOceanSide"] = OceanSide;
            tag["tideEdgeX"] = EdgeX;
            tag["tideWaterTopY"] = WaterTopY;
            tag["tideZoneBottomY"] = new List<int>(ZoneBottomY);
            tag["tideZoneWidth"] = new List<int>(ZoneWidth);

            var seals = new List<int>();
            foreach (TideSealSite site in SealSites)
            {
                seals.Add(site.Step);
                seals.Add(site.X);
                seals.Add(site.Y);
                seals.Add(site.Width);
                seals.Add(site.Height);
            }
            tag["tideSeals"] = seals;
            tag["tideInlandEdgeTopY"] = InlandEdgeTopY;
            tag["tideInlandEdge"] = new List<int>(InlandEdge);
        }

        public override void LoadWorldData(TagCompound tag)
        {
            OceanSide = tag.GetInt("tideOceanSide");
            EdgeX = tag.GetInt("tideEdgeX");
            WaterTopY = tag.GetInt("tideWaterTopY");

            CopyInto(tag.GetList<int>("tideZoneBottomY"), ZoneBottomY);
            CopyInto(tag.GetList<int>("tideZoneWidth"), ZoneWidth);

            InlandEdgeTopY = tag.GetInt("tideInlandEdgeTopY");
            InlandEdge = tag.GetList<int>("tideInlandEdge")?.ToArray() ?? Array.Empty<int>();
            ClearUprootedKelp();

            SealSites = new List<TideSealSite>();
            var seals = tag.GetList<int>("tideSeals");
            if (seals == null)
                return;

            for (int i = 0; i + 4 < seals.Count; i += 5)
            {
                SealSites.Add(new TideSealSite
                {
                    Step = seals[i], X = seals[i + 1], Y = seals[i + 2],
                    Width = seals[i + 3], Height = seals[i + 4]
                });
            }
        }

        // В мирах, созданных до чистки в ReefCleanupPass, у входа в камеру с мерцанием и у корабля
        // висят стебли без грунта. Сами они отпали бы только по случайному тику
        private static void ClearUprootedKelp()
        {
            if (!HasBounds)
                return;
            int width = 0;
            foreach (int zoneWidth in ZoneWidth)
                width = Math.Max(width, zoneWidth);
            int left = InlandDir > 0 ? EdgeX : EdgeX - width;
            Tidekelp_tile.ClearUprooted(new Rectangle(left, WaterTopY, width + 1, ZoneBottomY[ZoneCount - 1] - WaterTopY + 1));
        }

        private static void CopyInto(IList<int> source, int[] target)
        {
            if (source == null)
                return;
            for (int i = 0; i < target.Length && i < source.Count; i++)
                target[i] = source[i];
        }

        public override void NetSend(BinaryWriter writer)
        {
            writer.Write((sbyte)OceanSide);
            writer.Write(EdgeX);
            writer.Write(WaterTopY);
            for (int i = 0; i < ZoneCount; i++)
            {
                writer.Write(ZoneBottomY[i]);
                writer.Write(ZoneWidth[i]);
            }

            writer.Write((byte)SealSites.Count);
            foreach (TideSealSite site in SealSites)
            {
                writer.Write((byte)site.Step);
                writer.Write(site.X);
                writer.Write(site.Y);
                writer.Write((byte)site.Width);
                writer.Write((byte)site.Height);
            }

            // Сдвиги кромки — сотни тайлов, в short помещаются с запасом
            writer.Write(InlandEdgeTopY);
            writer.Write((ushort)InlandEdge.Length);
            foreach (int edge in InlandEdge)
                writer.Write((short)edge);
        }

        public override void NetReceive(BinaryReader reader)
        {
            OceanSide = reader.ReadSByte();
            EdgeX = reader.ReadInt32();
            WaterTopY = reader.ReadInt32();
            for (int i = 0; i < ZoneCount; i++)
            {
                ZoneBottomY[i] = reader.ReadInt32();
                ZoneWidth[i] = reader.ReadInt32();
            }

            SealSites = new List<TideSealSite>();
            int count = reader.ReadByte();
            for (int i = 0; i < count; i++)
            {
                SealSites.Add(new TideSealSite
                {
                    Step = reader.ReadByte(),
                    X = reader.ReadInt32(),
                    Y = reader.ReadInt32(),
                    Width = reader.ReadByte(),
                    Height = reader.ReadByte()
                });
            }

            InlandEdgeTopY = reader.ReadInt32();
            InlandEdge = new int[reader.ReadUInt16()];
            for (int i = 0; i < InlandEdge.Length; i++)
                InlandEdge[i] = reader.ReadInt16();
        }
    }

    // Счётчик тайлов биома: обновляется движком каждый тик сцены
    public class NobodysShoreTileCount : ModSystem
    {
        public int TidesandCount { get; private set; }
        public int StoneCount { get; private set; }

        public override void TileCountsAvailable(ReadOnlySpan<int> tileCounts)
        {
            TidesandCount = tileCounts[ModContent.TileType<Tidesand_tile>()];
            StoneCount = 0;
            foreach (int stone in ZoneStones.All)
                StoneCount += tileCounts[stone];
        }
    }

    // Кастомный задний фон биома: Common/Backgrounds автозагружается tML как фоновые слоты
    public class NobodysShoreBackgroundStyle : ModSurfaceBackgroundStyle
    {
        public override void ModifyFarFades(float[] fades, float transitionSpeed)
        {
            for (int i = 0; i < fades.Length; i++)
            {
                if (i == Slot)
                {
                    fades[i] += transitionSpeed;
                    if (fades[i] > 1f)
                        fades[i] = 1f;
                }
                else
                {
                    fades[i] -= transitionSpeed;
                    if (fades[i] < 0f)
                        fades[i] = 0f;
                }
            }
        }

        // Своих текстур стиль не рисует: море и гряды рисует OceanBackdrop (свой параллакс у
        // каждого слоя, корабль в одном месте мира). Стиль нужен, чтобы погасить чужие фоны
        public override int ChooseFarTexture() => -1;

        public override int ChooseMiddleTexture() => -1;

        public override int ChooseCloseTexture(ref float scale, ref double parallax, ref float a, ref float b) => -1;
    }

    // Ничей берег: океан со стороны джунглей, засыпанный Tidesand.
    public class NobodysShoreBiome : ModBiome
    {
        private const int RequiredTidesand = 50;
        private const int OceanEdgeTiles = 380;

        public override ModSurfaceBackgroundStyle SurfaceBackgroundStyle
            => ModContent.GetInstance<NobodysShoreBackgroundStyle>();

        public override ModWaterStyle WaterStyle
            => ModContent.GetInstance<TideWaterStyle>();

        // Фон полной карты меняется с глубиной
        public override string MapBackground => MapBackgrounds.Sea;
        public override void MapBackgroundColor(ref Color color) => color = MapBackgrounds.SeaLight;

        public override int BiomeTorchItemType => ModContent.ItemType<Ttorch>();
        public override int BiomeCampfireItemType => ModContent.ItemType<Tcampfire>();
        // BiomeHigh: иначе ванильный океан перебивает наш задний фон у побережья
        public override SceneEffectPriority Priority => SceneEffectPriority.BiomeHigh;

        // Тема верхней зоны, выросла из колыбельной смотрительницы (ноты — Docs/art_sources/ShoreMusic).
        // Петля (вступление играет один раз) задана тегом LOOPSTART внутри .ogg.
        // С Чёрного леса вниз трек затухает (TideAtmosphere.MusicLevel), потом — 0, тишина:
        // слышна только глубина (AmbientSoundscape). Музыку боссов это не трогает — приоритет выше
        public const string MusicPath = "Assets/Music/NobodysShore";

        // В камере с мерцанием играет ванильная тема Эфира
        public override int Music => Main.LocalPlayer.ZoneShimmer ? -1 : TideAtmosphere.MusicSilent ? 0 : MusicLoader.GetMusicSlot(Mod, MusicPath);

        public override bool IsBiomeActive(Player player)
        {
            var counts = ModContent.GetInstance<NobodysShoreTileCount>();
            return IsInBiome((int)(player.Center.X / 16f), (int)(player.Center.Y / 16f),
                counts.TidesandCount + counts.StoneCount);
        }

        // То же для любой точки (по ней проверяется пилон); shoreTiles — сколько вокруг Tidesand и камня моря
        public static bool IsInBiome(int tileX, int tileY, int shoreTiles)
        {
            // Основной путь: точные границы, снятые при генерации. Проверка по слою
            // здесь недопустима — зоны 3-5 лежат ниже поверхности, и биом бы гас
            if (NobodysShoreWorldData.ZoneAt(tileX, tileY) != 0)
                return true;

            // Запасной путь для построек руками: много Tidesand и камня моря у любого океана
            bool nearLeftEdge = tileX < OceanEdgeTiles;
            bool nearRightEdge = tileX > Main.maxTilesX - OceanEdgeTiles;
            return (nearLeftEdge || nearRightEdge) && shoreTiles >= RequiredTidesand;
        }

        // SpecialVisuals нет намеренно: сумрак над Ничьим берегом (NobodysShoreSky) убран —
        // он затемнял экран, а биому это не нужно ни в бою, ни вне его
    }
}
