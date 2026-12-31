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
using SoADev.Common.Systems.BlackForest;
using SoADev.Common.Utils;
using SoADev.Common.Weapons;
using SoADev.Content.Items.Weapons;

namespace SoADev.Content.Projectiles
{
    // Удочка Обманки в руке (FalseBubble): корешок в кулаке, гибкий ус, на конце пузырь. Замах за голову — пузырь надувается,
    // хлёсткий бросок вперёд — срывается и летит на место (FalseBubbleTrap), ус ещё качается. Потом рука опускается.
    // Ус гнётся сам: конец — груз на пружине и отстаёт от руки. Прицел знает только владелец и пишет его в velocity,
    // начало броска все видят по itemAnimation. Пузырь рисует AirBubbles
    public class FalseBubbleRod : ModProjectile, IBubbleDecoy
    {
        // ---------- Бросок ----------
        private const float WindShare = 0.4f, LashShare = 0.16f;
        private const int WindLeast = 8, LashLeast = 4, LowerTicks = 14;
        // Углы для взгляда вправо: 0 — вперёд, вниз — положительный
        private const float RestArm = 1.15f, BackArm = -2.15f, FrontArm = -0.2f, AimShare = 0.4f, FrontMost = 0.7f;
        private const float RestLean = -0.95f, BackLean = -0.2f, FrontLean = -0.3f;     // ус против руки

        // ---------- Ус ----------
        private const float Length = 46f, Droop = 5f, Hook = 13f;
        private const float Stiffness = 0.34f, Damping = 0.66f, Recoil = 7f;
        private const float ShortestShare = 0.6f;
        private static readonly Color Outline = new(0x12, 0x0a, 0x20), Dark = new(0x6b, 0x2c, 0x66), Body = new(0x98, 0x46, 0x7a), Lit = new(0xc8, 0x70, 0x8e), Tip = new(0xf0, 0xa8, 0xa0);
        private static readonly Rectangle Root = new(30, 32, 16, 12);                   // корешок на иконке
        private static readonly Vector2 RootMiddle = new(8f, 6f);
        private const float RootBehind = 7f;                                            // торчит из кулака сзади

        // Доля роста пузыря на усе: с ней он и срывается (FalseBubbleTrap.CastGrowth)
        private const float SmallRadius = 8f, BigRadius = 12f, SwellFrom = 0.3f, SwellTo = 0.75f;

        private int _clock = int.MaxValue / 2, _lastAnimation, _windTicks = WindLeast, _lashTicks = LashLeast;
        private bool _loaded, _seen;
        private float _arm = RestArm, _lean = RestLean, _armFrom, _leanFrom;
        private Vector2 _fist, _axis = Vector2.UnitX, _end, _endVelocity;               // конец уса — от кулака

        // Заряд: ждёт у владельца до конца броска
        private IEntitySource _source;
        private Vector2 _place;
        private int _damage;
        private float _knockback;

        private Player Owner => Main.player[Projectile.owner];

        public override string Texture => "SoADev/Content/Items/Weapons/BlackForest/FalseBubble";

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

        internal void Charge(IEntitySource source, Vector2 place, int damage, float knockback)
            => (_source, _place, _damage, _knockback) = (source, place, damage, knockback);

        // Откуда срывается пузырь
        internal Vector2 BubbleAt => _seen ? _fist + _end + Hang * (_loaded ? Radius : BigRadius) : Owner.MountedCenter;

        #region Поведение

        public override void AI()
        {
            Player owner = Owner;
            if (!owner.active || owner.dead || owner.HeldItem.ModItem is not FalseBubble)
            {
                Projectile.Kill();
                return;
            }
            Projectile.timeLeft = 10;
            bool started = owner.itemAnimation > _lastAnimation;
            _lastAnimation = owner.itemAnimation;
            if (started)
                Start(owner);
            else if (_clock < int.MaxValue / 2)
                _clock++;

            if (_clock >= CastEnd(owner) + LowerTicks)
            {
                _seen = _loaded = false;
                (_arm, _lean) = (RestArm, RestLean);
                Projectile.Center = owner.MountedCenter;
                return;
            }
            owner.heldProj = Projectile.whoAmI;
            Pose(owner);
            if (_clock == _windTicks && !Main.dedServ)
                SoundEngine.PlaySound(SoundID.Item1 with { Pitch = -0.15f }, _fist);
            if (_clock > _windTicks && _clock <= _windTicks + _lashTicks)
                Froth();
            if (_loaded && _clock >= _windTicks + _lashTicks)
                Release();
        }

