using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Common.Graphics;
using SoA.Common.Graphics.Particles;
using SoA.Common.Utils;
using SoA.Common.Weapons;
using SoA.Content.Buffs;
using SoA.Content.Items.Weapons;

namespace SoA.Content.Projectiles
{
    // Удар Когтей Лавовой Тени: короткий замах назад, хлёст к курсору и мягкий дохлёст,
    // попеременно правой и левой рукой. За когтем остаются три раскалённых разреза и серп
    // воздуха (LavaClaw.fx); коготь в пике размазан вдоль движения. Каждый четвёртый удар —
    // тяжёлый: шире, дальше, с белым накалом и гребнем, расходящимся от дуги. Попадание ставит
    // лавовую метку (LavaExplosionGlobalNPC), останавливает удар на миг и выбрасывает искру.
    // Сами разрезы тоже жгут, слабее удара: урон наносит LavaClawTrail, геометрию даёт TrailHits.
    //   ai[0] — сторона взмаха (±1), ai[1] — 1 для тяжёлого, ai[2] — угол прицела
    public class LavaClawSlash : ModProjectile
    {
        public override string Texture => "SoA/Content/Items/Weapons/ClawsOfLavaShadow";

        // ---------- ДУГА ----------
        private const int SlashUpdates = 16;          // 8 тиков × 2 подшага
        private const float ArcHalf = 1.0f;           // полураствор дуги, рад
        private const float ArcHalfHeavy = 1.3f;
        private const float Reach = 60f;              // от центра игрока до кончиков когтей
        private const float ReachHeavy = 78f;
        private const float WindupPart = 0.16f;       // доля времени удара на замах
        private const float WindupBack = 0.07f;       // насколько коготь уходит назад, доля дуги
        private const float WhipPower = 3.2f;         // чем больше, тем резче хлёст и дольше дохлёст
        private const float ActiveFrom = 0.16f;       // доля времени, в которую коготь режет
        private const float ActiveTo = 0.8f;
        private const float HitLineWidth = 22f;

        private const int LingerUpdates = 12;         // разрезы остывают после удара
        private const int LingerUpdatesHeavy = 18;
        private const int ReturnUpdates = 8;          // бьющая рука плавно опускается после удара

        // ---------- РУКИ ----------
        private const float GuardArm = -1.35f;        // свободная рука держит коготь перед грудью
        private const float RecoilReach = 0.18f;      // отскок от цели: доля вылета
        private const float RecoilDecay = 0.82f;
        private const float Lunge = 8f;               // на сколько кисть выбрасывается в пике
        private const float LungeHeavy = 14f;
        private const float BodyLean = 0.11f;         // наклон корпуса в удар, рад
        private const float BodyLeanHeavy = 0.22f;

        // ---------- ВИД ----------
        private const float MarkSpacing = 14f;        // расстояние между разрезами
        private const float MarkSpacingHeavy = 18f;
        private const float MarkHalfWidth = 4.7f;
        private const float MarkHalfWidthHeavy = 6.4f;
        private const float ClawScale = 1f;           // спрайт нарисован в 2×2: в масштабе 1 пиксели как у героя
        private const float ClawScaleHeavy = 1.2f;
        private const float ClawScaleStart = 0.43f;   // коготь «выпрыгивает» из размера стойки
        private const int PopUpdates = 3;
        private const int GhostCount = 3;             // плоские огненные копии когтя по дуге
        private const float SmearAmount = 0.2f;
        private const float SmearAmountHeavy = 0.26f;
        private const float SmearFullSpeed = 0.5f;    // рад за подшаг, на которых смир максимальный
        private const int HeavyFlashUpdates = 8;

        // ---------- ПОПАДАНИЕ ----------
        private const int HitStopUpdates = 2;
        private const int HitStopUpdatesHeavy = 6;
        private const int ImpactUpdates = 16;         // сколько живёт искра попадания
        private const float ImpactSize = 54f;
        private const float ImpactSizeHeavy = 82f;
        private const int MaxImpacts = 6;

        // ---------- СЛЕД ----------
        // Разрезы повторяют SlashPass (LavaClaw.fx): правишь форму там — правь и здесь
        private readonly record struct Gash(float Offset, float From, float To, float WidthMul);
        private static readonly Gash[] Gashes =
        {
            new(-1f, 0.12f, 0.88f, 0.86f),
            new(0f, 0f, 1f, 1.15f),
            new(1f, 0.2f, 0.95f, 0.9f),
        };
        private const float GashInset = 6f;           // разрезы лежат чуть ближе кончика когтя
        private const float TrailBehindHead = 0.04f;  // след начинает жечь сразу за когтем, доля дуги
        private const float TrailHotCool = 0.75f;     // остывший сильнее этого участок уже не жжёт
        private const int TrailSegments = 8;          // на столько отрезков делится разрез при проверке

