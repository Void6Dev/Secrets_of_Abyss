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
using SoADev.Content.Items.Weapons;
using SoADev.Content.NPCs.Bosses.KingCrab;

namespace SoADev.Content.Projectiles
{
    // ПОСОХ КРАБА-МАГА В РУКАХ: снаряд-держатель живёт, пока посох выбран, сам рисует посох
    // и ведёт обе руки игрока. Ванильная отрисовка предмета выключена (noUseGraphic).
    //
    // Позы (углы — «лицевые»: 0 — вперёд по взгляду, −π/2 — вверх; зеркалятся по направлению):
    //   покой  — посох поднят вперёд-вверх, качается с шагом, сфера дышит, вокруг неё две капли;
    //   залп   — замах назад-вверх (WindupTicks) → рывок вперёд с выстрелом и отдачей →
    //            возврат к прицелу; на замахе у сферы прочерчивается круг рун, на выстреле он
    //            вспыхивает и рассыпается; посох оставляет за собой след-силуэты;
    //   заряд  — посох поднят над головой и дрожит с силой, вторая рука тянется к луже,
    //            вокруг сферы водоворот и круг рун, руны загораются ступенями;
    //   удар   — на отпускании посох рубит вниз на лужу за SlamSwingTicks (ровно до извержения
    //            столба), из сферы в лужу бьёт водяной хлыст, затем отдача и возврат.
    //
    // Пузыри залпа вылетают отсюда, в миг рывка: CrabMageStaff.Shoot только кладёт выстрел
    // в CrabMageStaffPlayer. Сеть: прицел есть только у владельца — он пишет его в velocity
    // (сервер разносит). Фазы у всех свои: залп — по ванильному itemAnimation владельца,
    // заряд — по живому CrabStaffCharge, удар — по появлению CrabStaffGeyser.
    public class CrabStaffHoldout : ModProjectile
    {
        public override string Texture => "SoADev/Content/Items/Weapons/CrabMageStaff";

        private const int WindupTicks = 4;
        private const int ThrustTicks = 5;
        private const int SettleTicks = 13;
        private const int SlamSwingTicks = 4;          // = EruptWarnTicks заряда: удар совпадает с извержением
        private const int SlamLiftTicks = 2;           // из них — предзамах вверх
        private const int SlamHoldTicks = 16;
        private const int SlamRecoverTicks = 16;
        private const float GripFromTail = 0.16f;      // хват: доля длины от хвоста древка к сфере
        private const int GhostCount = 3;
        private const float GhostMinTurn = 0.07f;      // рад за тик: быстрее — остаётся след
        private const float AimResync = 0.995f;
        private const float BackStretch = 0.75f;       // задняя рука на древке
        private const float ThrustSnap = 0.75f;        // первый тик рывка: почти скачок, но с одним кадром пути

        private enum Mode { Idle, Volley, Charge, Slam }

        // Поза рук и посоха в лицевых углах
        private struct Pose
        {
            public float Arm;          // передняя рука
            public float Stretch;      // 0..1 → ванильные ступени вытяжения
            public float Staff;        // ось «хват → сфера»
            public float Push;         // посох скользит в кисти вдоль оси, px
            public float Back;         // задняя рука
            public float BackOn;       // 0..1 — задняя рука своя (1) или ванильная (0)

            public static Pose Lerp(in Pose a, in Pose b, float t) => new()
            {
                Arm = MathHelper.Lerp(a.Arm, b.Arm, t),
                Stretch = MathHelper.Lerp(a.Stretch, b.Stretch, t),
                Staff = MathHelper.Lerp(a.Staff, b.Staff, t),
                Push = MathHelper.Lerp(a.Push, b.Push, t),
                Back = MathHelper.Lerp(a.Back, b.Back, t),
                BackOn = MathHelper.Lerp(a.BackOn, b.BackOn, t),
            };
        }

