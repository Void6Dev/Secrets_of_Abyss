using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Weapons;

namespace SoADev.Content.Projectiles
{
    // Пиратский мушкетон в руках: ствол идёт за курсором, на выстреле отъезжает и задирается, раструб
    // выдыхает огонь и клуб дыма. Прицел есть только у владельца, он пишет его в velocity;
    // выстрел все клиенты видят по ванильному itemAnimation
    public class PirateBlunderbussHoldout : ModProjectile
    {
        public override string Texture => "SoADev/Content/Items/Weapons/PirateBlunderbuss";

        // Точки спрайта 58×20 (ствол вправо)
        private static readonly Vector2 GripPixel = new(16f, 13f);
        private static readonly Vector2 MuzzlePixel = new(56f, 10f);
        private static readonly Vector2 BarrelPixel = new(34f, 13f);

        private const float GripStretch = 0.7f;
        private const float AimOmega = 0.45f;
        private const float AimResync = 0.999f;
        private const float KickPush = 9f;
        private const float KickTilt = 0.42f;
        private const float KickDecayTicks = 8f;
        private const int SmokeTicks = 34;

        private static readonly Color FlashCore = new(255, 232, 176);
        private static readonly Color FlashRim = new(255, 132, 48);
        private static readonly Color SparkColor = new(255, 190, 96);
        private static readonly Color SmokeColor = new(186, 180, 174);

        private bool _started;
        private float _aimFacing;
        private float _aimVelocity;
        private int _sinceShot = -1;
        private int _lastItemAnimation;
        private Vector2 _grip;
        private float _rotation;
        private int _dir = 1;

        // Полная отдача в воздухе уже потрачена (PirateBlunderbuss.Kick), земля её возвращает
        public bool AirKickSpent;

        private Player Owner => Main.player[Projectile.owner];
        // Какой стороной повёрнут спрайт: вверх ногами ложе остаётся в руке, а не над ней
        private int Side => _dir * (int)Owner.gravDir;

        public override void SetDefaults()
        {
            Projectile.width = 12;
            Projectile.height = 12;
            Projectile.penetrate = -1;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.netImportant = true;
            Projectile.timeLeft = 10;
        }

        public override bool? CanDamage() => false;

        public override bool ShouldUpdatePosition() => false;

        // Жерло, если ствол смотрит по aim: выстрел уходит раньше, чем поза догонит курсор
        public Vector2 MuzzleToward(Vector2 aim) => HeldProjectiles.PointOnSprite(_grip, aim, GripPixel, MuzzlePixel, Side);

        public override void AI()
        {
            Player owner = Owner;
            if (!owner.active || owner.dead || owner.HeldItem.ModItem is not Items.Weapons.PirateBlunderbuss)
            {
                Projectile.Kill();
                return;
            }
            Projectile.timeLeft = 10;
            owner.heldProj = Projectile.whoAmI;
            if (owner.velocity.Y == 0f)
                AirKickSpent = false;

            if (Projectile.owner == Main.myPlayer)
            {
                Vector2 toCursor = (Main.MouseWorld - owner.MountedCenter).SafeNormalize(Vector2.UnitX * owner.direction);
                if (Vector2.Dot(toCursor, Projectile.velocity.SafeNormalize(Vector2.Zero)) < AimResync)
                    Projectile.netUpdate = true;
                Projectile.velocity = toCursor;
            }
            Vector2 aim = Projectile.velocity.SafeNormalize(Vector2.UnitX * owner.direction);
            if (MathF.Abs(aim.X) > 0.05f)
                owner.ChangeDir(aim.X > 0f ? 1 : -1);

            // Углы — в системе героя; гравитация учитывается на входе и на выходе
            float facing = WeaponPose.Facing(new Vector2(aim.X, aim.Y * owner.gravDir), owner.direction);
            if (!_started || _dir != owner.direction)
            {
                _aimFacing = facing;
                _aimVelocity = 0f;
                _started = true;
            }
            _dir = owner.direction;
            _aimFacing = WeaponPose.Spring(_aimFacing, ref _aimVelocity, facing, AimOmega);

            bool fired = owner.itemAnimation > _lastItemAnimation;
            _lastItemAnimation = owner.itemAnimation;
            _sinceShot = fired ? 0 : _sinceShot >= 0 ? _sinceShot + 1 : -1;

            float kick = _sinceShot >= 0 ? MathF.Exp(-_sinceShot / KickDecayTicks) : 0f;
            float barrel = _aimFacing - KickTilt * kick * (1f - 0.6f * MathF.Abs(MathF.Sin(_aimFacing)));
            Vector2 axis = new(MathF.Cos(barrel) * _dir, MathF.Sin(barrel) * owner.gravDir);
            PoseArms(owner, barrel, axis);
            _grip -= axis * (KickPush * kick);
            _rotation = axis.ToRotation();
            Projectile.Center = _grip;
            Projectile.rotation = _rotation;
            Projectile.direction = Projectile.spriteDirection = _dir;
            // Ванильный itemRotation — как у предметов useStyle 5, для чужого кода
            owner.itemRotation = MathF.Atan2(axis.Y * _dir, axis.X * _dir);

            if (!Main.dedServ)
                TickEffects(axis, fired);
        }

