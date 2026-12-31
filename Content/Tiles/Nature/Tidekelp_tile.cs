using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.Utilities;
using SoADev.Common.Graphics.Kelp;
using SoADev.Common.Systems.BlackForest;
using SoADev.Content.Biomes;
using SoADev.Content.Items.Materials;

namespace SoADev.Content.Tiles.Nature
{
    // Приливная флора: стебель из 1x1 сегментов, растущий со дна вверх сквозь толщу
    // воды. Один тайл держит все три вида — лозу, папоротник и пузырчатый куст: логика
    // роста, обрыва и качания у них общая, различаются только рисунок, свечение,
    // высота и жёсткость.
    //
    // TileObjectData намеренно нет: сегменты стоят друг на друге, и проверка якоря
    // «под собой твёрдый тайл» убила бы всё выше первого. Рамки ставит генератор
    // (PlantKelpForests / PlantBlackForest), обрыв стебля разбирается цепочкой
    // в KillTile — так же устроены ванильные лианы.
    //
    // Рамка тайла (TileFrameX/Y) — логическая: форма * 50 и вид * 18, так её пишет
    // генератор и хранят миры. Рисунка по рамке нет: весь лес рисует KelpForestRenderer,
    // а текстура тайла — его атлас (Tidekelp_tile.png с _Glow и _Haze, области — KelpAtlas).
    public partial class Tidekelp_tile : ModTile
    {
        public const int FrameStepX = 50;
        public const int FrameStepY = 18;

        // Столбцы листа — форма сегмента
        public const int VariantBase = 0;         // комель: камни у грунта
        public const int VariantStem = 1;         // голая косичка, просвет в кроне
        public const int VariantBranchLeftA = 2;
        public const int VariantBranchLeftB = 3;
        public const int VariantBranchRightA = 4;
        public const int VariantBranchRightB = 5;
        public const int VariantBranchBoth = 6;
        public const int VariantCrown = 7;        // верхушка, только верхний сегмент
        public const int VariantCluster = 8;      // два плода по бокам косички (у лозы)
        public const int VariantCount = 9;

        // Ряды листа — виды. Имена исторические: «ель» теперь лоза
        public const int SpeciesSpruce = 0;   // лоза: косичка из двух лент, листья-языки, циановые плоды
        public const int SpeciesFern = 1;     // папоротник: одна волнистая лента, светлее и тоньше
        public const int SpeciesBush = 2;     // куст у дна: тёмный жгут из трёх лент, крупные плоды
        public const int SpeciesCount = 3;

        // Лаймовый побег — редкая светлая веточка на стебле; с неё падает Lime Kelp.
        // Место задаёт хеш координат, а не рамка: побеги есть и в уже созданных мирах,
        // а рисунок (KelpLayout), свет и дроп всегда согласны между собой
        private const uint LimeSprigRarity = 450;  // 1 из N сегментов, но не больше одного на стебель
        private static readonly Vector3 LimeSprigLight = new(0.07f, 0.12f, 0.03f);

        private const float GlowPulseSpeed = 0.02f;
        private const float GlowPulseDepth = 0.18f;
        private const float ForestGlow = 0.4f;
        private const int ClusterChance = 6;      // 1 из N сегментов лозы — пара плодов

        // Биолюминесценция: стебель тлеет ровно, верхушка светит заметно ярче.
        // Свет держится на верхушках намеренно — в Чёрном лесу стебли уходят
        // за экран вверх, и цепочка огоньков по кронам показывает высоту зала,
        // которую иначе не видно
        public readonly struct SpeciesTraits
        {
            public readonly int MinHeight;
            public readonly int MaxHeight;
            // Поведение в воде (TideKelpPhysics)
            public readonly float Buoyancy;        // тяга вверх: выше — быстрее и твёрже встаёт
            public readonly float BendStiffness;   // 0..1, как сильно сегмент выравнивается по соседям: выше — плавнее дуга
            public readonly float Pliancy;         // 0..1, насколько стебель увлекает проплывающий
            public readonly float CurrentResponse; // насколько его колышет течение
            public readonly Vector3 StemGlow;
            public readonly Vector3 CrownGlow;
            // Нижний предел освещённости рисунка: ткань сама тлеет, и в полной темноте
            // глубины заросли читаются тусклым силуэтом своего цвета, а не исчезают
            public readonly Vector3 SelfLight;
            public readonly Color MapColor;

            public SpeciesTraits(int minHeight, int maxHeight, float buoyancy, float bendStiffness,
                float pliancy, float currentResponse, Vector3 stemGlow, Vector3 crownGlow, Vector3 selfLight,
                Color mapColor)
            {
                MinHeight = minHeight;
                MaxHeight = maxHeight;
                Buoyancy = buoyancy;
                BendStiffness = bendStiffness;
                Pliancy = pliancy;
                CurrentResponse = currentResponse;
                StemGlow = stemGlow;
                CrownGlow = crownGlow;
                SelfLight = selfLight;
                MapColor = mapColor;
            }
        }

