using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using SoADev.Common.Graphics;
using SoADev.Common.Systems.CloakArena;

namespace SoADev.Content.NPCs.Bosses
{
    // Общее для рисунка атак: перо, дуги, цвета и кто что рисует. Сами рисунки и звуки — в файлах атак. Всё — звёзды,
    // линии и дуги в арт-пикселях, теми же цветами, что и сам скиталец; золото — только у шнурка
    public partial class VoidWanderer
    {
        internal static readonly Color Thread = new(255, 236, 176);      // нить, которой зашита ночь
        private static readonly Color Gold = new(255, 222, 122), GoldDark = new(205, 148, 44), GoldEdge = new(54, 28, 22);

        // ---------- ПЕРО ----------

        // Ставит арт-пиксели подряд и рисует их полосами: соседние в одной строке или колонке — один
        // прямоугольник. edge — кромка вокруг, px
        internal ref struct Pen
        {
            private readonly SpriteBatch _sb;
            private readonly Color _color;
            private readonly int _edge;
            private Point _start, _last;
            private bool _down;

            public Pen(SpriteBatch sb, Color color, int edge)
            {
                _sb = sb;
                _color = color;
                _edge = edge;
                _start = _last = default;
                _down = false;
            }

            public void Put(int x, int y)
            {
                var p = new Point(x, y);
                if (_down)
                {
                    if (p == _last)
                        return;
                    bool near = Math.Abs(p.X - _last.X) + Math.Abs(p.Y - _last.Y) == 1;
                    if (near && (p.Y == _start.Y && _last.Y == _start.Y || p.X == _start.X && _last.X == _start.X))
                    {
                        _last = p;
                        return;
                    }
                    Lift();
                }
                _start = _last = p;
                _down = true;
            }

            public void Lift()
            {
                if (!_down)
                    return;
                _down = false;
                int x = Math.Min(_start.X, _last.X), y = Math.Min(_start.Y, _last.Y);
                Pixels(_sb, new Vector2(x * 2 - _edge, y * 2 - _edge), (Math.Abs(_last.X - _start.X) + 1) * 2 + _edge * 2,
                    (Math.Abs(_last.Y - _start.Y) + 1) * 2 + _edge * 2, _color);
            }
        }

        internal static void DrawArc(SpriteBatch sb, Vector2 center, float radius, float from, float length, Color color, int edge)
        {
            if (radius < 3f || length <= 0f || color.PackedValue == 0)
                return;
            // вне экрана не считаем: кольца шире кадра
            float step = 1.6f / radius;
            var pen = new Pen(sb, color, edge);
            Rectangle seen = new((int)Eye.X - 40, (int)Eye.Y - 40, Main.screenWidth + 80, Main.screenHeight + 80);
            for (float a = 0f; a <= length; a += step)
            {
                Vector2 p = center + (from + a).ToRotationVector2() * radius;
                if (seen.Contains((int)p.X, (int)p.Y))
                    pen.Put((int)MathF.Floor(p.X / 2f), (int)MathF.Floor(p.Y / 2f));
                else
                    pen.Lift();
            }
            pen.Lift();
        }

        // ---------- КАЖДЫЙ ТИК ----------

        // Вспышка звезды на посохе, 0..1
        private float AttackFlare => State switch
        {
            EState.Three => LungeFlare(LungeClock(0)),
            EState.Patches => PatchFlare,
            EState.Comet => Pulse(Ramp(Timer, CometFirst - 16, CometFirst + 4)),
            EState.Pole => 0.8f * Ramp(Timer, PoleRise - 20, PoleRise),
            EState.Sun => SunFlare,
            EState.Ladder => LadderFlare,
            _ => 0f,
        };

        private static float Pulse(float t) => t is > 0f and < 1f ? MathF.Sin(t * MathHelper.Pi) : 0f;

        private bool _burst;            // лопнувший мешок уже показан

        private void UpdateAttackVisuals()
        {
            if (State != EState.Dazed)
                _burst = false;
            switch (State)
            {
                case EState.Sack when Eating: SuckDust(); break;
                case EState.Cord: CordDust(); break;
                case EState.Flip: LiftDust(); break;
                case EState.Sun: SunDust(); break;
                case EState.Cannons: CannonsDust(); break;
                case EState.Pole: PoleFx(); break;
                case EState.Ladder: LadderFx(); break;
                case EState.End: EndFx(); break;
                case EState.Plea: PleaFx(); break;
                case EState.Slain: SlainFx(); break;
                case EState.Spared: SparedFx(); break;
                // Счёт с нуля — только у лопнувшего мешка. С запасом: пакет сервера может прийти уже не с нулём
                case EState.Dazed when Timer is >= 1f and < 9f && !_burst:
                    _burst = true;
                    BurstSack();
                    break;
            }
        }

