using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using SoADev.Common.Graphics;
using SoADev.Content.NPCs.Bosses.KingCrab;

namespace SoADev.Content.NPCs.Bosses
{
    // Конец. Полярная звезда догорела: силы кончились, он падает с неба на землю, и от удара у него выпадает лицо —
    // самая яркая звезда — и укатывается. Встать он не может. Снимает мешок, отодвигает к игроку и на ощупь ищет звезду.
    // Дальше решает игрок (.Plea.cs), а что из этого выйдет — .Verdict.cs: Slain — добили, Spared — вернули лицо.
    // Счёт — Timer, он же тики части Farewell: земля — её сильная доля (EndLand), конец сцены — начало её петли (EndCall).
    // Где лежат мешок и звезда, выбирает сервер; NPC жив до конца, иначе добыча выпала бы раньше развязки.
    public partial class VoidWanderer
    {
        // Повис, упал, звезда докатилась, пробует встать, осел, снял мешок, дальше — слово игроку
        private const int EndHang = 46, EndLand = 170, EndStar = 256, EndTry = 232, EndSink = 298, EndOff = 322, EndCall = 384;
        private const int SackFall = 22;                // мешок летит на землю
        private const float SackAside = 150f, StarAside = 236f;     // от места падения: мешок в одну сторону, звезда в другую
        private const float StarHover = 16f;            // лежит, чуть приподнявшись над землёй
        private const float EndDeep = 150f;             // земли ниже этого не ищет, блоков

        private Vector2 _endFrom, _sackAt, _starAt;     // откуда падает; где на земле мешок и звезда. Куда падает — _anchor
        private bool _fell;                             // места уже выбраны

        // Бой кончен: он больше не бьёт и сам отсюда не уйдёт
        private bool Finale => State >= EState.End;

        private void SendEnd(BinaryWriter writer)
        {
            writer.WriteVector2(_endFrom);
            writer.WriteVector2(_sackAt);
            writer.WriteVector2(_starAt);
            writer.Write((byte)_struck);
            writer.Write(_struckAt);
            writer.Write(_carrier);
            writer.Write(_crawled);
        }

        private void ReceiveEnd(BinaryReader reader)
        {
            _endFrom = reader.ReadVector2();
            _sackAt = reader.ReadVector2();
            _starAt = reader.ReadVector2();
            _struck = reader.ReadByte();
            _struckAt = reader.ReadSingle();
            _carrier = reader.ReadByte();
            _crawled = reader.ReadSingle();
        }

        // Зовётся из PlaceAttack, только сервер: ближайшее место, где он, мешок и звезда окажутся на сухом и ровном
        private void FindEnd()
        {
            _fell = true;
            _endFrom = NPC.Center;
            _anchor = NPC.Center + new Vector2(0f, 560f);       // пустота без дна: падает просто вниз
            _sackAt = _anchor + new Vector2(SackAside, 0f);
            _starAt = _anchor - new Vector2(StarAside, 0f);
            float best = float.MaxValue;
            for (int step = 0; step <= 36; step++)
            {
                float x = NPC.Center.X + (step % 2 == 0 ? 1 : -1) * (step + 1) / 2 * 32f;
                if (!FloorAt(x, NPC.Center.Y, out float feet, out bool dry))
                    continue;
                for (int side = -1; side <= 1; side += 2)
                {
                    if (!FloorAt(x + side * SackAside, feet - 200f, out float low, out bool dryToo) || !FloorAt(x - side * StarAside, feet - 200f, out float rolled, out bool dryStar))
                        continue;
                    float cost = step + (MathF.Abs(low - feet) + MathF.Abs(rolled - feet)) / 4f + (dry ? 0f : 40f) + (dryToo ? 0f : 40f) + (dryStar ? 0f : 40f) + (side == _facing ? 0.5f : 0f);
                    if (cost >= best)
                        continue;
                    best = cost;
                    _anchor = Snap(new Vector2(x, feet));
                    _sackAt = Snap(new Vector2(x + side * SackAside, low));
                    _starAt = Snap(new Vector2(x - side * StarAside, rolled));
                }
            }
        }

        // Пол под точкой: блок, платформа или вода — на воде он стоит, как на стекле
        private static bool FloorAt(float x, float y, out float feet, out bool dry)
        {
            feet = 0f;
            dry = true;
            int column = (int)(x / 16f), top = (int)(y / 16f);
            bool open = false;
            for (int row = top; row < top + EndDeep; row++)
            {
                if (!WorldGen.InWorld(column, row, 5))
                    return false;
                Tile tile = Main.tile[column, row];
                bool solid = tile.HasUnactuatedTile && Main.tileSolid[tile.TileType];
                if (!solid && tile.LiquidAmount == 0)
                    open = true;
                else if (open)
                {
                    dry = solid;
                    feet = row * 16f + (solid ? 0f : (255 - tile.LiquidAmount) / 16f);
                    return true;
                }
            }
            return false;
        }

