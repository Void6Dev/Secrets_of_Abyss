using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Players;
using SoADev.Common.Utils;
using SoADev.Common.Weapons;

namespace SoADev.Content.Projectiles
{
    // Один удар Королевского копья. Удары выпускает RoyalRegaliaFlurry — и короткую
    // связку ЛКМ, и шквал после зажатия.
    //
    // Вода удара — TideSpear.fx (TideSpearFx): из острия вырастает водяное лезвие, вокруг
    // древка вьётся спираль, на пике лезвие срывается с острия и летит дальше, рассыпаясь,
    // а с него сходит кольцо пробоя. Взмах оставляет серп волны с пенным гребнем.
    // Попадание останавливает удар на миг, отбрасывает острие назад и даёт всплеск навылет.
    //   ai[0] — форма удара (StrikeStyle)
    //   ai[1] — разброс этого удара (-1..1), брошенный владельцем и потому одинаковый
    //           у всех клиентов
    //   ai[2] — сколько тиков живёт удар; 0 — взять длительность формы по умолчанию
    public class RoyalRegaliaProjectile : ModProjectile
    {
        public enum StrikeStyle
        {
            Jab,     // быстрый прямой укол
            Sweep,   // взмах древком снизу вверх
            Lunge,   // тяжёлый выпад с замахом назад
            Flurry,  // лёгкий укол шквала
        }

        // Спрайт лежит рядом с кодом в папке оружия, а не по пути пространства имён
        public override string Texture => "SoADev/Content/Projectiles/RoyalRegalia/RoyalRegaliaProjectile";

        private const float TipOffset = 10f;

        // По форме удара (индекс — StrikeStyle): вылет, масштаб копья, длительность
        private static readonly float[] StyleReach = { 66f, 56f, 98f, 60f };
        private static readonly float[] StyleScale = { 1.35f, 1.35f, 1.55f, 1.25f };
        private static readonly int[] StyleDuration = { 6, 8, 12, 7 };

        // Водяное лезвие, которое выстреливает из острия на выпаде (как энергия у Dark
        // Lance): удлиняет удар и бьёт вместе с древком. Длина и полуширина по форме удара
        private static readonly float[] StyleSpikeLength = { 44f, 30f, 64f, 34f };
        private static readonly float[] StyleSpikeWidth = { 9f, 11f, 12f, 7f };

        // Лезвие растёт на отрезке вылета от SpikeFrom до SpikeFull
        private const float SpikeFrom = 0.3f;
        private const float SpikeFull = 0.75f;

        private const float ReachVariance = 0.12f;  // насколько разброс тянет вылет

        // Взмах проходит дугу от нижнего края к верхнему, половина дуги в радианах
        private const float SweepHalfArc = 0.95f;

        // Выпад сначала отводит копьё назад за кисть, потом выстреливает
        private const float LungeWindupPull = 0.3f;

        // С какого вылета острие срывает лезвие, вспыхивает и сыплет брызги
        private const float PeakFrom = 0.72f;

        // ---------- ВОДА (TideSpear.fx) ----------
        // Лезвие на экране чуть длиннее и уже хитбокса: оно срывается и летит дальше
        private const float LanceLengthScale = 1.15f;
        private const float LanceWidthScale = 0.85f;
        private static readonly int[] StyleLanceFade = { 9, 7, 14, 6 };   // тиков рассыпается после пика
        private static readonly int[] StyleRingTicks = { 9, 0, 13, 0 };   // 0 — кольца нет
        private static readonly float[] StyleRush = { 0.6f, 0f, 1f, 0.35f };
        private const float LanceDrift = 3.2f;          // px/тик, с которыми сорванное лезвие летит дальше
        private const float LanceDriftDecay = 0.8f;
        private const float SpiralShare = 0.85f;        // какая доля древка до острия обвита спиралью
        private const float SweepWidth = 34f;
        private const int SweepLinger = 8;              // тиков опадает волна после взмаха

