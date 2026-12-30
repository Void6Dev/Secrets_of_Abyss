using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using SoADev.Common.Graphics;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Укус не убил: игрок в пасти. Темнота и жевание, потом она светлеет, и видно, как зверь давится:
    // голову ведёт назад и вверх, горло ходит толчками. Рывок вперёд — и игрок вылетает кувырком
    // далеко вперёд, пока не ударится или не выдохнется. Зверь уходит (Stage.Leave)
    public sealed partial class DeepBeast
    {
        private const int ChewTicks = 46;           // темнота: держит
        private const int GagTicks = 44;            // давится, игрока видно в зубах
        private const int ThrustTicks = 12;         // рывок головы, на нём и выплёвывает
        private const int LaunchAt = 3;             // на каком тике рывка
        private const float SpitBlack = 0.6f;       // начал давиться — темнота разом светлеет

        private const float MouthAhead = 0.62f;     // где в голове держит, доля её длины
        private const float MouthDrop = 14f;        // и насколько ниже оси, px
        private const float LipAhead = 0.82f, LipDrop = 44f;        // откуда вылетает: между раскрытых челюстей
        private const float HoldDepth = 10f;        // голова целиком поверх мира
        private const float GagBack = 74f, GagUp = 30f, GagTilt = 0.30f;
        private const float GagShake = 5f;
        private const float ThrustPx = 105f, ThrustTilt = -0.12f;

        private const int FlingTicks = 36;
        private const float FlingSpeed = 38f, FlingEndSpeed = 6f;   // в воде тело сдвигается на половину скорости
        private const float FlingLift = 0.24f;      // вверх на столько от хода вперёд
        private const float LiftFrom = 0.12f, LiftFull = 0.3f;      // сперва прямо из пасти, потом вверх; доли полёта
        private const int FlingTurns = 2;
        private static readonly Vector3 FlingLight = new(0.85f, 0.95f, 1f);     // без него кувырок тонет в темноте
        private static readonly Vector3 TeethLight = new(0.45f, 0.50f, 0.55f);
        private const float ShowFade = 0.06f;
        private const float SlamShare = 0.25f;      // прошёл меньше этой доли хода — ударился
        private const int SpitImmuneTicks = 120;

        private static Vector2 _held;               // где схватило, px мира
        private static bool _spat;
        private static int _fling;                  // тиков полёта осталось
        private static float _flingDir, _spin;
        private static float _shown;                // игрок нарисован ещё раз поверх воды, 0..1
        private static Vector2 _flingFrom;          // где игрок был тик назад

        private static void StartChew(Vector2 at)
        {
            _held = at;
            _blackHold = ChewTicks;
            Enter(Stage.Chew);
        }

        private static void UpdateChew(Player player)
        {
            _reaching = true;       // схватить могло и в корабле: пока держит, борт его не выталкивает
            _speed = 0f;
            _emerge = 1f;
            _heading = SafeUnit(Vector3.Lerp(_heading, new Vector3(_dir, 0f, 0f), 0.08f), _heading);

            int gag = _stageAge - ChewTicks, thrust = gag - GagTicks;
            if (gag == 0)
            {
                _blackHold = 0;
                _black = SpitBlack;
                SoundEngine.PlaySound(DoubtSnort with { Pitch = -0.6f }, _held);
            }

            Vector2 offset = Vector2.Zero;
            float tilt = 0f;
            if (gag < 0)
                _jaw = 0.12f + 0.10f * MathF.Max(MathF.Sin(_stageAge * 0.4f), 0f);
            else if (thrust < 0)
            {
                // Три толчка горлом, каждый сильнее; к последнему голова отведена до конца
                float t = gag / (float)GagTicks;
                float back = MathHelper.SmoothStep(0f, 1f, t);
                float heave = MathF.Pow(MathF.Abs(MathF.Sin(t * MathHelper.Pi * 3f)), 3f) * (0.4f + 0.6f * t);
                offset = new Vector2(-GagBack * back - 14f * heave, -GagUp * back) + Main.rand.NextVector2Circular(GagShake, GagShake) * t;
                tilt = GagTilt * back + 0.10f * heave;
                _jaw = 0.14f + 0.22f * heave;
                if (gag % (GagTicks / 3) == GagTicks / 6)
                {
                    SoundEngine.PlaySound(SoundID.NPCDeath13 with { Volume = 0.35f + 0.3f * t, Pitch = -0.8f }, _held);
                    ScreenShake.Punch(_held, new Vector2(-_dir, 0f), 2f + 3f * t, 8f, 12, uniqueIdentity: "SoADeepBeastGag");
                    Froth(MouthWorld(), 8, 4f);
                }
            }
            else
            {
                float t = MathHelper.Clamp(thrust / (float)(LaunchAt + 2), 0f, 1f);
                offset = Vector2.Lerp(new Vector2(-GagBack, -GagUp), new Vector2(ThrustPx, 6f), 1f - (1f - t) * (1f - t));
                tilt = MathHelper.Lerp(GagTilt, ThrustTilt, t);
                _jaw = MathHelper.Lerp(0.3f, 1f, t);
            }

            // Всё тело разом: так шея не ломается, когда голова идёт назад
            var rest = new Vector2(_held.X - _dir * HeadLength * MouthAhead, _held.Y - MouthDrop);
            Vector3 move = Place(rest + new Vector2(offset.X * _dir, offset.Y), HoldDepth) - _head;
            Shift(gag < 0 ? move * 0.14f : thrust < 0 ? move * 0.5f : move * 0.8f);
            _headTilt = -_dir * tilt;

            if (thrust < LaunchAt)
                Hold(player, gag >= 0);
            else if (thrust == LaunchAt)
                Launch(player);
            if (thrust < ThrustTicks)
                return;

            _noise = 0f;
            _calm = CalmTicks;      // иначе в логове тут же бросилось бы снова
            Enter(Stage.Leave);
            _dir = -_dir;
            _spat = true;
        }

        private static void Shift(Vector3 by)
        {
            _head += by;
            for (int i = 0; i < _trail.Length; i++)
                _trail[i] += by;
        }

        private static Vector2 MouthWorld() => Apparent(_head + _heading * (HeadLength * MouthAhead)) + new Vector2(0f, MouthDrop);

        private static void Hold(Player player, bool carried)
        {
            player.RemoveAllGrapplingHooks();
            if (player.mount.Active)
                player.mount.Dismount(player);
            // В зубах едет вместе с головой, но в блоки его не затащит
            Vector2 next = carried ? MouthWorld() : _held;
            if (!Collision.SolidCollision(next - player.Size / 2f, player.width, player.height))
                player.Center = next;
            if (carried)
            {
                _shown = 1f;
                Lighting.AddLight(player.Center, TeethLight);
            }
            player.velocity = Vector2.Zero;
            player.fallStart = (int)(player.position.Y / 16f);
            player.immune = true;
            player.immuneTime = Math.Max(player.immuneTime, 2);
        }

        private static void Launch(Player player)
        {
            // По шагу: от зубов до губ может стоять блок
            Vector2 lip = Apparent(_head + _heading * (HeadLength * LipAhead)) + new Vector2(0f, LipDrop);
            Vector2 step = (lip - player.Center) / 12f;
            for (int i = 0; i < 12 && !Collision.SolidCollision(player.position + step, player.width, player.height); i++)
                player.position += step;

            _fling = FlingTicks;
            _flingDir = _dir;
            _flingFrom = player.position;
            _spin = 0f;
            player.velocity = new Vector2(_dir * FlingSpeed, 0f);
            player.immune = true;
            player.immuneTime = SpitImmuneTicks;

            Vector2 at = player.Center;
            SoundEngine.PlaySound(SoundID.NPCDeath13 with { Volume = 1f, Pitch = -0.5f }, at);
            SoundEngine.PlaySound(HuntRoar with { Volume = 0.8f, Pitch = -0.35f }, at);
            ScreenShake.Punch(at, new Vector2(_dir, 0f), 18f, 8f, 36, uniqueIdentity: "SoADeepBeast");
            RoarShockwaveFx.Trigger(at, 30f, 0.5f);
            Froth(at, 60, 16f);
        }

        // Пузыри и кровь из пасти
        private static void Froth(Vector2 at, int count, float speed)
        {
            for (int i = 0; i < count; i++)
                Dust.NewDustPerfect(at + Main.rand.NextVector2Circular(18f, 22f), i % 4 == 0 ? DustID.Blood : DustID.BubbleBurst_White,
                    new Vector2(_dir * Main.rand.NextFloat(0.2f, 1f) * speed, Main.rand.NextFloat(-0.3f, 0.2f) * speed), 60, default,
                    Main.rand.NextFloat(1f, 1.9f));
        }

        // Полёт идёт сам по себе, что бы ни делал зверь. Управление отдаёт, когда выдохся
        private static void UpdateFling(Player player)
        {
            if (_stage != Stage.Chew && _fling <= 0)
                _shown = Math.Max(_shown - ShowFade, 0f);
            if (_fling <= 0 && _spin == 0f)
                return;
            if (player.dead || !player.active)
            {
                StopFling();
                return;
            }

            if (_fling > 0)
            {
                float t = 1f - _fling / (float)FlingTicks;
                float speed = FlingEndSpeed + (FlingSpeed - FlingEndSpeed) * MathF.Pow(1f - t, 1.5f);
                float went = (player.position.X - _flingFrom.X) * _flingDir;
                if (_fling < FlingTicks && went < speed * 0.5f * SlamShare || player.grappling[0] >= 0)
                {
                    Slam(player, speed);
                    return;
                }
                _flingFrom = player.position;
                Lighting.AddLight(player.Center, FlingLight);
                player.velocity = new Vector2(_flingDir * speed, -FlingLift * speed * (1f - 1.4f * t)
                    * MathHelper.Clamp((t - LiftFrom) / (LiftFull - LiftFrom), 0f, 1f));
                player.fallStart = (int)(player.position.Y / 16f);
                _spin = _flingDir * MathHelper.TwoPi * FlingTurns * (1f - (1f - t) * (1f - t));
                for (int i = 0; i < 3; i++)
                    Dust.NewDustPerfect(player.Center + Main.rand.NextVector2Circular(14f, 20f), DustID.BubbleBurst_White,
                        player.velocity * Main.rand.NextFloat(0.05f, 0.2f), 80, default, Main.rand.NextFloat(0.9f, 1.5f));
                if (--_fling == 0)
                    _spin = 0f;     // полное число оборотов: уже стоит прямо
            }
            else
            {
                // После удара доворачивается
                _spin = MathHelper.WrapAngle(_spin) * 0.8f;
                if (Math.Abs(_spin) < 0.03f)
                    _spin = 0f;
            }
            player.fullRotation = _spin;
            player.fullRotationOrigin = player.Size / 2f;
        }

        // Блок на пути: удар без урона, отскок
        private static void Slam(Player player, float speed)
        {
            _fling = 0;
            player.velocity = new Vector2(-_flingDir * 4f, -2f);
            if (speed < FlingSpeed * 0.3f)
                return;
            SoundEngine.PlaySound(SoundID.Dig with { Volume = 1f, Pitch = -0.5f }, player.Center);
            ScreenShake.Punch(player.Center, new Vector2(_flingDir, 0f), 8f, 9f, 18, uniqueIdentity: "SoADeepBeastSlam");
        }

        // Вода и фильтр охоты съедают игрока до тени, а кувырок должен быть виден. В зубах голова ложится сверху
        private static void DrawSpat(SpriteBatch sb)
        {
            Player player = Main.LocalPlayer;
            if (_shown <= 0f || player.dead)
                return;
            sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, Main.DefaultSamplerState, DepthStencilState.None,
                Main.Rasterizer, null, Main.Transform);
            Main.PlayerRenderer.DrawPlayer(Main.Camera, player, player.position + new Vector2(0f, player.gfxOffY),
                player.fullRotation, player.fullRotationOrigin, 1f - _shown);
            sb.End();
        }

        private static void StopFling()
        {
            _shown = 0f;
            if (_fling <= 0 && _spin == 0f)
                return;
            _fling = 0;
            _spin = 0f;
            Main.LocalPlayer.fullRotation = 0f;
        }
    }
}