        public static readonly SpeciesTraits[] Traits =
        {
            // Лоза: несущий вид Чёрного леса, тянется от пола до свода — косичка из двух лент.
            // Пловец отводит её сдержанно, и она неторопливо встаёт обратно
            new(12, 150, 0.004f, 0.50f, 0.45f, 1.0f, new Vector3(0.015f, 0.045f, 0.035f),
                new Vector3(0.100f, 0.300f, 0.420f), new Vector3(0.40f, 0.48f, 0.46f), new Color(26, 80, 50)),
            // Папоротник: подлесок по пояс, одна волнистая лента, гибкий — легко увлекается
            // следом и сильнее колышется
            new(6, 26, 0.006f, 0.30f, 0.85f, 1.5f, new Vector3(0.020f, 0.060f, 0.055f),
                new Vector3(0.060f, 0.180f, 0.220f), new Vector3(0.38f, 0.52f, 0.52f), new Color(28, 96, 82)),
            // Куст: акцент у самого дна, плотный жгут из трёх лент, жёсткий, почти не шевелится
            new(3, 7, 0.020f, 0.60f, 0.40f, 0.3f, new Vector3(0.015f, 0.040f, 0.030f),
                new Vector3(0.100f, 0.300f, 0.420f), new Vector3(0.40f, 0.46f, 0.42f), new Color(32, 70, 40)),
        };

        public static int MinHeightOf(int species) => Traits[species].MinHeight;

        public static int MaxHeightOf(int species) => Traits[species].MaxHeight;

        public static int SpeciesAt(Tile tile) =>
            Math.Clamp(tile.TileFrameY / FrameStepY, 0, SpeciesCount - 1);

        public static int VariantOf(Tile tile) =>
            Math.Clamp(tile.TileFrameX / FrameStepX, 0, VariantCount - 1);

        // Форма сегмента по его месту в стебле. Живёт в тайле, а не в генераторе:
        // раскладку листа знает тайл, и оба места посадки обязаны выбирать лапы
        // одинаково. branchedLeft переносит сторону предыдущей лапы — лапы идут
        // вразбежку, иначе куст заваливается на один бок
        public static int VariantAt(int indexFromBottom, int height, int species,
            UnifiedRandom rand, ref bool branchedLeft)
        {
            if (indexFromBottom <= 0)
                return VariantBase;
            if (indexFromBottom >= height - 1)
                return VariantCrown;

            // Плоды — по всей лозе, кроме самого низа: огоньки по высоте
            // показывают размер зала, как гирлянда
            if (species == SpeciesSpruce && indexFromBottom > 2 && rand.NextBool(ClusterChance))
                return VariantCluster;

            // Просветы: сквозь заросли должно быть видно, сплошная стена лап
            // читается как текстура, а не как лес
            if (rand.NextBool(species == SpeciesBush ? 6 : 5))
                return VariantStem;

            // Низ гуще верха: лапы в обе стороны только в нижней половине стебля
            float reach = indexFromBottom / (float)(height - 1);
            if (reach < 0.45f && rand.NextBool(3))
                return VariantBranchBoth;

            branchedLeft = !branchedLeft;
            int variant = branchedLeft ? VariantBranchLeftA : VariantBranchRightA;
            return rand.NextBool(2) ? variant : variant + 1;
        }

