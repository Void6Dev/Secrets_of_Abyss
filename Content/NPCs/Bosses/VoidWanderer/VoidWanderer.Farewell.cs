using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using SoADev.Common.Graphics;

namespace SoADev.Content.NPCs.Bosses
{
    // Прощание. Добит — не умирает: рывок сквозь остаток неба, врата раскрываются, внутри его дом, и там его ждут
    // двое. Он снимает мешок и оставляет его игроку, кланяется, уходит в свет звезда за звездой и встаёт рядом
    // со своими; врата зашиваются золотой ниткой. Круг с мешком опускает игрока домой, на земле мешок
    // развязывается — там добыча. Босс жив до самого конца сцены (NPC едет вместе с мешком), иначе добыча осталась бы в небе
    public partial class VoidWanderer
    {
        // Тики прощания: рывок, у врат, снял мешок, поклон, выпрямился, уходит, дошёл, шьётся, зашито, вниз
        private const int FarewellRush = 34, FarewellGate = 170, FarewellOff = 188, FarewellBow = 232, FarewellUp = 284,
            FarewellGo = 300, FarewellIn = 366, FarewellSew = 446, FarewellSewn = 504, FarewellDown = 524;
        private const int SackFall = 22;                // мешок летит на круг
        private const float SackAside = 196f;
        private const float DescendRush = 23f;
        private const int HomeOpen = 22, HomeEnd = 46;  // круг на земле: мешок распахнулся; всё

        private int SackSide => _seed / 2 % 2 == 0 ? 1 : -1;
        private Vector2 SackRest => SceneAt + new Vector2(SackSide * SackAside, 6f);

        private int FarewellAct
        {
            get
            {
                if (_farewell < FarewellRush)
                    return PlantFirst;
                if (_farewell < FarewellGate)
                    return LeapFirst + 1;
                if (_farewell < FarewellOff)
                    return 0;
                if (_farewell < FarewellBow)
                    return _farewell < FarewellOff + 16 ? HeaveFirst : 0;       // через голову — и наземь
                return _farewell < FarewellUp ? BowFirst : 0;
            }
        }

        // true — сцена кончилась
        private bool SayFarewell(Player target, Vector2 stair)
        {
            if (_farewell == FarewellGate)
                FaceTarget(target);
            else if (_farewell == FarewellUp)
                NPC.direction = -NPC.direction;         // отвернулся от игрока, к своим

            if (_farewell < FarewellSewn)
                FlyTo(Vector2.Lerp(stair, GateAt + new Vector2(0f, 64f), Ease(Ramp(_farewell, FarewellRush, FarewellGate))), 1f, 30f);
            else
                FlyTo(SackRest - new Vector2(0f, 70f), 1f, 60f);        // звёзды ушли, остался мешок

            if (_home > 0)
                _home++;
            if (_home < HomeEnd)
                return false;
            NPC.velocity = Vector2.Zero;
            NPC.dontTakeDamage = false;
            if (Server)
                NPC.StrikeInstantKill();
            return true;
        }

        // Круг едет домой и мягко встаёт на то же место
        private void Descend()
        {
            if (_home > 0)
            {
                _rise = _riseSpeed = 0f;
                return;
            }
            float want = -MathHelper.Clamp(_rise * 0.035f, 1.4f, DescendRush);
            _riseSpeed = MathF.Max(MathHelper.Lerp(_riseSpeed, want, 0.05f), -_rise);
            if (_rise < 420f)
                _riseSpeed = MathF.Max(_riseSpeed, want);       // у земли тормозит сразу
            _rise += _riseSpeed;
            if (_rise > 0.5f)
                return;
            _rise = _riseSpeed = 0f;
            _home = 1;
            if (Server)
                NPC.netUpdate = true;
        }

        // Добит: вместо смерти — прощание. true — всё уже сыграно, можно гаснуть
        private bool DiesNow()
        {
            if (State == EState.Ladder && _home >= HomeEnd)
                return true;
            NPC.life = 1;
            NPC.dontTakeDamage = true;
            if (State != EState.Ladder)
            {
                Stage = EStage.Spent;
                Enter(EState.Ladder);
            }
            return false;
        }

        // ---------- ЗВУК ----------

