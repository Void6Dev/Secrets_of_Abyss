using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Utils;
using SoADev.Common.Weapons;

namespace SoADev.Content.Projectiles
{
    // БРЫЗГУН В РУКАХ: снаряд-держатель живёт, пока рыба выбрана, сам рисует её и ведёт обе руки
    // (WeaponPose). Ванильная отрисовка предмета выключена (noUseGraphic).
    //   покой   — рыба лежит на ладони у груди, мордой вперёд-вниз, дышит (чуть раздувается)
    //             и лениво водит хвостом; с губы капает, в воде изо рта идут пузыри;
    //   стрельба — морда на курсор; на каждом выстреле рыбу сжимает (струя выдавлена), она
    //             вытягивается вперёд, отдаёт назад и бьёт хвостом то в одну, то в другую сторону;
    //             до следующего выстрела снова набирает воду — раздувается. Изо рта пенная
    //             вспышка и брызги. После стрельбы морда ещё AimHoldTicks смотрит на цель.
    // Хвост рисуется отдельным куском спрайта и поворачивается в своём суставе — без новых кадров.
    // Спрайт смотрит влево (иконка), здесь он отражён: морда по оси ствола.
    // Сеть: прицел есть только у владельца — он пишет направление на курсор в velocity.
    // Выстрел все клиенты видят по ванильному itemAnimation владельца
    public class ArcherfishHoldout : ModProjectile
    {
        public override string Texture => "SoADev/Content/Items/Weapons/Archerfish";

        // Точки спрайта уже в отражённом виде (морда вправо), пиксели мира
        private const int SpriteHeight = 22;
        private const int TailWidth = 10;                        // хвост — левые 10 px показанного спрайта
        private static readonly Rectangle BodySource = new(0, 0, 24, SpriteHeight);   // в PNG морда слева
        private static readonly Rectangle TailSource = new(24, 0, TailWidth, SpriteHeight);
        private static readonly Vector2 GripPixel = new(12f, 13f);       // ладонь у хвоста: рыба вся впереди руки, как ствол
        private static readonly Vector2 MouthPixel = new(34f, 11f);
        private static readonly Vector2 SupportPixel = new(25f, 15f);    // задняя рука придерживает под жабрами
        private static readonly Vector2 TailJoint = new(TailWidth, 11f);

        private const float IdleFacing = 0.3f;          // морда вперёд-вниз
        private const float IdleArmFacing = 0.75f;
        private const float AimArmStretch = 1f;
        private const float IdleArmStretch = 0.5f;
        private const float AimOmega = 0.45f;
        private const float IdleOmega = 0.18f;
        private const float AimResync = 0.998f;
        private const int AimHoldTicks = 24;

        private const float SqueezeDecayTicks = 2.4f;
        private const float SqueezeStretch = 0.1f;      // вытягивается вперёд
        private const float SqueezeFlatten = 0.16f;     // и сплющивается
        private const float InflateSwell = 0.1f;        // набрал воды — раздулся
        private const float BreathSwell = 0.025f;
        private const float BreathSpeed = 0.07f;
        private const float RecoilPush = 3f;
        private const float RecoilTilt = 0.12f;
        private const float TailIdleWag = 0.12f;
        private const float TailIdleSpeed = 0.11f;
        private const float TailFlick = 0.32f;

        private const int DripIdleChance = 45;           // капля с губы раз в ~столько тиков покоя
        private const int BubbleIdleChance = 30;

        private bool _started;
        private float _facing;
        private float _facingVelocity;
        private float _armFacing;
        private float _armVelocity;
        private float _inflate;
        private float _inflateVelocity;
        private int _shotClock = int.MaxValue / 2;
        private int _shotCount;
        private int _lastItemAnimation;
        private bool _shotPending;
        private int _idleTicks;

        // Что нарисовать в этом кадре (считается в AI)
        private Vector2 _grip;
        private float _rotation;
        private Vector2 _scale = Vector2.One;
        private float _tailAngle;
        private int _dir = 1;

        private Player Owner => Main.player[Projectile.owner];
        // Какой стороной повёрнут спрайт: вверх ногами спина рыбы остаётся над рукой
        private int Side => _dir * (int)Owner.gravDir;

        // Пасть при прицеле точно по aim — струя выходит отсюда, даже если рыба ещё догоняет курсор
        public bool Ready => _started;

        public Vector2 MouthToward(Vector2 aim) => HeldProjectiles.PointOnSprite(_grip, aim, GripPixel, MouthPixel, Side);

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
            if (!owner.active || owner.dead || owner.HeldItem.ModItem is not Items.Weapons.Archerfish)
            {
                Projectile.Kill();
                return;
            }
            Projectile.timeLeft = 10;
            owner.heldProj = Projectile.whoAmI;