        private Pose _pose;
        private Pose _slamFrom;
        private bool _started;
        private Mode _mode;
        private int _volleyClock = -1;
        private int _lastItemAnimation;
        private float _spin;
        private float _orbit;          // угол капель вокруг сферы
        private float _castFlash;      // 1 → 0 после выстрела: вспышка силуэта и круга
        private float _sigilAppear;
        private float _sigilFlare = 1f;
        private int _lastStep;

        // Что нарисовать в этом кадре (считается в AI)
        private Vector2 _grip;
        private float _rotation;       // мировой угол оси посоха
        private int _dir = 1;          // какой стороной повёрнут спрайт
        private readonly Vector2[] _ghostGrip = new Vector2[GhostCount];
        private readonly float[] _ghostRot = new float[GhostCount];
        private readonly int[] _ghostDir = new int[GhostCount];
        private int _ghostFill;
        private float _gravDir = 1f;

        private Player Owner => Main.player[Projectile.owner];
        private Vector2 Aim => Projectile.velocity.SafeNormalize(new Vector2(Owner.direction, 0f));

        public override void SetDefaults()
        {
            Projectile.width = 12;
            Projectile.height = 12;
            Projectile.friendly = false;
            Projectile.hostile = false;
            Projectile.penetrate = -1;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.netImportant = true;
            Projectile.timeLeft = 10;
        }

        public override bool? CanDamage() => false;

        public override bool ShouldUpdatePosition() => false;

        public override void AI()
        {
            Player owner = Owner;
            if (!owner.active || owner.dead || owner.HeldItem.ModItem is not CrabMageStaff)
            {
                Projectile.Kill();
                return;
            }
            Projectile.timeLeft = 10;
            owner.heldProj = Projectile.whoAmI;
            var staff = owner.GetModPlayer<CrabMageStaffPlayer>();

            if (Projectile.owner == Main.myPlayer)
            {
                Vector2 aim = (Main.MouseWorld - owner.MountedCenter).SafeNormalize(new Vector2(owner.direction, 0f));
                if (Vector2.Dot(aim, Projectile.velocity.SafeNormalize(Vector2.Zero)) < AimResync)
                    Projectile.netUpdate = true;
                Projectile.velocity = aim;
            }

            CrabStaffCharge charge = FindCharge(owner);
            DetectVolley(owner, charge);
            _mode = PickMode(staff, charge);

            float aimFacing = Facing(Aim, owner.direction);
            Pose target = TargetPose(owner, staff, charge, ref aimFacing, out float rate);
            if (!_started)
            {
                _pose = target;
                _started = true;
            }
            _pose = Pose.Lerp(_pose, target, rate);

            ApplyPose(owner, staff);
            TickEffects(owner, staff, charge);
            _castFlash = Math.Max(0f, _castFlash - 0.12f);
        }

        // ---------- режимы ----------

        private static CrabStaffCharge FindCharge(Player owner)
        {
            int type = ModContent.ProjectileType<CrabStaffCharge>();
            foreach (Projectile p in Main.ActiveProjectiles)
            {
                if (p.type == type && p.owner == owner.whoAmI && p.ModProjectile is CrabStaffCharge { Breaking: false } c)
                    return c;
            }
            return null;
        }

        // Новый взмах залпа: ванильный itemAnimation вырос (автоповтор тоже), и это не ПКМ
        private void DetectVolley(Player owner, CrabStaffCharge charge)
        {
            if (owner.itemAnimation > _lastItemAnimation && owner.altFunctionUse != 2 && charge == null)
                _volleyClock = 0;
            else if (_volleyClock >= 0)
                _volleyClock++;
            _lastItemAnimation = owner.itemAnimation;
            if (_volleyClock > WindupTicks + ThrustTicks + SettleTicks)
                _volleyClock = -1;
        }