        // ---------- ПОПАДАНИЕ ----------
        private static readonly int[] StyleHitStop = { 2, 2, 5, 1 };
        private static readonly float[] StyleImpactSize = { 48f, 52f, 76f, 34f };
        private const float RecoilReach = 0.14f;       // отскок острия от цели: доля вылета
        private const float RecoilDecay = 0.78f;

        // ---------- ХВОСТ УКОЛА ----------
        // За остриём тянется та же вода, что за брошенным копьём, только короче: длина в долях
        // древка на полном вылете и полуширина по форме удара (0 — взмах, у него серп)
        private const float WakeShare = 1.25f;
        private static readonly float[] StyleWakeWidth = { 13f, 0f, 17f, 10f };

        // Блик силуэта: начало выпада и отскок от цели — пара тиков, копьё не тонет в заливке
        private const int LungeFlashTicks = 4;
        private const float FlashStrength = 0.45f;
        private const float RecoilFlashFrom = 0.6f;

        // Спрайт 22x100, острие сверху. Точка опоры — не центр текстуры, а пятка древка:
        // при центре половина копья уходила игроку за спину и вперёд торчала только
        // половина длины. GripOffset — сколько рукояти остаётся позади кисти.
        // SpriteLength обязан совпадать с высотой PNG: от него считаются хитбокс древка
        // и всё, что рисуется на острие. Перерисовал спрайт другой высоты — поправь здесь.
        // Публичные: этой же опорой рисуют копьё в руке замахи (RoyalRegaliaCharge, RoyalRegaliaFlurry)
        public const float SpriteLength = 100f;
        public const float GripOffset = 36f;
        private const float ShaftWidth = 20f;

        public static int DefaultDuration(StrikeStyle style) => StyleDuration[(int)style];

        // Куда достаёт острие от центра снаряда
        private float TipDistance => (SpriteLength - GripOffset) * Projectile.scale;

        // 0..1 — насколько выросло лезвие; убранное копьё лезвия не несёт
        private float SpikeGrowth => MathHelper.Clamp((extension - SpikeFrom) / (SpikeFull - SpikeFrom), 0f, 1f);

        private float SpikeLength => StyleSpikeLength[(int)Style] * SpikeGrowth * Projectile.scale;

        private Vector2 SpearTip => Projectile.Center + strikeDir * TipDistance;

        private StrikeStyle Style => (StrikeStyle)Math.Clamp((int)Projectile.ai[0], 0, StyleReach.Length - 1);

        private bool IsLunge => Style == StrikeStyle.Lunge;

        private float Variance => Projectile.ai[1];

        private int Duration => Projectile.ai[2] > 0f ? (int)Projectile.ai[2] : DefaultDuration(Style);

        // Копьё показано в этом тике. Не Lingering: возраст растёт в конце тика, и последний кадр
        // удара остался бы без копья — серия мигала бы
        private bool spearShown;

        // Стоп-кадр затянул удар, а следующий в связке уже начался: бьём дальше, но копьё и рука
        // достаются новому — в руках не бывает двух копий. Шквал сделан внахлёст намеренно
        private bool superseded;

        // Удар отработал: копья в руке уже нет, доигрывает только вода
        private bool Lingering => age >= Duration;

        private float Seed => Projectile.identity * 0.6180339f % 1f;

        // Куда смотрит копьё в этом тике. velocity хранит исходный прицел удара, а взмах
        // проворачивает древко вокруг него — поэтому направление считаем отдельно
        private Vector2 strikeDir = Vector2.UnitX;
        private Vector2 previousStrikeDir = Vector2.UnitX;

        private float extension;
        private bool started;

        private int age;        // тики удара без стоп-кадра
        private int clock;      // тики с начала, идут и в стоп-кадре
        private float lastT;
        private int hitStop;
        private bool hitStopUsed;
        private float recoil;   // 1 сразу после попадания, гаснет
        private int flash;