        // ---------- МЕТКА ----------
        public const int MarkTicks = 30; // сколько после последнего удара метка ждёт взрыва

        private float Side => Projectile.ai[0] >= 0f ? 1f : -1f;
        private bool Heavy => Projectile.ai[1] == 1f;
        private float Aim => Projectile.ai[2];
        private ref float Age => ref Projectile.localAI[0];

        private float Arc => Heavy ? ArcHalfHeavy : ArcHalf;
        private float ReachMax => Heavy ? ReachHeavy : Reach;
        private int Linger => Heavy ? LingerUpdatesHeavy : LingerUpdates;
        private float Seed => Projectile.identity * 0.6180339f % 1f;

        private struct Impact
        {
            public Vector2 Position;
            public float Angle;
            public int Born;
        }

        private readonly Impact[] _impacts = new Impact[MaxImpacts];
        private readonly float[] _ghosts = new float[GhostCount];
        private int _impactCount;
        private int _ghostCount;
        private int _clock;           // подшаги с начала, идут и во время стоп-кадра
        private int _hitStop;
        private bool _hitStopUsed;
        private bool _flaredHand;
        private float _angle;
        private float _previousAngle;
        private float _reachNow;
        private float _recoil;        // 1 сразу после попадания, гаснет
        private int _flash;           // вспышка тяжёлого удара

        public override void SetDefaults()
        {
            Projectile.width = 16;
            Projectile.height = 16;
            Projectile.friendly = true;
            Projectile.hostile = false;
            Projectile.DamageType = DamageClass.Melee;
            Projectile.penetrate = -1;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.ownerHitCheck = true;       // сквозь стену не режет
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = -1;   // один взмах — одно попадание по каждому
            Projectile.extraUpdates = 1;
            Projectile.timeLeft = SlashUpdates + LingerUpdatesHeavy;
            DrawHeldProjInFrontOfHeldItemAndArms = true;
        }

        private float Progress => MathHelper.Clamp(Age / SlashUpdates, 0f, 1f);
        private bool Lingering => Age > SlashUpdates;
        private float Cool => Lingering ? MathHelper.Clamp((Age - SlashUpdates) / Linger, 0f, 1f) : 0f;

        // Замах назад, затем хлёст на полной скорости и долгий дохлёст
        private static float EaseSlash(float t)
        {
            if (t < WindupPart)
                return -WindupBack * (float)Math.Sin(t / WindupPart * MathHelper.PiOver2);
            float s = (t - WindupPart) / (1f - WindupPart);
            return MathHelper.Lerp(-WindupBack, 1f, 1f - (float)Math.Pow(1f - s, WhipPower));
        }

        private float AngleAt(float u) => Aim + Side * Arc * (1f - 2f * u);

        // Рука выбрасывается вперёд в середине дуги. Та же формула в SlashPass: разрезы лежат точно под когтем
        private float ReachAt(float u) => ReachMax * (0.82f + 0.28f * (float)Math.Sin(MathHelper.Clamp(u, 0f, 1f) * MathHelper.Pi));

