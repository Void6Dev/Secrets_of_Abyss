using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Utils;
using SoADev.Content.Biomes;

namespace SoADev.Common.Systems.Tide
{
    // Волны шторма на море Ничьего берега: на сколько пикселей вода в столбце стоит выше ровного уровня.
    // Тайлы не меняются. Волна только поднимается над ними, впадина — почти ровный уровень, поэтому жидкость
    // мира и всё, что её читает, живут как раньше, а вода никогда не «отходит» от тайла, где она есть.
    //
    // Море — столбцы от маяка до пляжа, где зеркало стоит на общем уровне. На каждом краю волна заходит на
    // сушу, пока грунт ниже её гребня (SwashTiles). Обмер (Survey) повторяется раз в SurveyTicks: берег могут
    // застроить. Высота — чистая функция места, обмера и TideStorm.Clock, одинаковая у сервера и клиентов.
    //
    // Рисует волны TideSwellView. Здесь же — кто их чувствует: тело в гребне мокрое, а всё, что держится
    // на зеркале (утки, поплавки, герой на надувном круге), едет на волне
    public class TideSwell : ModSystem
    {
        public const float MaxRaisePx = 26f;            // самый высокий гребень самого сильного шторма
        public const int SwashTiles = 9;                // на столько тайлов волна заходит на пологий пляж

        private const int SurveyTicks = 30;             // в сети тайлы моря приходят клиенту по дороге к нему
        internal const int LookUpTiles = 14, LookDownTiles = 40; // где искать зеркало: после генерации море оседает
        private const int LevelSlackPx = 8;             // столбец на общем уровне, если отличается не больше
        private const int DeepTiles = 9;                // с такой глубины волна в полный рост
        private const float ShoreGain = 0.62f;          // на мелководье — такая доля роста
        private const int GainBlurTiles = 3;
        private const int HeadroomTiles = 3;            // просвет над водой, в который помещается любой гребень
        private const float WetSlackPx = -3f;           // чуть выше зеркала — ещё мокро: иначе на рябом гребне тело плюхалось бы каждый миг

        // Валы бегут к берегу: длина, доля высоты, острота гребня, сдвиг фазы. Скорость — как у волн на глубокой воде
        private static readonly (float LengthPx, float Share, float Sharpness, float Phase)[] Waves =
        {
            (368f, 0.42f, 1.7f, 0.3f), (226f, 0.31f, 1.5f, 2.1f), (118f, 0.17f, 1.3f, 4.0f), (54f, 0.10f, 1f, 1.2f),
        };
        private static readonly float[] WaveNumbers = Array.ConvertAll(Waves, w => MathHelper.TwoPi / w.LengthPx);
        private static readonly float[] WaveSpeeds = Array.ConvertAll(WaveNumbers, k => MathF.Sqrt(Gravity * k));
        private const float Gravity = 226f;             // px/с², под длины выше: крупный вал проходит экран за ~17 с
        private const float CrestLean = 0.32f;          // гребень заваливается вперёд
        private const float GroupPx = 1500f, GroupSeconds = 19f;    // волны идут пачками: то выше, то ниже
        private const float GroupLow = 0.68f;
        internal const float MainWaveSpeedPx = 115f;    // px/с, самый длинный вал: с ним едет пена

        // Дальняя череда: шире, медленнее и чуть выше — выглядывает из-за ближней
        private const float FarLift = 0.22f, FarHeight = 0.78f, FarStretch = 0.71f, FarPace = 0.62f, FarOffsetPx = 5200f;

        // Отвесная стенка, в которую упирается волна: X её лица (px мира) и сторона, с которой стенка
        internal readonly record struct Wall(float X, int Side);

        private enum Kind : byte { None, Sea, Land }

        private struct Column
        {
            public Kind Kind;
            public float Gain;      // доля полной высоты волны
            public float FloorY;    // px: ниже — вода тайлов (море) или грунт (суша)
            public float DepthPx;   // сколько воды под зеркалом до грунта, не больше DeepTiles
            public float RoofY;     // px: выше волне нельзя, там блок
            public int SeaX;        // у суши: столбец моря, чья вода на неё заходит
        }