        private void PoseArms(Player owner, float barrel, Vector2 axis)
        {
            float arm = WeaponPose.ArmToward(barrel * 0.85f + 0.12f);
            ArmPose pose = ArmPose.FrontOnly(arm, GripStretch);
            Vector2 support = HeldProjectiles.PointOnSprite(WeaponPose.FrontHand(owner, pose), axis, GripPixel, BarrelPixel, Side);
            Vector2 toSupport = support - (owner.MountedCenter + new Vector2(6f * _dir, -2f * owner.gravDir));
            pose.Back = WeaponPose.ArmToward(WeaponPose.Facing(new Vector2(toSupport.X, toSupport.Y * owner.gravDir), _dir));
            pose.BackOn = true;
            ArmPose shown = WeaponPose.Apply(owner, pose);
            _grip = WeaponPose.FrontHand(owner, shown);
        }

        private void TickEffects(Vector2 axis, bool fired)
        {
            Vector2 muzzle = HeldProjectiles.PointOnSprite(_grip, axis, GripPixel, MuzzlePixel, Side);
            if (fired)
                MuzzleBlast(muzzle, axis);
            else if (_sinceShot >= 2 && _sinceShot < SmokeTicks && Main.rand.NextBool(3))
                SoAParticles.SpawnPuff(muzzle, axis * 0.4f + new Vector2(0f, -0.5f), SmokeColor, 2,
                    0.35f * (1f - _sinceShot / (float)SmokeTicks), 24, drag: 0.95f, gravity: -0.02f);
        }

        private static void MuzzleBlast(Vector2 muzzle, Vector2 axis)
        {
            if (Collision.WetCollision(muzzle - new Vector2(4f), 8, 8))
            {
                for (int i = 0; i < 10; i++)
                    SoAParticles.SpawnBubble(muzzle, axis.RotatedByRandom(0.6f) * Main.rand.NextFloat(1f, 4f),
                        Main.rand.NextFloat(2f, 5f), new Color(200, 230, 255));
                return;
            }
            SoAImpactFx.Burst(muzzle + axis * 8f, 42f, FlashCore, FlashRim, 7);
            for (int i = 0; i < 4; i++)
                SoAParticles.SpawnPuff(muzzle + axis * 8f, axis.RotatedByRandom(0.5f) * Main.rand.NextFloat(1.5f, 4f),
                    SmokeColor, 2, 0.75f, 32, drag: 0.9f);
            for (int i = 0; i < 9; i++)
                SoAParticles.SpawnStreak(muzzle, axis.RotatedByRandom(0.4f) * Main.rand.NextFloat(4f, 8f), SparkColor,
                    2f, 0.12f, Main.rand.Next(8, 16), 2f);
            Lighting.AddLight(muzzle, 1f, 0.65f, 0.25f);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            Vector2 gfx = new(0f, Owner.gfxOffY);   // сдвиг героя на ступеньках
            Texture2D tex = TextureAssets.Projectile[Type].Value;
            bool flipped = Side == -1;
            Vector2 origin = new(GripPixel.X, flipped ? tex.Height - GripPixel.Y : GripPixel.Y);
            Main.EntitySpriteDraw(tex, (_grip + gfx - Main.screenPosition).Floor(), null, Lighting.GetColor(_grip.ToTileCoordinates()),
                _rotation, origin, 1f, flipped ? SpriteEffects.FlipVertically : SpriteEffects.None, 0);
            return false;
        }
    }
}
