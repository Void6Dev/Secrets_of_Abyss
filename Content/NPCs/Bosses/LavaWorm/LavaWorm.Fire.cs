using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Utils;
using SoADev.Content.Buffs;

namespace SoADev.Content.NPCs.Bosses
{
    // Огонь на черве: грива вдоль спины, сгусток перед плевком, бугор перед выныриванием. Всё выводится из состояния
    // и таймера, свои у него только сглаженные накал, ветер и толчки жара. Формы — LavaWormFx.
    // Накал читается как угроза: готовится — разгорается, крючья застряли — гаснет и дымит: время бить
    public partial class LavaWorm
    {
        private const float BodyWide = 24f, HeadWide = 36f, TailWide = 9f;      // полуширина тела: от неё растут языки
        private const float ManeLow = 12f, ManeHigh = 24f, ManeTail = 0.75f;
        private const float InfernoHigh = 17f;
        private const float MawWide = 19f;
        private const float MaxGust = 1.5f;
        private static readonly Color Soot = new(52, 40, 46);

        private float _burn, _cool, _pulse, _seed;
        private Vector2 _wind = -Vector2.UnitY;
        private Vector2 _wasHead;

        private float WantedBurn()
        {
            float burn = State switch
            {
                EState.Burst => 0.62f,
                EState.Wind => 0.45f + 0.55f * Timer / WindTicks,
                EState.Lunge => 1f,
                EState.Hold => 0.5f,
                EState.Stuck => Param > 0f ? 0.6f : 0.04f,
                EState.Spit => 0.35f + 0.5f * MawPower(),
                EState.Leap => 0.9f,
                EState.Crack => Timer < ShedTick(0) ? 0.25f + 0.4f * Timer / ShedTick(0) : 1.1f,
                EState.Sink => 0.3f,
                _ => 0f,
            };
            return _bare && burn > 0.1f ? MathF.Min(burn + 0.28f, 1.15f) : burn;
        }

        private void UpdateFire()
        {
            if (_seed == 0f)
                _seed = 1f + NPC.whoAmI * 0.37f;
            float wanted = WantedBurn();
            _burn += (wanted - _burn) * (wanted > _burn ? 0.11f : 0.06f);

            // Застрял — остыл. Треснул или убит раньше — жар возвращается так же плавно, а не за кадр
            float cool = State == EState.Stuck && Param == 0f ? Rise(4f, 26f) * (1f - Rise(StuckFor - 14f, StuckFor)) : 0f;
            _cool = Math.Max(cool, _cool - 1f / 14f);

            _pulse += 0.07f + 0.09f * _burn;

            // Огонь тянется вверх и отстаёт от головы
            Vector2 head = ToWorld(_pose.Head);
            Vector2 gust = _wasHead == Vector2.Zero || Hidden ? Vector2.Zero : (_wasHead - head) * 0.13f;
            if (gust.Length() > MaxGust)
                gust *= MaxGust / gust.Length();
            _wasHead = head;
            _wind += (gust - Vector2.UnitY * 0.9f - _wind) * 0.12f;

            // Искры срываются с гривы, погасший дымит
            for (int i = 0; i < _rings; i++)
                if (Exposed(i) && Main.rand.NextFloat() < 0.05f * _burn)
                    SoAParticles.SpawnEmber(ToWorld(_ringAt[i] + new Vector2(Main.rand.NextFloat(30f, 30f + ManeHigh * 0.5f * _burn), Main.rand.NextFloat(-12f, 6f)).RotatedBy(_ringTurn[i])),
                        new Vector2(_wind.X * 2f + Main.rand.NextFloat(-0.6f, 0.6f), Main.rand.NextFloat(-3.2f, -1.2f)), EmberColor, Main.rand.NextBool(4) ? 4f : 2f, Main.rand.Next(34, 64));
            if (State == EState.Stuck && Param == 0f && (int)Timer % 5 == 0)
            {
                int ring = Main.rand.Next(Math.Max(_rings, 1));
                Vector2 at = Exposed(ring) ? ToWorld(_ringAt[ring]) : head;
                SoAParticles.SpawnCloud(at - new Vector2(0f, 14f), new Vector2(Main.rand.NextFloatDirection() * 0.5f, -1.3f), Soot, 2, 0.55f, 46);
            }
        }

        // Жар в пасти: 0..1
        private float MawPower()
        {
            switch (State)
            {
                case EState.Burst:
                    return 0.8f * Rise(2f, 10f) * (1f - Rise(24f, 40f));
                case EState.Wind:
                    return SoAEasing.CubicOut(Timer / WindTicks);
                case EState.Lunge:
                    return 1f - Rise(LungeTicks - 3f, LungeEndTicks);
                case EState.Spit:
                {
                    int from = 8;
                    foreach (int shot in SpitShots)
                    {
                        if (Timer < shot)
                            return 0.25f + 0.75f * Rise(from, shot - 3f);
                        from = shot;
                    }
                    return 0.25f * (1f - Rise(from, from + 14f));
                }
                case EState.Crack:
                    return Rise(92f, 100f) * (1f - Rise(120f, CrackTicks));
                default:
                    return 0f;
            }
        }