        private static Column[] _columns = Array.Empty<Column>();
        private static readonly List<Wall> _walls = new();
        private static int _left;
        private static int _surveyAge;

        // Ровный уровень моря, px мира
        public static float Level { get; private set; }

        // Волны выключены настройкой игры или их нечем нарисовать — тогда и не качает
        public static bool Active => _columns.Length > 0 && TideStorm.Strength > 0.004f && (Main.dedServ || Shown);

        private static bool Shown => Main.WaveQuality > 0 && !Main.drawToScreen;

        internal static IReadOnlyList<Wall> Walls => _walls;

        public static int LeftTile => _left;
        public static int RightTile => _left + _columns.Length - 1;

        public override void Load()
        {
            On_Collision.WetCollision += WetInCrest;
            On_Collision.GetWaterLine_int_int_refSingle += RideWaterLine;
            On_Projectile.AI_061_FishingBobber_GetWaterLine += RideBobberLine;
            On_Projectile.GetFishingPondState += MeasurePondBelowCrest;
        }

        public override void ClearWorld()
        {
            _columns = Array.Empty<Column>();
            _surveyAge = 0;
        }

        public override void PostUpdateEverything()
        {
            if (TideStorm.Strength <= 0f)
            {
                _columns = Array.Empty<Column>();
                _surveyAge = 0;
                return;
            }
            if (_surveyAge-- > 0)
                return;
            _surveyAge = SurveyTicks;
            Survey();
        }

        #region Высота волны

        // На сколько px вода в этом столбце выше ровного уровня. ahead — через сколько секунд
        public static float RaiseAt(float worldX, float ahead = 0f)
            => MaxRaisePx * TideStorm.Strength * GainAt(worldX) * Profile(worldX, TideStorm.Clock + ahead);

        // Вторая череда валов, позади первой: только рисунок (TideSwellView). crest — FarCrestAt
        internal static float FarRaiseFor(float worldX, float crest)
            => MaxRaisePx * TideStorm.Strength * GainAt(worldX) * (FarLift + FarHeight * crest);

        internal static float FarCrestAt(float worldX) => Profile(worldX * FarStretch + FarOffsetPx, TideStorm.Clock * FarPace);

        // 0..1: насколько высок здесь вал сам по себе, без силы шторма и мели
        internal static float CrestAt(float worldX, float ahead = 0f) => Profile(worldX, TideStorm.Clock + ahead);

        // Куда и как сильно вода сейчас несёт вбок: гребень — к берегу, впадина — в море. balance — высота вала, где она стоит
        public static float SwayAt(float worldX, float balance)
            => NobodysShoreWorldData.InlandDir * (CrestAt(worldX) - balance) * GainAt(worldX) * TideStorm.Strength;

        // Доля полной высоты, которую берег и глубина оставляют волне в этом месте
        private static float GainAt(float worldX)
        {
            if (!Active)
                return 0f;
            float at = worldX / 16f - 0.5f - _left;
            int i = (int)MathF.Floor(at);
            if (i < -1 || i >= _columns.Length)
                return 0f;
            // У отвесной стены волна не опускается к нулю, а упирается в неё во весь рост
            Column a = _columns[Math.Clamp(i, 0, _columns.Length - 1)], b = _columns[Math.Clamp(i + 1, 0, _columns.Length - 1)];
            return a.Kind == Kind.None ? b.Gain : b.Kind == Kind.None ? a.Gain : MathHelper.Lerp(a.Gain, b.Gain, at - i);
        }

        // Зеркало с волной в столбце. false — моря здесь нет или волна не выше грунта
        public static bool TryGetSurface(float worldX, out float surfaceY, out float floorY, float ahead = 0f)
        {
            surfaceY = floorY = 0f;
            return HasColumn(worldX) && TryGetSurfaceFor(worldX, CrestAt(worldX, ahead), out surfaceY, out floorY);
        }

