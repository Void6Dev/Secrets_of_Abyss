using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Utils;
using SoADev.Common.Weapons;

namespace SoADev.Content.Projectiles
{
    // Рогатка в руках: передняя рука держит рогульку, задняя оттягивает кожанку с ягодой. Ягода вылетает не в начале
    // использования, а когда резина оттянута; потом резина проскакивает вперёд и дрожит.
    // Видна, только пока стреляют, и ещё ShowTicks: ныряльщик с поднятыми руками не лёг бы по ходу (DivingSuitPlayer).
    // Прицел знает только владелец и пишет его в velocity, начало выстрела все видят по itemAnimation
    public class SlingshotHoldout : ModProjectile
    {
        // Точки спрайта 32x40, рогулька стоит, цель справа
        private const int SpriteHeight = 40;
        private static readonly Vector2 Grip = new(15f, 32f), NearTie = new(5f, 10f), FarTie = new(26f, 11f), Rest = new(15f, 14f);

        private const float Lean = 0.5f, Ahead = 5f;         // рогулька наклонена вперёд: иначе рога закрывают лицо

        private const float DrawShare = 0.45f;               // доля использования до выстрела
        private const int DrawLeast = 5, ShowTicks = 16;
        private const float PullBack = 21f, SnapAhead = 11f, SnapDecay = 3.2f, SnapSpeed = 1.5f;
        private const float RecoilPush = 4f, RecoilDecay = 3f, AimOmega = 0.55f, AimResync = 0.998f;

        private static readonly Color Rubber = new(206, 66, 58), RubberLight = new(244, 128, 96), RubberDark = new(122, 28, 46), Hide = new(112, 62, 48), HideDark = new(52, 24, 34);

        private int _clock = int.MaxValue / 2, _lastAnimation, _drawTicks = DrawLeast;
        private bool _loaded, _seen;
        private float _facing, _facingVelocity;
        private Vector2 _grip, _axis = Vector2.UnitX, _pouch;

        // Заряд: ждёт у владельца, пока резина не оттянута
        private IEntitySource _source;
        private int _type, _damage;
        private float _knockback, _speed;

        private Player Owner => Main.player[Projectile.owner];
        private int Side => Owner.direction * (int)Owner.gravDir;

        public override string Texture => "SoADev/Content/Projectiles/BlackForest/SlingshotHoldout";

        public override void SetStaticDefaults() => ProjectileID.Sets.NoLiquidDistortion[Type] = true;

        public override void SetDefaults()
        {
            Projectile.width = Projectile.height = 12;
            Projectile.penetrate = -1;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.netImportant = true;
            Projectile.timeLeft = 10;
        }

        public override bool? CanDamage() => false;

        public override bool ShouldUpdatePosition() => false;

        internal void Charge(IEntitySource source, int type, int damage, float knockback, float speed)
            => (_source, _type, _damage, _knockback, _speed) = (source, type, damage, knockback, speed);

        public override void AI()
        {
            Player owner = Owner;
            if (!owner.active || owner.dead || owner.HeldItem.ModItem is not Items.Weapons.Slingshot)
            {
                Projectile.Kill();
                return;
            }
            Projectile.timeLeft = 10;
            if (Projectile.owner == Main.myPlayer)
            {
                Vector2 aim = (Main.MouseWorld - owner.MountedCenter).SafeNormalize(Vector2.UnitX * owner.direction);
                if (owner.itemAnimation > 0 && Vector2.Dot(aim, Projectile.velocity.SafeNormalize(Vector2.Zero)) < AimResync)
                    Projectile.netUpdate = true;
                Projectile.velocity = aim;
            }

            bool started = owner.itemAnimation > _lastAnimation;
            _lastAnimation = owner.itemAnimation;
            if (started)
            {
                _clock = 0;
                _loaded = true;
                _drawTicks = Math.Max(DrawLeast, (int)(owner.itemAnimationMax * DrawShare));
            }
            else if (_clock < int.MaxValue / 2)
            {
                _clock++;
            }

            bool shown = _clock < Math.Max(owner.itemAnimationMax, _drawTicks) + ShowTicks;
            if (!shown)
            {
                _seen = _loaded = false;
                Projectile.Center = owner.MountedCenter;
                return;
            }
            owner.heldProj = Projectile.whoAmI;
            Pose(owner);
            _seen = true;
            if (_loaded && _clock >= _drawTicks)
                Release(owner);
        }