        // Лезвие после пика: где сорвалось (смещение от игрока — едет вместе с ним) и куда летит
        private bool peaked;
        private int peakClock;
        private Vector2 peakOffset;
        private float peakAngle;
        private bool armReleased;
        private const int StrikeBlendTicks = 2;
        private const int PutAwayBlendTicks = 3;
        private float drift;
        private float driftSpeed;

        public override void SetDefaults()
        {
            Projectile.width = 8;
            Projectile.height = 18;
            Projectile.aiStyle = -1;
            Projectile.friendly = true;
            Projectile.DamageType = DamageClass.Melee;
            Projectile.penetrate = -1;
            Projectile.tileCollide = false;
            Projectile.scale = StyleScale[0];
            Projectile.ownerHitCheck = true;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = -1;
            Projectile.timeLeft = StyleDuration[0];
        }

        public override bool PreAI()
        {
            Player player = Main.player[Projectile.owner];
            if (!player.active || player.dead)
            {
                Projectile.Kill();
                return false;
            }

            if (!started)
                Start();

            clock++;
            recoil *= RecoilDecay;
            if (flash > 0)
                flash--;
            if (peaked)
            {
                drift += driftSpeed;
                driftSpeed *= LanceDriftDecay;
            }

            if (Lingering)
            {
                Linger();
                started = true;
                return false;
            }

            superseded = superseded || Style != StrikeStyle.Flurry && NewerStrikeExists();
            spearShown = !superseded;
            if (!superseded)
                player.heldProj = Projectile.whoAmI;
            player.SetDummyItemTime(2);

            // Стоп-кадр: копьё замирает в цели, время удара стоит
            bool frozen = hitStop > 0;
            if (frozen)
                hitStop--;
            float t = frozen ? lastT : age / (float)Duration;
            lastT = t;

            Vector2 aim = Projectile.velocity.SafeNormalize(Vector2.UnitX);
            previousStrikeDir = strikeDir;
            strikeDir = aim.RotatedBy(SweepOffset(t, aim));
            if (!started || frozen)
                previousStrikeDir = strikeDir;

            // Держим удар в сторону прицела: и спрайт, и рука игрока
            Projectile.direction = Projectile.spriteDirection = aim.X >= 0f ? 1 : -1;
            Projectile.rotation = strikeDir.ToRotation() + MathHelper.PiOver2;
            player.ChangeDir(Projectile.direction);
            player.itemRotation = strikeDir.ToRotation();
            if (Projectile.spriteDirection == -1)
                player.itemRotation += MathHelper.Pi;

            float reach = StyleReach[(int)Style] * (1f + ReachVariance * Variance);
            extension = Extension(Style, t);

            // Рука идёт за ударом: копьё держит кисть, а не абстрактный центр игрока.
            // Формула поворота — ванильная (useStyle 13, «рапира»), поэтому работает
            // и на левом повороте, и при перевёрнутой гравитации
            // Рука — через WeaponPose: между ударами серии и на входе не прыгает
            float armRotation = player.itemRotation * player.gravDir
                - MathHelper.PiOver2 * player.direction;
            ArmPose shown = superseded
                ? player.GetModPlayer<WeaponPosePlayer>().Current
                : WeaponPose.Apply(player,
                    ArmPose.FrontOnly(HeldProjectiles.Mirror(armRotation, player.direction), StretchFor(extension)));
            Player.CompositeArmStretchAmount stretch = WeaponPose.StretchOf(shown.FrontStretch);
            armRotation = WeaponPose.World(player, shown.Front);

            // Отскок: острие отпрыгивает от цели и снова доходит
            Projectile.Center = WeaponPose.OnDrawnArm(player, player.GetFrontHandPosition(stretch, armRotation))
                + strikeDir * extension * reach * (1f - RecoilReach * recoil);

            // Копьё чуть вытягивается на выпаде — вместе с ним растёт и досягаемость
            Projectile.scale = StyleScale[(int)Style] * (0.94f + 0.06f * MathHelper.Max(extension, 0f));

            Lighting.AddLight(Projectile.Center + strikeDir * (TipDistance * 0.5f),
                new Vector3(0.2f, 0.4f, 0.55f) * (0.5f + 0.5f * MathHelper.Max(extension, 0f)));

            if (!peaked && extension >= PeakFrom)
                OnPeak(player);

            if (!frozen)
            {
                EmitTip();
                age++;
            }
            started = true;
            return false;
        }