        private void FarewellSounds()
        {
            switch (_farewell)
            {
                case 2:
                    SoundEngine.PlaySound(SoundID.Item35 with { Pitch = -0.8f, Volume = 1f }, NPC.Center);
                    SoundEngine.PlaySound(SoundID.DD2_ExplosiveTrapExplode with { Pitch = -0.3f, Volume = 0.8f }, NPC.Center);
                    Shake(NPC.Center, 10f);
                    break;
                case FarewellRush:
                    SoundEngine.PlaySound(SoundID.DD2_BetsyWindAttack with { Pitch = 0.1f, Volume = 1f }, SceneAt);
                    break;
                case FarewellGate - 40:
                    SoundEngine.PlaySound(SoundID.DD2_EtherianPortalOpen with { Pitch = 0.2f, Volume = 1f }, GateAt);
                    break;
                case FarewellOff + 8:
                    SoundEngine.PlaySound(SoundID.Item1 with { Pitch = -0.5f, Volume = 0.8f }, NPC.Center);
                    break;
                case FarewellOff + SackFall:
                    SoundEngine.PlaySound(SoundID.Item37 with { Pitch = -0.7f, Volume = 0.5f }, SackRest);
                    SoundEngine.PlaySound(SoundID.Dig with { Pitch = -0.4f, Volume = 0.9f }, SackRest);
                    Shake(SackRest, 3f);
                    break;
                case FarewellBow:
                    SoundEngine.PlaySound(SoundID.Item29 with { Pitch = -0.1f, Volume = 0.7f }, NPC.Center);
                    break;
                case FarewellGo:
                    SoundEngine.PlaySound(SoundID.Item29 with { Pitch = 0.3f, Volume = 0.9f }, NPC.Center);
                    break;
                case FarewellIn:
                    for (int i = 0; i < 3; i++)         // все трое вместе — аккорд
                        SoundEngine.PlaySound(SoundID.Item25 with { Pitch = -0.4f + i * 0.33f, Volume = 0.6f, MaxInstances = 6 }, GateAt);
                    break;
                case FarewellSewn:
                    SoundEngine.PlaySound(SoundID.Item4 with { Pitch = 0.2f, Volume = 1f }, GateAt);
                    Shake(SceneAt, 5f);
                    break;
                case FarewellDown:
                    SoundEngine.PlaySound(SoundID.DD2_BetsyWindAttack with { Pitch = -0.6f, Volume = 0.6f }, SceneAt);
                    break;
            }
            if (_farewell > FarewellRush && _farewell < FarewellGate && _farewell % 7 == 0)
                Note((_farewell - FarewellRush) / 7, 0.55f);        // последний рывок — бегом по той же гамме
            else if (_farewell > FarewellGo && _farewell < FarewellIn && _farewell % 10 == 0)
                Note(10 + (_farewell - FarewellGo) / 10, 0.35f);
            else if (_farewell > FarewellSew && _farewell < FarewellSewn && _farewell % 6 == 0)
                SoundEngine.PlaySound(SoundID.Item37 with { Pitch = 0.3f + 0.6f * Ramp(_farewell, FarewellSew, FarewellSewn), Volume = 0.3f, MaxInstances = 4 }, GateAt);      // стежок

            if (_home == 2)
            {
                SoundEngine.PlaySound(SoundID.Dig with { Pitch = -0.6f, Volume = 1f }, SceneAt);
                Shake(SceneAt, 5f);
            }
            else if (_home == HomeOpen)
            {
                SoundEngine.PlaySound(SoundID.Item29 with { Pitch = 0.2f, Volume = 1f }, SackRest);
                SoundEngine.PlaySound(SoundID.Item4 with { Pitch = 0.5f, Volume = 0.8f }, SackRest);
            }
        }

        // ---------- ИСКРЫ ----------