        private int ToStar => SideOf(_starAt.X - _anchor.X);

        private void End(Player target)
        {
            if (Timer < EndHang)
                FaceTarget(target);
            else if (Timer < EndLand)
                NPC.direction = ToStar;
            else if (Timer > EndSink)
                NPC.direction = Timer < EndOff + 40 ? -ToStar : ToStar;

            float fall = Ramp(Timer, EndHang, EndLand);
            StandAt(Vector2.Lerp(_endFrom + new Vector2(0f, 6f * MathF.Sin(Timer * 0.12f) * (1f - fall)), _anchor - new Vector2(0f, FeetBelow), fall * fall));
            if (Server && Timer >= EndCall)
                Enter(EState.Plea);
        }

        private void StandAt(Vector2 spot) => NPC.velocity = spot - NPC.Center;

        // Каждый тик конца: ни урона от старых ожогов, ни самонаведения на лежачего
        private void Helpless()
        {
            NPC.life = 1;
            NPC.chaseable = false;
            NPC.BossBar = Main.BigBossProgressBar.NeverValid;       // боя больше нет
            NPC.DeathSound = null;              // звук смерти у него другой: погасшая звезда
        }

        // Добит раньше срока: сначала вознесение. true — всё уже сыграно, можно гаснуть
        private bool DiesNow()
        {
            if (Settled)
                return true;
            NPC.life = 1;
            if (State == EState.Plea)
            {
                TakeStrike();
                return false;
            }
            NPC.dontTakeDamage = true;
            if (State < EState.Ladder)
            {
                if (!InCloak)
                    Stage = EStage.Spent;       // из мешка сначала выйдет (.Breach.cs)
                Enter(EState.Ladder);
            }
            return false;
        }

        private int EndAct
        {
            get
            {
                if (Timer < EndHang)
                    return Clip(Timer, PuppetFirst, [12, 10, 10, 14]);      // руки падают одна за другой
                if (Timer < EndHang + 50)
                    return PuppetFirst + 3;
                if (Timer < EndLand)
                    return DiveFirst + 1;
                if (Timer < EndTry)
                    return Kneel;
                if (Timer < EndSink)
                    return Timer < EndTry + 12 || Timer >= EndSink - 14 ? BraceFirst + 1 : PlantFirst;
                if (Timer < EndOff)
                    return Kneel;
                return Timer < EndOff + 14 ? HeaveFirst : Timer < EndOff + 22 ? HeaveFirst + 1 : Kneel;
            }
        }

        // ---------- ЗВЕЗДА-ЛИЦО ----------

        private Vector2 _starSeen;          // где её рисуем: у каждого клиента своё, без рывков

        // Выбита ударом о землю и катится: два отскока, каждый ниже прежнего
        private Vector2 StarRolls()
        {
            Vector2 from = _anchor - new Vector2(0f, 96f), to = _starAt - new Vector2(0f, StarHover);
            float t = Ramp(Timer, EndLand, EndStar);
            (float a, float b, float high) = t < 0.48f ? (0f, 0.48f, 74f) : t < 0.78f ? (0.48f, 0.78f, 30f) : (0.78f, 1f, 10f);
            float hop = (t - a) / (b - a), x = MathHelper.Lerp(from.X, to.X, 1f - (1f - t) * (1f - t));
            float ground = t < 0.48f ? MathHelper.Lerp(from.Y, to.Y, hop * hop) : to.Y;
            return new Vector2(x, ground - high * 4f * hop * (1f - hop));
        }

        // ---------- КАЖДЫЙ ТИК ----------

        private bool Watching => !Main.LocalPlayer.dead && Main.LocalPlayer.Distance(NPC.Center) < LoseRange;

        private void EndFx()
        {
            WandererDusk.Hold();
            if (Timer >= EndLand)
                ShowStar(StarRolls(), 1f);
            if (Watching)
            {
                CrabSummonFx.RequestLetterbox();
                Vector2 look = Timer < EndLand ? NPC.Center : Vector2.Lerp(_anchor, _starAt, 0.45f * Ease(Ramp(Timer, EndLand + 10, EndStar))) - new Vector2(0f, 90f);
                CameraFocusFx.Frame(look, 0.75f * Ramp(Timer, 10f, 50f), 0.3f);
            }
            if (Timer > EndHang && Timer < EndLand)
            {
                for (int i = 0; i < 2; i++)
                    Spark(NPC.Center + Main.rand.NextVector2Circular(46f, 80f), new Vector2(Main.rand.NextFloat(-0.6f, 0.6f), -2f - 3f * Ramp(Timer, EndHang, EndLand)), Main.rand.NextFloat(0.9f, 1.4f));
            }
        }