        // 0 — висит, 1 — оттянута до предела; после выстрела уходит в минус и дрожит
        private float Pull()
        {
            if (_clock < _drawTicks)
                return SoAEasing.CubicOut((_clock + 1f) / _drawTicks);
            float since = _clock - _drawTicks;
            return -SnapAhead / PullBack * MathF.Exp(-since / SnapDecay) * MathF.Cos(since * SnapSpeed);
        }

        private void Pose(Player owner)
        {
            Vector2 aim = Projectile.velocity.SafeNormalize(Vector2.UnitX * owner.direction);
            if (Math.Abs(aim.X) > 0.05f)
                owner.ChangeDir(aim.X > 0f ? 1 : -1);
            int dir = owner.direction;
            float grav = owner.gravDir, target = WeaponPose.Facing(new Vector2(aim.X, aim.Y * grav), dir);
            if (!_seen)
                (_facing, _facingVelocity) = (target, 0f);
            _facing = WeaponPose.Spring(_facing, ref _facingVelocity, target, AimOmega);
            _axis = new Vector2(MathF.Cos(_facing) * dir, MathF.Sin(_facing) * grav);

            float pull = Pull();
            ArmPose arms = ArmPose.FrontOnly(WeaponPose.ArmToward(_facing));
            Vector2 hand = WeaponPose.FrontHand(owner, arms);
            Vector2 drawn = Point(hand + _axis * Ahead, Rest) - _axis * (Math.Max(pull, 0f) * PullBack);
            Vector2 toPouch = drawn - (owner.MountedCenter + new Vector2(6f * dir, -2f * grav));
            arms.BackOn = true;
            arms.Back = WeaponPose.ArmToward(WeaponPose.Facing(new Vector2(toPouch.X, toPouch.Y * grav), dir));
            arms.BackStretch = toPouch.Length() > 12f ? 1f : toPouch.Length() > 7f ? 0.7f : 0.5f;

            ArmPose now = WeaponPose.Apply(owner, arms, enterTicks: 2);
            // Отдача: рогульку подбрасывает вперёд вслед за ягодой
            float recoil = _loaded ? -pull * 0.35f : MathF.Exp(-(_clock - _drawTicks) / RecoilDecay);
            _grip = WeaponPose.FrontHand(owner, now) + _axis * (Ahead + RecoilPush * recoil);
            _pouch = Point(_grip, Rest) - _axis * (pull * PullBack);
            Projectile.Center = _grip;
            Projectile.rotation = Wood.ToRotation();
            Projectile.direction = Projectile.spriteDirection = dir;
            owner.itemRotation = MathF.Atan2(_axis.Y * dir, _axis.X * dir);
        }

        // Ось дерева: прицел плюс наклон
        private Vector2 Wood => _axis.RotatedBy(Lean * Side);

        private Vector2 Point(Vector2 grip, Vector2 pixel) => HeldProjectiles.PointOnSprite(grip, Wood, Grip, pixel, Side);

