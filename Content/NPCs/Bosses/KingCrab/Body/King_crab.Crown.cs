using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Graphics.Animation;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // Корона Короля-краба — отдельный спрайт поверх панциря.
    // Чистая косметика: сидит на теле (едет вместе со squash & stretch), светится как слабое место,
    // при «заботе» прижимается клешнёй, в сцене смерти её сбивает молния — и она уходит к игроку.
    // Считается локально на каждом клиенте из синхронизированных State/Timer — по сети ничего не шлём.
    public partial class King_crab
    {
        // Наклон и прижатие при «заботе» (CrownCareTilt/Press) — в King_crab.Rig.cs
        private const float CrownFallGravity = 0.35f; // гравитация слетевшей короны

        // ---------- КОРОНА В СЦЕНЕ СМЕРТИ ----------
        // Молния сбивает её с головы (DeathCrownOffTick): летит высоко и падает между королём и игроком,
        // дважды подскакивает и катится к его ногам. Игрок отошёл — катится следом. В конце сцены
        // (DeathCrownGoTick) приподнимается и уходит в игрока золотыми искрами
        private const float CrownBlastGravity = 0.62f;
        private const int CrownBlastTicks = 56;           // столько она в воздухе до первого касания
        private const float CrownBlastShare = 0.8f;       // падает на этой доле пути от короля к игроку…
        private const float CrownBlastMinDist = 235f;     // …но за клешнями лежащего короля (игрок ближе — перелетает его)
        private const float CrownBlastMaxDist = 340f;
        private const float CrownBlastSpin = 0.38f;       // рад/тик на старте
        private const float CrownBounceSpeed = 4.4f;      // первый отскок; второй — вдвое слабее
        private const float CrownFollowStop = 34f;        // на таком расстоянии от игрока ложится
        private const float CrownFollowResume = 46f;      // место у ног игрока ушло дальше этого — снова катится
        private const float CrownKeyClear = 56f;          // не ложится вплотную к ключу: встаёт по другую сторону от игрока
        private const float CrownFollowSpeed = 5.5f;
        private const float CrownRollWobble = 0.4f;       // покачивание на ребре, пока катится
        private const int CrownGlintInterval = 45;        // лёжа у ног, изредка блестит
        private const int CrownGoRiseTicks = 14;          // приподнимается и разгорается перед уходом
        private const int CrownGoMotes = 26;
        private const float CrownGoMoteSpeed = 9f;

        private Asset<Texture2D> _crownTex;
        private Asset<Texture2D> _crownGlowTex;
        private bool _crownGlowChecked;

        // Слетевшая корона: локальная симуляция; старт детерминирован по синхронизированному Timer
        // Корона живёт отдельным маленьким автоматом: пока король под землёй (или умирает)
        // она не исчезает, а сваливается с головы и остаётся лежать на грунте; когда король
        // возвращается наверх, под ней вздрагивает песок, бьёт фонтан и подбрасывает её
        // по дуге, а король ловит её головой (Returning).
        // Hidden — корона ещё под песком (появление), Emerging — встаёт из грунта,
        // Rolling — в сцене смерти катится к ногам игрока, Leaving — уходит к нему искрами
        private enum CrownMode { Seated, Falling, Landed, Returning, Hidden, Emerging, Rolling, Leaving }

        private const float CrownSeatDrop = 19f;   // обод ниже точки привязки (Rig: CrownOffsetY)
        private const float CrownFaceShift = 4f;   // новая морда: корона ровно между глазами
        private const float CrownRestOffset = 6f;  // насколько основание короны утоплено в грунт

        // Возврат: дрожь на песке → фонтан подбрасывает → летит, кувыркаясь → король ловит головой.
        // Целиком около секунды: 20 тиков дрожи + 38–44 полёта
        private const int CrownSummonTicks = 20;        // дрожит перед подбросом — видно, что сейчас взлетит
        private const float CrownFlightGravity = 0.32f;
        private const float CrownFlightPxPerTick = 11f; // по ней считаем время полёта от расстояния
        private const int CrownFlightMinTicks = 38;
        private const int CrownFlightMaxTicks = 44;
        private const float CrownFlightHoming = 0.7f;   // с этой доли полёта корона доводится на голову
        private const float CrownCatchSpringKick = 0.3f;
        private const float CrownCatchSquash = 0.22f;
        private const float CrownSelfGlow = 0.22f;      // слетевшая корона чуть светится сама: в темноте не пропадает

        private CrownMode _crownMode;
        private Vector2 _crownPos;   // позиция ОСНОВАНИЯ короны (пивот — низ текстуры)
        private Vector2 _crownVel;
        private float _crownRot;
        private float _crownRotVel;
        private int _crownSummonLeft;
        private int _crownFlightTick;
        private int _crownFlightTicks;
        private Vector2 _crownReturnFrom;
        private Vector2 _crownLaunchVel;
        private float _crownReturnRotFrom;
        private float _crownEmergeSurfaceY; // поверхность, из которой встаёт корона: ниже неё не рисуем
        private bool _crownEmergedFully;
        private float _crownRollTraveled;
        private int _crownBounces;       // смерть: сколько раз уже подскочила
        private float _crownHeat;        // смерть: раскалена молнией, остывает в полёте
        private bool _crownGone;         // смерть: рассыпалась искрами, больше не рисуется
        private readonly List<Dust> _crownMotes = new(); // искры, летящие к игроку

        private void UpdateCrown()
        {
            // Чистая косметика: считается на клиентах из синхронизированных State/Timer.
            // На сервере нет текстур, а они нужны для посадки короны на панцирь.
            if (Main.dedServ)
                return;

            EnsureCrownTextures();
            if (_crownTex?.Value == null)
                return;

            if (_crownScattered && !InVictory)
                RegatherCrown(); // кто-то ожил, пока король уходил: бой идёт дальше, корона снова здесь

            if (InCrownWar)
            {
                UpdateWarCrown(); // корону ведёт сервер (King_crab.CrownWar.cs)
                return;
            }
            if (CrownKept)
            {
                WearKeptCrown(); // унесло волной: корона на победителе (King_crab.TideTaken.cs)
                UpdateCrownLeaving();
                return;
            }
            ReleaseWarCrown();

            // Появление: пока король идёт под землёй, короны нет; в тишине она встаёт из песка
            if (State == CrabState.Intro && SubState < IntroSubErupt)
            {
                _crownMode = SubState == IntroSubCrown ? CrownMode.Emerging : CrownMode.Hidden;
                if (_crownMode == CrownMode.Emerging)
                    UpdateCrownEmerging();
                return;
            }
            if (_crownMode == CrownMode.Hidden)
                _crownMode = CrownMode.Seated;
            else if (_crownMode == CrownMode.Emerging)
                BeginCrownReturn(); // король вылетел из песка — корона взлетает к нему на голову

            // Смерть — корону сбивает НАСОВСЕМ, по часам сцены. Уход под землю — временно, потом вернётся
            // После борьбы за корону она уже не на короле и к нему не вернётся
            bool dying = State == CrabState.Dying && (DeathElapsed >= DeathCrownOffTick || _war);
            if (State != CrabState.Dying && !_crownScattered)
            {
                _crownGone = false;
                _crownHeat = 0f;
                _crownMotes.Clear();
            }
            bool underground = (State == CrabState.Burrow && SubState < 2f)
                            || (State == CrabState.CourtDuel && (SubState < 2f || SubState == CourtSubBreach)); // на всплытии корона остаётся лежать

            if (_crownMode == CrownMode.Seated && (dying || underground))
                DropCrown();

            switch (_crownMode)
            {
                case CrownMode.Falling:
                    UpdateCrownFall();
                    break;

                case CrownMode.Rolling:
                    UpdateCrownRoll();
                    break;

                case CrownMode.Landed:
                    // Король вынырнул и жив — корона возвращается сама
                    if (_crownScattered)
                        break;
                    if (LeavingWithoutCrown)
                        ScatterWithVictory();
                    else if (!dying && !underground)
                        BeginCrownReturn();
                    else if (dying)
                        UpdateCrownAtFeet();
                    break;

                case CrownMode.Returning:
                    // Успел снова уйти под землю — корона падает оттуда, где была (в полёте —
                    // со своей скоростью), а не с головы: DropCrown сначала ставит её на панцирь
                    if (dying || underground)
                    {
                        _crownVel = _crownSummonLeft > 0 ? Vector2.Zero
                            : _crownLaunchVel + new Vector2(0f, CrownFlightGravity * _crownFlightTick);
                        _crownRotVel = 0.08f * Math.Sign(_crownVel.X);
                        _crownMode = CrownMode.Falling;
                    }
                    else
                        UpdateCrownReturn();
                    break;
            }

            if (State == CrabState.Dying && _crownMode != CrownMode.Seated)
                UpdateCrownLeaving();
        }

        // Король победил и уходит под землю, а корона осталась лежать: сам он за ней уже не вернётся.
        // Раньше она пропадала рывком вместе с ним — теперь рассыпается теми же искрами, что и в сцене смерти.
        // InVictory каждый клиент считает сам, по сети не шлём
        private const int VictoryCrownGoTick = 50;
        private bool _crownScattered;

        private bool LeavingWithoutCrown => InVictory && _victoryTicks >= VictoryCrownGoTick
            && (BurrowBuried || NPC.Center.Y - BurrowHideMargin > _crownPos.Y);

        private void ScatterWithVictory()
        {
            _crownScattered = true;
            ScatterCrown();
            _crownMotes.Clear(); // лететь не к кому: искры просто гаснут
        }

        private void RegatherCrown()
        {
            _crownScattered = _crownGone = false;
            SpawnFlash(_crownPos - new Vector2(0f, 16f), 120f, CrownGoldColor, 4);
        }

        // Появление: корона медленно встаёт из песка над точкой выхода и загорается
        private void UpdateCrownEmerging()
        {
            float surfaceY = IntroSurfaceY(); // песок или вода (King_crab.WaterIntro.cs)
            float progress = 1f - Timer / Math.Max(1f, IntroHush);
            float rise = MathHelper.Clamp(progress / IntroCrownRiseShare, 0f, 1f);
            rise = 1f - (1f - rise) * (1f - rise); // выходит быстро, у поверхности замедляется

            float height = _crownTex.Value.Height * NPC.scale;
            _crownEmergeSurfaceY = surfaceY;
            _crownPos = new Vector2(StateData, surfaceY + CrownRestOffset + (height - CrownRestOffset) * (1f - rise));
            _crownRot = 0f;

            // Перед выходом корона дрожит: под ней шевелится сам король
            float tremble = IntroTremble;
            if (tremble > 0f)
                _crownPos += new Vector2((float)Math.Sin(Main.GameUpdateCount * 1.9f) * 2.2f,
                    (float)Math.Sin(Main.GameUpdateCount * 2.7f) * 1.2f) * tremble;

            // Корона светится в темноте сама — видно, что она живая, а не клад на дне
            SoAParticles.AddLight(_crownPos - new Vector2(0f, height * 0.5f), CrownGoldColor, 0.9f + 0.6f * rise + 0.8f * tremble, 2);

            if (Main.rand.NextBool(4))
            {
                Dust d = Dust.NewDustPerfect(_crownPos + new Vector2(Main.rand.NextFloatDirection() * 14f, -height * rise),
                    _introFromWater ? DustID.Water : GroundDustType(_crownPos), new Vector2(Main.rand.NextFloatDirection() * 0.4f, Main.rand.NextFloat(0.3f, 1.2f)));
                d.scale = Main.rand.NextFloat(0.7f, 1.1f);
            }

            // Вышла целиком — одинокий блик и тонкий звон в полной тишине
            if (rise >= 1f && !_crownEmergedFully)
            {
                _crownEmergedFully = true;
                SpawnFlash(_crownPos - new Vector2(0f, height * 0.6f), 140f, CrownGoldColor, 6);
                SoundEngine.PlaySound(SoundID.Item29 with { Pitch = 0.6f, Volume = 0.5f }, _crownPos);
            }
            else if (rise < 1f)
            {
                _crownEmergedFully = false;
            }
        }

        // Смерть: корона катится по грунту к ногам игрока и ложится там
        private void UpdateCrownRoll()
        {
            Player player = Main.player[NPC.target];
            bool follow = player.active && !player.dead;
            float gap = CrownRestX(player) - _crownPos.X;
            float left = Math.Abs(gap) - 3f;
            float want = follow && left > 0f ? Math.Sign(gap) * MathHelper.Clamp(left * 0.07f, 0.6f, CrownFollowSpeed) : 0f;
            _crownVel.X = MathHelper.Lerp(_crownVel.X, want, 0.12f);
            _crownPos.X += _crownVel.X;
            _crownRollTraveled += Math.Abs(_crownVel.X);

            float ground = FindGroundY(_crownPos.X, _crownPos.Y - 24f, 80f, true);
            if (float.IsNaN(ground))
            {
                // Край уступа — дальше падает, а там покатится снова
                _crownMode = CrownMode.Falling;
                return;
            }
            _crownPos.Y = ground - CrownRestOffset;

            // На ходу качается на ребре, останавливаясь — встаёт ровно
            float speedT = MathHelper.Clamp(Math.Abs(_crownVel.X) / CrownFollowSpeed, 0f, 1f);
            float wobble = (float)Math.Sin(_crownRollTraveled * 0.12f) * CrownRollWobble * speedT;
            _crownRot = MathHelper.Lerp(MathHelper.WrapAngle(_crownRot), wobble, 0.25f);

            if (Math.Abs(_crownVel.X) > 1f && Main.rand.NextBool(3))
            {
                Dust d = Dust.NewDustPerfect(_crownPos + new Vector2(0f, 4f), GroundDustType(_crownPos),
                    new Vector2(-_crownVel.X * 0.2f, -Main.rand.NextFloat(0.2f, 0.9f)));
                d.scale = 0.9f;
            }

            if (left > 0f || Math.Abs(_crownVel.X) > 0.3f)
                return;

            _crownVel = Vector2.Zero;
            _crownMode = CrownMode.Landed;
            SoundEngine.PlaySound(SoundID.Tink with { Pitch = 0.5f, Volume = 0.4f }, _crownPos);
            SoAParticles.SpawnGlint(_crownPos - new Vector2(0f, 18f), CrownGoldColor, 7f, 14);
        }

        // Место короны у ног игрока: со стороны короля; если там лежит ключ — с другой стороны
        private float CrownRestX(Player player)
        {
            int side = Math.Sign(NPC.Center.X - player.Center.X);
            if (side == 0)
                side = 1;
            float x = player.Center.X + side * CrownFollowStop;
            if (_keyLand != Vector2.Zero && Math.Abs(x - _keyLand.X) < CrownKeyClear)
                x = player.Center.X - side * CrownFollowStop;
            return x;
        }

        // Смерть: лежит у ног игрока, изредка блестит; игрок отошёл — катится следом
        private void UpdateCrownAtFeet()
        {
            _crownRot = MathHelper.WrapAngle(_crownRot) * 0.8f;
            Player player = Main.player[NPC.target];
            if (player.active && !player.dead && Math.Abs(CrownRestX(player) - _crownPos.X) > CrownFollowResume)
            {
                _crownMode = CrownMode.Rolling;
                return;
            }
            if (EveryTicks(CrownGlintInterval))
                SoAParticles.SpawnGlint(_crownPos + new Vector2(Main.rand.NextFloat(-12f, 12f), -Main.rand.NextFloat(10f, 26f)), CrownGoldColor, 5f, 12);
        }

        // Конец сцены: корона приподнимается, разгорается и уходит в игрока золотыми искрами
        private void UpdateCrownLeaving()
        {
            float go = DeathElapsed - DeathCrownGoTick;
            if (go < 0f)
                return;

            Player player = Main.player[NPC.target];
            if (!_crownGone)
            {
                if (_crownMode != CrownMode.Leaving)
                {
                    _crownMode = CrownMode.Leaving;
                    SoundEngine.PlaySound(SoundID.Item35 with { Pitch = 0.6f, Volume = 0.45f }, _crownPos);
                }
                if (!CrownKept)
                {
                    _crownPos.Y -= 0.9f;
                    _crownRot = MathHelper.WrapAngle(_crownRot) * 0.8f;
                }
                _crownHeat = MathHelper.Clamp(go / CrownGoRiseTicks, 0f, 1f);
                if (go < CrownGoRiseTicks)
                    return;

                ScatterCrown();
                return;
            }

            // Искры летят к игроку и гаснут на нём. Игрока нет — просто разлетаются
            if (_crownMotes.Count == 0 || !player.active || player.dead)
                return;
            float speed = MathHelper.Clamp(2.5f + (go - CrownGoRiseTicks) * 0.35f, 0f, CrownGoMoteSpeed);
            int arrived = 0;
            for (int i = _crownMotes.Count - 1; i >= 0; i--)
            {
                Dust d = _crownMotes[i];
                if (!d.active || d.type != DustID.GoldCoin)
                {
                    _crownMotes.RemoveAt(i);
                    continue;
                }
                Vector2 to = player.Center - d.position;
                if (to.LengthSquared() < 18f * 18f)
                {
                    d.active = false;
                    _crownMotes.RemoveAt(i);
                    arrived++;
                    continue;
                }
                d.velocity = Vector2.Lerp(d.velocity, to.SafeNormalize(Vector2.Zero) * speed, 0.16f);
                d.scale = Math.Max(d.scale, 0.9f); // не гаснут в пути
            }
            if (arrived > 0)
            {
                SoAParticles.AddLight(player.Center, CrownGoldColor, 0.8f, 6);
                if (_crownMotes.Count == 0)
                {
                    // Последняя искра дошла: игрок на миг в золоте
                    SoAParticles.SpawnGlint(player.Center - new Vector2(0f, 26f), CrownGoldColor, 9f, 16);
                    SoundEngine.PlaySound(SoundID.Item4 with { Pitch = 0.5f, Volume = 0.35f }, player.Center);
                }
                else if (Main.rand.NextBool(3))
                    SoundEngine.PlaySound(SoundID.CoinPickup with { Pitch = 0.3f, Volume = 0.35f, MaxInstances = 2 }, player.Center);
            }
        }

        // Рассыпалась: искры — ванильная золотая пыль, в сцене смерти дальше их ведём сами
        private void ScatterCrown()
        {
            _crownGone = true;
            Vector2 center = _crownPos - new Vector2(0f, 16f);
            SpawnFlash(center, 120f, CrownGoldColor, 4);
            ImpactLight(center, CrownGoldColor, 1.2f, 12);
            for (int i = 0; i < CrownGoMotes; i++)
            {
                Dust d = Dust.NewDustPerfect(center + Main.rand.NextVector2Circular(18f, 14f), DustID.GoldCoin,
                    Main.rand.NextVector2Circular(3.5f, 3.5f) - new Vector2(0f, 1.5f));
                d.noGravity = true;
                d.scale = Main.rand.NextFloat(1.1f, 1.6f);
                _crownMotes.Add(d);
            }
        }

        // Срыв с головы: соскальзывает назад и вверх
        private void DropCrown()
        {
            _crownMode = CrownMode.Falling;
            _crownPos = CrownSeatWorld(out _crownRot);
            int dir = NPC.spriteDirection;
            _crownVel = new Vector2(-dir * 1.5f, -3f);
            _crownRotVel = -dir * 0.05f;

            if (State == CrabState.Dying)
            {
                BlastCrown(dir);
                return;
            }
            SoundEngine.PlaySound(SoundID.Tink with { Pitch = -0.2f, Volume = 0.6f }, _crownPos);
        }

        // Смерть: молния сбила корону. Скорость подобрана так, чтобы через CrownBlastTicks она
        // упала между королём и игроком; раскалена, искрит, вертится
        private void BlastCrown(int dir)
        {
            Player player = Main.player[NPC.target];
            int toPlayer = Math.Sign(player.Center.X - NPC.Center.X);
            if (toPlayer == 0)
                toPlayer = dir;
            float dist = MathHelper.Clamp(Math.Abs(player.Center.X - NPC.Center.X) * CrownBlastShare, CrownBlastMinDist, CrownBlastMaxDist);
            float landX = NPC.Center.X + toPlayer * dist;
            float landY = FindGroundY(landX, _crownPos.Y - 40f, 600f, true);
            if (float.IsNaN(landY))
                landY = NPC.Bottom.Y;

            float t = CrownBlastTicks;
            _crownVel = new Vector2((landX - _crownPos.X) / t,
                (landY - CrownRestOffset - _crownPos.Y) / t - 0.5f * CrownBlastGravity * t);
            _crownRotVel = toPlayer * CrownBlastSpin;
            _crownBounces = 0;
            _crownHeat = 1f;

            Vector2 at = _crownPos - new Vector2(0f, 16f);
            RoyalBurst(at, 10, 5f);
            SpawnSparks(at, 12, 9f);
            SoundEngine.PlaySound(SoundID.Item35 with { Pitch = -0.2f, Volume = 0.8f }, at);
            SoundEngine.PlaySound(SoundID.Tink with { Pitch = -0.4f, Volume = 0.9f }, at);
        }

        private void UpdateCrownFall()
        {
            bool blasted = State == CrabState.Dying;
            _crownVel.Y += blasted ? CrownBlastGravity : CrownFallGravity;
            _crownPos += _crownVel;
            _crownRot += _crownRotVel;
            if (blasted)
                TrailBlastedCrown();

            float ground = FindGroundY(_crownPos.X, _crownPos.Y - 8f, 600f, true);
            if (float.IsNaN(ground) || _crownPos.Y < ground - CrownRestOffset)
                return;

            _crownPos.Y = ground - CrownRestOffset;

            // Смерть: два отскока, каждый слабее, потом катится к игроку
            if (blasted)
            {
                bool first = _crownBounces == 0;
                OnCrownClang(first);
                if (_crownBounces < 2 && _crownVel.Y > 2f)
                {
                    _crownBounces++;
                    _crownVel = new Vector2(_crownVel.X * 0.55f, -(first ? CrownBounceSpeed : CrownBounceSpeed * 0.5f));
                    _crownRotVel *= 0.45f;
                    return;
                }
                _crownVel = new Vector2(_crownVel.X * 0.5f, 0f);
                _crownRollTraveled = 0f;
                _crownMode = CrownMode.Rolling;
                return;
            }

            _crownRot *= 0.4f; // почти выравнивается, лёжа на песке
            _crownMode = CrownMode.Landed;
            SoundEngine.PlaySound(SoundID.Tink with { Pitch = 0.1f, Volume = 0.5f }, _crownPos);

            for (int i = 0; i < 6; i++)
            {
                Dust d = Dust.NewDustPerfect(_crownPos + new Vector2(0f, 8f), GroundDustType(_crownPos),
                    new Vector2(Main.rand.NextFloatDirection() * 1.5f, -Main.rand.NextFloat(0.5f, 1.5f)));
                d.scale = 1.1f;
            }
        }

        // Сбитая молнией корона в полёте: золотой след, первые тики на ней ещё бегут искры разряда
        private void TrailBlastedCrown()
        {
            _crownRotVel *= 0.992f;
            _crownHeat *= 0.965f;
            Vector2 center = _crownPos - new Vector2(0f, 16f).RotatedBy(_crownRot);
            SoAParticles.AddLight(center, CrownGoldColor, 0.5f + 0.9f * _crownHeat, 2);
            if (EveryTicks(2))
            {
                Dust trail = Dust.NewDustPerfect(center + Main.rand.NextVector2Circular(8f, 8f), DustID.GoldCoin, -_crownVel * 0.1f);
                trail.noGravity = true;
                trail.scale = Main.rand.NextFloat(0.8f, 1.2f);
            }
            if (_crownHeat > 0.35f && Main.rand.NextBool(2))
            {
                Dust spark = Dust.NewDustPerfect(center + Main.rand.NextVector2Circular(14f, 12f), DustID.Electric,
                    Main.rand.NextVector2Circular(1.5f, 1.5f));
                spark.noGravity = true;
                spark.scale = Main.rand.NextFloat(0.5f, 0.8f);
            }
        }

        // Корона ударилась о грунт: звон, пыль, на первом касании — золотые искры и трещина тайла
        private void OnCrownClang(bool first)
        {
            int dust = GroundDustType(_crownPos);
            for (int i = 0; i < (first ? 10 : 4); i++)
            {
                Dust d = Dust.NewDustPerfect(_crownPos + new Vector2(Main.rand.NextFloat(-14f, 14f), 6f), dust,
                    new Vector2(Main.rand.NextFloatDirection() * 2f, -Main.rand.NextFloat(0.5f, 2.2f)));
                d.scale = Main.rand.NextFloat(0.9f, 1.3f);
            }
            if (!first)
            {
                SoundEngine.PlaySound(SoundID.Tink with { Pitch = 0.3f, Volume = 0.55f }, _crownPos);
                return;
            }
            SoundEngine.PlaySound(SoundID.Item35 with { Pitch = 0.2f, Volume = 0.7f }, _crownPos);
            SoundEngine.PlaySound(SoundID.Tink with { Pitch = -0.2f, Volume = 1f }, _crownPos);
            ScreenPunch(2f, 8, Vector2.UnitY);
            RoyalBurst(_crownPos - new Vector2(0f, 10f), 6, 3.5f);
            CrackSurface(_crownPos + new Vector2(0f, CrownRestOffset), 0, 150);
        }

        private void BeginCrownReturn()
        {
            _crownMode = CrownMode.Returning;
            _crownSummonLeft = CrownSummonTicks;
            _crownFlightTick = 0;
            _crownReturnFrom = _crownPos;
            _crownReturnRotFrom = _crownRot;
            SoundEngine.PlaySound(SoundID.Dig with { Pitch = 0.2f, Volume = 0.5f }, _crownPos);
        }

        // Возврат: сначала дрожит на песке, потом фонтан подбрасывает её к королю
        private void UpdateCrownReturn()
        {
            if (_crownSummonLeft > 0)
            {
                _crownSummonLeft--;
                float t = 1f - _crownSummonLeft / (float)CrownSummonTicks;
                _crownPos = _crownReturnFrom + new Vector2((float)Math.Sin(Main.GameUpdateCount * 2.1f) * 1.6f * t,
                    -Math.Abs((float)Math.Sin(Main.GameUpdateCount * 1.3f)) * 2f * t);
                _crownRot = _crownReturnRotFrom + (float)Math.Sin(Main.GameUpdateCount * 1.7f) * 0.12f * t;
                if (Main.rand.NextBool(2))
                {
                    Dust d = Dust.NewDustPerfect(_crownReturnFrom + new Vector2(Main.rand.NextFloatDirection() * 16f, 4f),
                        GroundDustType(_crownReturnFrom), new Vector2(Main.rand.NextFloatDirection() * 0.6f, -Main.rand.NextFloat(1f, 2.5f + 2f * t)));
                    d.scale = Main.rand.NextFloat(0.8f, 1.2f);
                }
                if (_crownSummonLeft == 0)
                    LaunchCrown();
                return;
            }

            _crownFlightTick++;
            float flight = _crownFlightTick / (float)_crownFlightTicks;
            float tk = _crownFlightTick;

            // Баллистика от точки подброса; в конце доводим на живое посадочное место:
            // король за время полёта мог сдвинуться, а ловить корону он обязан головой
            Vector2 ballistic = _crownReturnFrom + _crownLaunchVel * tk + new Vector2(0f, 0.5f * CrownFlightGravity * tk * tk);
            Vector2 seat = CrownSeatWorld(out float seatRot);
            float home = MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp((flight - CrownFlightHoming) / (1f - CrownFlightHoming), 0f, 1f));
            _crownPos = Vector2.Lerp(ballistic, seat, home);

            // Один полный кувырок в воздухе, к приземлению — ровно в посадочный наклон
            int spinDir = Math.Sign(_crownLaunchVel.X) == 0 ? 1 : Math.Sign(_crownLaunchVel.X);
            float spun = _crownReturnRotFrom + spinDir * MathHelper.TwoPi * MathHelper.SmoothStep(0f, 1f, flight);
            _crownRot = spun + MathHelper.WrapAngle(seatRot - spun) * home;

            if (EveryTicks(2))
            {
                Dust trail = Dust.NewDustPerfect(_crownPos - new Vector2(0f, 14f), DustID.GoldCoin,
                    -_crownLaunchVel * 0.1f);
                trail.noGravity = true;
                trail.scale = 0.9f;
            }

            if (_crownFlightTick < _crownFlightTicks)
                return;

            CatchCrown();
        }

        // Фонтан из песка: время полёта — по расстоянию, цель — где король БУДЕТ к приземлению
        private void LaunchCrown()
        {
            Vector2 seat = CrownSeatWorld(out _);
            _crownFlightTicks = (int)MathHelper.Clamp(Vector2.Distance(_crownReturnFrom, seat) / CrownFlightPxPerTick,
                CrownFlightMinTicks, CrownFlightMaxTicks);
            Vector2 target = seat + NPC.velocity * _crownFlightTicks;
            float t = _crownFlightTicks;
            _crownLaunchVel = (target - _crownReturnFrom) / t - new Vector2(0f, 0.5f * CrownFlightGravity * t);
            _crownReturnRotFrom = _crownRot;
            _crownReturnFrom = _crownPos;

            TriggerBurrowBurst(_crownReturnFrom + new Vector2(0f, CrownRestOffset), 70f, 56f, 22f);
            int dust = GroundDustType(_crownReturnFrom);
            for (int i = 0; i < 16; i++)
            {
                Dust d = Dust.NewDustPerfect(_crownReturnFrom + new Vector2(Main.rand.NextFloatDirection() * 12f, 2f), dust,
                    new Vector2(Main.rand.NextFloatDirection() * 1.5f, -Main.rand.NextFloat(3f, 8f)));
                d.scale = Main.rand.NextFloat(1f, 1.5f);
            }
            SoundEngine.PlaySound(SoundID.Item14 with { Pitch = 0.4f, Volume = 0.45f }, _crownReturnFrom);
            SoundEngine.PlaySound(SoundID.Item25 with { Pitch = 0.4f, Volume = 0.45f }, _crownReturnFrom);
        }

        // Поймал головой: звон, корона качается на пружине, туша чуть приседает
        private void CatchCrown()
        {
            _crownMode = CrownMode.Seated;
            Vector2 at = CrownSeatWorld(out _) - new Vector2(0f, 18f);
            _crownSpringVel += NPC.spriteDirection * CrownCatchSpringKick;
            _squashImpact = Math.Max(_squashImpact, CrownCatchSquash);
            SpawnFlash(at, 110f, CrownGoldColor, 4);
            for (int i = 0; i < 10; i++)
            {
                Dust d = Dust.NewDustPerfect(at, DustID.GoldCoin, Main.rand.NextVector2Circular(3f, 3f) - new Vector2(0f, 1.5f));
                d.noGravity = true;
                d.scale = Main.rand.NextFloat(0.8f, 1.2f);
            }
            SoundEngine.PlaySound(SoundID.Item29 with { Pitch = 0.5f, Volume = 0.45f }, at);
            SoundEngine.PlaySound(SoundID.Tink with { Pitch = 0.6f, Volume = 0.6f }, at);
        }

        private void EnsureCrownTextures()
        {
            _crownTex ??= ModContent.Request<Texture2D>("SoADev/Content/NPCs/Bosses/KingCrab/KingCrabCrown", AssetRequestMode.ImmediateLoad);
            // Свечение — по желанию: пока его PNG нет (перерисовывается), корона рисуется без него.
            // Раньше отсутствующий файл ронял отрисовку короля целиком
            if (!_crownGlowChecked)
            {
                _crownGlowChecked = true;
                const string glowPath = "SoADev/Content/NPCs/Bosses/KingCrab/KingCrabCrown_Glow";
                if (ModContent.HasAsset(glowPath))
                    _crownGlowTex = ModContent.Request<Texture2D>(glowPath, AssetRequestMode.ImmediateLoad);
            }
        }

        // Мировая позиция ОСНОВАНИЯ короны, когда она сидит на панцире. Пивот у короны — низ
        // текстуры; отступ от привязки постоянный, чтобы высокая корона росла вверх, а не сползала на лоб.
        private Vector2 CrownSeatWorld(out float rotation)
        {
            Vector2 center = CrownWorldPos(out rotation);
            Vector2 crownScale = new Vector2(NPC.scale) * AnimPose(LayerCrown).Scale;
            return center + new Vector2(0f, CrownSeatDrop * crownScale.Y).RotatedBy(AnimatedBodyRotation());
        }

        // Положение короны на панцире: та же привязка и поправка на squash, что у DrawBody
        private Vector2 CrownWorldPos(out float rotation)
        {
            LayerPose crownPose = AnimPose(LayerCrown);
            float sx = 1f + _bodySquash * BodySquashAmount;
            float sy = 1f - _bodySquash * BodySquashAmount;
            Texture2D tex = TextureAssets.Npc[Type].Value;
            int frameCount = Math.Max(1, Main.npcFrameCount[Type]);
            float halfHeightWorld = tex.Height / frameCount / 2f * NPC.scale;
            Vector2 bodyCenter = AnimatedBodyCenter()
                + new Vector2(0f, halfHeightWorld * (1f - sy));

            float dirSign = YawRaw;
            float seatX = _hasParts == true ? CrownOffsetX - CrownFaceShift : CrownOffsetX;
            Vector2 local = (new Vector2(seatX * dirSign * sx, CrownOffsetY * sy)
                + new Vector2(crownPose.Offset.X * dirSign, crownPose.Offset.Y)) * NPC.scale;
            Vector2 world = bodyCenter + local.RotatedBy(AnimatedBodyRotation());

            rotation = AnimatedBodyRotation() + crownPose.Rotation * dirSign;
            // Покачивание в шаг авторит walk-клип (слой crown), не _stepCycle

            // Вторичная физика: демпфированный осциллятор от ускорения тела и плюхи панциря.
            // Без него корона — приклеенная наклейка, и именно это читается как «анимация».
            rotation += dirSign * _crownSpring;

            // Амплитуда мотания растёт со скоростью хода: на 7.5 корона должна мотаться
            // заметно сильнее, чем на 4.2, а клипом это не выразить
            float speedT = MathHelper.Clamp(Math.Abs(NPC.velocity.X) / FullSpeed, 0f, 1f);
            rotation += dirSign * crownPose.Rotation * speedT * CrownSpeedSway * 10f;

            // Своё дыхание с периодом 113 тиков — не совпадает ни с телом, ни с клешнями
            rotation += _breathCrown * 0.012f * _calmness;

            // Сбитая тяжёлым ударом корона выправляется НЕ сразу: живёт 20 тиков и медленно
            // возвращается. Визуально «корона съехала», и это стыкуется с guard_crown.
            if (_hurtCrownTilt > 0)
                rotation += dirSign * HurtCrownTiltAmount * (_hurtCrownTilt / (float)HurtCrownTiltTicks);

            // «Забота о короне»: сбилась от удара — король прижимает её клешнёй.
            // Прижатие идёт кривой 0 → 6 → 4 → 0, а не постоянными 4 px: под клешнёй корона
            // обязана просаживаться сильнее именно в момент касания.
            if (_crownCareTimer > 0)
            {
                float care = _crownCareTimer / (float)CrownCareTicks;
                float press = care > 0.75f ? MathHelper.Lerp(0f, 1.5f, (1f - care) / 0.25f)
                    : MathHelper.Lerp(0f, 1f, care / 0.75f);
                rotation += dirSign * CrownCareTilt * care;
                world.Y += CrownCarePress * press;
            }
            return world;
        }

        // Зовётся из PreDraw между телом и клешнями: клешня «заботы» ложится поверх короны
        private void DrawCrown(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            EnsureCrownTextures();
            Texture2D tex = _crownTex.Value;
            if (tex == null)
                return;

            // Под землёй корону больше НЕ прячем: она к этому моменту уже свалилась с головы
            // и лежит на поверхности (см. UpdateCrown), так что рисуется на своём месте.
            Vector2 crownScale = new Vector2(NPC.scale) * AnimPose(LayerCrown).Scale;
            float rot;
            // Пивот — в ОСНОВАНИИ короны (низ текстуры) во ВСЕХ режимах: наклоны от клипов
            // раскачивают её на ободе, сидя на панцире, а не отрывают от него, а слетевшая
            // корона вращается вокруг обода. Единый пивот нужен ещё и затем, чтобы возврат
            // на голову не дёргался в момент старта.
            if (_crownMode == CrownMode.Hidden)
                return;
            if (_crownMode == CrownMode.Emerging)
            {
                DrawEmergingCrown(spriteBatch, screenPos, tex);
                return;
            }

            if (_crownGone || CrownKept)
                return; // ушла к игроку искрами или ещё на нём (WornCrownLayer)
            if (InCrownWar && !WarCrownWorn)
                return; // в борьбе за корону её рисуют DrawWarCrown и WornCrownLayer

            Vector2 origin = new Vector2(tex.Width / 2f, tex.Height);
            Vector2 pos;
            bool loose = _crownMode != CrownMode.Seated;
            if (!loose)
            {
                pos = CrownSeatWorld(out rot);
            }
            else
            {
                pos = _crownPos; // слетела/лежит/возвращается — позу ведёт UpdateCrown
                rot = _crownRot;
                // Свет — в точке самой короны: drawColor считан в центре короля, а тот в это
                // время под землёй, и лежащая на песке корона рисовалась чёрной
                float fade = drawColor.A / 255f;
                drawColor = Lighting.GetColor((pos - new Vector2(0f, tex.Height * 0.5f)).ToTileCoordinates()) * fade;
            }

            SpriteEffects fx = VisualDir > 0f ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
            spriteBatch.Draw(WornCrownTexture(tex), pos - screenPos, null, drawColor, rot, origin, crownScale, fx, 0f);
            if (!loose)
                DrawCrownAgonyGlow(spriteBatch, pos - screenPos, rot, origin, crownScale, fx); // King_crab.Wear.cs

            // Свечение слабого места: слабое в фазе 2, пульс в Desperate;
            // клипы добавляют своё через канал Aux слоя crown (разгорание на входе в фазу 2)
            float glow = 0f;
            if (Desperate)
                glow = 0.5f + 0.3f * (float)Math.Sin(Main.GameUpdateCount * 0.15f);
            else if (Phase2)
                glow = 0.3f;
            glow = MathHelper.Clamp(glow + AnimPose(LayerCrown).Aux, 0f, 1f);
            // Король прикрыл корону клешнёй — слабое место закрыто, и свечение это показывает
            if (_crownCareTimer > 0)
                glow *= 0.25f;

            if (loose) // слетевшая — едва тлеет, но видна в темноте; сбитая молнией и уходящая — горит
                glow = Math.Max(CrownSelfGlow, State == CrabState.Dying ? _crownHeat : 0f) * (drawColor.A / 255f);
            if (glow > 0f && _crownGlowTex?.Value != null)
                spriteBatch.Draw(_crownGlowTex.Value, pos - screenPos, null, Color.White * glow, rot, origin, crownScale, fx, 0f);
        }

        // Встающая из песка корона: рисуем только часть над поверхностью, иначе закопанный
        // низ просвечивал бы сквозь грунт. Свет берём в точке короны, а не у короля под землёй
        private void DrawEmergingCrown(SpriteBatch spriteBatch, Vector2 screenPos, Texture2D tex)
        {
            float height = tex.Height * NPC.scale;
            float topY = _crownPos.Y - height;
            int visibleRows = (int)(MathHelper.Clamp(_crownEmergeSurfaceY - topY, 0f, height) / NPC.scale);
            if (visibleRows <= 0)
                return;

            Rectangle src = new Rectangle(0, 0, tex.Width, visibleRows);
            Vector2 origin = new Vector2(tex.Width / 2f, 0f);
            Vector2 top = new Vector2(_crownPos.X, topY);
            Color light = Lighting.GetColor(top.ToTileCoordinates());
            SpriteEffects fx = NPC.spriteDirection * ClawDirFix > 0f ? SpriteEffects.FlipHorizontally : SpriteEffects.None;

            spriteBatch.Draw(WornCrownTexture(tex), top - screenPos, src, light, 0f, origin, NPC.scale, fx, 0f);
            if (_crownGlowTex?.Value != null)
            {
                float glow = 0.55f + 0.3f * (float)Math.Sin(Main.GameUpdateCount * 0.12f) + 0.35f * IntroTremble;
                spriteBatch.Draw(_crownGlowTex.Value, top - screenPos, src, Color.White * glow, 0f, origin, NPC.scale, fx, 0f);
            }
        }
    }
}