        private Mode PickMode(CrabMageStaffPlayer staff, CrabStaffCharge charge)
        {
            if (staff.SlamClock >= 0)
                return Mode.Slam;
            if (charge != null)
                return Mode.Charge;
            if (_volleyClock >= 0)
                return Mode.Volley;
            return Mode.Idle;
        }

        // ---------- позы ----------

        private Pose TargetPose(Player owner, CrabMageStaffPlayer staff, CrabStaffCharge charge, ref float aimFacing, out float rate)
        {
            float time = (float)Main.timeForVisualEffects;
            switch (_mode)
            {
                case Mode.Volley:
                {
                    // Смотрим туда, куда стреляем
                    owner.ChangeDir(Aim.X >= 0f ? 1 : -1);
                    aimFacing = Facing(Aim, owner.direction);
                    Pose ready = Ready(aimFacing);
                    int c = _volleyClock;
                    if (c < WindupTicks)
                    {
                        // Замах: посох назад и вверх, кисть ближе к телу
                        float t = (c + 1) / (float)WindupTicks;
                        rate = 0.35f + 0.5f * t;
                        return new Pose
                        {
                            Arm = aimFacing - 0.55f, Stretch = 0.45f, Staff = aimFacing - 0.75f, Push = -3f,
                            Back = aimFacing + 0.2f, BackOn = 1f,
                        };
                    }
                    if (c < WindupTicks + ThrustTicks)
                    {
                        // Рывок: проскакивает прицел вниз и вперёд, затем отдача вверх-назад
                        float t = (c - WindupTicks) / (float)ThrustTicks;
                        rate = c == WindupTicks ? ThrustSnap : 0.5f;
                        float overshoot = MathHelper.Lerp(0.16f, -0.1f, SoAEasing.QuadOut(t));
                        return new Pose
                        {
                            Arm = aimFacing + overshoot * 0.6f, Stretch = 1f, Staff = aimFacing + overshoot,
                            Push = MathHelper.Lerp(5f, -2f, t), Back = aimFacing + 0.35f, BackOn = 1f,
                        };
                    }
                    rate = 0.22f;
                    return ready;
                }
                case Mode.Charge:
                {
                    float power = charge.Power;
                    owner.ChangeDir(charge.Projectile.Center.X >= owner.Center.X ? 1 : -1);
                    float toPool = Facing(charge.Projectile.Center - owner.MountedCenter, owner.direction);
                    float strain = power >= 1f ? Main.rand.NextFloat(-0.04f, 0.04f) : MathF.Sin(time * 0.45f) * 0.025f * power;
                    rate = 0.2f;
                    return new Pose
                    {
                        Arm = MathHelper.Lerp(-0.7f, -0.95f, power) + strain,
                        Stretch = 1f,
                        Staff = MathHelper.Lerp(-0.8f, -1.1f, power) + strain * 2f,
                        Push = 0f,
                        Back = toPool,
                        BackOn = 1f,
                    };
                }
                case Mode.Slam:
                {
                    int c = staff.SlamClock;
                    if (c == 0)
                        _slamFrom = _pose;   // рубим из той позы, в которой застал удар
                    owner.ChangeDir(staff.SlamTarget.X >= owner.Center.X ? 1 : -1);
                    float toPool = Facing(staff.SlamTarget - owner.MountedCenter, owner.direction);
                    Pose hit = new()
                    {
                        Arm = toPool, Stretch = 1f, Staff = toPool + 0.08f, Push = 4f, Back = toPool + 0.25f, BackOn = 1f,
                    };
                    if (c <= SlamSwingTicks)
                    {
                        // Рубящий удар без сглаживания — поза задаётся кадром: два тика посох
                        // ещё задирается назад (предзамах), затем рушится на лужу с разгоном
                        Pose lifted = _slamFrom;
                        lifted.Staff -= 0.35f;
                        lifted.Arm -= 0.2f;
                        rate = 1f;
                        if (c < SlamLiftTicks)
                            return Pose.Lerp(_slamFrom, lifted, SoAEasing.QuadOut((c + 1) / (float)SlamLiftTicks));
                        float t = SoAEasing.QuadIn((c - SlamLiftTicks + 1) / (float)(SlamSwingTicks - SlamLiftTicks + 1));
                        return Pose.Lerp(lifted, hit, t);
                    }
                    if (c <= SlamSwingTicks + SlamHoldTicks)
                    {
                        // Держит посох на столбе; отдача гаснет
                        float t = (c - SlamSwingTicks) / (float)SlamHoldTicks;
                        rate = 0.4f;
                        Pose hold = hit;
                        hold.Staff = toPool - 0.12f * (1f - t);
                        hold.Push = MathHelper.Lerp(-2f, 0f, t);
                        return hold;
                    }
                    rate = 0.16f;
                    return Idle(owner, time);
                }
                default:
                    rate = 0.18f;
                    return Idle(owner, time);
            }
        }