            if (Projectile.owner == Main.myPlayer)
            {
                Vector2 toCursor = (Main.MouseWorld - owner.MountedCenter).SafeNormalize(Vector2.UnitX * owner.direction);
                if (Vector2.Dot(toCursor, Projectile.velocity.SafeNormalize(Vector2.Zero)) < AimResync)
                    Projectile.netUpdate = true;
                Projectile.velocity = toCursor;
            }

            DetectShot(owner);
            bool aiming = owner.itemAnimation > 0 || _shotClock < AimHoldTicks;
            Vector2 aim = Projectile.velocity.SafeNormalize(Vector2.UnitX * owner.direction);
            if (aiming && MathF.Abs(aim.X) > 0.05f)
                owner.ChangeDir(aim.X > 0f ? 1 : -1);
            _idleTicks = aiming ? 0 : _idleTicks + 1;

            float facingTarget = aiming ? WeaponPose.Facing(new Vector2(aim.X, aim.Y * owner.gravDir), owner.direction) : IdleFacing;
            float armTarget = aiming ? facingTarget : IdleArmFacing;
            // Выстрел — морда сразу на цели, как у ванильных ружей: струя уходит из пасти, а не мимо
            if (!_started || _dir != owner.direction || _shotClock == 0)
            {
                _facing = facingTarget;
                _armFacing = armTarget;
                _facingVelocity = _armVelocity = 0f;
                _started = true;
            }
            float omega = aiming ? AimOmega : IdleOmega;
            _facing = WeaponPose.Spring(_facing, ref _facingVelocity, facingTarget, omega);
            _armFacing = WeaponPose.Spring(_armFacing, ref _armVelocity, armTarget, omega);

            // Между выстрелами рыба снова набирает воду; бросили стрелять — сдувается
            int cycle = Math.Max(owner.itemAnimationMax, 1);
            float inflateTarget = owner.itemAnimation > 0 ? SoAEasing.SmoothStep(WeaponPose.Phase(_shotClock, 2f, cycle - 2)) : 0f;
            _inflate = WeaponPose.Spring(_inflate, ref _inflateVelocity, inflateTarget, 0.5f);

            ApplyPose(owner, aiming);
            TickEffects(owner, aiming);
        }

        // Новый выстрел: ванильный itemAnimation вырос (автоповтор тоже)
        private void DetectShot(Player owner)
        {
            if (owner.itemAnimation > _lastItemAnimation)
            {
                _shotClock = 0;
                _shotCount++;
                _shotPending = !Main.dedServ;
            }
            else if (_shotClock < int.MaxValue / 2)
            {
                _shotClock++;
            }
            _lastItemAnimation = owner.itemAnimation;
        }

        // ---------- поза ----------

        private void ApplyPose(Player owner, bool aiming)
        {
            int dir = owner.direction;
            float grav = owner.gravDir;   // позы — в системе героя, в мир и обратно — через grav
            float squeeze = MathF.Exp(-_shotClock / SqueezeDecayTicks);
            float breath = aiming ? 0f : MathF.Sin(Main.GameUpdateCount * BreathSpeed) * BreathSwell;

            float bodyFacing = _facing - RecoilTilt * squeeze;
            Vector2 axis = World(bodyFacing, dir, grav).ToRotationVector2();

            float stretch = aiming ? AimArmStretch : IdleArmStretch;
            ArmPose arms = ArmPose.FrontOnly(WeaponPose.ArmToward(_armFacing - RecoilTilt * squeeze), stretch);
            // Задняя рука придерживает рыбу под жабрами. Целимся от ванильного плеча
            Vector2 handGuess = WeaponPose.FrontHand(owner, arms);
            Vector2 support = HeldProjectiles.PointOnSprite(handGuess, axis, GripPixel, SupportPixel, dir * (int)grav);
            Vector2 toSupport = support - (owner.MountedCenter + new Vector2(6f * dir, -2f * grav));
            arms.Back = WeaponPose.ArmToward(WeaponPose.Facing(new Vector2(toSupport.X, toSupport.Y * grav), dir));
            arms.BackStretch = aiming ? 1f : 0.75f;
            arms.BackOn = true;

            ArmPose shown = WeaponPose.Apply(owner, arms);
            Vector2 hand = WeaponPose.FrontHand(owner, shown);

            _grip = hand - axis * (RecoilPush * squeeze);
            _rotation = axis.ToRotation();
            _dir = dir;
            _scale = new Vector2(1f + SqueezeStretch * squeeze - InflateSwell * 0.3f * _inflate,
                1f - SqueezeFlatten * squeeze + InflateSwell * _inflate + breath);

            // Хвост: в покое лениво ходит, на выстреле бьёт — каждый раз в другую сторону
            float side = (_shotCount & 1) == 0 ? 1f : -1f;
            _tailAngle = MathF.Sin(Main.GameUpdateCount * TailIdleSpeed) * TailIdleWag * (aiming ? 0.4f : 1f)
                + TailFlick * side * squeeze;

            Projectile.Center = _grip;
            Projectile.rotation = _rotation;
            Projectile.direction = Projectile.spriteDirection = dir;
            owner.itemRotation = MathF.Atan2(axis.Y * dir, axis.X * dir);
        }