        // Плевок копится между крючьями и срывается: 0..1
        private float SpitGrowth()
        {
            if (State != EState.Spit)
                return 0f;
            int from = 14;
            foreach (int shot in SpitShots)
            {
                if (Timer < shot)
                    return SoAEasing.CubicOut(Rise(from, shot - 2f));
                from = shot + 4;
            }
            return 0f;
        }

        // Горит от Инферно сам или любой кусок тела: здоровье и огонь у них общие
        private float Inferno()
        {
            float fire = HellFireGlobalNPC.OpacityOf(NPC);
            foreach (NPC part in Main.ActiveNPCs)
                if (part.realLife == NPC.whoAmI && part.whoAmI != NPC.whoAmI)
                    fire = MathF.Max(fire, HellFireGlobalNPC.OpacityOf(part));
            return fire;
        }

        private float Rise(float from, float to) => MathHelper.Clamp((Timer - from) / (to - from), 0f, 1f);

        // ---------- рисунок: между LavaWormFx.Open и Close ----------

        // За телом: грива и чужой огонь
        private void DrawFireBehind(SpriteBatch sb)
        {
            Span<Vector2> at = stackalloc Vector2[MaxRings + 1];
            Span<float> wide = stackalloc float[MaxRings + 1];
            int count = 0;
            if (State == EState.Leap || !Hidden)
            {
                at[count] = ToWorld(_pose.Head);
                wide[count++] = HeadWide;
            }
            bool leap = State == EState.Leap;
            for (int i = 0; i < _rings; i++)
            {
                if (!leap && _ringAt[i].Y > 40f)
                    break;
                at[count] = ToWorld(_ringAt[i]);
                wide[count++] = leap ? MathHelper.Lerp(BodyWide, TailWide, MathHelper.Clamp((i - 10f) / (LeapRings - 11f), 0f, 1f)) : BodyWide;
            }
            float high = MathHelper.Lerp(ManeLow, ManeHigh, MathHelper.Clamp(_burn, 0f, 1.15f));
            LavaWormFx.Flames(sb, at[..count], wide[..count], _burn, high * MathHelper.Clamp(_burn * 5f, 0f, 1f), ManeTail, _wind, _side, _base.Y, _seed);
            float inferno = Inferno();
            LavaWormFx.Flames(sb, at[..count], wide[..count], inferno, InfernoHigh * inferno, 1f, _wind, 0f, _base.Y, _seed + 0.4f, torch: true);
        }

        // Выкатывается из пасти к крючьям, откуда и полетит. Поверх головы, под ближними крючьями
        private void DrawMaw(SpriteBatch sb)
        {
            float grown = SpitGrowth();
            if (grown > 0f && !Hidden)
                LavaWormFx.Maw(sb, ToWorld(_pose.Head + Facing(_pose.Angle) * MathHelper.Lerp(26f, GripReach, grown)), grown, MawWide, _seed);
        }

        // Тело стоит в лаве или проходит сквозь неё: в прыжке таких мест два
        private void DrawFoam(SpriteBatch sb)
        {
            for (int i = 1; i < _rings; i++)
            {
                Vector2 a = _ringAt[i - 1], b = _ringAt[i];
                if (a.Y < 0f == b.Y < 0f)
                    continue;
                float x = MathHelper.Lerp(a.X, b.X, a.Y / (a.Y - b.Y));
                float half = State == EState.Leap ? MathHelper.Lerp(BodyWide, TailWide, MathHelper.Clamp((i - 10f) / (LeapRings - 11f), 0f, 1f)) : BodyWide;
                LavaWormFx.Foam(sb, ToWorld(new Vector2(x, 0f)), 1f, half + 4f, _seed + i * 0.01f);
            }
        }

        // Лава вспухает там, где он ждёт, и вскипает перед самым выныриванием
        private void DrawSwell(SpriteBatch sb)
        {
            float power, boil;
            if (State == EState.Feel)
            {
                boil = SoAEasing.SmoothStep(Rise(FeelTicks - BoilTicks - 8f, FeelTicks - 4f));
                power = 0.42f * SoAEasing.SmoothStep(Rise(0f, FeelTicks * 0.35f)) + 0.58f * boil;
            }
            else if (State is EState.Burst or EState.Leap && Timer < 22f)
            {
                power = 1f - Rise(4f, 22f);
                boil = power;
            }
            else
                return;
            LavaWormFx.Swell(sb, _base, power, 66f + 26f * boil, 15f + 15f * boil, 0.18f + 0.82f * boil, _seed);
        }
    }
}