        private int CastEnd(Player owner) => Math.Max(owner.itemAnimationMax, _windTicks + _lashTicks + 6);

        private void Start(Player owner)
        {
            _clock = 0;
            _loaded = true;
            _windTicks = WeaponPose.PhaseTicks(owner.itemAnimationMax, WindShare, WindLeast);
            _lashTicks = WeaponPose.PhaseTicks(owner.itemAnimationMax, LashShare, LashLeast);
            (_armFrom, _leanFrom) = (_arm, _lean);
            if (Projectile.owner == Main.myPlayer)
            {
                Projectile.velocity = (Main.MouseWorld - owner.MountedCenter).SafeNormalize(Vector2.UnitX * owner.direction);
                Projectile.netUpdate = true;
            }
            if (!Main.dedServ)
                SoundEngine.PlaySound(SoundID.Item85 with { Pitch = 0.25f, Volume = 0.35f }, owner.MountedCenter);
        }

        private void Pose(Player owner)
        {
            Vector2 aim = Projectile.velocity.SafeNormalize(Vector2.UnitX * owner.direction);
            if (_clock < CastEnd(owner) && Math.Abs(aim.X) > 0.05f)
                owner.ChangeDir(aim.X > 0f ? 1 : -1);
            int dir = owner.direction;
            float grav = owner.gravDir;
            float front = Math.Clamp(FrontArm + WeaponPose.Facing(new Vector2(aim.X, aim.Y * grav), dir) * AimShare, -FrontMost, FrontMost);

            if (_clock < _windTicks)
            {
                float t = SoAEasing.SmoothStep((_clock + 1f) / _windTicks);
                (_arm, _lean) = (MathHelper.Lerp(_armFrom, BackArm, t), MathHelper.Lerp(_leanFrom, BackLean, t));
            }
            else if (_clock < CastEnd(owner))
            {
                float t = SoAEasing.QuadOut(WeaponPose.Phase(_clock + 1f, _windTicks, _lashTicks));
                (_arm, _lean) = (MathHelper.Lerp(BackArm, front, t), MathHelper.Lerp(BackLean, FrontLean, t));
            }
            else
            {
                float t = SoAEasing.SmoothStep((_clock - CastEnd(owner) + 1f) / LowerTicks);
                (_arm, _lean) = (MathHelper.Lerp(front, RestArm, t), MathHelper.Lerp(FrontLean, RestLean, t));
            }

            // Замах сам начинается от опущенной руки: второй подъём поверх него не нужен
            ArmPose now = WeaponPose.Apply(owner, ArmPose.FrontOnly(WeaponPose.ArmToward(_arm)), enterTicks: 1);
            float rod = _arm + _lean;
            _axis = new Vector2(MathF.Cos(rod) * dir, MathF.Sin(rod) * grav);
            Vector2 fist = WeaponPose.FrontHand(owner, now);
            Bend(owner, fist, grav);
            _fist = fist;
            _seen = true;
            Projectile.Center = _fist;
            Projectile.direction = Projectile.spriteDirection = dir;
        }

        // Конец уса догоняет своё место с опозданием на движение кулака и проскакивает его
        private void Bend(Player owner, Vector2 fist, float grav)
        {
            Vector2 rest = _axis * (Length * 0.94f) + new Vector2(0f, Droop * grav);
            if (!_seen || Vector2.DistanceSquared(fist, _fist) > Length * Length)
            {
                (_end, _endVelocity) = (rest, Vector2.Zero);
                return;
            }
            _end -= (fist - _fist - owner.velocity) * 0.5f;
            _endVelocity = (_endVelocity + (rest - _end) * Stiffness) * Damping;
            _end += _endVelocity;
            // Ус не тянется и не складывается пополам
            float reach = _end.Length();
            if (reach > Length || reach < Length * ShortestShare)
                _end = _end.SafeNormalize(_axis) * MathHelper.Clamp(reach, Length * ShortestShare, Length);
        }