        private bool NewerStrikeExists()
        {
            foreach (Projectile other in Main.ActiveProjectiles)
            {
                if (other.type == Type && other.owner == Projectile.owner && other.whoAmI != Projectile.whoAmI
                    && other.ModProjectile is RoyalRegaliaProjectile strike && strike.clock < clock)
                    return true;
            }
            return false;
        }

        // Копьё уже убрано: удар не бьёт, рука свободна, доигрывают лезвие, кольцо и волна
        private void Linger()
        {
            Projectile.friendly = false;
            spearShown = false;
            Player player = Main.player[Projectile.owner];
            // Рука отпускает копьё: следующий удар или замах серии перетекает из последней позы
            if (!armReleased)
            {
                armReleased = true;
                WeaponPose.Blend(player, PutAwayBlendTicks);
            }
            Projectile.Center = player.MountedCenter;
            age++;

            int visualTicks = Math.Max(StyleLanceFade[(int)Style], StyleRingTicks[(int)Style]);
            bool lanceDone = !peaked || clock - peakClock > visualTicks;
            bool sweepDone = Style != StrikeStyle.Sweep || age > Duration + SweepLinger;
            if (lanceDone && sweepDone)
                Projectile.Kill();
        }

        // Первый тик удара: запас жизни на доигрывание воды и звук. Звук здесь, а не у
        // владельца при спавне, — так его слышат все, кто видит удар
        private void Start()
        {
            // Удар серии начинается из позы, в которой рука осталась после прошлого
            WeaponPose.Blend(Main.player[Projectile.owner], StrikeBlendTicks);
            Projectile.timeLeft = Duration + 40;
            Projectile.scale = StyleScale[(int)Style];

            if (IsLunge)
                flash = LungeFlashTicks;

            if (Main.dedServ)
                return;

            Vector2 at = Main.player[Projectile.owner].Center;
            switch (Style)
            {
                case StrikeStyle.Jab:
                    SoundEngine.PlaySound(SoundID.Item1 with { Volume = 0.75f, Pitch = 0.15f }, at);
                    break;
                case StrikeStyle.Sweep:
                    SoundEngine.PlaySound(SoundID.Item1 with { Volume = 0.8f, Pitch = -0.1f }, at);
                    SoundEngine.PlaySound(SoundID.Item7 with { Volume = 0.5f, Pitch = 0.3f }, at);
                    break;
                case StrikeStyle.Lunge:
                    SoundEngine.PlaySound(SoundID.Item1 with { Volume = 0.95f, Pitch = -0.4f }, at);
                    WindupGather(Main.player[Projectile.owner]);
                    break;
                case StrikeStyle.Flurry:
                    // В шквале звуки идут очередью — тише и с разбросом тона,
                    // иначе двенадцать одинаковых ударов сливаются в гудок
                    SoundEngine.PlaySound(SoundID.Item1 with
                    {
                        Volume = 0.45f,
                        Pitch = 0.2f + 0.3f * Variance,
                        MaxInstances = 4,
                    }, at);
                    break;
            }
        }