        private void FarewellDust()
        {
            if (_farewell < FarewellRush)
                Spark(NPC.Center + Main.rand.NextVector2Circular(40f, 80f), Main.rand.NextVector2Circular(5f, 5f), 1.3f);
            if (_farewell > FarewellGo && _farewell < FarewellIn)
            {
                for (int i = 0; i < 2; i++)
                {
                    Vector2 from = NPC.Center + Main.rand.NextVector2Circular(60f, 90f);
                    Spark(from, (HomePoint(0) - from) * 0.04f, 1.2f);
                }
            }
            if (_farewell == FarewellOff + SackFall)
            {
                for (int i = 0; i < 18; i++)
                    Spark(SackRest + new Vector2(Main.rand.NextFloat(-60f, 60f), -4f), new Vector2(Main.rand.NextFloat(-5f, 5f), -Main.rand.NextFloat(0.5f, 3f)), 1.2f);
            }
            if (_farewell > FarewellSew && _farewell <= FarewellSewn)
            {
                for (int i = 0; i < 2; i++)
                    Spark(new Vector2(GateAt.X, SewY) + Main.rand.NextVector2Circular(8f, 8f), Main.rand.NextVector2Circular(3f, 3f), 1.2f);
            }
            if (_farewell > FarewellDown && _home == 0 && Main.rand.NextBool(6))
                Spark(SackRest + new Vector2(Main.rand.NextFloat(-50f, 50f), -Main.rand.NextFloat(10f, 110f)), new Vector2(0f, -2f), 0.9f);
            if (_home is >= HomeOpen and < HomeEnd)
            {
                for (int i = 0; i < 4; i++)
                    Spark(SackRest - new Vector2(Main.rand.NextFloat(-26f, 26f), 112f), new Vector2(Main.rand.NextFloat(-3.5f, 3.5f), -Main.rand.NextFloat(3f, 10f)), Main.rand.NextFloat(1f, 1.6f));
            }
        }

        // ---------- МЕШОК ----------

        private const int SackW = 92, SackH = 84;

        private void DrawLeftSack(SpriteBatch sb)
        {
            float t = _farewell - FarewellOff - 8;
            if (t < 0f || _sackSheet is not { IsLoaded: true })
                return;
            Vector2 at = SackRest;
            int frame = 0;
            if (t < SackFall - 8)
            {
                float fall = t / (SackFall - 8);
                Vector2 from = GateAt + new Vector2(0f, 130f);
                at = new Vector2(MathHelper.Lerp(from.X, at.X, fall), MathHelper.Lerp(from.Y, at.Y, fall * fall) - 40f * MathF.Sin(fall * MathHelper.Pi));
            }
            else if (t < SackFall)
                frame = 1;
            if (_home >= HomeOpen)
                frame = 2;
            Vector2 corner = Snap(at - new Vector2(SackW, SackH * 2f - 8f));
            var cell = new Rectangle(frame * SackW, 0, SackW, SackH);
            sb.Draw(_sackSheet.Value, corner - Main.screenPosition, cell, Color.White, 0f, Vector2.Zero, 2f, SpriteEffects.None, 0f);
            // пряжка мигает, пока мешок едет: это теперь твоё
            if (frame == 0 && t > SackFall)
                DrawStar(sb, Snap(corner + new Vector2(94f, 50f)), 3, false, 0.5f + 0.5f * MathF.Sin(_farewell * 0.12f), 0.5f * Pulse(_farewell % 70 / 24f), 1f);
            if (frame == 2)
                DrawStar(sb, Snap(corner + new Vector2(94f, 34f)), 6, true, 1f, 1f - Ramp(_home, HomeOpen, HomeEnd), 1f);
        }

        // ---------- ДОМА ----------

        // За вратами (AscentKin.png, строка — фигура, столбцы — стоит и машет): 0 — он сам, 1 — кто-то высокий,
        // 2 — маленький. X и высота ног — от середины врат
        private static readonly (float X, float Feet, int Facing)[] Kin = { (2f, 204f, 1), (44f, 188f, -1), (-40f, 190f, 1) };
        private const int KinW = 44, KinH = 52;

        // Куда летит его звезда: на рост фигуры, что соберётся у своих
        private Vector2 HomePoint(int star) => GateAt + new Vector2(Kin[0].X + (Hash(star + 11) - 0.5f) * 30f, Kin[0].Feet - 8f - 74f * Hash(star + 17));

        private float SewY => GateAt.Y + MathHelper.Lerp(300f, -300f, Ramp(_farewell, FarewellSew, FarewellSewn));

        private bool Homecoming => State == EState.Ladder && _farewell > FarewellGo;