        private static Pose Ready(float aimFacing) => new()
        {
            Arm = aimFacing, Stretch = 1f, Staff = aimFacing, Push = 0f, Back = aimFacing + 0.35f, BackOn = 1f,
        };

        // Покой: посох поднят вперёд-вверх; на бегу отклоняется назад, в прыжке задирается
        private static Pose Idle(Player owner, float time)
        {
            float run = MathHelper.Clamp(owner.velocity.X * owner.direction * 0.035f, -0.2f, 0.25f);
            float air = MathHelper.Clamp(owner.velocity.Y * owner.gravDir * 0.02f, -0.12f, 0.12f);
            float breathe = MathF.Sin(time * 0.05f) * 0.04f;
            return new Pose
            {
                Arm = 0.75f - run * 0.5f,
                Stretch = 1f,
                Staff = -1.05f - run + air + breathe,
                Push = 0f,
                Back = 0.6f,
                BackOn = 0f,
            };
        }

        // Позы — в системе героя; гравитация учитывается только здесь, на входе и на выходе
        private float Facing(Vector2 world, int dir) => WeaponPose.Facing(new Vector2(world.X, world.Y * Owner.gravDir), dir);

        private float World(float facing, int dir) => MathF.Atan2(MathF.Sin(facing) * Owner.gravDir, MathF.Cos(facing) * dir);

        // Руки по позе, посох в кисти. Формула поворота руки — ванильная: 0 — рука вниз
        private void ApplyPose(Player owner, CrabMageStaffPlayer staff)
        {
            int dir = owner.direction;
            // Руки — через WeaponPose: вход, выход и задняя рука, которая берётся за посох и отпускает его, — плавно
            ArmPose arms = ArmPose.FrontOnly(WeaponPose.ArmToward(_pose.Arm), _pose.Stretch);
            if (_pose.BackOn > 0.5f)
            {
                arms.Back = WeaponPose.ArmToward(_pose.Back);
                arms.BackStretch = BackStretch;
                arms.BackOn = true;
            }
            ArmPose shown = WeaponPose.Apply(owner, arms);

            float staffWorld = World(_pose.Staff, dir);
            Vector2 axis = staffWorld.ToRotationVector2();
            Vector2 hand = WeaponPose.FrontHand(owner, shown);

            // След-силуэты: прошлые положения посоха
            for (int i = GhostCount - 1; i > 0; i--)
            {
                _ghostGrip[i] = _ghostGrip[i - 1];
                _ghostRot[i] = _ghostRot[i - 1];
                _ghostDir[i] = _ghostDir[i - 1];
            }
            _ghostGrip[0] = _grip;
            _ghostRot[0] = _rotation;
            _ghostDir[0] = _dir;
            _ghostFill = Math.Min(_ghostFill + 1, GhostCount);
            if (_gravDir != owner.gravDir)
            {
                // Перевернулся весь мир, а не посох: след из-под ног не тянем
                _gravDir = owner.gravDir;
                _ghostFill = 0;
            }

            _grip = hand + axis * _pose.Push;
            _rotation = staffWorld;
            _dir = dir * (int)owner.gravDir;
            Projectile.Center = _grip;
            Projectile.rotation = staffWorld;
            Projectile.direction = Projectile.spriteDirection = dir;

            // Ванильный itemRotation — как у предметов useStyle 5, для чужого кода и звука
            owner.itemRotation = MathF.Atan2(axis.Y * dir, axis.X * dir);
            staff.OrbPosition = _grip + axis * StaffLength;
            staff.HoldoutTicks = 2;
        }