        public override void SetStaticDefaults()
        {
            Main.tileFrameImportant[Type] = true;
            Main.tileNoAttach[Type] = true;
            // Оружие водоросли не срезает (tileCut нет): только кирка или постройка поверх
            TileID.Sets.BreakableWhenPlacing[Type] = true;
            Main.tileNoFail[Type] = true;
            Main.tileLighted[Type] = true;

            TileID.Sets.IgnoredByGrowingSaplings[Type] = true;
            TileID.Sets.ReplaceTileBreakDown[Type] = true;

            DustType = DustID.JungleGrass;
            HitSound = SoundID.Grass;

            // Один ключ названия на все три вида: на карте они различаются цветом,
            // а не подписью
            foreach (SpeciesTraits traits in Traits)
                AddMapEntry(traits.MapColor, CreateMapEntryName());
        }

        // Комель не в счёт: у самого грунта побег закрыли бы камни и листья
        public static bool HasLimeSprig(int x, int y)
        {
            if (!SprigHash(x, y))
                return false;

            // На стебле только один побег — самый нижний: он не сменится, если срезать макушку
            int type = ModContent.TileType<Tidekelp_tile>();
            int below = y + 1;
            for (; below < Main.maxTilesY - 1; below++)
            {
                Tile tile = Main.tile[x, below];
                if (!tile.HasTile || tile.TileType != type)
                    break;
                // Комель (под ним уже не водоросль) побегом не считается
                Tile next = Main.tile[x, below + 1];
                if (next.HasTile && next.TileType == type && SprigHash(x, below))
                    return false;
            }
            return below > y + 1;
        }

        private static bool SprigHash(int x, int y)
        {
            uint h = unchecked((uint)x * 2654435761u ^ (uint)y * 2246822519u);
            h ^= h >> 15;
            h = unchecked(h * 3266489917u);
            h ^= h >> 13;
            return h % LimeSprigRarity == 0;
        }

        #region Спелая гроздь

        // Синеглазка (BlueEyedBerry): редкая тяжёлая гроздь на лозе Чёрного леса. Срывают её рукой (VineBerries), лоза цела.
        // Место задаёт хеш координат, поэтому грозди есть и в старых мирах; сорвана ли — рамка: у пустого места она голая
        // (VariantStem). Отрастает случайным тиком
        private const uint BerryRarity = 40;
        private const int BerryRegrowth = 2;       // 1 из N случайных тиков

        public static bool IsBerryCell(int x, int y)
        {
            uint h = unchecked((uint)x * 2246822519u ^ (uint)y * 3266489917u);
            h ^= h >> 15;
            h = unchecked(h * 2654435761u);
            h ^= h >> 13;
            return h % BerryRarity == 0 && KelpLayout.PlanOf(x) != KelpLayout.PlanBack && NobodysShoreWorldData.BelowPort(x, y);
        }

        public static bool IsRipe(int x, int y)
        {
            if (!WorldGen.InWorld(x, y, 2))
                return false;
            Tile tile = Main.tile[x, y];
            return tile.HasTile && tile.TileType == ModContent.TileType<Tidekelp_tile>() && SpeciesAt(tile) == SpeciesSpruce
                && VariantOf(tile) is not (VariantBase or VariantStem or VariantCrown) && IsBerryCell(x, y);
        }

        internal static void SetRipe(int x, int y, bool ripe)
        {
            Main.tile[x, y].TileFrameX = (short)((ripe ? VariantCluster : VariantStem) * FrameStepX);
            if (Main.netMode != NetmodeID.SinglePlayer)
                NetMessage.SendTileSquare(-1, x, y);
        }

        #endregion

        public override bool CanExplode(int i, int j) => false;

        public override IEnumerable<Item> GetItemDrops(int i, int j)
        {
            if (HasLimeSprig(i, j))
                yield return new Item(ItemID.LimeKelp);
            if (IsRipe(i, j))
                yield return new Item(ModContent.ItemType<BlueEyedBerry>(), Main.rand.Next(VineBerries.PickMin, VineBerries.PickMax + 1));
        }

        public override ushort GetMapOption(int i, int j) => (ushort)SpeciesAt(Main.tile[i, j]);

        // Пульс идёт волной по стеблю: фаза сдвинута высотой, соседние
        // верхушки не мигают в такт
        private static float GlowPulse(int i, int j) => 1f + GlowPulseDepth *
            MathF.Sin(Main.GameUpdateCount * GlowPulseSpeed + i * 0.7f + j * 0.23f);

