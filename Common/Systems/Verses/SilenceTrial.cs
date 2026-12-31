using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using SoADev.Common.Graphics.Atmosphere;
using SoADev.Common.Graphics.Particles;

namespace SoADev.Common.Systems.Verses
{
    // Раковина в тупике верхнего этажа лежит под каменным навесом и поёт, только пока рядом никого. Подплывёшь —
    // захлопнется, и на стук приходит змей: обходит навес и светит во все щели (DeepBeast.Siege). Пересидел его в укрытии,
    // не попался — раковина просыпается. Пока он рядом, захлопнутая пускает пузыри: воздуха хватит до конца (VerseAirPlayer).
    //
    // Где навеса нет (старый мир) или змея не будет никогда, остаётся тишина: шумит быстрое движение, чем ближе — тем
    // громче для неё; спугнул — захлопнулась, подобрался вплотную и дал привыкнуть — проснулась.
    // Идёт у своего игрока, на чужого не отзывается
    public static class SilenceTrial
    {
        private const float EarRangePx = 15f * 16f;
        private const float CalmRangePx = 4.5f * 16f;
        private const float QuietSpeed = 1.2f;         // px/тик; обычный шаг — 3
        private const float VerticalShare = 0.5f;      // погружение тише рывка вбок
        private const float NoisePerSpeed = 0.016f;
        private const float NoiseDecay = 0.009f;
        private const float CalmNoise = 0.55f;
        private const int CalmTicks = 150;
        private const int ClosedTicks = 5 * 60;
        private const float KnockRangePx = 5f * 16f;   // ближе — захлопывается, и начинается осада
        private const int FailedTicks = 15 * 60;       // попался или уплыл — столько ждать новой попытки

        private static int _closed;

        // Змей ищет игрока в её укрытии
        public static bool Besieged { get; private set; }

        // Насколько она насторожена и насколько уже привыкла, 0..1
        public static float Noise { get; private set; }
        public static float Trust { get; private set; }
        public static bool Closed => _closed > 0 || Besieged;

        internal static void Reset()
        {
            _closed = 0;
            Besieged = false;
            Noise = Trust = 0f;
        }

        internal static void Update(Player player)
        {
            int index = VerseSystem.IndexOf(VerseTrial.Silence);
            if (index < 0 || VerseSystem.IsAwake(index))
            {
                Reset();
                return;
            }
            if (Besieged)
            {
                WatchSiege(player, index);
                return;
            }
            if (_closed > 0)
            {
                _closed--;
                Noise = Trust = 0f;
                return;
            }

            Vector2 center = VerseSystem.Shells[index].Center;
            float distance = player.Distance(center);
            if (DeepBeast.CanBesiege(player))
            {
                Noise = Trust = 0f;
                if (distance < KnockRangePx && DeepBeast.TryBesiege(player))
                {
                    Startle(center);
                    Besieged = true;
                }
                return;
            }
            bool heard = player.active && !player.dead && distance < EarRangePx;
            float loudness = 0f;
            if (heard)
            {
                loudness = Loudness(player);
                loudness *= MathHelper.Lerp(1f, 0.35f, distance / EarRangePx);
            }

            Noise = loudness > 0f ? Noise + loudness : Math.Max(0f, Noise - NoiseDecay);
            if (Noise >= 1f)
            {
                Startle(center);
                return;
            }

            bool settling = heard && distance < CalmRangePx && Noise < CalmNoise;
            Trust = MathHelper.Clamp(Trust + (settling ? 1f : -1.5f) / CalmTicks, 0f, 1f);
            if (Trust >= 1f)
                VerseSystem.RequestAwaken(index);
        }

        // Проснётся, когда змей уплывёт ни с чем. Запрос повторяется, пока сервер не ответит
        private static void WatchSiege(Player player, int index)
        {
            if (DeepBeast.Besieging)
                return;
            if (DeepBeast.SiegeHeld && !player.dead)
            {
                VerseSystem.RequestAwaken(index);
                return;
            }
            Besieged = false;
            _closed = FailedTicks;
        }

        // Насколько игрок сейчас шумит, за тик. Тем же слухом слышит его змей в логове (DeepBeast.Lair)
        internal static float Loudness(Player player)
        {
            float speed = Math.Abs(player.velocity.X) + Math.Abs(player.velocity.Y) * VerticalShare;
            return Math.Max(0f, speed - QuietSpeed) * NoisePerSpeed;
        }

        private static void Startle(Vector2 center)
        {
            _closed = ClosedTicks;
            Noise = Trust = 0f;
            SoundEngine.PlaySound(SoundID.Item50 with { Pitch = -0.7f, Volume = 0.8f }, center);
            for (int i = 0; i < 18; i++)
            {
                SoAParticles.SpawnBubble(center + Main.rand.NextVector2Circular(26f, 14f), Main.rand.NextVector2Circular(3f, 2.4f),
                    Main.rand.NextFloat(3f, 6f), VerseSong.AlarmColor);
            }
        }
    }
}