        // ---------- эффекты по тикам ----------

        private void TickEffects(Player owner, CrabMageStaffPlayer staff, CrabStaffCharge charge)
        {
            Vector2 orb = staff.OrbPosition;
            Vector2 axis = _rotation.ToRotationVector2();
            float power = charge?.Power ?? 0f;
            _spin += (0.25f + 1.5f * power + (_mode == Mode.Volley ? 1.2f : 0f)) / 60f;
            _orbit = (_orbit + (2.2f + 3f * power) / 60f) % MathHelper.TwoPi;

            // Круг рун у сферы: прочерчивается на замахе и на заряде, вспыхивает на выстреле
            bool wantSigil = _mode == Mode.Charge || (_mode == Mode.Volley && _volleyClock < WindupTicks);
            if (wantSigil)
            {
                _sigilAppear = Math.Min(1f, _sigilAppear + (_mode == Mode.Volley ? 1f / WindupTicks : 0.08f));
                _sigilFlare = 0f;
            }
            else if (_sigilFlare < 1f)
            {
                _sigilFlare = Math.Min(1f, _sigilFlare + 0.11f);
                if (_sigilFlare >= 1f)
                    _sigilAppear = 0f;
            }

            if (Main.dedServ)
                return;

            Lighting.AddLight(orb, Water3 * (0.25f + 0.5f * power + 0.6f * _castFlash));

            switch (_mode)
            {
                case Mode.Volley:
                    if (_volleyClock == 0)
                        SoundEngine.PlaySound(CrabStaffSounds.Windup, orb);
                    if (_volleyClock < WindupTicks && Main.rand.NextBool(2))
                    {
                        // Вода стягивается к сфере перед выстрелом
                        Vector2 from = Main.rand.NextVector2CircularEdge(22f, 22f);
                        SoAParticles.SpawnStreak(orb + from, -from * 0.16f, Color.Lerp(CrabStaffFx.Water, TideSpearFx.Foam, 0.4f), 2f,
                            gravity: 0f, life: 7, lengthPerSpeed: 1.6f);
                    }
                    break;

                case Mode.Charge:
                    // Спираль капель к сфере: быстрее и гуще с зарядом
                    if (!charge.Starved && Main.rand.NextFloat() < 0.35f + 0.5f * power)
                    {
                        float a = Main.rand.NextFloat(MathHelper.TwoPi);
                        Vector2 from = a.ToRotationVector2() * (20f + 10f * power);
                        Vector2 swirl = from.RotatedBy(MathHelper.PiOver2 * owner.direction) * 0.09f;
                        SoAParticles.SpawnStreak(orb + from, -from * (0.1f + 0.06f * power) + swirl,
                            Main.rand.NextBool(3) ? TideSpearFx.Foam : TideSpearFx.Crest, 2f, gravity: 0f, life: 9, lengthPerSpeed: 1.8f);
                    }
                    int step = charge.Step;
                    if (step > _lastStep)
                    {
                        // Ступень: круг вспыхивает и раскрывается, руны загораются дальше
                        _castFlash = step >= CrabStaffCharge.ChargeSteps ? 1f : 0.55f;
                        TideSpearFx.RingBurst(orb, 8 + 3 * step, 2.5f + step, 6f);
                    }
                    _lastStep = step;
                    break;

                case Mode.Slam:
                    if (staff.SlamClock == 0)
                    {
                        SoundEngine.PlaySound(CrabStaffSounds.SlamSwing, orb);
                        _castFlash = 0.6f;
                    }
                    if (staff.SlamClock == SlamSwingTicks)
                    {
                        // Удар: хлыст бьёт в лужу, вспышка на сфере, пена кольцом — дальше бьёт столб (CrabStaffGeyser)
                        _castFlash = 1f;
                        SoundEngine.PlaySound(CrabStaffSounds.Lash, staff.SlamTarget);
                        SoAImpactFx.Burst(orb, 44f + 30f * staff.SlamPower, King_crab.FoamCore, King_crab.FoamRim, 8);
                        SoAParticles.SpawnGlint(orb, TideSpearFx.Foam, 20f + 12f * staff.SlamPower, 10);
                        TideSpearFx.SpraySplash(orb, axis, 6, 4, 7f, 0.5f);
                        SoAParticles.AddLight(orb, TideSpearFx.Crest, 1.3f, 12);
                    }
                    break;
            }
            // Залп оплачен — уходит в свой тик, даже если посох ещё доигрывает удар по луже
            if (_volleyClock == WindupTicks)
                Cast(owner, staff, orb, Aim);
            if (_mode != Mode.Charge)
                _lastStep = 0;

            if (_mode == Mode.Slam && staff.SlamClock >= 0)
                staff.SlamClock++;
            if (staff.SlamClock > SlamSwingTicks + SlamHoldTicks + SlamRecoverTicks)
                staff.SlamClock = -1;
        }