        // Чёрный лес тёмный весь: ниже порта лоза только тлеет
        internal static float GlowAt(int i, int j) => NobodysShoreWorldData.BelowPort(i, j) ? ForestGlow : 1f;

        public override void ModifyLight(int i, int j, ref float r, ref float g, ref float b)
        {
            Tile tile = Main.tile[i, j];
            SpeciesTraits traits = Traits[SpeciesAt(tile)];
            // Плоды светят сами из KelpForestRenderer — там они и висят
            Vector3 glow = VariantOf(tile) == VariantCrown ? traits.CrownGlow : traits.StemGlow;
            float pulse = GlowPulse(i, j) * GlowAt(i, j);

            r += glow.X * pulse;
            g += glow.Y * pulse;
            b += glow.Z * pulse;

            if (HasLimeSprig(i, j))
            {
                r += LimeSprigLight.X * pulse;
                g += LimeSprigLight.Y * pulse;
                b += LimeSprigLight.Z * pulse;
            }
        }

        // Верхние сегменты держатся на нижнем: срезал стебель — уплыла вся макушка
        public override void KillTile(int i, int j, ref bool fail, ref bool effectOnly, ref bool noItem)
        {
            if (fail || effectOnly || j <= 1)
                return;

            Tile above = Main.tile[i, j - 1];
            if (above.HasTile && above.TileType == Type)
                WorldGen.KillTile(i, j - 1);
        }

        // Флора живёт только в воде и только на грунте либо на своём же стебле.
        // Осушил бухту или выбил опору — стебель распадается
        public override void RandomUpdate(int i, int j)
        {
            Tile tile = Main.tile[i, j];
            if (tile.LiquidAmount < 100 || !HasSupport(i, j))
                Uproot(i, j);
            else if (VariantOf(tile) == VariantStem && SpeciesAt(tile) == SpeciesSpruce && IsBerryCell(i, j) && Main.rand.NextBool(BerryRegrowth))
                SetRipe(i, j, true);
        }

        // Выбили грунт — стебель падает сразу, случайного тика не ждёт. Клиент сервера сам не решает:
        // соседняя секция мира могла ещё не прийти, и опоры в ней не видно
        public override bool TileFrame(int i, int j, ref bool resetFrame, ref bool noBreak)
        {
            if (noBreak || WorldGen.generatingWorld || Main.netMode == NetmodeID.MultiplayerClient || HasSupport(i, j))
                return true;

            Uproot(i, j);
            return false;
        }

        private static void Uproot(int i, int j)
        {
            WorldGen.KillTile(i, j);
            // Решает сервер, а KillTile сам никому не сообщает
            if (Main.netMode == NetmodeID.Server)
                NetMessage.SendData(MessageID.TileManipulation, -1, -1, null, 0, i, j);
        }

        private static bool HasSupport(int i, int j)
        {
            if (j + 1 >= Main.maxTilesY)
                return false;

            Tile below = Main.tile[i, j + 1];
            if (!below.HasTile)
                return false;
            return below.TileType == ModContent.TileType<Tidekelp_tile>() || Main.tileSolid[below.TileType];
        }

        // Стебли, под которыми генерация срезала грунт (устье камеры с мерцанием, корабль): убирает
        // без пыли и предметов, вода в клетках остаётся. Возвращает число снятых клеток
        internal static int ClearUprooted(Rectangle area)
        {
            int type = ModContent.TileType<Tidekelp_tile>();
            int removed = 0;
            for (int x = Math.Max(area.Left, 1); x < Math.Min(area.Right, Main.maxTilesX - 1); x++)
            {
                // Снизу вверх: снятый сегмент сам лишает опоры следующий
                for (int y = Math.Min(area.Bottom, Main.maxTilesY - 1) - 1; y >= Math.Max(area.Top, 1); y--)
                {
                    Tile tile = Main.tile[x, y];
                    if (!tile.HasTile || tile.TileType != type || HasSupport(x, y))
                        continue;
                    tile.HasTile = false;
                    removed++;
                }
            }
            return removed;
        }

        // Весь лес рисует KelpForestRenderer: стебель целиком одной лентой вдоль физической
        // цепи, с листьями и плодами. Сам тайл не рисуется
        public override bool PreDraw(int i, int j, SpriteBatch spriteBatch) => false;
    }
}
