using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using SoADev.Common.Players;
using SoADev.Common.Systems.BlackForest;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Осада укрытия раковины-молчуньи (SilenceTrial). Она захлопывается, стоит к ней подплыть, и чудовище приходит на
    // стук: предвестие, а потом оно обходит каменный навес, под которым она лежит, и светит во все его щели — со входа,
    // сквозь пролом в крыше, с дальнего входа и ещё раз сверху. Последним гасит глаза и слушает. Каждый раз тёмный угол
    // другой: за светом надо переплывать, но тихо — на шум оно бросит обход и заглянет оттуда, откуда шумного видно.
    // Это та же охота в лесу: увидело — бросится, и камень не спасёт. Не нашло — уплывает, осада выдержана
    public sealed partial class DeepBeast
    {
        private const int SiegeStops = 4;
        private const float StopAside = 7f * 16f, StopRise = 7f * 16f;      // от входа вбок и над дном
        private const float StopAbove = 13f * 16f;                          // над крышей
        private const float CornerAside = 7f * 16f, CornerRise = 15f * 16f; // дальний вход огибает: оттуда разворачивается лицом
        private const float SiegeSpread = 190f;         // водит светом по укрытию, а не вокруг
        private const float SiegeRange = 14f * 16f;     // уплыл от укрытия дальше — это уже обычная охота

        private static bool _siege;
        private static float _cornerSide;               // с этой стороны ещё огибает угол, осматривать рано; 0 — нет

        internal static bool Besieging => _active && _siege;

        // Последняя осада кончилась тем, что оно никого не нашло
        internal static bool SiegeHeld { get; private set; }

        // Бывает ли здесь осада вообще: навес стоит только в новых мирах, а зверя можно выключить или лишить глаза
        internal static bool CanBesiege(Player player)
            => !BlackForestSystem.Shelter.IsEmpty && TideFishSchools.Enabled && !player.GetModPlayer<DeepBeastPlayer>().TookEye;

        // false — сейчас нельзя: оно уже охотится, рядом босс или игрок не в воде
        internal static bool TryBesiege(Player player)
        {
            if (_active && !Asleep || !CanBesiege(player) || player.dead || !InWoods() || TideAtmosphere.Submersion < 0.5f
                || AltarScare.Running || Main.CurrentFrameFlags.AnyActiveBossNPC)
                return false;

            MeasureWoods(player);
            BeginProwl(player, -BlackForestSystem.MouthSide);
            _pass = TaughtPass;
            _siege = true;
            SiegeHeld = false;
            return true;
        }

        private static void WatchSiege(Player player)
        {
            if (!_siege)
                return;
            Rectangle shelter = ShelterArea;
            float outside = Math.Max(Math.Max(shelter.Left - player.Center.X, player.Center.X - shelter.Right),
                Math.Max(shelter.Top - player.Center.Y, player.Center.Y - shelter.Bottom));
            if (player.dead || outside > SiegeRange || _stage == Stage.Leave)
                _siege = false;
        }

        private static Rectangle ShelterArea
        {
            get
            {
                Rectangle tiles = BlackForestSystem.Shelter;
                return new Rectangle(tiles.X * 16, tiles.Y * 16, tiles.Width * 16, tiles.Height * 16);
            }
        }

        private static void NextStop()
        {
            Rectangle shelter = ShelterArea;
            _prowl = false;
            _cornerSide = 0f;
            _suspect = new Vector2(shelter.Center.X, shelter.Bottom - 40f);
            float near = BlackForestSystem.MouthSide;       // приходит от входа в лес
            switch (SiegeStops - _spotsLeft)
            {
                case 0:
                    GoTo(Beside(near));
                    break;
                case 2:
                    RoundCorner(-near);
                    break;
                default:
                    GoTo(new Vector2(shelter.Center.X, shelter.Top - StopAbove));
                    break;
            }
        }

        private static void RoundCorner(float side)
        {
            _cornerSide = side;
            GoTo(Beside(side) + new Vector2(side * CornerAside, -CornerRise));
        }

        // Обогнуло угол — теперь к самому входу
        private static bool TurnsCorner()
        {
            if (_cornerSide == 0f)
                return false;
            GoTo(Beside(_cornerSide));
            _cornerSide = 0f;
            return true;
        }

        // Услышало: из трёх мест выбирает ближайшее, откуда шумного видно. Если не видно ниоткуда — остаётся где было
        private static void RushToNoise(Player player)
        {
            if (_heardIn > 0)
                return;
            Vector2 at = Apparent(_head);
            Rectangle shelter = ShelterArea;
            Vector2[] places = [Beside(-1f), Beside(1f), new(shelter.Center.X, shelter.Top - StopAbove)];
            Vector2? best = null;
            foreach (Vector2 place in places)
            {
                if (SeesThrough(place, player.Center) && (best is not { } known || Vector2.DistanceSquared(at, place) < Vector2.DistanceSquared(at, known)))
                    best = place;
            }
            _heardIn = HeardCooldown;
            _suspect = player.Center;
            if (best is not { } spot || Vector2.DistanceSquared(at, spot) < SpotReachPx * SpotReachPx)
                return;

            SoundEngine.PlaySound(DistantRoar with { Volume = 0.7f, Pitch = -0.5f }, Vector2.Lerp(player.Center, at, 0.5f));
            _peer = 0;
            _hurry = true;
            float side = Math.Sign(spot.X - shelter.Center.X);
            if (side != 0f && (at.X - shelter.Center.X) * side < shelter.Width / 2f)
                RoundCorner(side);
            else
                GoTo(spot);
        }

        // Уплывает поверх плиты, а не сквозь укрытие, и в сторону зала: с другой стороны от раковины глухая стена
        private static void TurnFromShelter()
        {
            _dir = BlackForestSystem.MouthSide;
            _passY = ShelterArea.Top - StopAbove;
        }

        private static Vector2 Beside(float side)
        {
            Rectangle shelter = ShelterArea;
            return new Vector2(shelter.Center.X + side * (shelter.Width / 2f + StopAside), shelter.Bottom - StopRise);
        }

        private static void GoTo(Vector2 spot)
        {
            _spot = new Vector2(spot.X, ClampHeight(spot.Y, spot.X - 60f, spot.X + 60f));
            _spotAge = 0;
        }

        // Пока не развернулось к укрытию, осмотр не в счёт
        private static bool TurnsToShelter()
            => _siege && ++_spotAge < SpotTimeout && Math.Abs(MathHelper.WrapAngle(AngleFromEye(_suspect) - HeadingAngle)) > GazeReach * 0.8f;
    }
}