        private static readonly Vector3 Water3 = CrabStaffFx.Water.ToVector3() * 0.6f;

        // Рывок залпа: пузыри из сферы (только у владельца), вспышка и брызги у всех
        private void Cast(Player owner, CrabMageStaffPlayer staff, Vector2 orb, Vector2 aim)
        {
            _castFlash = 1f;
            staff.OrbFlash = 1f;
            SoundEngine.PlaySound(CrabStaffSounds.Cast, orb);
            CrabStaffFx.VolleyFx(orb, aim);
            if (Projectile.owner == Main.myPlayer && staff.PendingVolley)
                CrabMageStaff.FireVolley(owner, staff, orb, aim);
        }

        // Посох убрали посреди замаха — выстрел, за который уже заплачено, всё равно уходит
        public override void OnKill(int timeLeft)
        {
            Player owner = Owner;
            var staff = owner.GetModPlayer<CrabMageStaffPlayer>();
            staff.HoldoutTicks = 0;
            if (Projectile.owner == Main.myPlayer && staff.PendingVolley)
                CrabMageStaff.FireVolley(owner, staff, owner.MountedCenter, Aim);
        }

        // ---------- отрисовка ----------

        // Геометрия спрайта: хват у хвоста древка, ось «хват → сфера»
        private static Vector2 GripInSprite => CrabStaffFx.TailInSprite + (CrabStaffFx.OrbInSprite - CrabStaffFx.TailInSprite) * GripFromTail;
        private static float StaffLength => Main.dedServ ? 30f : Vector2.Distance(CrabStaffFx.OrbInSprite, GripInSprite);

        private static void Layout(Texture2D tex, int dir, float worldAngle, out SpriteEffects effect, out Vector2 origin, out float rotation)
        {
            // В файле сфера слева: смотрим вправо — отражаем
            effect = dir == 1 ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
            Vector2 grip = GripInSprite;
            Vector2 orb = CrabStaffFx.OrbInSprite;
            if (dir == 1)
            {
                grip.X = tex.Width - grip.X;
                orb.X = tex.Width - orb.X;
            }
            origin = grip;
            rotation = worldAngle - (orb - grip).ToRotation();
        }

