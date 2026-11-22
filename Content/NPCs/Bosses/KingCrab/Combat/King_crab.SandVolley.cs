using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Common.Graphics;
using SoA.Common.Graphics.Particles;
using SoA.Content.Projectiles;

namespace SoA.Content.NPCs.Bosses.KingCrab
{
    // ==========================================================================================
    //  ПОДЗЕМНЫЙ ЗАЛП (Т5). Игрок далеко или выше короля — тот зарывается и обстреливает его
    //  из-под песка песчаными шарами (KingCrabSandBall), а между залпами выглядывает:
    //
    //    роет → проваливается → [ под песком: идёт ближе и выбивает 3–4 шара →
    //                             выныривает по плечи (можно бить) → ныряет ] × 2–3 →
    //    с последнего окна — выход наружу.
    //
    //  Пока игрок наверху (платформа, уступ, высокий полёт), залп — постоянный: король берёт его вне
    //  очереди и не выходит из песка, пока игрок не спустится (King_crab.cs → TryHighGroundAttack).
    //
    //  Под песком король неуязвим (BurrowHidden), выглянувший — уязвим, но не ранит касанием:
    //  это окно для удара, а не ловушка. Шары на взлёте летят сквозь платформы, на спуске
    //  разбиваются о грунт и о платформы; точка падения горит на грунте с самого выстрела.
    //  Туша ниже кромки грунта не рисуется (GroundClipLine) — поэтому над песком видно ровно
    //  то, что выглянуло: панцирь, глаза, корона, клешни на кромке.
    //  Решения — сервер (StateData = где выглянет в следующий раз), клиенты считают косметику.
    // ==========================================================================================
    public partial class King_crab
    {
        // ---------- СТАДИИ ----------
        // Меньше 2 — король в грунте (риг держит лапы поджатыми, корона на голове и уходит вместе с ним)
        private const float SandSubSink = 0.5f;    // проваливается
        private const float SandSubLurk = 1f;      // под песком: идёт к следующему окну и стреляет (скрыт)
        private const float SandSubRise = 1.25f;   // выныривает по плечи
        private const float SandSubPeek = 1.5f;    // выглянул: уязвим
        private const float SandSubDuck = 1.75f;   // ныряет обратно
        private const float SandSubErupt = 2f;     // выход наружу с последнего окна

        // ---------- ТАЙМИНГИ (единицы Timer, идут в темпе атаки) ----------
        private const int SandSinkTicks = 20;
        private const int SandRiseTicks = 12;      // = длина клипа sand_rise
        private const int SandPeekTicks = 52;      // = длина клипа sand_peek
        private const int SandDuckTicks = 14;      // = длина клипа sand_duck
        private const int SandShotGap = 11;        // между шарами одного залпа
        private const int SandShotLead = 6;        // первый шар — чуть позже нырка, когда песок уже сомкнулся
        private const int SandLurkTail = 24;       // после последнего шара — дойти до окна

        // ---------- ДВИЖЕНИЕ ----------
        private const float SandLurkDepth = 170f;  // центр туши под поверхностью: скрыта целиком (BurrowHideMargin 130 + запас)
        private const float SandPeekDepth = 8f;    // и когда выглянул: над песком верхняя половина панциря
        private const float SandShiftMin = 120f;   // под песком подбирается к игроку на столько между окнами
        private const float SandShiftMax = 210f;
        private const float SandLurkSpeed = 7f;
        private const float SandRiseSpeedMax = 22f;   // выныривает за ~8 тиков
        private const float SandDuckSpeedMax = 18f;
        private const float SandEruptClearance = 70f; // выход наружу невысокий: это не кульминация, а конец серии
        private const float SandEruptHop = 2.5f;      // и с небольшим скачком к игроку

        // ---------- ШАРЫ ----------
        private const int SandBallDamage = 22;
        private const float SandBallArcMin = 230f; // вершина дуги над высшей из точек (выстрел/падение)
        private const float SandBallArcMax = 290f;
        private const float SandBallSpread = 170f; // шаг между точками падения в залпе
        private const float SandBallLead = 0.3f;   // доля упреждения по скорости игрока: честно, но стоять нельзя
        private const float SandAboveMargin = 110f; // «выше короля»: опора игрока выше ног короля на столько
        private const float SandFlyMargin = 320f;   // в полёте (крылья) — сами ноги выше на столько: прыжок не считается