        public override void AI()
        {
            Player owner = Main.player[Projectile.owner];
            if (!owner.active || owner.dead)
            {
                Projectile.Kill();
                return;
            }

            if (Age == 0f)
                OnSlashStart(owner);

            bool frozen = _hitStop > 0;
            _clock++;
            if (frozen)
                _hitStop--;
            else
                Age++;
            _recoil *= RecoilDecay;
            if (_flash > 0)
                _flash--;

            Projectile.Center = owner.MountedCenter;
            Projectile.velocity = Vector2.Zero;

            // Удар закончен: коготь не режет, разрезы остывают, рука плавно опускается
            if (Lingering)
            {
                Projectile.friendly = false;
                if (!_flaredHand)
                {
                    // Дальше кисть рисует слой игрока: отдаём ему размер, чтобы коготь опал плавно
                    _flaredHand = true;
                    owner.GetModPlayer<LavaClawsPlayer>().FlareHand(Side > 0f, (Heavy ? ClawScaleHeavy : ClawScale) / LavaClawHandLayer.ClawScale - 1f);
                }
                ReturnArm(owner);
                return;
            }

            float t = Progress;
            float u = EaseSlash(t);
            float angle = AngleAt(u);
            if (!frozen)
                PushGhost(_angle);
            _previousAngle = _clock == 1 ? angle : _angle;
            _angle = angle;
            _reachNow = ReachAt(u) * (1f - RecoilReach * _recoil);

            Projectile.rotation = angle;
            Projectile.friendly = t >= ActiveFrom && t <= ActiveTo;

            // Игрок смотрит туда, куда бьёт; руки чередуются вместе со стороной взмаха,
            // свободная рука собирается в стойку у груди
            LavaClawsPlayer claws = owner.GetModPlayer<LavaClawsPlayer>();
            bool frontStrikes = Side > 0f;
            claws.MarkHandBusy(frontStrikes);
            owner.heldProj = Projectile.whoAmI;
            owner.ChangeDir(Math.Cos(Aim) >= 0.0 ? 1 : -1);
            SetStrikingArm(owner, angle - MathHelper.PiOver2);

            float guardEase = SoAEasing.CircOut(Math.Min(Age / (float)PopUpdates, 1f));
            float guard = HeldProjectiles.Mirror(MathHelper.Lerp(claws.StanceRotation(!frontStrikes), GuardArm, guardEase), owner.direction);
            if (frontStrikes)
                owner.SetCompositeArmBack(true, Player.CompositeArmStretchAmount.Quarter, guard);
            else
                owner.SetCompositeArmFront(true, Player.CompositeArmStretchAmount.Quarter, guard);

            if (!Main.dedServ && !frozen)
                EmitSwing(owner, t, angle);
        }

        // Угольки срываются с кончика по ходу взмаха, тяжёлый ещё и роняет капли расплава
        private void EmitSwing(Player owner, float t, float angle)
        {
            Vector2 radial = angle.ToRotationVector2();
            Vector2 tangent = (angle - Side * MathHelper.PiOver2).ToRotationVector2();
            Vector2 tip = owner.MountedCenter + radial * (_reachNow - 6f);
            Lighting.AddLight(tip, LavaClawFx.LavaOrange.ToVector3() * (Heavy ? 0.95f : 0.65f));

            if (t < ActiveFrom || t > ActiveTo)
                return;

            float spacing = Heavy ? MarkSpacingHeavy : MarkSpacing;
            Vector2 at = tip + radial * (Main.rand.Next(-1, 2) * spacing) + Main.rand.NextVector2Circular(3f, 3f);
            if (Main.rand.NextBool(Heavy ? 1 : 2))
            {
                SoAParticles.SpawnEmber(at, tangent * Main.rand.NextFloat(0.6f, 2.4f) + new Vector2(0f, -Main.rand.NextFloat(0.4f, 1.6f)),
                    Color.Lerp(LavaClawFx.LavaOrange, LavaClawFx.Gold, Main.rand.NextFloat()),
                    Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(24, 44));
            }
            if (Main.rand.NextBool(Heavy ? 2 : 5))
            {
                SoAParticles.SpawnMolten(at, tangent * Main.rand.NextFloat(1f, 3.5f) + new Vector2(0f, Main.rand.NextFloat(-1.2f, 0.6f)),
                    Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(50, 90));
            }
        }

        private void SetStrikingArm(Player owner, float rotation)
        {
            if (Side > 0f)
                owner.SetCompositeArmFront(true, Player.CompositeArmStretchAmount.Full, rotation);
            else
                owner.SetCompositeArmBack(true, Player.CompositeArmStretchAmount.Full, rotation);
        }

        // После удара бьющая рука возвращается в стойку, а не падает рывком. Только если это
        // последний взмах: следующий уже сам ведёт руки
        private void ReturnArm(Player owner)
        {
            float since = Age - SlashUpdates;
            if (since > ReturnUpdates || owner.ownedProjectileCounts[Type] > 1)
                return;

            float from = _angle - MathHelper.PiOver2;
            float rest = HeldProjectiles.Mirror(owner.GetModPlayer<LavaClawsPlayer>().StanceRotation(Side > 0f), owner.direction);
            SetStrikingArm(owner, from.AngleLerp(rest, SoAEasing.QuadOut(since / ReturnUpdates)));
        }