        public override bool PreDraw(ref Color lightColor)
        {
            Player owner = Owner;
            if (!_started)
                return false;
            var staff = owner.GetModPlayer<CrabMageStaffPlayer>();
            SpriteBatch sb = Main.spriteBatch;
            bool held = owner.heldProj == Projectile.whoAmI;
            Texture2D tex = TextureAssets.Projectile[Type].Value;
            Vector2 off = new(0f, owner.gfxOffY);
            Vector2 axis = _rotation.ToRotationVector2();
            Vector2 orb = _grip + axis * StaffLength + off;
            CrabStaffCharge charge = FindCharge(owner);
            float power = charge?.Power ?? 0f;
            bool full = power >= 1f && charge != null && !charge.Starved;

            // След-силуэты: посох быстро повернулся — за ним тянутся бледные копии
            Texture2D silhouette = SilhouetteCache.Get(tex);
            for (int i = 0; i < Math.Min(_ghostFill, 2); i++)
            {
                float turn = Math.Abs(MathHelper.WrapAngle((i == 0 ? _rotation : _ghostRot[i - 1]) - _ghostRot[i]));
                if (turn < GhostMinTurn)
                    continue;
                Layout(tex, _ghostDir[i], _ghostRot[i], out SpriteEffects gfx, out Vector2 gOrigin, out float gRot);
                float fade = (1f - i / 2f) * MathHelper.Clamp(turn / 0.3f, 0f, 1f);
                Color ghost = SoAVfx.Additive(TideSpearFx.Crest) * (0.17f * fade);
                Main.EntitySpriteDraw(silhouette, _ghostGrip[i] + off - Main.screenPosition, null, ghost, gRot, gOrigin, 1f, gfx, 0);
            }

            // Сам посох, сфера без света мира, вспышка силуэта
            Layout(tex, _dir, _rotation, out SpriteEffects effect, out Vector2 origin, out float rotation);
            Vector2 at = _grip + off - Main.screenPosition;
            Color lit = Lighting.GetColor(_grip.ToTileCoordinates());
            Main.EntitySpriteDraw(tex, at, null, lit, rotation, origin, 1f, effect, 0);
            float glow = Math.Max(power, Math.Max(_castFlash, staff.OrbFlash));
            Main.EntitySpriteDraw(CrabStaffFx.OrbMask, at, null, Color.White * (0.7f + 0.3f * glow), rotation, origin, 1f, effect, 0);
            float white = Math.Max(_castFlash * 0.7f, staff.ReadyFlash / (float)CrabMageStaffPlayer.ReadyFlashTicks);
            if (white > 0f)
                Main.EntitySpriteDraw(silhouette, at, null, SoAVfx.Additive(Color.White) * white, rotation, origin, 1f, effect, 0);

            // Ореол сферы; на полном заряде дышит
            Texture2D soft = SoAVfx.SoftGlow;
            float pulse = full ? 0.5f + 0.5f * MathF.Sin(Main.GlobalTimeWrappedHourly * 14f) : 0f;
            float idle = 0.5f + 0.5f * MathF.Sin(Main.GlobalTimeWrappedHourly * 2.5f);
            Color halo = SoAVfx.Additive(Color.Lerp(CrabStaffFx.Water, TideSpearFx.Foam, 0.3f * _castFlash + 0.25f * pulse))
                * (0.14f + 0.06f * idle + 0.2f * power + 0.4f * _castFlash);
            Main.EntitySpriteDraw(soft, orb - Main.screenPosition, null, halo, 0f, soft.Size() / 2f,
                (18f + 16f * power + 22f * _castFlash + 8f * pulse) / soft.Width, SpriteEffects.None, 0);

            // Две капли кружат вокруг сферы (в покое и на заряде)
            if (_mode is Mode.Idle or Mode.Charge)
                DrawOrbiters(orb, axis, power);

            // Шейдеры: водоворот заряда и круг рун. Мы посреди прохода игрока — после них
            // возвращаем тот батч, который ждёт его рендер
            bool sigil = _sigilAppear > 0f && _sigilFlare < 1f;
            bool vortex = _mode == Mode.Charge && power > 0.05f;
            bool lash = _mode == Mode.Slam && staff.SlamClock >= SlamSwingTicks && staff.SlamClock <= SlamSwingTicks + LashTicks;
            // Хлыст — сотни пиксельных квадов: отдельным отложенным батчем (в Immediate каждый
            // квад — свой вызов отрисовки, кадр проседал) и до шейдеров, которые остаются на батче
            if (lash)
            {
                SoAVfx.BeginPixelDeferred(sb);
                DrawLash(orb, staff);
                if (!sigil && !vortex)
                    SoAVfx.EndPixelBatch(sb, held);
            }
            if (sigil || vortex)
            {
                SoAVfx.BeginPixelImmediate(sb);
                if (vortex)
                    TideSpearFx.DrawVortex(orb, _rotation, charge.Starved ? power * 0.6f : power, MathHelper.Lerp(20f, 15f, power),
                        _spin % 1f, full, Projectile.identity * 0.6180339f % 1f);
                if (sigil)
                {
                    float radius = _mode == Mode.Charge ? 16f + 8f * power : 16f;
                    float lit01 = _mode == Mode.Charge ? power : _sigilAppear;
                    CrabStaffFx.DrawSigil(orb + axis * 7f, _rotation, radius, 0.42f, _spin, lit01, _sigilAppear, _sigilFlare,
                        half: 0, star: false, opacity: 1f);
                }
                SoAVfx.EndPixelBatch(sb, held);
            }
            return false;
        }