        // Двое ждут с той минуты, как врата раскрылись; маленький машет, пока он не дошёл, потом — все трое
        private void DrawKin(SpriteBatch sb)
        {
            if (_kinSheet is not { IsLoaded: true })
                return;
            for (int who = Kin.Length - 1; who >= 0; who--)
            {
                (float x, float feet, int facing) = Kin[who];
                float here = who == 0 ? Ramp(_farewell, FarewellIn - 16, FarewellIn) : Ramp(_farewell, FarewellGate - 8 + who * 6, FarewellGate + 10 + who * 6);
                here *= 1f - Ramp(_farewell, FarewellSew - 2, FarewellSew + 12);       // шов идёт снизу — свет укрывает их раньше
                if (here <= 0f)
                    continue;
                bool waves = _farewell > FarewellIn + 14 || who == 2 && _farewell < FarewellGo || who == 1 && _farewell is > FarewellBow and < FarewellUp;
                int frame = waves ? 1 + (_farewell + who * 5) / 9 % 2 : 0;
                int hop = who == 2 && _farewell is > FarewellIn - 8 and < FarewellIn + 30 && _farewell % 14 < 6 ? 4 : 0;     // прыгает от радости
                Vector2 corner = Snap(GateAt + new Vector2(x - KinW, feet - 100f - hop));
                sb.Draw(_kinSheet.Value, corner - Main.screenPosition, new Rectangle(frame * KinW, who * KinH, KinW, KinH), Color.White * (MathF.Ceiling(here * 4f) / 4f), 0f, Vector2.Zero, 2f,
                    facing < 0 ? SpriteEffects.FlipHorizontally : SpriteEffects.None, 0f);
            }
        }

        // Созвездие уходит в свет звезда за звездой и собирается по ту сторону
        private void DrawHomecoming(SpriteBatch sb, Vector2 corner, Color light)
        {
            if (_farewell >= FarewellSew)
                return;
            // Линии втягиваются, прежде чем звёзды снимутся с мест. Тона и кромка — как в DrawConstellation
            float links = 1f - Ramp(_farewell, FarewellGo, FarewellGo + 10), day = (light.R + light.G + light.B) / 765f * 0.55f;
            for (int link = 0; link < Links.Length * 2 && links > 0f; link++)
            {
                bool edge = link < Links.Length;
                if (edge && day < 0.12f || !LinkIn(_frame, link % Links.Length, out Star a, out Star b))
                    continue;
                bool staff = a == Star.StaffFoot || b == Star.StaffTop;
                Color line = edge ? NightEdge * (day * (staff ? 1f : 0.4f)) : LineColor * (staff ? 0.85f : 0.34f);
                if (!edge && !staff)
                    line.A = 0;
                DrawLink(sb, Snap(PointIn(corner, _facing, StarAt(_frame, (int)a))), Snap(PointIn(corner, _facing, StarAt(_frame, (int)b))), links, line, edge ? 2 : 0);
            }
            for (int i = 0; i < StarCount; i++)
            {
                float gone = Ease(Ramp(_farewell, FarewellGo + 6 + 22f * Hash(i), FarewellIn - 24 + 22f * Hash(i)));
                if (gone >= 1f)
                    continue;
                Vector2 home = PointIn(corner, _facing, StarAt(_frame, i)), to = HomePoint(i);
                Vector2 bend = (home + to) / 2f + new Vector2((Hash(i + 31) - 0.5f) * 150f, -60f - 70f * Hash(i + 7));
                for (int k = 10; k >= 0; k--)
                {
                    float t = gone - k * 0.02f;
                    if (t <= 0f && k > 0)
                        continue;
                    t = MathF.Max(t, 0f);
                    Vector2 at = Snap(Vector2.Lerp(Vector2.Lerp(home, bend, t), Vector2.Lerp(bend, to, t), t));
                    if (k > 0)
                        Pixels(sb, at, 2, 2, Color.Lerp(new Color(70, 40, 150), IrisColor(i * 0.13f + k * 0.03f), 0.35f) * (1f - k / 11f));       // по светлому небу — тёмный след
                    else
                    {
                        Pixels(sb, at - new Vector2(2f), 6, 6, new Color(60, 30, 130) * (0.8f * Ramp(gone, 0f, 0.1f)));
                        DrawStar(sb, at, Math.Max(1, StarSize[i] - (int)(gone * 3f)), Warm(i), 0.5f + 0.5f * MathF.Sin(_farewell * 0.1f + i), 0.4f * Pulse(gone), 1f);
                    }
                }
            }
        }
    }
}