        private void OnSlashStart(Player owner)
        {
            Projectile.timeLeft = SlashUpdates + Linger + 2;
            _angle = AngleAt(0f);
            _reachNow = ReachAt(0f);
            if (Heavy)
                _flash = HeavyFlashUpdates;

            if (Projectile.owner == Main.myPlayer)
            {
                Projectile.NewProjectile(Projectile.GetSource_FromAI(), owner.MountedCenter, Vector2.Zero,
                    ModContent.ProjectileType<LavaClawTrail>(), Math.Max(1, (int)(Projectile.damage * LavaClawTrail.DamageFactor)),
                    0f, Projectile.owner, Projectile.whoAmI, Projectile.identity);
            }

            owner.GetModPlayer<LavaClawsPlayer>().PushLean((Heavy ? BodyLeanHeavy : BodyLean) * (Math.Cos(Aim) >= 0.0 ? 1f : -1f));

            if (Main.dedServ)
                return;

            // Тяжёлый удар: кольцо искр вокруг кисти на замахе
            if (Heavy)
            {
                Vector2 wrist = owner.MountedCenter + AngleAt(0f).ToRotationVector2() * 16f;
                for (int i = 0; i < 14; i++)
                {
                    Vector2 dir = (MathHelper.TwoPi * i / 14f).ToRotationVector2();
                    SoAParticles.SpawnStreak(wrist + dir * 6f, dir * Main.rand.NextFloat(2.5f, 5.5f), LavaClawFx.HotWhite, 2f,
                        gravity: 0f, life: 12, lengthPerSpeed: 2f);
                }
                SoAParticles.SpawnGlow(wrist, Vector2.Zero, LavaClawFx.Gold * 0.6f, 20f, 90f, 10);
            }

            SoundEngine.PlaySound((Heavy ? SoundID.Item74 : SoundID.Item71) with
            {
                Pitch = Heavy ? -0.35f : 0.15f + Side * 0.12f,
                PitchVariance = 0.1f,
                Volume = Heavy ? 0.7f : 0.55f,
                MaxInstances = 3,
            }, Projectile.Center);
        }

        private void PushGhost(float angle)
        {
            for (int i = Math.Min(_ghostCount, GhostCount - 1); i > 0; i--)
                _ghosts[i] = _ghosts[i - 1];
            _ghosts[0] = angle;
            _ghostCount = Math.Min(_ghostCount + 1, GhostCount);
        }

        // Режет всё, через что прошли когти: текущее положение, прошлое и середина между ними
        public override bool? Colliding(Rectangle projHitbox, Rectangle targetHitbox)
        {
            if (!Projectile.friendly)
                return false;

            Vector2 center = Main.player[Projectile.owner].MountedCenter;
            return HitsAlong(center, _angle, targetHitbox)
                || HitsAlong(center, _previousAngle, targetHitbox)
                || HitsAlong(center, _angle.AngleLerp(_previousAngle, 0.5f), targetHitbox);
        }

        private bool HitsAlong(Vector2 center, float angle, Rectangle targetHitbox)
        {
            float collisionPoint = 0f;
            Vector2 tip = center + angle.ToRotationVector2() * _reachNow;
            return Collision.CheckAABBvLineCollision(targetHitbox.TopLeft(), targetHitbox.Size(), center, tip,
                HitLineWidth, ref collisionPoint);
        }

        public bool TrailIsHot => Cool < TrailHotCool;

        public float SweepAngle => _angle - Side * MathHelper.PiOver2;

        // Задевает ли цель горячая часть разрезов. Точки считаются от текущего центра игрока:
        // след едет вместе с ним, как и на экране
        public bool TrailHits(Rectangle target)
        {
            float head = MathHelper.Clamp(EaseSlash(Progress), 0f, 1f) - TrailBehindHead;
            if (head <= 0f || !TrailIsHot)
                return false;

            Vector2 center = Main.player[Projectile.owner].MountedCenter;
            float spacing = Heavy ? MarkSpacingHeavy : MarkSpacing;
            float halfWidth = Heavy ? MarkHalfWidthHeavy : MarkHalfWidth;

            float maxRadius = ReachMax * 1.1f + spacing + halfWidth;
            Vector2 nearest = Vector2.Clamp(center, target.TopLeft(), target.BottomRight());
            if (Vector2.DistanceSquared(center, nearest) > maxRadius * maxRadius)
                return false;

            float cool = Cool;
            foreach (Gash gash in Gashes)
            {
                float to = Math.Min(gash.To, head);
                if (to <= gash.From)
                    continue;

                float step = (to - gash.From) / TrailSegments;
                Vector2 previous = GashPoint(center, gash, gash.From, spacing);
                for (int i = 1; i <= TrailSegments; i++)
                {
                    float u = gash.From + step * i;
                    Vector2 point = GashPoint(center, gash, u, spacing);

                    // Остывание идёт от начала дуги к концу, как в шейдере
                    float collisionPoint = 0f;
                    if (cool * (1.7f - 0.7f * u) < TrailHotCool
                        && Collision.CheckAABBvLineCollision(target.TopLeft(), target.Size(), previous, point,
                            halfWidth * gash.WidthMul * 2f, ref collisionPoint))
                        return true;
                    previous = point;
                }
            }
            return false;
        }