        private int SandPeekCount => Phase2 ? 3 : 2;
        private int SandBallsPerSalvo => Phase2 ? 4 : 3;
        private int SandLurkTicks => (SandBallsPerSalvo - 1) * SandShotGap + SandShotLead + SandLurkTail;

        private int _sandPeeksLeft;      // только сервер
        private bool _sandStartedHigh;   // только сервер: залп начат потому, что игрок наверху — идёт, пока он там

        private bool InSandVolley => State == CrabState.SandVolley;
        // Король в грунте (видна только часть над кромкой) — от провала до выхода
        private bool SandSubmerged => InSandVolley && SubState >= SandSubSink && SubState < SandSubErupt;
        private bool SandHidden => InSandVolley && SubState == SandSubLurk;
        private bool SandPeeking => InSandVolley && SubState is SandSubRise or SandSubPeek;

        // Игрок наверху: стоит на платформе или уступе выше короля, или летит высоко.
        // По опоре под ним, а не по ногам — иначе каждый прыжок считался бы «наверху»
        private bool PlayerHighAbove(Player target)
        {
            float baseY = SandSubmerged ? SurfaceAbove(NPC.Center.X, NPC.Center.Y) : NPC.Bottom.Y;
            float support = FindGroundY(target.Center.X, target.Bottom.Y - 4f, 1200f, true);
            if (!float.IsNaN(support) && support < baseY - SandAboveMargin)
                return true;
            return target.Bottom.Y < baseY - SandFlyMargin;
        }

        // Далеко или наверху — и стоит на сплошном грунте, не в воде
        private bool SandVolleyReady(float dist)
        {
            Player target = Main.player[NPC.target];
            if (dist <= SweepRange && !PlayerHighAbove(target))
                return false;
            if (!Landed() || StandingOnPlatform() || WaterAt(NPC.Bottom - new Vector2(0f, 12f)))
                return false;
            return !float.IsNaN(FindGroundY(NPC.Center.X, NPC.Bottom.Y - 16f, 48f, false));
        }

        private void StartSandVolley()
        {
            _sandPeeksLeft = SandPeekCount;
            _sandStartedHigh = PlayerHighAbove(Main.player[NPC.target]);
        }

        // Игрок наверху — подземный залп вне очереди, и так всё время, пока он там.
        // В Expert в фазе 2 залп время от времени перебивает королевский взлёт (King_crab.Ascent.cs)
        private bool TryHighGroundAttack(float dist)
        {
            Player target = Main.player[NPC.target];
            if (_swimming || !PlayerHighAbove(target))
                return false;
            if (Main.expertMode && Phase2 && _ascentCooldown <= 0 && RoyalAscentReady())
            {
                StartAttack(CrabState.RoyalAscent);
                return true;
            }
            if (!AttackReady(CrabState.SandVolley, dist))
                return false;
            StartAttack(CrabState.SandVolley);
            return true;
        }

        // Выглянул — нырять снова или выходить. Начат из-за игрока наверху — без конца, пока тот
        // наверху; иначе — 2–3 окна. Выходит всегда, когда пора взлетать или ждёт смена фазы/финал:
        // сидя под песком, король не дал бы им начаться никогда
        private bool SandKeepGoing(Player target)
        {
            if ((Phase2 && !_phase2Announced) || LastTidePending)
                return false;
            bool high = PlayerHighAbove(target);
            if (high && Main.expertMode && Phase2 && _ascentCooldown <= 0)
                return false;
            if (_sandStartedHigh)
                return high;
            return _sandPeeksLeft > 0;
        }

        private void AISandVolley(Player target)
        {
            // Кромка, за которую уходит туша, — под ним, где бы он сейчас ни шёл (косметика клиента)
            if (SubState >= SandSubSink && SubState < SandSubErupt)
                _burrowSurfaceY = SurfaceAbove(NPC.Center.X, NPC.Center.Y);

            switch (SubState)
            {
                case 0f: SandPrep(target); break;
                case SandSubSink: SandSink(target); break;
                case SandSubLurk: SandLurk(target); break;
                case SandSubRise: SandRise(target); break;
                case SandSubPeek: SandPeek(target); break;
                case SandSubDuck: SandDuck(target); break;
                default: SandEruptFlight(); break;
            }
        }

