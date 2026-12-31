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
    // Смерть. Полярная звезда догорела: силы кончились, он падает с неба на землю, пробует встать — и не может.
    // Снимает мешок, ставит рядом и гаснет звезда за звездой; первой гаснет та, что зажглась последней, последней —
    // та, с которой он когда-то начался. Потом мешок развязывается сам — там добыча.
    // Счёт — Timer, он же тики части Farewell: земля — её сильная доля (EndLand), последняя звезда — её последняя нота
    // (EndLast). NPC жив до конца сцены, иначе добыча выпала бы раньше, чем он погас.
    public partial class VoidWanderer
    {
        // Повис, упал, пробует встать, осел, снял мешок, звёзды гаснут, последняя, мешок раскрылся, всё
        private const int EndHang = 46, EndLand = 170, EndTry = 232, EndSink = 298, EndOff = 322, EndFade = 344, EndLast = 504, EndOpen = 598, EndDone = 622;
        private const int EndLonely = 44;               // столько последняя звезда горит одна
        private const int SackFall = 22;                // мешок летит на землю
        private const float SackAside = 150f;
        private const float EndDeep = 150f;             // земли ниже этого не ищет, блоков

        private Vector2 _endFrom, _sackAt;              // откуда падает; где встанет мешок. Куда падает — _anchor

        private void SendEnd(BinaryWriter writer)
        {
            writer.WriteVector2(_endFrom);
            writer.WriteVector2(_sackAt);
        }

        private void ReceiveEnd(BinaryReader reader)
        {
            _endFrom = reader.ReadVector2();
            _sackAt = reader.ReadVector2();
        }

        // Зовётся из PlaceAttack, только сервер: ближайшее место, где он и мешок встанут рядом на сухом и ровном
        private void FindEnd()
        {
            _endFrom = NPC.Center;
            _anchor = NPC.Center + new Vector2(0f, 560f);       // пустота без дна: падает просто вниз
            _sackAt = _anchor + new Vector2(SackAside, 0f);
            float best = float.MaxValue;
            for (int step = 0; step <= 36; step++)
            {
                float x = NPC.Center.X + (step % 2 == 0 ? 1 : -1) * (step + 1) / 2 * 32f;
                if (!FloorAt(x, NPC.Center.Y, out float feet, out bool dry))
                    continue;
                for (int side = -1; side <= 1; side += 2)
                {
                    if (!FloorAt(x + side * SackAside, feet - 200f, out float low, out bool dryToo))
                        continue;
                    float cost = step + MathF.Abs(low - feet) / 4f + (dry ? 0f : 40f) + (dryToo ? 0f : 40f) + (side == _facing ? 0.5f : 0f);
                    if (cost >= best)
                        continue;
                    best = cost;
                    _anchor = Snap(new Vector2(x, feet));
                    _sackAt = Snap(new Vector2(x + side * SackAside, low));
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

        private void End(Player target)
        {
            NPC.life = 1;
            NPC.DeathSound = null;              // звук смерти у него другой: погасшая звезда
            if (Timer < EndHang)
                FaceTarget(target);
            else if (Timer < EndLand)
                NPC.direction = SideOf(_sackAt.X - _anchor.X);

            Vector2 kneel = _anchor - new Vector2(0f, FeetBelow);
            float fall = Ramp(Timer, EndHang, EndLand);
            Vector2 spot = Vector2.Lerp(_endFrom + new Vector2(0f, 6f * MathF.Sin(Timer * 0.12f) * (1f - fall)), kneel, fall * fall);
            if (Timer > EndLast + 10)
                spot = _sackAt - new Vector2(0f, 70f);      // его уже нет, остался мешок
            NPC.velocity = spot - NPC.Center;
            if (Timer < EndDone)
                return;
            NPC.velocity = Vector2.Zero;
            NPC.dontTakeDamage = false;
            if (Server)
                NPC.StrikeInstantKill();
        }

        // Добит раньше срока: сначала вознесение. true — всё уже сыграно, можно гаснуть
        private bool DiesNow()
        {
            if (State == EState.End && Timer >= (Server ? EndDone : EndOpen))       // клиент мог отстать на пару тиков
                return true;
            NPC.life = 1;
            NPC.dontTakeDamage = true;
            if (State is not (EState.Ladder or EState.Pole or EState.End))
            {
                Stage = EStage.Spent;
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
                    return BowFirst + 1;                                    // на колене
                if (Timer < EndSink)
                    return Timer < EndTry + 12 || Timer >= EndSink - 14 ? BraceFirst + 1 : PlantFirst;
                if (Timer < EndOff)
                    return BowFirst + 1;
                return Timer < EndOff + 14 ? HeaveFirst : Timer < EndOff + 22 ? HeaveFirst + 1 : BowFirst + 1;
            }
        }

        // ---------- КАК ГАСНЕТ ----------

        // Тик, на котором гаснет звезда: сначала часто, к концу всё реже
        private static float OutAt(int star)
        {
            int turn = StarCount - 1 - StarOrder[star];
            return turn == StarCount - 1 ? EndLast : EndFade + (EndLast - EndLonely - EndFade) * MathF.Pow(turn / (StarCount - 2f), 1.25f);
        }

        // Горит ли ещё: перед концом мигает
        private float StarLeft(int star)
        {
            if (State != EState.End)
                return 1f;
            float left = OutAt(star) - Timer;
            return left <= 0f ? 0f : left > 14f ? 1f : (int)left / 3 % 2 == 0 ? 0.45f : 1f;
        }

        private float EndFlesh => 1f - Ramp(Timer, EndFade + 30, EndLast - EndLonely - 14);

        // ---------- КАЖДЫЙ ТИК ----------

        private void EndFx()
        {
            WandererMusic.KeepFarewell((int)Timer);
            Player me = Main.LocalPlayer;
            if (me.dead || me.Distance(NPC.Center) > LoseRange)
                return;
            if (Timer < EndLast + 40)
                CrabSummonFx.RequestLetterbox();
            CameraFocusFx.Frame(Timer < EndLand ? NPC.Center : _anchor - new Vector2(0f, 90f), 0.75f * Ramp(Timer, 10f, 50f) * (1f - Ramp(Timer, EndLast + 30, EndOpen)), 0.3f);
            if (Timer > EndHang && Timer < EndLand)
            {
                for (int i = 0; i < 2; i++)
                    Spark(NPC.Center + Main.rand.NextVector2Circular(46f, 80f), new Vector2(Main.rand.NextFloat(-0.6f, 0.6f), -2f - 3f * Ramp(Timer, EndHang, EndLand)), Main.rand.NextFloat(0.9f, 1.4f));
            }
            else if (Timer > EndFade && Timer < EndLast - EndLonely && Main.rand.NextBool(3))
                Spark(NPC.Center + Main.rand.NextVector2Circular(36f, 80f), new Vector2(Main.rand.NextFloat(-0.4f, 0.4f), -1.2f), 0.9f);      // тело уходит дымом
            else if (Timer >= EndOpen && Timer < EndDone)
            {
                for (int i = 0; i < 4; i++)
                    Spark(_sackAt - new Vector2(Main.rand.NextFloat(-26f, 26f), 112f), new Vector2(Main.rand.NextFloat(-3.5f, 3.5f), -Main.rand.NextFloat(3f, 10f)), Main.rand.NextFloat(1f, 1.6f));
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
                Shake(_anchor, 11f);
                for (int i = 0; i < 50; i++)
                {
                    float way = Main.rand.NextBool() ? 1f : -1f;
                    Spark(_anchor + new Vector2(way * Main.rand.NextFloat(70f), -4f), new Vector2(way * Main.rand.NextFloat(1f, 9f), -Main.rand.NextFloat(0f, 3.5f)), Main.rand.NextFloat(1f, 1.7f));
                }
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
            // Те же звёзды, что звенели, когда он появлялся; теперь — вниз
            for (int i = 0; i < StarCount; i++)
            {
                if (!Heard(OutAt(i)))
                    continue;
                bool last = StarOrder[i] == 0;
                SoundEngine.PlaySound(SoundID.Item25 with { Volume = last ? 0.6f : 0.4f, Pitch = last ? -0.95f : -0.5f + StarOrder[i] * 0.05f, MaxInstances = 4 }, NPC.Center);
                Vector2 at = StarWorld((Star)i);
                for (int k = 0; k < (last ? 14 : 4); k++)
                    Spark(at, Main.rand.NextVector2Circular(1.6f, 1.6f) + new Vector2(0f, 0.6f), last ? 1.2f : 0.9f);
            }
            if (Heard(EndOpen))
            {
                SoundEngine.PlaySound(SoundID.Item29 with { Pitch = 0f, Volume = 0.8f }, _sackAt);
                SoundEngine.PlaySound(SoundID.Item4 with { Pitch = 0.3f, Volume = 0.6f }, _sackAt);
            }
        }

        // ---------- МЕШОК ----------

        private const int SackW = 92, SackH = 84;

        // AscentSack.png: завязан, шлёпнулся, раскрыт
        private void DrawLeftSack(SpriteBatch sb)
        {
            float t = Timer - EndOff - 8;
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
            if (Timer >= EndOpen)
                frame = 2;
            Vector2 corner = Snap(at - new Vector2(SackW, SackH * 2f - 8f));
            sb.Draw(_sackSheet.Value, corner - Main.screenPosition, new Rectangle(frame * SackW, 0, SackW, SackH), Color.White, 0f, Vector2.Zero, 2f, SpriteEffects.None, 0f);
            // он погас — и одна пряжка ещё мигает: мешок теперь твой
            if (frame == 0 && Timer > EndLast + 30)
                DrawStar(sb, Snap(corner + new Vector2(94f, 50f)), 3, false, 0.5f + 0.5f * MathF.Sin(Timer * 0.12f), 0.5f * Pulse(Ramp(Timer, EndLast + 34, EndLast + 64)), 1f);
            if (frame == 2)
                DrawStar(sb, Snap(corner + new Vector2(94f, 34f)), 6, true, 1f, 1f - Ramp(Timer, EndOpen, EndDone), 1f);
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
            float ring = Ramp(Timer, EndLand, EndLand + 26);
            if (ring is > 0f and < 1f)
            {
                // удар о землю: свет разбегается низко, по самой земле
                for (int way = -1; way <= 1; way += 2)
                {
                    for (int i = 0; i < 9; i++)
                        Pixels(sb, Snap(_anchor + new Vector2(way * (30f + ring * 300f - i * 16f), -4f - 6f * MathF.Abs(MathF.Sin(i * 1.7f)))), 14, 2 + (8 - i) / 3 * 2, RayColor * ((1f - ring) * (1f - i / 9f)));
                }
            }
            DrawLeftSack(sb);
        }
    }
}