        private static float World(float facing, int dir, float grav) => MathF.Atan2(MathF.Sin(facing) * grav, MathF.Cos(facing) * dir);

        // Точка показанного спрайта с учётом сжатия (оно идёт от ладони)
        private Vector2 Scaled(Vector2 pixel)
        {
            Vector2 local = (pixel - GripPixel) * _scale;
            local.Y *= Side;
            return _grip + local.RotatedBy(_rotation);
        }

        // ---------- эффекты (клиент) ----------

        private void TickEffects(Player owner, bool aiming)
        {
            if (Main.dedServ)
                return;
            Vector2 axis = _rotation.ToRotationVector2();
            Vector2 mouth = Scaled(MouthPixel);
            bool wet = Collision.WetCollision(mouth - new Vector2(3f), 6, 6);

            if (_shotPending)
            {
                _shotPending = false;
                Spit(mouth, axis, wet);
            }

            // С губы капает, в воде изо рта поднимаются пузыри
            if (wet)
            {
                if (Main.rand.NextBool(aiming ? BubbleIdleChance / 3 : BubbleIdleChance))
                    SoAParticles.SpawnBubble(mouth, new Vector2(axis.X * 0.4f, -0.6f), Main.rand.NextFloat(2f, 3.5f), new Color(200, 230, 255));
                return;
            }
            bool dribble = _shotClock == 3 && Main.rand.NextBool(2);
            if (dribble || (!aiming && _idleTicks > 20 && Main.rand.NextBool(DripIdleChance)))
                SoAParticles.SpawnDroplet(mouth + new Vector2(0f, 2f), new Vector2(owner.velocity.X * 0.5f, 0.4f),
                    TideSpearFx.SprayColor(), 2f, 40);
        }

        // Плевок: короткий водяной «чпок» у губы, конус капель по ходу струи, пара капель
        // срывается с губы вниз. В воде — пузыри вместо брызг
        private static void Spit(Vector2 mouth, Vector2 axis, bool wet)
        {
            Vector2 lip = mouth + axis * 2f;
            SoAImpactFx.Burst(lip + axis * 2f, 10f, TideSpearFx.Crest, TideSpearFx.Mid, 4);
            SoAParticles.AddLight(lip, CrabStaffFx.Water, 0.45f, 6);
            if (wet)
            {
                for (int i = 0; i < 3; i++)
                    SoAParticles.SpawnBubble(lip, axis.RotatedByRandom(0.6f) * Main.rand.NextFloat(1f, 2.5f),
                        Main.rand.NextFloat(2f, 4f), new Color(200, 230, 255));
                return;
            }
            for (int i = 0; i < 3; i++)
                SoAParticles.SpawnDroplet(lip, axis.RotatedByRandom(0.3f) * Main.rand.NextFloat(2.5f, 5f),
                    TideSpearFx.SprayColor(), 2f, Main.rand.Next(16, 26));
            for (int i = 0; i < 2; i++)
                SoAParticles.SpawnDroplet(lip, axis * Main.rand.NextFloat(0.3f, 1f) + new Vector2(0f, Main.rand.NextFloat(0.2f, 0.8f)),
                    TideSpearFx.SprayColor(), 2f, Main.rand.Next(22, 34));
        }

        // ---------- рисование ----------

        public override bool PreDraw(ref Color lightColor)
        {
            Vector2 gfx = new(0f, Owner.gfxOffY);   // сдвиг героя на ступеньках
            Texture2D tex = TextureAssets.Projectile[Type].Value;
            SpriteEffects fx = SpriteEffects.FlipHorizontally | (Side == -1 ? SpriteEffects.FlipVertically : SpriteEffects.None);
            Color light = Lighting.GetColor(_grip.ToTileCoordinates());

            // Origin задан в показанных (отражённых) координатах куска
            float gripY = Side == 1 ? GripPixel.Y : SpriteHeight - GripPixel.Y;
            float jointY = Side == 1 ? TailJoint.Y : SpriteHeight - TailJoint.Y;

            Vector2 joint = Scaled(TailJoint);
            Main.EntitySpriteDraw(tex, (joint + gfx - Main.screenPosition).Floor(), TailSource, light,
                _rotation + _tailAngle * Side, new Vector2(TailJoint.X, jointY), _scale, fx, 0);
            Main.EntitySpriteDraw(tex, (_grip + gfx - Main.screenPosition).Floor(), BodySource, light,
                _rotation, new Vector2(GripPixel.X - TailWidth, gripY), _scale, fx, 0);
            return false;
        }
    }
}