        // 1. Роет (клип burrow_prep) — тот же жест, что перед подкопом: читается «уходит под землю»
        private void SandPrep(Player target)
        {
            ApplyGravity();
            Brake();
            FaceTarget(target);
            if (Timer > 0f)
                return;
            BeginSink();
            EnterSubState(SandSubSink, SandSinkTicks);
        }

        // 2. Проваливается до глубины ожидания
        private void SandSink(Player target)
        {
            float goalY = _burrowSurfaceY + SandLurkDepth;
            if (NPC.Center.Y < goalY)
            {
                SinkTick();
                if (NPC.Center.Y + NPC.velocity.Y > goalY)
                    NPC.velocity.Y = goalY - NPC.Center.Y;
            }
            else
            {
                NPC.noTileCollide = true;
                NPC.velocity *= 0.5f;
            }

            if (Timer > 0f)
                return;
            FinishSink();
            BeginSandLurk(target);
        }

        // Куда выглянет в следующий раз. Только сервер: StateData уходит клиентам с ai[3]
        private void BeginSandLurk(Player target)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;
            StateData = PickPeekX(target);
            EnterSubState(SandSubLurk, SandLurkTicks);
        }

        // Ближе к игроку, но не под ним: выглянувшего короля бьют, а не прыгают ему на голову.
        // Только на ровный сплошной грунт без воды — иначе остаётся на месте
        private float PickPeekX(Player target)
        {
            float x0 = NPC.Center.X;
            float gap = target.Center.X - x0;
            int toward = Math.Sign(gap);
            if (toward == 0)
                return x0;
            float shift = Math.Min(Main.rand.NextFloat(SandShiftMin, SandShiftMax), Math.Max(0f, Math.Abs(gap) - KeepDistance));
            float x = x0 + toward * shift;

            float here = SurfaceAbove(x0, NPC.Center.Y);
            float there = SurfaceAbove(x, NPC.Center.Y);
            if (Math.Abs(there - here) > 48f || WaterAt(new Vector2(x, there - 12f))
                || float.IsNaN(FindGroundY(x, there - 8f, 32f, false)))
                return x0;
            return x;
        }

        // 3. Под песком: идёт к окну, по пути выбивает залп. След на поверхности рисует WakeTick
        private void SandLurk(Player target)
        {
            NPC.noTileCollide = true;
            float surfaceY = SurfaceAbove(StateData, NPC.Center.Y);
            Vector2 goal = new(StateData, surfaceY + SandLurkDepth);
            Vector2 want = goal - NPC.Center;
            if (want.Length() > SandLurkSpeed)
                want = Vector2.Normalize(want) * SandLurkSpeed;
            NPC.velocity = Vector2.Lerp(NPC.velocity, want, 0.2f);
            FaceTarget(target);

            if (EveryTicks(BurrowRumbleInterval))
                ScreenRumble(BurrowRumbleMin);

            int balls = SandBallsPerSalvo;
            for (int i = 0; i < balls; i++)
            {
                if (TimerPassed(SandLurkTicks - SandShotLead - i * SandShotGap))
                    FireSandBall(target, i, balls);
            }

            if (Timer > 0f)
                return;
            EnterSubState(SandSubRise, SandRiseTicks);
        }

        // Залп: первый шар — в игрока (с упреждением), остальные — по бокам от него, чтобы
        // загнать в щель. Выбивается из грунта над королём, по очереди с разных боков туши
        private void FireSandBall(Player target, int index, int count)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;

            float side = index % 2 == 0 ? 1f : -1f;
            float launchX = NPC.Center.X + side * (24f + 18f * index);
            float launchY = SurfaceAbove(launchX, NPC.Center.Y);
            if (WaterAt(new Vector2(launchX, launchY - 12f)))
                return;
            Vector2 launch = new(launchX, launchY - 14f);

            // Точки падения: 0, затем ±шаг в случайную сторону, затем другая сторона
            int sign = (_attackSerial + _sandPeeksLeft) % 2 == 0 ? 1 : -1; // сторона на весь залп
            float offset = index == 0 ? 0f : (index + 1) / 2 * SandBallSpread * (index % 2 == 1 ? sign : -sign);
            float guessT = 80f;
            float aimX = target.Center.X + target.velocity.X * guessT * SandBallLead + offset
                + Main.rand.NextFloatDirection() * 20f;
            float landY = FindGroundY(aimX, target.Top.Y - 40f, 900f, true);
            if (float.IsNaN(landY))
                landY = target.Bottom.Y;

