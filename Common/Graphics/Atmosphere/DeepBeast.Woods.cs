using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using SoADev.Common.Players;
using SoADev.Common.Systems.BlackForest;
using SoADev.Content.Biomes;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Чудовище выходит из логова искать игрока по всему Чёрному лесу. Срок каждый раз новый и нигде не виден.
    // Предвестие, потом тень на заднике, за лозами, пауза — и один проход со светом: дольше воздуха не хватит.
    // Прячет от света любой блок. Телом не губит: ярусы тесные, оно проходит позади них.
    // Пока оно в лесу, логово пусто, и ещё немного после: домой ему тоже плыть. Застал его в пустом логове — увидишь,
    // как вернётся. А кто рядом со спящим, за тем оно не выйдет.
    // В счёт встреч это не идёт
    public sealed partial class DeepBeast
    {
        private const int WoodsMinTicks = 5 * 60 * 60, WoodsMaxTicks = 12 * 60 * 60;
        private const int WoodsRetryMinTicks = 20 * 60, WoodsRetryMaxTicks = 45 * 60;    // срок вышел, а начать нельзя
        private const int HomewardTicks = 40 * 60;
        private const float WoodsTopDepth = 0.85f, WoodsBottomDepth = 2.15f;    // выплыл из леса дальше — отстаёт
        private const float WoodsWaterShare = 0.35f;    // столько открытой воды в кадре, чтобы ему было где плыть
        private const int WoodsRoomTiles = 22;          // и такая высота между ярусами над игроком
        private const float HomewardDepth = 340f;
        // Проход вдали ближе, чем в открытом море, и ярче: лес перед ним густой, а свет задника его ещё погасит
        private const float WoodsFarDepth = 720f, WoodsFarGain = 2.6f, WoodsFarVeil = 0.25f;

        // Между какими ярусами плывёт: свод и дно столбец за столбцом. Настилы тоньше RockTiles не в счёт
        private const int RockTiles = 5, SpanReachTiles = 70, SpanSearchTiles = 30;
        private const float SpanBeyondPx = 1200f;       // насколько за край кадра мерить
        private const int SpanInterval = 20;

        private static bool _woods;                     // это охота в лесу, а не в порту и не в логове
        private static bool _out;                       // из леса ещё не вернулось на лежбище
        private static int _woodsIn, _homeIn;
        private static int _spanLeft;
        private static (int Roof, int Floor)[] _spans = [];

        private static bool BelowPort => _lair || _woods;

        private static int FinalPass => _woods ? TaughtPass : LastPass;

        private static float FarDepth => _woods ? WoodsFarDepth : PassDepth[0];

        // Проходит вдали: лес рисует его за ближними рощами
        private static bool BehindKelp => _woods && _stage == Stage.Far;

        private static void ResetWoods()
        {
            _woodsIn = Main.rand.Next(WoodsMinTicks, WoodsMaxTicks);
            _homeIn = 0;
            _out = false;
        }

        // Каждый тик. Срок идёт, только пока игрок в лесу
        private static void UpdateWoods(Player player)
        {
            if (_homeIn > 0)
                _homeIn--;
            else if (_out && !NearLair(player.Center))
                _out = false;
            if (!player.active || player.dead || !InWoods() || --_woodsIn > 0)
                return;
            _woodsIn = TryProwl(player) ? Main.rand.Next(WoodsMinTicks, WoodsMaxTicks) : Main.rand.Next(WoodsRetryMinTicks, WoodsRetryMaxTicks);
        }

        private static bool InWoods() => TideAtmosphere.Presence > 0.7f && TideAtmosphere.DepthLevel is > 1f and < 2f;

        // false — здесь или сейчас нельзя: рядом его лежбище, игрок в колоколе, вода тесная, мимо идёт великан (ForestGiants)
        internal static bool TryProwl(Player player)
        {
            if (_active || _homeIn > 0 || ForestGiants.Active || AltarScare.Running || player.dead || !InWoods() || TideAtmosphere.Submersion < 0.5f || !TideFishSchools.Enabled
                || Main.CurrentFrameFlags.AnyActiveBossNPC || !BlackForestSystem.HasLair || NearLair(player.Center)
                || player.GetModPlayer<DeepBeastPlayer>().TookEye)
                return false;
            MeasureWoods(player);
            WoodsSpan(player.Center.X, out float roof, out float floor);
            if (floor - roof < WoodsRoomTiles * 16f || WaterShare(player.Center.Y) < WoodsWaterShare)
                return false;

            Reset();
            _woods = true;
            _out = true;
            _refugeTop = [];
            _refugeBottom = [];
            _surfaceY = NobodysShoreWorldData.ZoneBottomY[0] * 16f - SkyPx;
            _lowestY = NobodysShoreWorldData.ZoneBottomY[1] * 16f;
            _anchor = player.Center;
            _dir = Main.rand.NextBool() ? 1f : -1f;
            _pass = 0;
            Enter(Stage.Omen);
            _active = true;
            TideFishSchools.Scare(player.Center + new Vector2(-_dir * 900f, 300f), 4000f);
            return true;
        }

        private static void EndProwl()
        {
            _woods = false;
            _homeIn = HomewardTicks;
        }

        // Вернулось, а игрок у логова: вплывает в зев из-за края кадра и ложится
        private static void SwimHome(Player player)
        {
            float side = BlackForestSystem.MouthSide, edge = player.Center.X + side * (HalfView + EnterPx);
            BlackForestSystem.LairSpan(BlackForestSystem.MouthX, out float roof, out float floor);
            float x = side > 0f ? Math.Max(edge, BlackForestSystem.MouthX) : Math.Min(edge, BlackForestSystem.MouthX);
            _head = Place(new Vector2(x, (roof + floor) * 0.5f), HomewardDepth);
            _heading = new Vector3(-side, 0f, 0f);
            _dir = -side;
            _speed = ReturnSpeed;
            StartTrail();
            SoundEngine.PlaySound(DistantRoar with { Volume = 0.6f, Pitch = -0.9f }, Apparent(_head));
            GoToBed();
        }

        #region Ярусы

        private static void MeasureWoods(Player player)
        {
            Point from = player.Center.ToTileCoordinates();
            int half = (int)((HalfView + SpanBeyondPx) / 16f) / BlackForestSystem.ProfileStep;
            _spanLeft = from.X - half * BlackForestSystem.ProfileStep;
            if (_spans.Length != half * 2 + 1)
                _spans = new (int, int)[half * 2 + 1];

            for (int side = -1; side <= 1; side += 2)
            {
                (int Roof, int Floor) span = (from.Y - SpanReachTiles, from.Y + SpanReachTiles);
                int y = from.Y;
                for (int i = 0; i <= half; i++)
                {
                    int x = from.X + side * i * BlackForestSystem.ProfileStep;
                    // Сплошная скала — плывёт за ней, на прежней высоте
                    if (FindOpen(x, ref y))
                    {
                        span = (RockFrom(x, y, -1), RockFrom(x, y, 1));
                        y = Math.Clamp(from.Y, span.Roof + 1, Math.Max(span.Floor - 1, span.Roof + 1));
                    }
                    _spans[half + side * i] = span;
                }
            }
        }

        private static bool FindOpen(int x, ref int y)
        {
            for (int i = 0; i <= SpanSearchTiles; i++)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    if (SightVision.BlocksSight(x, y + side * i))
                        continue;
                    y += side * i;
                    return true;
                }
            }
            return false;
        }

        // Первая строка толщи вверх или вниз от y
        private static int RockFrom(int x, int y, int step)
        {
            int run = 0;
            for (int i = 0; i < SpanReachTiles; i++, y += step)
            {
                run = SightVision.BlocksSight(x, y) ? run + 1 : 0;
                if (run == RockTiles)
                    return y - step * (RockTiles - 1);
            }
            return y;
        }

        private static void WoodsSpan(float worldX, out float roof, out float floor)
        {
            float at = Math.Clamp((worldX / 16f - _spanLeft) / BlackForestSystem.ProfileStep, 0f, _spans.Length - 1.001f);
            int i = (int)at;
            roof = MathHelper.Lerp(_spans[i].Roof, _spans[i + 1].Roof, at - i) * 16f;
            floor = MathHelper.Lerp(_spans[i].Floor, _spans[i + 1].Floor, at - i) * 16f;
        }

        #endregion
    }
}