        private void Release(Player owner)
        {
            _loaded = false;
            Vector2 muzzle = Point(_grip, Rest);
            if (!Collision.CanHitLine(owner.MountedCenter, 1, 1, muzzle, 1, 1))
                muzzle = owner.MountedCenter;
            if (Projectile.owner == Main.myPlayer && _source != null)
            {
                Vector2 way = (Main.MouseWorld - muzzle).SafeNormalize(_axis);
                // Курсор вплотную — бьём по оси, а не назад
                if (Vector2.Dot(way, _axis) < 0.3f)
                    way = _axis;
                Projectile.NewProjectile(_source, muzzle, way * _speed, _type, _damage, _knockback, Projectile.owner);
                _source = null;
            }
            if (Main.dedServ)
                return;
            SoundEngine.PlaySound(SoundID.Item5 with { Volume = 0.35f, Pitch = 0.45f, PitchVariance = 0.15f }, muzzle);
            for (int i = 0; i < 6; i++)
                BerryJuice.Drop(muzzle, _axis.RotatedByRandom(0.45f) * Main.rand.NextFloat(1.5f, 4.5f), 2f, Main.rand.Next(12, 22));
            SoAParticles.AddLight(muzzle, BerryJuice.Body, 0.45f, 6);
            if (BerryJuice.Wet(muzzle))
                for (int i = 0; i < 3; i++)
                    SoAParticles.SpawnBubble(muzzle, _axis.RotatedByRandom(0.8f) * Main.rand.NextFloat(0.6f, 2f), Main.rand.NextFloat(2f, 4f), BerryJuice.Pale, 40);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            if (!_seen)
                return false;
            SpriteBatch sb = Main.spriteBatch;
            Vector2 step = new(0f, Owner.gfxOffY);
            Color light = Lighting.GetColor(_grip.ToTileCoordinates());
            Texture2D fork = TextureAssets.Projectile[Type].Value;

            DrawBand(sb, Point(_grip, FarTie), step, light, true);
            Main.EntitySpriteDraw(fork, (_grip + step - Main.screenPosition).Floor(), null, light, Projectile.rotation,
                new Vector2(Grip.X, Side == 1 ? Grip.Y : SpriteHeight - Grip.Y), 1f, Side == 1 ? SpriteEffects.None : SpriteEffects.FlipVertically);
            DrawPouch(sb, step, light);
            DrawBand(sb, Point(_grip, NearTie), step, light, false);
            return false;
        }

        // Натянутая резина тоньше и светлее; отпущенная провисает
        private void DrawBand(SpriteBatch sb, Vector2 tie, Vector2 step, Color light, bool far)
        {
            float tension = MathHelper.Clamp(Vector2.Distance(tie, _pouch) / (PullBack + 10f), 0f, 1f);
            Vector2 sag = new(0f, (1f - tension) * 6f * Owner.gravDir);
            Span<Vector2> path = stackalloc Vector2[8];
            CellStroke.Bezier(path, tie, Vector2.Lerp(tie, _pouch, 0.35f) + sag, Vector2.Lerp(tie, _pouch, 0.7f) + sag, _pouch);
            Color body = (far ? RubberDark : Color.Lerp(Rubber, RubberLight, tension * 0.8f)).MultiplyRGB(light);
            Color root = (far ? RubberDark : Rubber).MultiplyRGB(light);
            CellStroke.Draw(sb, path, along => along < 0.18f || tension < 0.45f && !far ? 2 : 1, along => along < 0.18f ? root : body, step);
        }

        private void DrawPouch(SpriteBatch sb, Vector2 step, Color light)
        {
            Vector2 across = _axis.RotatedBy(MathHelper.PiOver2) * 4f, back = -_axis * 3f;
            Span<Vector2> path = stackalloc Vector2[6];
            CellStroke.Bezier(path, _pouch - across, _pouch - across + back * 1.4f, _pouch + across + back * 1.4f, _pouch + across);
            Color hide = Hide.MultiplyRGB(light), dark = HideDark.MultiplyRGB(light);
            CellStroke.Draw(sb, path, _ => 2, along => along < 0.55f ? hide : dark, step);
            if (!_loaded)
                return;
            Main.instance.LoadProjectile(ModContent.ProjectileType<SlingBerry>());
            Texture2D berry = TextureAssets.Projectile[ModContent.ProjectileType<SlingBerry>()].Value;
            Main.EntitySpriteDraw(berry, (_pouch + _axis * 2f + step - Main.screenPosition).Floor(), null, Color.Lerp(light, Color.White, 0.85f), 0f, berry.Size() / 2f, 1f, SpriteEffects.None);
        }
    }
}