        private void EndSounds()
        {
            if (Heard(EndHang))
                SoundEngine.PlaySound(SoundID.DD2_BetsyWindAttack with { Pitch = -0.7f, Volume = 0.6f }, NPC.Center);
            if (Heard(EndLand))
            {
                SoundEngine.PlaySound(SoundID.Item14 with { Pitch = -0.6f, Volume = 0.8f }, _anchor);
                SoundEngine.PlaySound(SoundID.Dig with { Pitch = -0.6f, Volume = 1f }, _anchor);
                SoundEngine.PlaySound(SoundID.Item27 with { Pitch = -0.2f, Volume = 0.8f }, _anchor);       // лицо выпало
                Shake(_anchor, 11f);
                for (int i = 0; i < 50; i++)
                {
                    float way = Main.rand.NextBool() ? 1f : -1f;
                    Spark(_anchor + new Vector2(way * Main.rand.NextFloat(70f), -4f), new Vector2(way * Main.rand.NextFloat(1f, 9f), -Main.rand.NextFloat(0f, 3.5f)), Main.rand.NextFloat(1f, 1.7f));
                }
            }
            for (int i = 0; i < 3; i++)
            {
                if (Heard(EndLand + (EndStar - EndLand) * (i == 0 ? 0.48f : i == 1 ? 0.78f : 1f)))
                    Chime(StarRolls(), 0.35f - i * 0.18f, 0.5f - i * 0.1f);     // звякает о землю
            }
            if (Heard(EndTry))
                SoundEngine.PlaySound(SoundID.Item37 with { Pitch = -0.6f, Volume = 0.35f }, NPC.Center);       // опёрся на посох
            if (Heard(EndSink))
                SoundEngine.PlaySound(SoundID.Dig with { Pitch = -0.8f, Volume = 0.7f }, _anchor);
            if (Heard(EndOff + 8))
                SoundEngine.PlaySound(SoundID.Item1 with { Pitch = -0.5f, Volume = 0.8f }, NPC.Center);
            if (Heard(EndOff + 8 + SackFall))
            {
                SoundEngine.PlaySound(SoundID.Dig with { Pitch = -0.4f, Volume = 0.9f }, _sackAt);
                for (int i = 0; i < 14; i++)
                    Spark(_sackAt + new Vector2(Main.rand.NextFloat(-60f, 60f), -4f), new Vector2(Main.rand.NextFloat(-4f, 4f), -Main.rand.NextFloat(0.5f, 2.5f)), 1.1f);
            }
        }

        // Те же звёзды, что звенели, когда он появлялся
        private static void Chime(Vector2 at, float pitch, float volume)
            => SoundEngine.PlaySound(SoundID.Item25 with { Volume = volume, Pitch = pitch, MaxInstances = 5 }, at);

        // Звезда этого тика: плавно к месту, свет и искры. power — сколько в ней осталось
        private void ShowStar(Vector2 at, float power)
        {
            _starSeen = _starSeen == Vector2.Zero || Vector2.DistanceSquared(_starSeen, at) > 700f * 700f ? at : Vector2.Lerp(_starSeen, at, Timer < EndStar && State == EState.End ? 1f : 0.22f);
            _starPower = power;
            Lighting.AddLight(_starSeen, 0.75f * power, 0.85f * power, 1.15f * power);
            if (Main.rand.NextFloat() < 0.16f * power)
                Spark(_starSeen + Main.rand.NextVector2Circular(12f, 12f), new Vector2(Main.rand.NextFloat(-0.3f, 0.3f), -0.7f), 0.8f);
        }

        private float _starPower;

        private void DrawLostStar(SpriteBatch sb)
        {
            if (_starPower <= 0f || _starSeen == Vector2.Zero)
                return;
            float time = Main.GlobalTimeWrappedHourly, beat = MathF.Pow(0.5f + 0.5f * MathF.Sin(time * 3.4f), 3f);
            Vector2 at = Snap(_starSeen);
            // точки вокруг неё кружат, как вокруг живой
            for (int i = 0; i < 6; i++)
            {
                float angle = time * 0.9f + i * MathHelper.TwoPi / 6f;
                Pixels(sb, Snap(at + new Vector2(MathF.Cos(angle) * (22f + 5f * beat), MathF.Sin(angle) * (12f + 3f * beat))), 2, 2, (i % 2 == 0 ? RayColor : IrisColor(i * 0.17f)) * (0.75f * _starPower));
            }
            DrawStar(sb, at, 5, false, 0.4f + 0.6f * beat, 0.35f * beat, _starPower);
        }