        // Замах выпада: вода стягивается к кисти, видно, что сейчас прилетит
        private static void WindupGather(Player player)
        {
            Vector2 hand = player.MountedCenter;
            for (int i = 0; i < 10; i++)
            {
                Vector2 dir = Main.rand.NextVector2Unit();
                float distance = Main.rand.NextFloat(26f, 40f);
                SoAParticles.SpawnStreak(hand + dir * distance, -dir * distance / 7f,
                    Color.Lerp(TideSpearFx.Lite, TideSpearFx.Foam, Main.rand.NextFloat()), 2f,
                    gravity: 0f, life: 7, lengthPerSpeed: 1.6f);
            }
        }

        // Взмах поворачивает древко от нижнего края дуги к верхнему. «Низ» зависит от
        // того, куда смотрит игрок: вправо — поворот по часовой стрелке, влево — против
        private static float SweepEase(float t) => SoAEasing.SmoothStep(t);

        private float SweepOffset(float t, Vector2 aim)
        {
            if (Style != StrikeStyle.Sweep)
                return 0f;
            int facing = aim.X >= 0f ? 1 : -1;
            return MathHelper.Lerp(SweepHalfArc, -SweepHalfArc, SweepEase(t)) * facing;
        }

        // Рука уходит вперёд вместе с древком: от подобранной на замахе до полностью
        // вытянутой на пике (доля вытяжения для WeaponPose)
        private static float StretchFor(float extension) => MathHelper.Lerp(0.25f, 1f, MathHelper.Clamp(extension, 0f, 1f));

        // Пик удара: лезвие срывается с острия, брызги и блик, у выпада — ещё плеск и
        // толчок камеры
        private void OnPeak(Player player)
        {
            peaked = true;
            peakClock = clock;
            peakOffset = SpearTip - player.MountedCenter;
            peakAngle = strikeDir.ToRotation();
            driftSpeed = LanceDrift * (IsLunge ? 1.5f : 1f);

            if (Main.dedServ)
                return;

            Vector2 tip = SpearTip + strikeDir * SpikeLength;
            int streaks = Style switch
            {
                StrikeStyle.Lunge => 12,
                StrikeStyle.Flurry => 2,
                StrikeStyle.Sweep => 4,
                _ => 6,
            };
            TideSpearFx.SpraySplash(tip, strikeDir, streaks, streaks / 2 + 1, IsLunge ? 9f : 6.5f, 0.35f);
            SoAParticles.SpawnGlint(SpearTip, TideSpearFx.Foam, IsLunge ? 22f : 12f, IsLunge ? 12 : 8);

            if (player.wet)
            {
                for (int i = 0; i < (IsLunge ? 8 : 3); i++)
                {
                    SoAParticles.SpawnBubble(tip + Main.rand.NextVector2Circular(8f, 8f),
                        strikeDir * Main.rand.NextFloat(1f, 3f), Main.rand.NextBool() ? 4f : 6f, TideSpearFx.Crest);
                }
            }

            if (!IsLunge)
                return;

            SoAParticles.AddLight(tip, TideSpearFx.Crest, 1.4f, 10);
            SoundEngine.PlaySound(SoundID.Item21 with { Volume = 0.6f, Pitch = 0.1f }, tip);
            if (Projectile.owner == Main.myPlayer)
                ScreenShake.Punch(
                    Projectile.Center, strikeDir, 5f, 6f, 10, 1000f, "RoyalRegaliaLunge");
        }