        // То же, когда высота вала (CrestAt) уже посчитана: на кадр таких столбцов около тысячи
        internal static bool TryGetSurfaceFor(float worldX, float crest, out float surfaceY, out float floorY)
        {
            surfaceY = floorY = 0f;
            if (!HasColumn(worldX))
                return false;
            int i = (int)MathF.Floor(worldX / 16f) - _left;
            ref Column column = ref _columns[i];
            floorY = column.Kind == Kind.Land ? column.FloorY + SlopeDip(_left + i, (int)(column.FloorY / 16f), worldX) : column.FloorY;
            surfaceY = Math.Max(Level - MaxRaisePx * TideStorm.Strength * GainAt(worldX) * crest, column.RoofY);
            return surfaceY < floorY;
        }

        private static bool HasColumn(float worldX)
        {
            int i = (int)MathF.Floor(worldX / 16f) - _left;
            return Active && i >= 0 && i < _columns.Length && _columns[i].Kind != Kind.None;
        }

        // На сколько px верх скоса или половинки ниже верха клетки в этом месте
        private static float SlopeDip(int tileX, int tileY, float worldX)
        {
            Tile tile = Main.tile[tileX, tileY];
            float across = worldX - tileX * 16f;
            return tile.IsHalfBlock ? 8f : tile.Slope switch
            {
                SlopeType.SlopeDownLeft => across,
                SlopeType.SlopeDownRight => 16f - across,
                _ => 0f,
            };
        }

        // Для отрисовки: сколько воды под зеркалом (px) и из какого столбца моря брать её картинку
        internal static void GetWater(float worldX, out bool land, out float depthPx, out float seaX)
        {
            int i = (int)MathF.Floor(worldX / 16f) - _left;
            ref Column column = ref _columns[i];
            land = column.Kind == Kind.Land;
            depthPx = column.DepthPx;
            seaX = land ? column.SeaX * 16f + (worldX - (_left + i) * 16f) : worldX;
        }

        // 0..1. Валы бегут вглубь суши, крупные чуть обгоняют мелкие
        private static float Profile(float worldX, double clock)
        {
            float s = worldX * NobodysShoreWorldData.InlandDir;
            float height = 0f;
            for (int i = 0; i < Waves.Length; i++)
            {
                float theta = (float)((WaveNumbers[i] * s - WaveSpeeds[i] * clock + Waves[i].Phase) % MathHelper.TwoPi);
                theta -= CrestLean * MathF.Cos(theta);
                height += Waves[i].Share * MathF.Pow(0.5f + 0.5f * MathF.Sin(theta), Waves[i].Sharpness);
            }
            float group = 0.5f + 0.5f * MathF.Sin((float)((s / GroupPx - clock / GroupSeconds) % 1.0) * MathHelper.TwoPi);
            return height * MathHelper.Lerp(GroupLow, 1f, group);
        }

        #endregion

        #region Обмер

        private static void Survey()
        {
            if (!NobodysShoreWorldData.HasBounds)
            {
                _columns = Array.Empty<Column>();
                return;
            }

            int edge = NobodysShoreWorldData.EdgeX, far = edge + NobodysShoreWorldData.InlandDir * NobodysShoreWorldData.ZoneWidth[0];
            int left = Math.Max(Math.Min(edge, far), 1), right = Math.Min(Math.Max(edge, far), Main.maxTilesX - 2);
            int count = right - left + 1;
            if (_columns.Length != count)
                _columns = new Column[count];
            _left = left;

            var mirror = new float[count];
            for (int i = 0; i < count; i++)
                mirror[i] = FindMirror(left + i);
            float[] found = Array.FindAll(mirror, y => y > 0f);
            if (found.Length == 0)
            {
                _columns = Array.Empty<Column>();
                return;
            }
            Array.Sort(found);
            Level = found[found.Length / 2];

            for (int i = 0; i < count; i++)
                _columns[i] = Math.Abs(mirror[i] - Level) <= LevelSlackPx ? MeasureSea(left + i) : default;
            SpreadToLand();
            BlurGain();
        }