        // Мусор в арене всплывает: сейчас всё перевернётся
        private void LiftDust()
        {
            float grip = Flipped ? 1f : Ramp(Timer, 6f, FlipWarn);
            for (int i = 0; i < 5; i++)
            {
                if (Main.rand.NextFloat() > grip)
                    continue;
                Vector2 at = Main.LocalPlayer.Center + new Vector2(Main.rand.NextFloat(-900f, 900f), Main.rand.NextFloat(-520f, 520f));
                if (CloakArenaSystem.Inside(at))
                    Spark(at, new Vector2(0f, -2f - 5f * grip), Main.rand.NextFloat(0.8f, 1.2f));
            }
        }

        // Шов лопнул: всё проглоченное вылетает вверх
        private void BurstSack()
        {
            Vector2 mouth = Mouth;
            SoundEngine.PlaySound(SoundID.DD2_ExplosiveTrapExplode with { Pitch = 0.2f, Volume = 1f }, mouth);
            SoundEngine.PlaySound(SoundID.Item25 with { Pitch = 0.5f, Volume = 0.9f }, mouth);
            Shake(mouth, 7f);
            for (int i = 0; i < 70; i++)
                Spark(mouth + Main.rand.NextVector2Circular(60f, 50f), new Vector2(Main.rand.NextFloat(-6f, 6f), Main.rand.NextFloat(-11f, 1f)), Main.rand.NextFloat(1f, 1.6f));
        }

        // Тяжёлый удар: толчок, а сильный ещё и бросает камеру вперёд
        private static void Shake(Vector2 at, float strength)
        {
            ScreenShake.Punch(at, Vector2.UnitY, strength, 8f, 18, 1600f, "SoADev:VoidWanderer");
            if (strength >= 5f && Main.LocalPlayer.Distance(at) < 1600f)
                CameraFocusFx.ZoomPunch(strength * 0.005f);
        }

        private void AttackSounds()
        {
            switch (State)
            {
                case EState.Sack: SackSounds(); break;
                case EState.Stars: StarsSounds(); break;
                case EState.Patches: PatchesSounds(); break;
                case EState.Comet: CometSounds(); break;
                case EState.Cord: CordSounds(); break;
                case EState.Flip: FlipSounds(); break;
                case EState.Sun: SunSounds(); break;
                case EState.Cannons: CannonsSounds(); break;
                case EState.Pole: PoleSounds(); break;
                case EState.Ladder: LadderSounds(); break;
                case EState.End: EndSounds(); break;
                case EState.Plea: PleaSounds(); break;
                case EState.Slain: SlainSounds(); break;
                case EState.Spared: SparedSounds(); break;
            }
        }

        // ---------- РИСУНОК ----------

        // Под ним
        private void DrawAttackUnder(SpriteBatch sb)
        {
            switch (Drawn)
            {
                case EState.Dash: DrawDash(sb); break;
                case EState.Sack: DrawDraught(sb); break;
                case EState.Stars: DrawFigure(sb); break;
                case EState.Comet: DrawComet(sb); break;
                case EState.Three: DrawLunges(sb); break;
                case EState.Flip: DrawFlip(sb); break;
                case EState.Cannons: DrawCannons(sb); break;
                case EState.Pole: DrawPole(sb); break;
                case EState.Ladder: DrawLadder(sb); break;
                case >= EState.End: DrawEnd(sb); break;
            }
        }

        // Над ним
        private void DrawAttackOver(SpriteBatch sb)
        {
            switch (Drawn)
            {
                case EState.Sack when _meal.Count > 0: DrawSwallowed(sb); break;
                case EState.Patches: DrawStab(sb); break;
                case EState.Cord: DrawCord(sb); break;
                case EState.Dazed: DrawDazed(sb); break;
                case EState.Pole: DrawWind(sb, 1); break;
                case EState.Ladder: DrawLadderOver(sb); break;
                case EState.Plea: DrawPlea(sb); break;
                case >= EState.End: DrawLostStar(sb); break;
            }
        }

        // Звёзды вокруг шляпы: сбит с толку. Задняя половина круга прячется за шляпой
        private void DrawDazed(SpriteBatch sb)
        {
            Vector2 hat = (StarWorld(Star.CrownBack) + StarWorld(Star.CrownFront)) / 2f - new Vector2(0f, 10f);
            float fade = 1f - Ramp(Timer, DazedTicks - 14, DazedTicks);
            for (int i = 0; i < 5; i++)
            {
                float angle = Timer * 0.085f + i * MathHelper.TwoPi / 5f;
                float depth = MathF.Sin(angle);
                Vector2 at = hat + new Vector2(MathF.Cos(angle) * 52f, depth * 13f);
                DrawStar(sb, Snap(at), depth > 0f ? 3 : 1, true, 1f, 0f, fade * (depth > 0f ? 1f : 0.5f));
            }
        }
    }
}