        private Vector2 GashPoint(Vector2 center, in Gash gash, float u, float spacing)
        {
            float along = (u - gash.From) / (gash.To - gash.From);
            float radius = ReachAt(u) - GashInset + gash.Offset * spacing * (0.65f + 0.35f * along);
            return center + AngleAt(u).ToRotationVector2() * radius;
        }

        public override void ModifyHitNPC(NPC target, ref NPC.HitModifiers modifiers)
            => modifiers.HitDirectionOverride = Main.player[Projectile.owner].direction;

        public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone)
        {
            float sweep = SweepAngle;

            target.AddBuff(ModContent.BuffType<LavaExplosionDebuff>(), MarkTicks);
            target.GetGlobalNPC<LavaExplosionGlobalNPC>().AddMark(target, Projectile.owner, Projectile.damage, sweep, Heavy);
            _recoil = 1f;   // рука отскакивает от цели

            // Стоп-кадр: один на удар, иначе толпа заморозит взмах
            if (!_hitStopUsed)
            {
                _hitStopUsed = true;
                _hitStop = Heavy ? HitStopUpdatesHeavy : HitStopUpdates;
                Projectile.timeLeft += _hitStop;
            }

            HitEffects(target, sweep);

            // Тяжёлый удар отдаётся в камеру: один короткий толчок на каждый четвёртый удар
            if (Heavy && Projectile.owner == Main.myPlayer)
                ScreenShake.Punch(target.Center, (target.Center - Projectile.Center).SafeNormalize(Vector2.UnitX),
                    2.5f, 8f, 8, 700f, "SoA:LavaClawHeavy");
        }

        // Искра в точке контакта, брызги по ходу взмаха, капли расплава и шипение
        private void HitEffects(NPC target, float sweepAngle)
        {
            if (Main.dedServ)
                return;

            Vector2 tip = Main.player[Projectile.owner].MountedCenter + _angle.ToRotationVector2() * _reachNow;
            Vector2 at = Vector2.Clamp(tip, target.Hitbox.TopLeft(), target.Hitbox.BottomRight());
            if (_impactCount < MaxImpacts)
                _impacts[_impactCount++] = new Impact { Position = at, Angle = sweepAngle, Born = _clock };

            Vector2 sweep = sweepAngle.ToRotationVector2();
            int sparks = Heavy ? 14 : 7;
            for (int i = 0; i < sparks; i++)
            {
                SoAParticles.SpawnStreak(at, sweep.RotatedByRandom(0.8f) * Main.rand.NextFloat(4f, 11f),
                    Color.Lerp(LavaClawFx.LavaOrange, LavaClawFx.HotWhite, Main.rand.NextFloat(0.6f)), Main.rand.NextFloat(2f, 3.2f),
                    gravity: 0.15f, life: Main.rand.Next(14, 26), lengthPerSpeed: 2.4f);
            }
            for (int i = 0; i < (Heavy ? 9 : 3); i++)
            {
                SoAParticles.SpawnMolten(at, sweep.RotatedByRandom(1.1f) * Main.rand.NextFloat(2f, 6f) + new Vector2(0f, -Main.rand.NextFloat(0.5f, 2.5f)),
                    Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(60, 110));
            }
            SoAParticles.SpawnGlow(at, Vector2.Zero, LavaClawFx.LavaOrange * 0.7f, 24f, Heavy ? 110f : 70f, 9);
            SoAParticles.AddLight(at, LavaClawFx.LavaOrange, Heavy ? 1.8f : 1.2f, 8);
            SoundEngine.PlaySound(SoundID.Item20 with { Pitch = 0.2f, PitchVariance = 0.2f, Volume = 0.45f, MaxInstances = 4 }, at);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            Player owner = Main.player[Projectile.owner];
            SpriteBatch sb = Main.spriteBatch;
            Vector2 center = owner.MountedCenter + new Vector2(0f, owner.gfxOffY);
            float head = MathHelper.Clamp(EaseSlash(Progress), 0f, 1f);

            SoAVfx.BeginPixelImmediate(sb);
            if (head > 0f)
            {
                LavaClawFx.DrawSlash(center, Aim, Side, Arc, head, Cool, ReachMax,
                    Heavy ? MarkSpacingHeavy : MarkSpacing, Heavy ? MarkHalfWidthHeavy : MarkHalfWidth, Heavy, Seed);
            }
            DrawImpacts();
            SoAVfx.EndPixelBatch(sb);

            if (!Lingering)
                DrawClaw(sb, owner, head);
            return false;
        }