        // Насколько копьё вынесено вперёд: 0 — у кисти, 1 — полный вылет, меньше нуля —
        // отведено назад на замахе
        private static float Extension(StrikeStyle style, float t)
        {
            switch (style)
            {
                case StrikeStyle.Sweep:
                {
                    // Выбрасывается вперёд и проходит дугу вытянутым, убирается в конце
                    const float Out = 0.2f;
                    const float Back = 0.8f;
                    if (t < Out)
                        return SoAEasing.QuadIn(t / Out);
                    if (t > Back)
                        return 1f - SoAEasing.SmoothStep((t - Back) / (1f - Back));
                    return 1f;
                }
                case StrikeStyle.Lunge:
                {
                    // Отвёл → выстрелил → задержал на вылете → убрал
                    const float Windup = 0.25f;
                    const float Strike = 0.45f;
                    const float Hold = 0.75f;
                    if (t < Windup)
                        return -LungeWindupPull * SoAEasing.SmoothStep(t / Windup);
                    if (t < Strike)
                        return MathHelper.Lerp(-LungeWindupPull, 1f, SoAEasing.QuadIn((t - Windup) / (Strike - Windup)));
                    if (t < Hold)
                        return 1f;
                    return 1f - SoAEasing.SmoothStep((t - Hold) / (1f - Hold));
                }
                default:
                {
                    // Укол выстреливает и убирается чуть медленнее, чем бьёт: с места, без рывка назад
                    const float StabOut = 0.4f;
                    return t < StabOut
                        ? SoAEasing.QuadIn(t / StabOut)
                        : 1f - SoAEasing.SmoothStep((t - StabOut) / (1f - StabOut));
                }
            }
        }

        // Капли срываются с острия по ходу удара и падают — гуще на самом выпаде
        private void EmitTip()
        {
            if (Main.dedServ)
                return;
            if (Main.rand.NextFloat() > 0.25f + 0.6f * extension)
                return;

            Vector2 tip = Projectile.Center + strikeDir * (TipDistance - TipOffset);
            Vector2 sideways = strikeDir.RotatedBy(MathHelper.PiOver2) * Main.rand.NextFloatDirection();
            SoAParticles.SpawnDroplet(tip + Main.rand.NextVector2Circular(3f, 3f),
                strikeDir * Main.rand.NextFloat(1f, 3f) + sideways * Main.rand.NextFloat(0.5f, 1.5f),
                TideSpearFx.SprayColor(), Main.rand.NextBool(4) ? 4f : 2f, Main.rand.Next(20, 34));

            if (IsLunge && extension > 0.5f)
            {
                SoAParticles.SpawnStreak(tip, strikeDir.RotatedByRandom(0.25f) * Main.rand.NextFloat(4f, 8f),
                    TideSpearFx.Crest, 2f, gravity: 0.1f, life: 12, lengthPerSpeed: 2.4f);
            }
        }

        // Копьё бьёт всем древком, а не точкой в центре хитбокса. Взмах за тик
        // проворачивается на добрых полтора десятка градусов — проверяем ещё и
        // промежуточное положение, иначе мелкий враг проскакивал бы между кадрами
        public override bool? Colliding(Rectangle projHitbox, Rectangle targetHitbox)
        {
            if (Lingering)
                return false;

            Player player = Main.player[Projectile.owner];
            Vector2 shaftStart = player.MountedCenter;
            float shaftLength = Vector2.Distance(shaftStart, SpearTip) + SpikeLength;

            if (ShaftHits(targetHitbox, shaftStart, strikeDir, shaftLength))
                return true;

            if (Style != StrikeStyle.Sweep)
                return false;

            Vector2 midDir = Vector2.Normalize(strikeDir + previousStrikeDir);
            return ShaftHits(targetHitbox, shaftStart, midDir, shaftLength);
        }

        private bool ShaftHits(Rectangle targetHitbox, Vector2 start, Vector2 dir, float length)
        {
            float _ = 0f;
            return Collision.CheckAABBvLineCollision(targetHitbox.TopLeft(), targetHitbox.Size(),
                start, start + dir * length, ShaftWidth * Projectile.scale, ref _);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            Player owner = Main.player[Projectile.owner];
            SpriteBatch sb = Main.spriteBatch;

            // Удар в heldProj рисуется посреди прохода игрока: после шейдера возвращаем
            // батч, который ждёт рендер игрока, иначе кисть ушла бы под древко
            bool held = owner.heldProj == Projectile.whoAmI;

            SoAVfx.BeginPixelImmediate(sb);
            if (Style == StrikeStyle.Sweep)
                DrawSweepWave(owner);
            else if (spearShown)
                DrawThrustWake(owner);
            DrawLance(owner, front: false);
            SoAVfx.EndPixelBatch(sb, held);

            if (spearShown)
                DrawSpear(lightColor);

            SoAVfx.BeginPixelImmediate(sb);
            DrawLance(owner, front: true);
            SoAVfx.EndPixelBatch(sb, held);
            return false;
        }

