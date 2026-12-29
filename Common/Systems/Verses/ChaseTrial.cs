using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using SoADev.Common.Graphics.Particles;

namespace SoADev.Common.Systems.Verses
{
    // Раковина Проплешины свою ноту упустила: та срывается с места, стоит подплыть, уходит над дном к дальнему
    // краю чаши — мимо алтаря и печати — и возвращается домой чуть выше. Рядом с игроком она рвётся вперёд,
    // издали поджидает; отстал совсем — возвращается одна. Вернулись вместе — раковина проснулась.
    //
    // Путь строится на ходу, по столбцу за шаг: у клиента в мультиплеере дальний край ещё не загружен.
    // Идёт у своего игрока
    public static class ChaseTrial
    {
        private const float StartRangePx = 7f * 16f;
        private const float NearPx = 6f * 16f, FarPx = 17f * 16f;     // между ними скорость падает
        private const float LostPx = 38f * 16f;
        private const float FastSpeed = 4.4f, SlowSpeed = 0.7f;       // px/тик
        private const int RestTicks = 4 * 60;                         // до следующей попытки

        private const int ColumnStep = 3;                             // тайлов между точками пути
        private const int ScanUp = 70, ScanDown = 70, Clearance = 4;
        private const float MaxClimb = 1.4f;                          // тайлов по вертикали на тайл пути
        private const int MaxOneWay = 130;
        private const float BeyondAltar = 1.9f;                       // дальний край чаши: столько же за алтарём, сколько до него

        private static bool _running;
        private static int _rest;
        private static Vector2 _position;
        private static Vector2 _next;
        private static int _direction;
        private static int _oneWay;            // тайлов до разворота
        private static int _travelled;
        private static bool _returning, _homing;
        private static int _tick;

        public static bool Running => _running;

        internal static void Reset()
        {
            _running = _returning = _homing = false;
            _rest = _travelled = _tick = 0;
        }

        internal static void Update(Player player)
        {
            int index = VerseSystem.IndexOf(VerseTrial.Chase);
            if (index < 0 || VerseSystem.IsAwake(index))
            {
                _running = false;
                return;
            }

            Vector2 home = VerseSystem.Shells[index].Center;
            if (!_running)
            {
                if (_rest > 0)
                    _rest--;
                else if (!player.dead && player.WithinRange(home, StartRangePx))
                    Break(home);
                return;
            }

            float distance = player.Distance(_position);
            if (player.dead || distance > LostPx)
            {
                GiveUp(home);
                return;
            }

            float speed = MathHelper.Lerp(FastSpeed, SlowSpeed, MathHelper.Clamp((distance - NearPx) / (FarPx - NearPx), 0f, 1f));
            Vector2 toNext = _next - _position;
            if (toNext.Length() <= speed)
            {
                _position = _next;
                if (_homing)
                {
                    _running = false;
                    _rest = RestTicks;
                    VerseSystem.RequestAwaken(index);
                    return;
                }
                PlanNext(home);
            }
            else
                _position += Vector2.Normalize(toNext) * speed;

            Shine();
        }

        private static void Break(Vector2 home)
        {
            _running = true;
            _returning = _homing = false;
            _travelled = _tick = 0;
            _position = _next = home - new Vector2(0f, 24f);
            float toAltar = VerseSystem.AltarCenter.X - home.X;
            _direction = toAltar >= 0f ? 1 : -1;
            _oneWay = Math.Min(MaxOneWay, (int)(Math.Abs(toAltar) / 16f * BeyondAltar));
            SoundEngine.PlaySound(SoundID.Item29 with { Pitch = 0.4f, Volume = 0.5f }, home);
        }

        private static void GiveUp(Vector2 home)
        {
            _running = false;
            _rest = RestTicks;
            SoundEngine.PlaySound(SoundID.Item50 with { Pitch = -0.6f, Volume = 0.5f }, _position);
            Vector2 back = _position.DirectionTo(home) * 6f;
            for (int i = 0; i < 8; i++)
                SoAParticles.SpawnGlow(_position, back * Main.rand.NextFloat(0.4f, 1f), VerseSong.SongColor, 14f, 3f, 40);
        }

        // Туда — над самым дном, обратно — повыше, но так, чтобы успеть за ней и без ласт
        private static void PlanNext(Vector2 home)
        {
            _travelled += ColumnStep;
            if (!_returning && _travelled >= _oneWay)
                Turn();
            if (_returning && _travelled >= _oneWay)
            {
                _homing = true;
                _next = home;
                return;
            }

            Point at = _position.ToTileCoordinates();
            int column = at.X + _direction * ColumnStep;
            if (!TryFindSpan(column, at.Y, out int top, out int bottom))
            {
                // Стена: дальше некуда — назад, а на обратном пути сразу домой
                if (_returning)
                {
                    _homing = true;
                    _next = home;
                    return;
                }
                _oneWay = _travelled;
                Turn();
                return;
            }

            float sway = MathF.Sin(_travelled * 0.13f);
            float wanted = _returning ? bottom - 11f - 4f * sway : bottom - 7f - 3f * sway;
            wanted = bottom - top > Clearance * 2 ? MathHelper.Clamp(wanted, top + Clearance, bottom - Clearance) : (top + bottom) * 0.5f;
            wanted = MathHelper.Clamp(wanted, at.Y - ColumnStep * MaxClimb, at.Y + ColumnStep * MaxClimb);
            _next = new Vector2(column, wanted) * 16f + new Vector2(8f);
        }

        private static void Turn()
        {
            _returning = true;
            _direction = -_direction;
            _travelled = 0;
        }

        // Просвет столбца, в котором лежит y или ближайшая к нему пустота
        private static bool TryFindSpan(int x, int y, out int top, out int bottom)
        {
            top = bottom = y;
            const int Search = 9;
            int open = int.MinValue;
            for (int offset = 0; offset <= Search && open == int.MinValue; offset++)
            {
                if (!WorldGen.SolidTile(x, y - offset))
                    open = y - offset;
                else if (!WorldGen.SolidTile(x, y + offset))
                    open = y + offset;
            }
            if (open == int.MinValue || !WorldGen.InWorld(x, open, ScanUp + 10))
                return false;

            top = bottom = open;
            while (open - top < ScanUp && !WorldGen.SolidTile(x, top - 1))
                top--;
            while (bottom - open < ScanDown && !WorldGen.SolidTile(x, bottom + 1))
                bottom++;
            return true;
        }

        private static void Shine()
        {
            const float ShineLight = 0.45f;
            const int NoteEvery = 26;
            Lighting.AddLight(_position, VerseSong.SongColor.ToVector3() * ShineLight);
            SoAParticles.SpawnGlow(_position + Main.rand.NextVector2Circular(3f, 3f), Vector2.Zero, VerseSong.SongColor, 26f, 5f, 18);
            if (Main.rand.NextBool(4))
                SoAParticles.SpawnBubble(_position, Main.rand.NextVector2Circular(0.6f, 0.6f), Main.rand.NextFloat(2.5f, 4.5f), VerseSong.SongColor, 70);

            if (_tick++ % NoteEvery != 0)
                return;
            ReadOnlySpan<VerseMelody.Note> line = VerseMelody.Line(VerseTrial.Chase);
            VerseSong.Voice(_position, line[_tick / NoteEvery % line.Length].Semitone + Utils.FluteVoice.Octave, 0.7f);
            SoAParticles.SpawnGlint(_position, Color.White, 12f, 14);
        }
    }
}