        // Верх воды, над которой есть воздух, px. Скала может нависать выше — море заходит и под неё. 0 — зеркала нет
        internal static float FindMirror(int x)
        {
            int from = Math.Max(NobodysShoreWorldData.WaterTopY - LookUpTiles, 2), to = Math.Min(NobodysShoreWorldData.WaterTopY + LookDownTiles, Main.maxTilesY - 2);
            for (int y = from; y <= to; y++)
            {
                if (!WaterShore.IsWater(x, y) || WaterShore.IsWater(x, y - 1) || WaterShore.BlocksFall(x, y))
                    continue;
                // Прямо под скалой: у неполного тайла над водой ещё есть щель
                if (!WaterShore.BlocksFall(x, y - 1) || Main.tile[x, y].LiquidAmount < 255)
                    return (y + 1) * 16f - Main.tile[x, y].LiquidAmount / 16f;
            }
            return 0f;
        }

        private static Column MeasureSea(int x)
        {
            int top = (int)(Level / 16f);
            int depth = 0;
            while (depth < DeepTiles && top + depth < Main.maxTilesY - 2 && !WaterShore.BlocksFall(x, top + depth))
                depth++;
            float deep = MathHelper.SmoothStep(0f, 1f, depth / (float)DeepTiles);
            return new Column
            {
                Kind = Kind.Sea,
                Gain = MathHelper.Lerp(ShoreGain, 1f, deep),
                FloorY = Level,
                DepthPx = (top + depth) * 16f - Level,
                RoofY = RoofAbove(x, top),
            };
        }

        private static float RoofAbove(int x, int top)
        {
            for (int up = 1; up <= HeadroomTiles; up++)
            {
                if (WaterShore.BlocksFall(x, top - up))
                    return (top - up + 1) * 16f;
            }
            return 0f;
        }

        // От каждого края моря — на сушу, пока её верх ниже самого высокого гребня. Стена или яма останавливают воду.
        // Туда же заходит вода на низкий мол: он для моря тоже суша
        private static void SpreadToLand()
        {
            _walls.Clear();
            for (int i = 0; i < _columns.Length; i++)
            {
                if (_columns[i].Kind != Kind.Sea)
                    continue;
                for (int dir = -1; dir <= 1; dir += 2)
                {
                    float gain = _columns[i].Gain;
                    for (int step = 1; step <= SwashTiles; step++)
                    {
                        int j = i + dir * step;
                        if (j < 0 || j >= _columns.Length || _columns[j].Kind == Kind.Sea)
                            break;
                        if (!TryMeasureLand(_left + j, out float floor, out float roof))
                        {
                            _walls.Add(new Wall((_left + j + (dir < 0 ? 1 : 0)) * 16f, dir));
                            break;
                        }
                        float reach = gain * (1f - (step - 0.5f) / SwashTiles);
                        if (_columns[j].Kind == Kind.Land && _columns[j].Gain >= reach)
                            break;
                        _columns[j] = new Column { Kind = Kind.Land, Gain = reach, FloorY = floor, RoofY = roof, SeaX = SeaBehind(i, dir, step) };
                    }
                }
            }
        }

        // Картинку воды на сушу берём из моря напротив — как отражение от кромки, не мельче самой высокой волны
        private static int SeaBehind(int shore, int dir, int step)
        {
            int best = shore;
            for (int back = 0; back < SwashTiles * 3; back++)
            {
                int k = shore - dir * back;
                if (k < 0 || k >= _columns.Length || _columns[k].Kind != Kind.Sea)
                    break;
                best = k;
                if (back >= step - 1 && _columns[k].DepthPx >= MaxRaisePx + 16f)
                    break;
            }
            return _left + best;
        }