        // Водяное лезвие: до пика растёт из острия, после — сорвано, летит и рассыпается
        private void DrawLance(Player owner, bool front)
        {
            int style = (int)Style;
            float scale = Projectile.scale;
            float length = StyleSpikeLength[style] * scale * LanceLengthScale;
            float halfWidth = StyleSpikeWidth[style] * scale * LanceWidthScale;
            Vector2 center = owner.MountedCenter + new Vector2(0f, owner.gfxOffY);

            Vector2 tip;
            float angle;
            float grow;
            float fade;
            float since = clock - peakClock;
            if (peaked)
            {
                angle = peakAngle;
                tip = center + peakOffset + angle.ToRotationVector2() * drift;
                grow = 1f;
                fade = MathHelper.Clamp(since / StyleLanceFade[style], 0f, 1f);
            }
            else
            {
                if (Lingering)
                    return;
                angle = strikeDir.ToRotation();
                tip = SpearTip + new Vector2(0f, owner.gfxOffY);
                grow = SpikeGrowth;
                fade = 0f;
            }

            int ringTicks = StyleRingTicks[style];
            float ring = peaked && ringTicks > 0 ? since / ringTicks : -1f;
            bool lanceAlive = fade < 1f;
            bool ringAlive = ring >= 0f && ring <= 1f;
            if ((!lanceAlive && !ringAlive) || grow <= 0.01f)
                return;

            float shaft = TipDistance * SpiralShare;
            TideSpearFx.DrawThrust(tip, angle, length, halfWidth, grow, lanceAlive ? fade : 1f, IsLunge,
                shaft, ring, StyleRush[style] * grow, front, Seed);
        }

        // Вода за остриём: тянется, пока копьё идёт вперёд, на возврате худеет
        private void DrawThrustWake(Player owner)
        {
            float reached = MathHelper.Clamp(extension, 0f, 1f);
            if (reached < 0.15f)
                return;
            float thin = peaked ? MathHelper.Clamp(1.2f - (clock - peakClock) / 6f, 0f, 1f) : 1f;
            float halfWidth = StyleWakeWidth[(int)Style] * Projectile.scale * thin;
            if (halfWidth < 3f)
                return;
            TideSpearFx.DrawWake(SpearTip + new Vector2(0f, owner.gfxOffY), strikeDir.ToRotation(),
                SpriteLength * Projectile.scale * WakeShare * reached, halfWidth, IsLunge ? 1f : 0.6f, Seed);
        }

        // Серп волны за взмахом: голова идёт за древком, после удара волна опадает
        private void DrawSweepWave(Player owner)
        {
            float t = MathHelper.Clamp(age / (float)Duration, 0f, 1f);
            float head = SweepEase(t);
            float coolFrom = Duration * 0.8f;
            float cool = MathHelper.Clamp((age - coolFrom) / (Duration - coolFrom + SweepLinger), 0f, 1f);
            if (head <= 0.02f || cool >= 1f)
                return;

            Vector2 aim = Projectile.velocity.SafeNormalize(Vector2.UnitX);
            int facing = aim.X >= 0f ? 1 : -1;
            Vector2 center = owner.MountedCenter + new Vector2(0f, owner.gfxOffY);
            float reach = TipDistance + StyleReach[(int)Style] * 0.55f + StyleSpikeLength[(int)Style] * Projectile.scale * 0.8f;
            TideSpearFx.DrawSweep(center, aim.ToRotation(), facing, SweepHalfArc, head, cool, reach,
                SweepWidth * Projectile.scale, Seed);
        }