            // Баллистика через вершину: дуга всегда выше и выстрела, и точки падения
            float apexY = Math.Min(launch.Y, landY) - Main.rand.NextFloat(SandBallArcMin, SandBallArcMax);
            float g = KingCrabSandBall.Gravity;
            float up = launch.Y - apexY;
            float down = landY - apexY;
            float vy = -(float)Math.Sqrt(2f * g * up);
            float flight = (float)Math.Sqrt(2f * up / g) + (float)Math.Sqrt(2f * down / g);
            float vx = (aimX - launch.X) / flight;

            // Снаряд меряет высоту низом хитбокса — точка падения тоже по низу
            Projectile.NewProjectile(NPC.GetSource_FromAI(), launch, new Vector2(vx, vy),
                ModContent.ProjectileType<KingCrabSandBall>(), ProjDamage(SandBallDamage), 3f, Main.myPlayer,
                aimX, landY, AttackTag);
        }

        // 4. Выныривает по плечи — быстро, с перелётом (перелёт рисует клип sand_rise)
        private void SandRise(Player target)
        {
            HoldAtDepth(SandPeekDepth, 0.3f, SandRiseSpeedMax);
            FaceTarget(target);
            if (Timer > 0f)
                return;
            EnterSubState(SandSubPeek, SandPeekTicks);
        }

        // 5. Выглянул: озирается, находит игрока, щёлкает клешнёй — и решает, нырять или выходить
        private void SandPeek(Player target)
        {
            HoldAtDepth(SandPeekDepth, 0.25f, SandRiseSpeedMax);
            FaceTarget(target);
            if (!Main.dedServ)
                PeekTrickleFx();

            if (Timer > 0f || Main.netMode == NetmodeID.MultiplayerClient)
                return;

            _sandPeeksLeft--;
            if (SandKeepGoing(target))
            {
                EnterSubState(SandSubDuck, SandDuckTicks);
                return;
            }
            SandBreakOut(target);
        }

        // 6. Ныряет обратно — и дальше снова под песком к следующему окну
        private void SandDuck(Player target)
        {
            HoldAtDepth(SandLurkDepth, 0.22f, SandDuckSpeedMax);
            if (Timer > 0f)
                return;
            BeginSandLurk(target);
        }

        // Держит центр туши на глубине depth под поверхностью в своей колонке
        // Скорость ограничена: без предела король за 3 тика пролетал 160 px — выныривание читалось телепортом
        private void HoldAtDepth(float depth, float response, float maxSpeed)
        {
            NPC.noTileCollide = true;
            float surfaceY = SurfaceAbove(NPC.Center.X, NPC.Center.Y);
            Vector2 goal = new(NPC.Center.X, surfaceY + depth);
            float vy = MathHelper.Clamp((goal.Y - NPC.Center.Y) * response, -maxSpeed, maxSpeed);
            NPC.velocity = new Vector2(NPC.velocity.X * 0.7f, vy);
        }

        // 7. С последнего окна — наружу. Разрыв слабее подкопа (breach): удар в серию, не кульминация
        private void SandBreakOut(Player target)
        {
            float surfaceY = SurfaceAbove(NPC.Center.X, NPC.Center.Y);
            float depth = Math.Max(0f, NPC.Bottom.Y - surfaceY);
            float vy = (float)Math.Sqrt(2f * Gravity * EruptGravityShare * (depth + SandEruptClearance));
            NPC.velocity = new Vector2(Math.Sign(target.Center.X - NPC.Center.X) * SandEruptHop, -vy);
            EruptFromGround(new Vector2(NPC.Center.X, surfaceY), breach: true);
            EnterSubState(SandSubErupt, BurrowMaxAir);
        }

        private void SandEruptFlight()
        {
            NPC.velocity.Y += Gravity * EruptGravityShare;
            if (NPC.velocity.Y > 0f)
                NPC.noTileCollide = false;
            EmergeSpray();

            if (!Landed() && Timer > 0f)
                return;

            LandFromEruption();
            NPC.velocity.X = 0f;
            // Не тяжёлая атака: окна для удара уже были — оглушения за промах нет
            ReturnToScuttle();
            // Вышел ради взлёта — взлетает почти сразу
            if (Main.netMode != NetmodeID.MultiplayerClient && PlayerHighAbove(Main.player[NPC.target]))
                Timer = Math.Min(Timer, 20f);
        }

        // ---------- КОСМЕТИКА (клиент) ----------

        // Выглянувший король осыпается: песок течёт с панциря и скатывается по кромке
        private void PeekTrickleFx()
        {
            if (!EveryTicks(4) || _burrowSurfaceY <= 0f)
                return;
            Color ground = GroundColor(new Vector2(NPC.Center.X, _burrowSurfaceY));
            float x = NPC.Center.X + Main.rand.NextFloatDirection() * 90f;
            Vector2 from = new(x, _burrowSurfaceY - Main.rand.NextFloat(20f, 70f));
            SoAParticles.SpawnGrain(from, new Vector2(Math.Sign(x - NPC.Center.X) * Main.rand.NextFloat(0.3f, 1.2f), Main.rand.NextFloat(0.2f, 1f)),
                Color.Lerp(ground, Color.White, 0.2f), Main.rand.Next(20, 34));
        }

        // Метка клипа sand_rise: песок раздаётся, по кромке встают кучки, с панциря сыплется
        private void OnPeekEmerge()
        {
            if (_burrowSurfaceY <= 0f)
                return;
            Vector2 surface = new(NPC.Center.X, _burrowSurfaceY);
            SoundEngine.PlaySound(CrabSounds.SandPeek, surface);
            Feel(Tier.Light, -Vector2.UnitY);
            Color ground = GroundColor(surface);
            Color dust = DustTone(surface);
            for (int side = -1; side <= 1; side += 2)
            {
                Vector2 rim = surface + new Vector2(side * 96f, -2f);
                for (int i = 0; i < 10; i++)
                    SoAParticles.SpawnGrain(rim + new Vector2(Main.rand.NextFloatDirection() * 30f, 0f),
                        new Vector2(side * Main.rand.NextFloat(1f, 4f), -Main.rand.NextFloat(2f, 6f)),
                        Color.Lerp(ground, Color.White, 0.25f), Main.rand.Next(22, 36));
                SoAParticles.SpawnClod(rim, new Vector2(side * Main.rand.NextFloat(1.5f, 3.5f), -Main.rand.NextFloat(3f, 6f)),
                    new Color(ground.ToVector3() * 0.8f), Main.rand.NextFloat(4f, 7f), Main.rand.Next(40, 60));
                SoAParticles.SpawnHeave(surface.X + side * 118f, surface.Y, 64f, 10f, ground, SandPeekTicks + 30, 0.15f);
                SoAParticles.SpawnPuff(rim - new Vector2(0f, 8f), new Vector2(side * 1.4f, -0.5f), dust, 2, 0.8f, 26, drag: 0.92f);
            }
            for (int tx = -7; tx <= 7; tx += 2)
                CrackSurface(surface + new Vector2(tx * 16f, 0f), Math.Abs(tx) > 4 ? 0 : 1, WarnCrackLife, 30);
            AddShellGrains(6);
            ShockBody(new Vector2(0f, -2f), 2f);
        }

        // Метка sand_peek: заметил игрока — щёлкает клешнёй
        private void OnPeekSnap()
        {
            SoundEngine.PlaySound(CrabSounds.KingClawSnap with { Pitch = 0.15f }, NPC.Center);
            HitStop(2);
            for (int i = 0; i < _clawGripWorld.Length; i++)
                SoAParticles.SpawnGlint(_clawGripWorld[i], new Color(255, 230, 170), Main.rand.NextFloat(4f, 7f), 10);
        }

        // Метка sand_duck: песок смыкается над ним
        private void OnPeekDuck()
        {
            if (_burrowSurfaceY <= 0f)
                return;
            Vector2 surface = new(NPC.Center.X, _burrowSurfaceY);
            SoundEngine.PlaySound(CrabSounds.KingBurrow with { Volume = 0.55f, Pitch = 0.25f }, surface);
            Color ground = GroundColor(surface);
            for (int side = -1; side <= 1; side += 2)
            {
                for (int i = 0; i < 8; i++)
                    SoAParticles.SpawnGrain(surface + new Vector2(side * Main.rand.NextFloat(60f, 120f), -4f),
                        new Vector2(-side * Main.rand.NextFloat(1.5f, 4f), -Main.rand.NextFloat(1f, 3f)),
                        Color.Lerp(ground, Color.White, 0.2f), Main.rand.Next(20, 30));
            }
            SoAImpactFx.Dust(surface, 260f, 26f, DustTone(surface), DustShade(surface), 30);
            ScreenRumble(1.4f);
        }
    }
}