        // ---------- МЕШОК ----------

        private const int SackW = 92, SackH = 84;

        // AscentSack.png: завязан, шлёпнулся, раскрыт
        private void DrawLeftSack(SpriteBatch sb)
        {
            float t = State == EState.End ? Timer - EndOff - 8 : 999f;
            if (t < 0f || _sackSheet is not { IsLoaded: true })
                return;
            Vector2 at = _sackAt;
            int frame = 0;
            if (t < SackFall - 8)
            {
                float fall = t / (SackFall - 8);
                Vector2 from = _anchor - new Vector2(0f, 60f);
                at = new Vector2(MathHelper.Lerp(from.X, at.X, fall), MathHelper.Lerp(from.Y, at.Y, fall * fall) - 40f * MathF.Sin(fall * MathHelper.Pi));
            }
            else if (t < SackFall)
                frame = 1;
            float opened = Timer - OpensAt;
            if (opened >= 0f)
                frame = 2;
            Vector2 corner = Snap(at - new Vector2(SackW, SackH * 2f - 8f));
            sb.Draw(_sackSheet.Value, corner - Main.screenPosition, new Rectangle(frame * SackW, 0, SackW, SackH), Color.White, 0f, Vector2.Zero, 2f, SpriteEffects.None, 0f);
            // его здесь больше нет — и одна пряжка ещё мигает: мешок теперь твой
            if (frame == 0 && opened > -64f)
                DrawStar(sb, Snap(corner + new Vector2(94f, 50f)), 3, false, 0.5f + 0.5f * MathF.Sin(Timer * 0.12f), 0.5f * Pulse(Ramp(opened, -60f, -30f)), 1f);
            if (frame == 2)
                DrawStar(sb, Snap(corner + new Vector2(94f, 34f)), 6, true, 1f, 1f - Ramp(opened, 0f, 24f), 1f);
        }

        // Мешок раскрылся: из него летят искры
        private void SackFx()
        {
            if (Heard(OpensAt))
            {
                SoundEngine.PlaySound(SoundID.Item29 with { Pitch = 0f, Volume = 0.8f }, _sackAt);
                SoundEngine.PlaySound(SoundID.Item4 with { Pitch = 0.3f, Volume = 0.6f }, _sackAt);
            }
            if (Timer < OpensAt)
                return;
            for (int i = 0; i < 4; i++)
                Spark(_sackAt - new Vector2(Main.rand.NextFloat(-26f, 26f), 112f), new Vector2(Main.rand.NextFloat(-3.5f, 3.5f), -Main.rand.NextFloat(3f, 10f)), Main.rand.NextFloat(1f, 1.6f));
        }

        // Отдал всё и сам разошёлся на искры
        private void SackGone()
        {
            for (int i = 0; i < 90; i++)
            {
                float up = Main.rand.NextFloat();
                Spark(_sackAt + new Vector2(Main.rand.NextFloat(-72f, 72f) * MathF.Sqrt(1f - up * up * 0.8f), -8f - 118f * up), new Vector2(Main.rand.NextFloat(-1.6f, 1.6f), -Main.rand.NextFloat(0.4f, 3f)), Main.rand.NextFloat(0.9f, 1.6f));
            }
        }

        private void DrawEnd(SpriteBatch sb)
        {
            float ring = State == EState.End ? Ramp(Timer, EndLand, EndLand + 26) : State == EState.Spared ? Ramp(Timer, SparedMeet, SparedMeet + 30) : 0f;
            if (ring is > 0f and < 1f)
            {
                // удар о землю или возвращённое лицо: свет разбегается низко, по самой земле
                Vector2 foot = NPC.Center + new Vector2(0f, FeetBelow);
                for (int way = -1; way <= 1; way += 2)
                {
                    for (int i = 0; i < 9; i++)
                        Pixels(sb, Snap(foot + new Vector2(way * (30f + ring * 300f - i * 16f), -4f - 6f * MathF.Abs(MathF.Sin(i * 1.7f)))), 14, 2 + (8 - i) / 3 * 2, RayColor * ((1f - ring) * (1f - i / 9f)));
                }
            }
            DrawLeftSack(sb);
            if (State == EState.Spared && Timer >= SparedWalk)
                DrawWalkAway(sb);
        }
    }
}