        // Рисуем сами: ванильная отрисовка ставит в кисть центр текстуры, из-за чего
        // половина копья уходит за спину. Опора — пятка древка. Аддитив — цветом с A = 0
        // на премультиплированной альфе, без смены батча
        private void DrawSpear(Color lightColor)
        {
            Texture2D tex = TextureAssets.Projectile[Type].Value;
            Vector2 origin = new(tex.Width / 2f, tex.Height - GripOffset);
            Vector2 drawPos = Projectile.Center + new Vector2(0f, Main.player[Projectile.owner].gfxOffY) - Main.screenPosition;
            Texture2D mask = SilhouetteCache.Get(tex);

            Main.EntitySpriteDraw(tex, drawPos, null,
                Projectile.GetAlpha(lightColor), Projectile.rotation, origin,
                Projectile.scale, SpriteEffects.None, 0);

            float glint = Math.Max(flash / (float)LungeFlashTicks,
                MathHelper.Clamp((recoil - RecoilFlashFrom) / (1f - RecoilFlashFrom), 0f, 1f));
            if (glint > 0f)
            {
                Main.EntitySpriteDraw(mask, drawPos, null, SoAVfx.Additive(TideSpearFx.Crest) * (glint * FlashStrength),
                    Projectile.rotation, origin, Projectile.scale, SpriteEffects.None, 0);
            }
        }

        public override void ModifyHitNPC(NPC target, ref NPC.HitModifiers modifiers)
        {
            SoACombat.ApplySoakBonus(target, ref modifiers);
        }

        public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone)
        {
            // Удар промачивает цель — следующие уже идут с водяным бонусом
            SoACombat.Soak(target);

            if (Projectile.owner == Main.myPlayer)
            {
                Main.player[Projectile.owner].GetModPlayer<RoyalRegaliaPlayer>().AddSlamDamage(damageDone);
            }

            // Стоп-кадр: один на удар, иначе толпа заморозит связку
            recoil = 1f;
            if (!hitStopUsed)
            {
                hitStopUsed = true;
                hitStop = StyleHitStop[(int)Style];
                Projectile.timeLeft += hitStop;
            }

            HitEffects(target);

            if (IsLunge && Projectile.owner == Main.myPlayer)
                ScreenShake.Punch(target.Center, strikeDir, 3f, 8f, 8, 800f, "RoyalRegaliaLungeHit");
        }

        // Пробой: всплеск в точке входа, брызги навылет по ходу удара, свет и плеск
        private void HitEffects(NPC target)
        {
            if (Main.dedServ)
                return;

            Vector2 tip = SpearTip + strikeDir * SpikeLength * 0.5f;
            Vector2 at = Vector2.Clamp(tip, target.Hitbox.TopLeft(), target.Hitbox.BottomRight());
            float size = StyleImpactSize[(int)Style];
            TideSpearFx.Hit(at, strikeDir.ToRotation(), size, IsLunge, IsLunge ? 18 : 13);

            // Брызги выходят с той стороны цели, куда шёл удар
            Vector2 exit = at + strikeDir * Math.Min(Math.Max(target.width, target.height) * 0.5f, 40f);
            int streaks = Style switch
            {
                StrikeStyle.Lunge => 16,
                StrikeStyle.Flurry => 4,
                _ => 9,
            };
            TideSpearFx.SpraySplash(exit, strikeDir, streaks, streaks / 2, IsLunge ? 11f : 8f);
            SoAParticles.AddLight(at, TideSpearFx.Crest, IsLunge ? 1.6f : 1f, 8);

            SoundEngine.PlaySound(SoundID.Splash with
            {
                Volume = Style == StrikeStyle.Flurry ? 0.2f : IsLunge ? 0.55f : 0.35f,
                Pitch = IsLunge ? 0.1f : 0.5f,
                PitchVariance = 0.2f,
                MaxInstances = 3,
            }, at);
        }
    }
}