        private static bool TryMeasureLand(int x, out float floorY, out float roofY)
        {
            floorY = roofY = 0f;
            int level = (int)(Level / 16f);
            if (!WaterShore.BlocksFall(x, level) && !WaterShore.BlocksFall(x, level + 1))
                return false;
            int y = WaterShore.BlocksFall(x, level) ? level : level + 1;
            while (y > level - HeadroomTiles && WaterShore.BlocksFall(x, y - 1))
                y--;
            floorY = y * 16f;
            roofY = RoofAbove(x, y);
            return floorY > Level - MaxRaisePx - 16f;
        }

        private static void BlurGain()
        {
            var gain = new float[_columns.Length];
            for (int i = 0; i < gain.Length; i++)
            {
                if (_columns[i].Kind == Kind.None)
                    continue;
                float sum = 0f, weight = 0f;
                for (int d = -GainBlurTiles; d <= GainBlurTiles; d++)
                {
                    int j = i + d;
                    if (j < 0 || j >= gain.Length || _columns[j].Kind == Kind.None)
                        continue;
                    float w = GainBlurTiles + 1 - Math.Abs(d);
                    sum += _columns[j].Gain * w;
                    weight += w;
                }
                gain[i] = sum / weight;
            }
            for (int i = 0; i < gain.Length; i++)
                _columns[i].Gain = gain[i];
        }

        #endregion

        #region Кто чувствует волну

        // Ваниль считает тело мокрым по его середине: столбик 10 px на полвысоты
        private static bool WetInCrest(On_Collision.orig_WetCollision orig, Vector2 position, int width, int height)
        {
            if (orig(position, width, height))
                return true;
            if (!Active)
                return false;
            float centerX = position.X + width / 2f, centerY = position.Y + height / 2f;
            float bottom = centerY + height / 4f;
            return bottom > Level - MaxRaisePx && centerY - height / 4f < Level + 16f
                && TryGetSurface(centerX, out float surface, out float floor) && bottom > surface + WetSlackPx && centerY < floor + 16f
                && !WalksOnWater(position);
        }

        // Кто ходит по воде, в гребень не проваливается: его держит TideSwellPlayer
        private static bool WalksOnWater(Vector2 position)
        {
            foreach (Player player in Main.ActivePlayers)
            {
                if (player.position == position)
                    return player.waterWalk || player.waterWalk2;
            }
            return false;
        }

        private static bool RideWaterLine(On_Collision.orig_GetWaterLine_int_int_refSingle orig, int x, int y, out float line)
        {
            if (!Active)
                return orig(x, y, out line);
            float worldX = x * 16f + 8f;
            bool found = orig(x, (int)(Settle(worldX, y * 16f + 8f) / 16f), out line);
            line = Lift(worldX, line);
            return found;
        }

        private static float RideBobberLine(On_Projectile.orig_AI_061_FishingBobber_GetWaterLine orig, Projectile self, int x, int y)
            => Lift(self.Center.X, orig(self, x, y));

        // Поплавок на гребне стоит в пустом тайле, а размер водоёма ваниль меряет от его тайла
        private static void MeasurePondBelowCrest(On_Projectile.orig_GetFishingPondState orig, int x, int y, out bool lava, out bool honey, out int numWaters, out int chumCount)
            => orig(x, (int)(Settle(x * 16f + 8f, y * 16f + 8f) / 16f), out lava, out honey, out numWaters, out chumCount);

        // Уровень воды, найденный по тайлам, — вместе с волной. Воды не на уровне моря не касается
        public static float Lift(float worldX, float waterLine)
            => Active && Math.Abs(waterLine - Level) <= MaxRaisePx + 16f && TryGetSurface(worldX, out float surface, out _) ? surface : waterLine;

        // Обратно: точка в гребне — под ровное зеркало, туда, где у тайла есть вода. Остальные как есть
        public static float Settle(float worldX, float worldY)
        {
            bool inCrest = Active && worldY <= Level && worldY > Level - MaxRaisePx - 16f
                && TryGetSurface(worldX, out float surface, out _) && worldY > surface - 16f;
            return inCrest ? Level + 1f : worldY;
        }

        #endregion
    }
}