        private void DrawImpacts()
        {
            float size = Heavy ? ImpactSizeHeavy : ImpactSize;
            for (int i = 0; i < _impactCount; i++)
            {
                float progress = (_clock - _impacts[i].Born) / (float)ImpactUpdates;
                if (progress < 1f)
                    LavaClawFx.DrawImpact(_impacts[i].Position, _impacts[i].Angle, progress, size);
            }
        }

        // Плоские огненные копии по дуге, ореол, живая лава спрайта и белая вспышка тяжёлого
        private void DrawClaw(SpriteBatch sb, Player owner, float head)
        {
            float pop = SoAEasing.BackOut(Math.Min(Age / PopUpdates, 1f));
            float baseScale = (Heavy ? ClawScaleHeavy : ClawScale) * MathHelper.Lerp(ClawScaleStart, 1f, pop);
            float lunge = (Heavy ? LungeHeavy : Lunge) * (float)Math.Sin(head * MathHelper.Pi) * (1f - RecoilReach * _recoil);

            float speed = MathHelper.Clamp(Math.Abs(MathHelper.WrapAngle(_angle - _previousAngle)) / SmearFullSpeed, 0f, 1f);
            float smear = speed * (Heavy ? SmearAmountHeavy : SmearAmount);

            Texture2D mask = SilhouetteCache.Get(LavaClawSprites.Base);
            for (int i = _ghostCount - 1; i >= 0; i--)
            {
                float ghost = 1f - (i + 1f) / (GhostCount + 1f);
                Color tint = Color.Lerp(LavaClawFx.DeepRed, LavaClawFx.LavaOrange, ghost);
                DrawClawAt(owner, mask, _ghosts[i], lunge, baseScale, smear, SoAVfx.Additive(tint) * (ghost * 0.75f));
            }

            Vector2 tip = owner.MountedCenter + _angle.ToRotationVector2() * (_reachNow - 18f);
            SoAVfx.DrawTintedGlow(sb, tip, new Vector2(Heavy ? 120f : 84f), SoAVfx.Additive(LavaClawFx.LavaOrange) * 0.42f);

            DrawClawAt(owner, LavaClawSprites.Current, _angle, lunge, baseScale, smear, Color.White);

            // Раскалённые пиксели светятся сильнее всего в пике взмаха
            DrawClawAt(owner, LavaClawSprites.HotMask, _angle, lunge, baseScale, smear,
                SoAVfx.Additive(LavaClawFx.Gold) * (0.15f + 0.45f * speed));

            if (_flash > 0)
            {
                float flash = SoAEasing.QuadIn(_flash / (float)HeavyFlashUpdates);
                DrawClawAt(owner, mask, _angle, lunge, baseScale, smear, SoAVfx.Additive(Color.White) * (flash * 1.2f));
            }
        }

        // Запястье — на настоящей кисти руки, поэтому коготь не отрывается от неё на любом угле
        private void DrawClawAt(Player owner, Texture2D tex, float angle, float lunge, float scale, float smear, Color color)
        {
            float armRotation = angle - MathHelper.PiOver2;
            Vector2 hand = Side > 0f
                ? owner.GetFrontHandPosition(Player.CompositeArmStretchAmount.Full, armRotation)
                : owner.GetBackHandPosition(Player.CompositeArmStretchAmount.Full, armRotation);
            Vector2 wrist = hand + new Vector2(0f, owner.gfxOffY) + angle.ToRotationVector2() * lunge;

            LavaClawFx.ClawPlacement(tex, angle, owner.direction, out float rotation, out Vector2 origin, out SpriteEffects effects);
            Vector2 motion = (angle - Side * MathHelper.PiOver2).ToRotationVector2();
            Vector2 scale2 = LavaClawFx.SmearScale(scale, rotation, owner.direction, motion, smear);

            Main.EntitySpriteDraw(tex, wrist - Main.screenPosition, null, color, rotation, origin, scale2, effects, 0);
        }
    }
}