        private void Froth()
        {
            if (Main.dedServ || !BerryJuice.Wet(_fist + _end))
                return;
            SoAParticles.SpawnBubble(_fist + _end + Main.rand.NextVector2Circular(4f, 4f), _endVelocity * 0.12f, Main.rand.NextFloat(2f, 4f), FalseBubbleTrap.BubbleColor, 34);
        }

        private void Release()
        {
            Vector2 at = BubbleAt;
            _loaded = false;
            _endVelocity -= _axis * Recoil;
            if (Projectile.owner == Main.myPlayer && _source != null)
            {
                FalseBubble.Place(_source, Owner, _place, _damage, _knockback);
                _source = null;
            }
            if (Main.dedServ)
                return;
            SoundEngine.PlaySound(SoundID.Item54 with { Pitch = 0.3f, Volume = 0.45f }, at);
            Vector2 way = Projectile.velocity.SafeNormalize(_axis);
            for (int i = 0; i < 6; i++)
                SoAParticles.SpawnDroplet(at, way.RotatedByRandom(0.7f) * Main.rand.NextFloat(1f, 3.6f), i % 3 == 0 ? Tip : FalseBubbleTrap.BubbleColor, 2f, Main.rand.Next(14, 24), 0.04f, 0.9f);
            SoAParticles.AddLight(at, FalseBubbleTrap.MoteColor, 0.4f, 6);
        }

        #endregion

        #region Рисунок

        private float Swell => WeaponPose.Phase(_clock, _windTicks * SwellFrom, _windTicks * (SwellTo - SwellFrom));
        private float Radius => Swell < 1f ? SmallRadius : BigRadius;

        // Изгиб уса: от кулака по оси, к концу загибается вниз крючком, как у Обманки
        private Vector2 Knee => _axis * (Length * 0.5f);
        private Vector2 Crook => _end - Hang * Hook;
        private Vector2 Hang => (new Vector2(0f, Owner.gravDir * 1.2f) + (_end - Knee).SafeNormalize(_axis) * 0.8f).SafeNormalize(Vector2.UnitY);

        public bool TryGetBubble(out Vector2 center, out float growth, out int pop)
        {
            center = BubbleAt + new Vector2(0f, Owner.gfxOffY);
            growth = Swell < 1f ? 0.1f : FalseBubbleTrap.CastGrowth;
            pop = 0;
            return _seen && _loaded && Swell > 0f;
        }

        public override bool PreDraw(ref Color lightColor)
        {
            if (!_seen)
                return false;
            Vector2 step = new(0f, Owner.gfxOffY);
            Color light = Lighting.GetColor(_fist.ToTileCoordinates());
            Span<Vector2> path = stackalloc Vector2[14];
            CellStroke.Bezier(path, _fist - _axis * RootBehind, _fist + Knee, _fist + Crook, _fist + _end);

            Color outline = Outline.MultiplyRGB(light), dark = Dark.MultiplyRGB(light), body = Body.MultiplyRGB(light), lit = Lit.MultiplyRGB(light), tip = Tip.MultiplyRGB(light);
            CellStroke.Draw(Main.spriteBatch, path, along => Width(along) + 2, _ => outline, step);
            CellStroke.Draw(Main.spriteBatch, path, Width, along => along > 0.9f ? tip : Ring(along) ? dark : body, step);
            CellStroke.Draw(Main.spriteBatch, path, along => Width(along) - 1, along => Ring(along) ? body : lit, step);

            Vector2 root = _fist - _axis * RootBehind + step - RootMiddle;
            root = new Vector2(MathF.Floor(root.X / 2f), MathF.Floor(root.Y / 2f)) * 2f;
            Main.EntitySpriteDraw(TextureAssets.Projectile[Type].Value, root - Main.screenPosition, Root, light, 0f, Vector2.Zero, 1f, SpriteEffects.None);
            return false;
        }

        private static int Width(float along) => along < 0.3f ? 3 : along < 0.85f ? 2 : 1;

        // Тёмные кольца, как на иконке; ближе к концу чаще
        private static bool Ring(float along) => (along * along * 3f + along * 4f) % 1f > 0.72f;

        #endregion
    }
}