        // Капли-спутники: эллипс поперёк посоха, ближняя половина ярче
        private void DrawOrbiters(Vector2 orb, Vector2 axis, float power)
        {
            Texture2D quad = SoAVfx.Quad;
            Vector2 normal = axis.RotatedBy(MathHelper.PiOver2);
            float time = _orbit;
            for (int k = 0; k < 2; k++)
            {
                float a = time + k * MathHelper.Pi;
                for (int tail = 0; tail < 3; tail++)
                {
                    float at = a - tail * 0.35f;
                    Vector2 p = orb + normal * MathF.Cos(at) * (9f + 4f * power) + axis * MathF.Sin(at) * 3.5f;
                    p = new Vector2(MathF.Floor(p.X / 2f) * 2f, MathF.Floor(p.Y / 2f) * 2f);
                    float near = 0.55f + 0.45f * MathF.Sin(at);
                    Color c = SoAVfx.Additive(tail == 0 ? TideSpearFx.Foam : TideSpearFx.Crest) * (near * (1f - tail * 0.3f));
                    Main.EntitySpriteDraw(quad, p - Main.screenPosition, null, c, 0f, Vector2.Zero, 2f / quad.Width, SpriteEffects.None, 0);
                }
            }
        }

        // Водяной хлыст из сферы в лужу в миг удара: дорастает за два тика, держится и
        // истончается. Каждые пару тиков излом новый — струя бьётся, а не висит картинкой
        private const int LashTicks = 9;

        private void DrawLash(Vector2 orb, CrabMageStaffPlayer staff)
        {
            int c = staff.SlamClock - SlamSwingTicks;
            float reach = Math.Min(1f, (c + 1) / 2f);
            float fade = 1f - Math.Max(0, c - 4) / (float)(LashTicks - 3);
            if (fade <= 0f)
                return;
            Vector2 target = staff.SlamTarget - new Vector2(0f, 4f);
            int width = c < 4 ? 2 + (staff.SlamPower >= 0.66f ? 1 : 0) : 1;
            PixelLightning.Draw(orb, target, Projectile.identity * 131 + c / 2 * 17, TideSpearFx.Foam * fade, TideSpearFx.Crest * fade,
                10f, 3.5f, 0.08f, width: width, halo: TideSpearFx.Lite * (0.55f * fade), haloWidth: 1, reach: reach);
        }
    }
}
