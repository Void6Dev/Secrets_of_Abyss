using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using SoADev.Common.Config;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Animation;
using SoADev.Common.Graphics.Particles;
using SoADev.Content.Projectiles;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // БОЛЬШАЯ ВОЛНА УНОСИТ КОРОЛЯ — конец борьбы за корону и последний удар боя. Часы — TakenAge:
    //   0    подножие дошло до короля: щит лопается, он упирается лапами, волна тащит его по песку;
    //   26   срывает: нижний палец водяной клешни подхватывает и поднимает его внутрь трубы;
    //   62   держит, как он сам держал других, — кувыркается, клешни молотят воду;
    //   102  клешня смыкается, гребень падает (обвал — KingCrabTidalWall);
    //   128  впечатывает в песок. Это тик 0 сцены смерти.
    //
    // Смерть от волны (TideDeath) — та же сцена, что от молнии, но последний удар здесь — сама волна:
    // ни разряда, ни белого силуэта, ни короны на голове короля — её давно нет. Он отскакивает, вал
    // уходит через него к берегу, вода сбегает, и он остаётся лежать. Корона всю сцену на победителе:
    // её король и ищет на макушке, к ней и тянется.
    public partial class King_crab
    {
        private const int WarTakenTicks = 128;
        private const int TakenSkidTicks = 26;
        private const int TakenGripTick = 62;
        private const int TakenCloseTick = WarTakenTicks - KingCrabTidalWall.SlamTicks;
        private const float TakenWaveSpeed = 3.6f;     // с добычей в клешне волна почти встаёт: король остаётся в кадре
        private const float TakenGroundProbe = 420f;   // песок под королём ищем от этой высоты над основанием волны
        private const float TakenSlamSlide = 5f;       // с такой скоростью проезжает по песку после удара
        private const int TideBounceTick = 17;         // отскочил и упал снова
        private const int TideDrainTicks = 46;         // столько вода над ним редеет
        private const int TideCrackDelay = 34;         // трещины разгораются, когда вал уже ушёл
        private static readonly Vector3 TideTint = new(0.47f, 0.73f, 0.86f);

        // Путь в осях волны: тик, px за передним краем, высота середины туши, поворот (× направление волны).
        // Середина трубы у целой волны — 314 за краем и 350 над песком (форма — Docs/tools/king_wave.py)
        private static readonly Vector4[] TakenPath =
        {
            new(0f, 0f, 100f, 0f),
            new(10f, 14f, 98f, -0.15f),                    // навалился на волну
            new(TakenSkidTicks, 78f, 104f, 0.16f),
            new(44f, 205f, 205f, 1.05f),
            new(TakenGripTick, 312f, 338f, 2.6f),
            new(82f, 330f, 368f, 3.5f),
            new(TakenCloseTick, 308f, 350f, 4.4f),
            new(114f, 250f, 322f, 5.1f),
            new(121f, 196f, 246f, 5.7f),
            new(WarTakenTicks, 118f, 90f, MathHelper.TwoPi),
        };

        private float TakenAge => State == CrabState.CrownTaken ? WarTakenTicks - Timer : 0f;
        private bool TakenSkidding => State == CrabState.CrownTaken && TakenAge < TakenSkidTicks;
        private bool TakenAloft => State == CrabState.CrownTaken && TakenAge >= TakenSkidTicks;

        // Умирает от большой волны, а не от удара
        private bool TideDeath => _war && State == CrabState.Dying;

        // Корона осталась на победителе: до ухода искрами её рисует WornCrownLayer
        private bool CrownKept => TideDeath && !_crownGone && _warOwner >= 0
            && Main.player[_warOwner] is { active: true, dead: false, ghost: false };

        internal bool ShowsCrown(Player player) => WearsCrown(player) || (CrownKept && _warOwner == player.whoAmI);

        #region AI

        // Скорость большой волны: схватив короля, она тормозит и поднимается на дыбы
        internal static float GreatWaveSpeed()
        {
            if (FindCrownWar() is not { } king)
                return KingCrabTidalWall.Speed;
            float held = king.TideDeath ? 1f : MathHelper.Clamp((king.TakenAge - 12f) / 34f, 0f, 1f);
            return MathHelper.SmoothStep(KingCrabTidalWall.Speed, TakenWaveSpeed, held);
        }

        // Только сервер: волна дошла до короля, и она не его
        private void BeginTaken(Projectile wave)
        {
            _swimLeap = false;
            _warShieldDown = WarTakenTicks * 2;
            NPC.direction = NPC.spriteDirection = -GreatWaveDir; // лицом к морю, которое его не слушается
            if (wave != null)
                KingCrabTidalWall.SlamIn(wave, WarTakenTicks);
            CalmTamedWaves();
            EnterState(CrabState.CrownTaken, WarTakenTicks);
        }

        private void AICrownTaken()
        {
            NPC.noTileCollide = true;
            int dir = GreatWaveDir;
            float age = Math.Min(TakenAge, WarTakenTicks);
            Vector3 at = TakenAt(age);
            NPC.rotation = dir * at.Z;

            Projectile wave = FindGreatWave();
            if (Timer <= 0f)
            {
                NPC.velocity *= 0.8f; // клиент ждёт, пока сервер скажет «умер»
            }
            else if (wave != null)
            {
                // Волна сделает свой ход после короля — целимся туда, где она будет
                Vector2 goal = KingCrabTidalWall.PointIn(wave, at.X, at.Y) + wave.velocity;
                // На песке — по песку: пока тащит и когда бьёт
                float sand = 1f - MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp((age - TakenSkidTicks) / 18f, 0f, 1f))
                    + MathHelper.Clamp((age - 118f) / (WarTakenTicks - 118f), 0f, 1f);
                float ground = FindGroundY(goal.X, wave.Center.Y - TakenGroundProbe, 1200f, true);
                if (!float.IsNaN(ground))
                    goal.Y = MathHelper.Lerp(goal.Y, ground - NPC.height / 2f, sand);
                // Первые тики волна только набирает его: иначе он прыгнул бы к её краю рывком
                NPC.velocity = Vector2.Lerp(NPC.velocity, goal - NPC.Center, MathHelper.Clamp(0.12f + age / 14f, 0f, 1f));
            }
            else
            {
                NPC.velocity = Vector2.Lerp(NPC.velocity, new Vector2(dir * 6f, 0f), 0.1f);
            }

            if (Timer > 0f || Main.netMode == NetmodeID.MultiplayerClient)
                return;
            // Внутри скалы не роняем; предохранитель — выше грунта
            for (int i = 0; i < 100 && Collision.SolidCollision(NPC.position, NPC.width, NPC.height); i++)
                NPC.position.Y -= 8f;
            BeginDying();
            NPC.velocity = new Vector2(dir * TakenSlamSlide, 0f);
        }

        // Мелкие волны победителя своё отслужили: рядом с большой они только мешают смотреть. Срок жизни
        // по сети не ходит, поэтому каждая машина гасит их сама
        private static void CalmTamedWaves()
        {
            foreach (Projectile p in Main.ActiveProjectiles)
                if (p.ModProjectile is KingCrabWave wave)
                    wave.Calm();
        }

        // Кривая через точки пути (Эрмит, касательные по соседям): x — за краем, y — высота, z — поворот
        private static Vector3 TakenAt(float age)
        {
            Vector4[] path = TakenPath;
            int i = 0;
            while (i < path.Length - 2 && age >= path[i + 1].X)
                i++;
            Vector4 a = path[i], b = path[i + 1];
            Vector4 before = path[Math.Max(i - 1, 0)], after = path[Math.Min(i + 2, path.Length - 1)];
            float span = b.X - a.X;
            float t = MathHelper.Clamp((age - a.X) / span, 0f, 1f);
            Vector4 from = (b - before) / (b.X - before.X) * span;
            Vector4 to = (after - a) / (after.X - a.X) * span;
            float t2 = t * t, t3 = t2 * t;
            Vector4 p = a * (2f * t3 - 3f * t2 + 1f) + from * (t3 - 2f * t2 + t) + b * (3f * t2 - 2f * t3) + to * (t3 - t2);
            return new Vector3(p.Y, p.Z, p.W);
        }

        #endregion

        #region Вид

        private float _takenClock = -1f;

        // Такт захвата: true один раз, когда часы пересекли tick (как DeathBeat)
        private bool TakenBeat(int tick) => _takenClock < tick && TakenAge >= tick;

        // Сколько воды над королём: 0 — сухо, 1 — в толще
        private float TideDepth()
        {
            if (TideDeath)
                return 1f - MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp(DeathElapsed / TideDrainTicks, 0f, 1f));
            if (State != CrabState.CrownTaken)
                return 0f;
            float age = TakenAge;
            float up = MathHelper.Clamp(age / 40f, 0f, 1f);
            float inside = MathHelper.Clamp((age - 48f) / 16f, 0f, 1f) * (1f - MathHelper.Clamp((age - TakenCloseTick) / 16f, 0f, 1f));
            return up * (1f - 0.65f * inside);          // в трубе воздух: его держат пальцы, а не толща
        }

        private Color TideLight(Color light)
        {
            float depth = TideDepth();
            return depth <= 0f ? light
                : new Color(light.ToVector3() * Vector3.Lerp(Vector3.One, TideTint, 0.75f * depth)) * (light.A / 255f);
        }

        // Клиент, каждый тик (TickRig)
        private void UpdateTaken()
        {
            if (State != CrabState.CrownTaken)
            {
                _takenClock = -1f;
                return;
            }
            int dir = GreatWaveDir;
            float age = TakenAge;

            if (TakenBeat(0))
                OnTakenHit(dir);
            if (TakenBeat(TakenSkidTicks))
                OnTakenLift(dir);
            if (TakenBeat(TakenCloseTick))
                OnTakenClose();
            _takenClock = age;

            if (age < TakenSkidTicks)
            {
                // Лапы пашут песок, волна наваливается сзади
                SpawnSandBurst(NPC.Bottom + new Vector2(dir > 0 ? 10f : -110f, -8f), 100, 8, 5, 3f, 1.5f, 6f);
                if (EveryTicks(2))
                {
                    Color ground = GroundColor(NPC.Bottom);
                    SoAParticles.SpawnClod(NPC.Bottom + new Vector2(dir * Main.rand.NextFloat(40f, 130f), -6f),
                        new Vector2(dir * Main.rand.NextFloat(5f, 11f), -Main.rand.NextFloat(3f, 8f)), ground, Main.rand.NextFloat(4f, 7f), 56);
                }
                if (EveryTicks(5))
                    ScreenRumble(3.5f);
                return;
            }

            // Внутри волны: с туши рвёт брызги, из пасти — пузыри
            if (EveryTicks(2))
            {
                Vector2 off = Main.rand.NextVector2Circular(120f, 80f);
                SoAParticles.SpawnDroplet(NPC.Center + off, NPC.velocity * 0.6f + off * 0.05f, WaterSprayColor,
                    Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(18, 34));
            }
            if (EveryTicks(4))
            {
                Dust b = Dust.NewDustPerfect(NPC.Center + Main.rand.NextVector2Circular(40f, 30f), DustID.BreatheBubble,
                    NPC.velocity * 0.5f - new Vector2(0f, Main.rand.NextFloat(1f, 2.5f)));
                b.noGravity = true;
                b.scale = Main.rand.NextFloat(1f, 1.5f);
            }
        }

        // Подножие ударило: щит лопается (UpdateWarShieldFx), стоп-кадр, вода столбом
        private void OnTakenHit(int dir)
        {
            CalmTamedWaves();
            Vector2 at = NPC.Center - new Vector2(dir * 120f, -40f);
            HitStop(5);
            ScreenPunch(9f, 24, new Vector2(dir, 0f));
            ScreenWaveFollow(0.7f, 34f);
            ShockBody(new Vector2(dir * 5f, -1f), 3f);
            SoAImpactFx.Crown(NPC.Bottom - new Vector2(dir * 60f, 0f), 420f, 230f, -dir * 0.6f, 34, clear: true);
            SpawnWaterSpray(at, 46, 14f, new Vector2(-dir * 0.4f, -1f), 0.9f);
            SoundEngine.PlaySound(CrabSounds.KingSplash with { Pitch = -0.2f, Volume = 1f }, at);
            SoundEngine.PlaySound(CrabSounds.KingBark with { Pitch = -0.3f }, NPC.Center);
        }

        // Песок ушёл из-под лап
        private void OnTakenLift(int dir)
        {
            SandImpact(NPC.Bottom, Tier.Medium, dir, hot: false);
            SpawnWaterSpray(NPC.Bottom, 30, 11f, new Vector2(dir * 0.5f, -1f), 0.7f);
            SoundEngine.PlaySound(CrabSounds.KingRoar with { Pitch = 0.15f, Volume = 0.9f }, NPC.Center);
            SoundEngine.PlaySound(CrabSounds.KingWaveRush with { Pitch = 0.1f }, NPC.Center);
        }

        // Клешня смыкается
        private void OnTakenClose()
        {
            ScreenRumble(5f);
            SoundEngine.PlaySound(CrabSounds.KingWaveRush with { Pitch = -0.6f, Volume = 1f }, NPC.Center);
            SoundEngine.PlaySound(CrabSounds.KingBark with { Pitch = 0.1f, Volume = 0.7f }, NPC.Center);
        }

        // Волна впечатала его в песок. Воду, гул и дождь брызг даёт сама волна (KingCrabTidalWall.OnSlam)
        private void OnTideSlam()
        {
            ScreenPunch(12f, 34, Vector2.UnitY);
            ScreenWave(NPC.Bottom - new Vector2(0f, 20f), 1f, 44f);
            if (LocalPlayerInFight())
            {
                CameraFocusFx.ZoomPunch(0.08f);
                FinaleScreenFx.Flash(0.3f);
            }
            ShockBody(new Vector2(0f, 6f), 5f);
            SandImpact(NPC.Bottom, Tier.Climax, hot: false);
            SpawnWaterSpray(NPC.Bottom - new Vector2(0f, 16f), 60, 17f, -Vector2.UnitY, 1.2f);
            SoundEngine.PlaySound(SoundID.NPCDeath1 with { Pitch = -0.6f }, NPC.Center);
            SoundEngine.PlaySound(CrabSounds.KingSlam with { Pitch = -0.4f }, NPC.Center);
            SoundEngine.PlaySound(CrabSounds.ShellCrack with { Pitch = -0.3f }, NPC.Center);
        }

        // Отскочил от песка и шлёпнулся снова — в воду, что ещё бежит через него
        private void OnTideBounce()
        {
            ScreenPunch(4f, 12, Vector2.UnitY);
            ShockBody(new Vector2(0f, 2.5f), 2f);
            SpawnWaterSpray(NPC.Bottom - new Vector2(0f, 10f), 22, 8f, -Vector2.UnitY, 1.1f);
            SoundEngine.PlaySound(CrabSounds.KingSlam with { Pitch = 0f, Volume = 0.5f }, NPC.Bottom);
            SoundEngine.PlaySound(CrabSounds.KingSplash with { Pitch = 0.2f, Volume = 0.5f }, NPC.Bottom);
        }

        // Вода сбегает с панциря: сначала ручьями, потом каплями
        private void DripTideWater()
        {
            float e = DeathElapsed;
            if (e < TideBounceTick || e > DeathSpitWindupTick || !EveryTicks(e < 60f ? 1 : e < 100f ? 3 : 7))
                return;
            Vector2 at = BodyAnchorToWorld(new Vector2(Main.rand.NextFloat(-105f, 105f), Main.rand.NextFloat(-30f, 24f)));
            SoAParticles.SpawnDroplet(at, new Vector2(Main.rand.NextFloatDirection() * 0.6f, Main.rand.NextFloat(0.5f, 1.8f)),
                WaterSprayColor, Main.rand.NextBool(4) ? 4f : 2f, Main.rand.Next(22, 36));
        }

        // Пена и пальцы водяной клешни — поверх туши: она в волне, а не перед ней
        private void DrawTideOver()
        {
            if ((State == CrabState.CrownTaken || TideDeath) && FindGreatWave() is { } wave)
                KingCrabTidalWall.DrawOver(wave);
        }

        #endregion

        #region Корона победителя

        // Сцена смерти: корона сидит на том, кто её отстоял
        private void WearKeptCrown()
        {
            _crownPos = WarHeadPoint(Main.player[_warOwner]);
            _crownRot = 0f;
            if (_crownMode != CrownMode.Leaving)
                _crownMode = CrownMode.Landed;
        }

        #endregion

        #region Клипы

        // Унесло. Часы — TakenAge (ClipRate), поворот всей туши ведёт AI
        private static AnimClip BuildTideTaken() => new AnimClip("tide_taken", WarTakenTicks, loop: false)
            .Key(LayerBody, 0f)
            .Key(LayerBody, 5f, oy: 16f, aux: 0.4f, ease: EaseMode.EaseOut)              // присел под ударом
            .Key(LayerBody, 14f, rot: -0.05f, oy: 11f, aux: 0.24f)
            .Key(LayerBody, 24f, rot: -0.1f, oy: 13f, aux: 0.3f, ease: EaseMode.EaseIn)
            .Key(LayerBody, 34f, oy: -6f, aux: -0.3f, scale: 1.02f)                      // сорвало: вытянулся
            .Key(LayerBody, 50f, rot: 0.08f, aux: 0.1f)
            .Key(LayerBody, 66f, rot: -0.1f, aux: -0.12f)
            .Key(LayerBody, 82f, rot: 0.1f, aux: 0.12f)
            .Key(LayerBody, 98f, rot: -0.08f, aux: -0.08f)
            .Key(LayerBody, 112f, aux: 0.3f, scale: 0.97f)                               // клешня сжала
            .Key(LayerBody, WarTakenTicks, rot: 0.06f, aux: -0.1f)
            // Клешни подняты навстречу морю — оно не слушается; дальше бьют по воде вразнобой
            .Key(LayerClawFront, 0f)
            .Key(LayerClawFront, 6f, rot: 0.9f, ox: 10f, oy: -26f, aux: 0.85f, ease: EaseMode.EaseOut)
            .Key(LayerClawFront, 22f, rot: 1.05f, ox: 4f, oy: -30f, aux: 0.7f, ease: EaseMode.EaseIn)
            .Key(LayerClawFront, 33f, rot: -0.5f, ox: 14f, oy: 20f, aux: 0.95f)
            .Key(LayerClawFront, 45f, rot: 0.8f, ox: 4f, oy: -20f, aux: 0.3f)
            .Key(LayerClawFront, 57f, rot: -0.55f, ox: 16f, oy: 16f, aux: 1f)
            .Key(LayerClawFront, 69f, rot: 0.75f, ox: 2f, oy: -22f, aux: 0.2f)
            .Key(LayerClawFront, 81f, rot: -0.45f, ox: 18f, oy: 14f, aux: 0.9f)
            .Key(LayerClawFront, 94f, rot: 0.6f, ox: 6f, oy: -14f, aux: 0.4f)
            .Key(LayerClawFront, 108f, rot: -0.2f, ox: 12f, oy: 8f, aux: 0.9f)
            .Key(LayerClawFront, WarTakenTicks, rot: 0.7f, ox: 12f, oy: -12f, aux: 0.9f)
            .Key(LayerClawBack, 0f)
            .Key(LayerClawBack, 8f, rot: 0.95f, ox: 8f, oy: -28f, aux: 0.8f, ease: EaseMode.EaseOut)
            .Key(LayerClawBack, 22f, rot: 1.1f, ox: 2f, oy: -32f, aux: 0.75f, ease: EaseMode.EaseIn)
            .Key(LayerClawBack, 38f, rot: 0.2f, ox: 10f, oy: -4f, aux: 0.2f)
            .Key(LayerClawBack, 51f, rot: -0.6f, ox: 16f, oy: 20f, aux: 0.95f)
            .Key(LayerClawBack, 63f, rot: 0.85f, ox: 2f, oy: -22f, aux: 0.25f)
            .Key(LayerClawBack, 75f, rot: -0.5f, ox: 14f, oy: 18f, aux: 1f)
            .Key(LayerClawBack, 88f, rot: 0.7f, ox: 4f, oy: -18f, aux: 0.35f)
            .Key(LayerClawBack, 102f, rot: -0.3f, ox: 14f, oy: 10f, aux: 0.9f)
            .Key(LayerClawBack, WarTakenTicks, rot: 0.8f, ox: 8f, oy: -16f, aux: 0.9f)
            .Key(LayerLegs, 0f)
            .Key(LayerLegs, 6f, oy: 8f, aux: 0.7f)
            .Key(LayerLegs, 24f, oy: 6f, aux: 0.75f)
            .Key(LayerLegs, 40f, aux: 0.4f)
            .Key(LayerLegs, WarTakenTicks, aux: 0.5f)
            .Key(LayerEyes, 0f, aux: 1f)
            .Key(LayerEyes, WarTakenTicks, aux: 1f)
            .Key(LayerJaw, 0f, aux: 0.2f)
            .Key(LayerJaw, 6f, aux: 1f, ease: EaseMode.EaseOut)
            .Key(LayerJaw, 24f, aux: 0.8f)
            .Key(LayerJaw, 32f, aux: 1.2f)
            .Key(LayerJaw, 56f, aux: 0.5f)
            .Key(LayerJaw, 74f, aux: 1.1f)
            .Key(LayerJaw, 96f, aux: 0.4f)
            .Key(LayerJaw, 112f, aux: 1.2f)
            .Key(LayerJaw, WarTakenTicks, aux: 1f);

        // Первые 62 тика сцены смерти, когда последний удар — волна; дальше клип общий (BuildDeath)
        private static AnimClip TideDeathOpening(AnimClip clip) => clip
            .Key(LayerBody, 0f, rot: 0.08f, oy: 30f, aux: 0.7f, scale: 0.96f, ease: EaseMode.EaseOut) // расплющило
            .Key(LayerBody, 8f, rot: -0.12f, oy: 2f, aux: -0.28f)                                    // отскочил
            .Key(LayerBody, 12f, rot: -0.06f, oy: 6f, aux: -0.1f, ease: EaseMode.EaseIn)
            .Key(LayerBody, TideBounceTick, rot: 0.16f, oy: 28f, aux: 0.55f, scale: 0.97f)
            .Key(LayerBody, 23f, rot: 0.12f, oy: 24f, aux: 0.32f, scale: 0.97f)
            .Key(LayerBody, 30f, rot: 0.16f, oy: 27f, aux: 0.44f, scale: 0.97f)
            .Key(LayerBody, 44f, rot: 0.15f, oy: 27f, aux: 0.4f, scale: 0.97f)                       // качает уходящей водой
            .Key(LayerClawFront, 0f, rot: 0.5f, ox: 16f, oy: 16f, aux: 0.95f, ease: EaseMode.EaseOut)
            .Key(LayerClawFront, 8f, rot: 0.95f, ox: 6f, oy: -24f, aux: 0.8f)
            .Key(LayerClawFront, 19f, rot: -1.2f, ox: 30f, oy: 44f, aux: 0.1f)
            .Key(LayerClawFront, 27f, rot: -1.1f, ox: 32f, oy: 41f)
            .Key(LayerClawFront, 38f, rot: -1.2f, ox: 30f, oy: 45f, aux: -0.2f)
            .Key(LayerClawBack, 0f, rot: 0.6f, ox: 10f, oy: 12f, aux: 0.95f, ease: EaseMode.EaseOut)
            .Key(LayerClawBack, 9f, rot: 1.1f, ox: 2f, oy: -28f, aux: 0.8f)
            .Key(LayerClawBack, 22f, rot: -1.2f, ox: 30f, oy: 44f, aux: 0.1f)
            .Key(LayerClawBack, 40f, rot: -1.2f, ox: 30f, oy: 45f, aux: -0.2f)
            .Key(LayerLegs, 0f, ox: 10f, oy: 14f, aux: 1f, aux2: 1f)
            .Key(LayerLegs, 9f, ox: 6f, oy: 2f, aux: 0.7f, aux2: 1f)
            .Key(LayerLegs, 18f, ox: 10f, oy: 12f, aux: 0.75f, aux2: 1f)
            .Key(LayerEyes, 0f, aux: 1f)
            .Key(LayerEyes, 20f, aux: 0.5f)
            .Key(LayerEyes, 34f, aux: 0.12f)                                                         // без сознания
            .Key(LayerJaw, 0f, aux: 1.2f)
            .Key(LayerJaw, TideBounceTick, aux: 0.9f)
            .Key(LayerJaw, 34f, aux: 0.65f);

        #endregion
    }
}
