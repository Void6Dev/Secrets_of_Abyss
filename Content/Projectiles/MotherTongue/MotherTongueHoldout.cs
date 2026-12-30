using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Animation;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Weapons;
using SoADev.Content.NPCs.Enemies;

namespace SoADev.Content.Projectiles.MotherTongue
{
    // Колокол в руке: рукоять вверх, чаша вниз. Напьётся — язык длиннее. Качается от шагов и ударов.
    // ПКМ зажата — рука поднимает его, и кровь тянется со всех врагов вокруг: им больно, владелец лечится
    // (MotherTonguePlayer). ЛКМ — звон, чашу из-под земли поднимает предмет (MotherTongue.Shoot). ai[0] — пьёт
    public class MotherTongueHoldout : ModProjectile
    {
        private const float DrinkPx = 260f;
        private const float DrinkShare = 0.35f;         // урон высасывания от урона предмета, раз в DrinkHitTicks
        private const int DrinkHitTicks = 15;
        private const float FillPerTick = 0.02f, DryPerTick = 0.006f;   // сытость колокола — только длина языка
        private const int CountTicks = 6;
        private const int DropTravel = 18;

        private const float IdleArm = -0.42f, DrinkArm = -0.95f, RaisedArm = -1.3f, StruckArm = -0.6f;
        private const float ArmOmega = 0.2f, StrikeOmega = 0.5f;
        private const float RaiseShare = 0.27f;         // доля удара на подъём руки
        private const float SwingShare = 0.6f;          // до этой доли колокол выброшен вперёд
        // Наклон колокола под рукой: 0 — висит, больше — чашей вперёд
        private const float DrinkTilt = 0.1f, RaisedTilt = -0.6f, StruckTilt = 0.95f;
        private const float SwayStiffness = 0.09f, SwayDamping = 0.1f, SwayPerSpeed = 0.06f, SwayMax = 0.7f;
        private const int RingDrops = 26, RingLife = 24;
        private const float RingSpeed = 7f;
        private const float TollKick = 0.22f;

        // Точки спрайта 34×44: хват на рукояти и середина чаши
        private static readonly Vector2 GripPixel = new(17f, 11f), MouthPixel = new(17f, 33f);
        private const int FrameCount = 4;

        private static readonly SoundStyle Toll = new("SoADev/Assets/Sounds/Weapons/MotherTongueRing") { Volume = 0.7f, PitchVariance = 0.08f, MaxInstances = 3 };
        private static readonly SoundStyle Gulp = new("SoADev/Assets/Sounds/Swamp/LeechGulp", 1, 2) { Volume = 0.4f, PitchVariance = 0.1f, MaxInstances = 3 };

        private int _prey, _age, _lastSwing;
        private float _fill;
        private float _arm = IdleArm, _armVelocity, _tilt, _tiltVelocity;
        private Spring1 _sway;
        private Vector2 _hand;
        private float _rotation;

        private Player Owner => Main.player[Projectile.owner];
        private bool Drinking => Projectile.ai[0] > 0f;
        private Vector2 Mouth => ToWorld(MouthPixel);

        private static Color Spray => Main.rand.NextBool(3) ? DrownedHauler.BloodFoam : DrownedHauler.BloodWater;
        private static float SprayStep => Main.rand.NextBool(3) ? 4f : 2f;

        public override void SetStaticDefaults() => Main.projFrames[Type] = FrameCount;

        public override void SetDefaults()
        {
            Projectile.width = Projectile.height = 20;
            Projectile.friendly = true;
            Projectile.DamageType = DamageClass.Magic;
            Projectile.penetrate = -1;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.netImportant = true;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = DrinkHitTicks;
            Projectile.timeLeft = 10;
        }

        public override bool ShouldUpdatePosition() => false;

        public override bool? CanCutTiles() => false;

        public override bool? CanDamage() => Drinking ? null : false;

        public override bool? Colliding(Rectangle projHitbox, Rectangle targetHitbox) => InReach(targetHitbox);

        private bool InReach(Rectangle box)
        {
            Vector2 from = Owner.MountedCenter;
            return Vector2.Distance(from, box.ClosestPointInRect(from)) < DrinkPx
                && Collision.CanHitLine(Owner.position, Owner.width, Owner.height, box.TopLeft(), box.Width, box.Height);
        }

        public override void AI()
        {
            Player owner = Owner;
            if (!owner.active || owner.dead || owner.HeldItem.ModItem is not Items.Weapons.MotherTongue)
            {
                Projectile.Kill();
                return;
            }
            Projectile.timeLeft = 10;
            owner.heldProj = Projectile.whoAmI;
            _age++;

            if (!Drinking)
                _prey = 0;
            else if (_age % CountTicks == 0)
                CountPrey();
            _fill = MathHelper.Clamp(_fill + (_prey > 0 ? FillPerTick : -DryPerTick), 0f, 1f);
            if (Projectile.owner == Main.myPlayer)
                Command(owner);
            Hold(owner);
            // Замах виден по анимации предмета, поэтому звон слышат и остальные игроки
            if (owner.itemAnimation > _lastSwing)
                Ring();
            _lastSwing = owner.itemAnimation;
            if (Main.dedServ)
                return;
            if (_prey > 0)
                DrawBlood(owner);
            Lighting.AddLight(Mouth, new Vector3(0.32f, 0.06f, 0.05f) * _fill);
        }

        // ---------- владелец ----------

        private void Command(Player owner)
        {
            Projectile.damage = Math.Max(1, (int)(owner.GetWeaponDamage(owner.HeldItem) * DrinkShare));

            bool wants = owner.controlUseTile && !owner.CCed && !owner.noItems && !owner.mouseInterface
                && !owner.tileInteractionHappened && owner.itemAnimation <= 0;
            if (wants == Drinking)
                return;
            Projectile.ai[0] = wants ? 1f : 0f;
            Projectile.netUpdate = true;
        }

        // Выпитое — сколько здоровья враг потерял на самом деле, без лишнего урона сверх остатка
        public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone)
        {
            if (!target.immortal && Owner.GetModPlayer<MotherTonguePlayer>().Drink(damageDone + Math.Min(target.life, 0)))
                SoundEngine.PlaySound(Gulp, Projectile.Center);
        }

        private void CountPrey()
        {
            _prey = 0;
            foreach (NPC npc in Main.ActiveNPCs)
                if (npc.CanBeChasedBy() && InReach(npc.Hitbox))
                    _prey++;
        }

        // ---------- поза ----------

        private void Hold(Player owner)
        {
            float arm = Drinking ? DrinkArm : IdleArm, tilt = Drinking ? DrinkTilt : 0f, omega = ArmOmega;
            if (owner.itemAnimation > 0 && owner.itemAnimationMax > 0)
            {
                // Удар: поднял, махнул чашей вперёд, дальше колокол докачивается сам
                float done = 1f - owner.itemAnimation / (float)owner.itemAnimationMax;
                arm = done < RaiseShare ? RaisedArm : StruckArm;
                tilt = done < RaiseShare ? RaisedTilt : done < SwingShare ? StruckTilt : 0f;
                omega = StrikeOmega;
            }
            _arm = WeaponPose.Spring(_arm, ref _armVelocity, arm, omega);
            _tilt = WeaponPose.Spring(_tilt, ref _tiltVelocity, tilt, omega);
            _sway.Step(MathHelper.Clamp(-owner.velocity.X * owner.direction * SwayPerSpeed, -SwayMax, SwayMax), SwayStiffness, SwayDamping);
            _sway.Limit(SwayMax);

            ArmPose shown = WeaponPose.Apply(owner, ArmPose.FrontOnly(WeaponPose.ArmToward(_arm)));
            _hand = WeaponPose.FrontHand(owner, shown);
            Projectile.direction = Projectile.spriteDirection = owner.direction;
            _rotation = HeldProjectiles.Mirror(-(_tilt + _sway.Value), owner.direction);
            if (owner.gravDir == -1f)
            {
                // Вверх ногами: зеркало по вертикали = зеркало по горизонтали и разворот
                Projectile.direction = Projectile.spriteDirection = -owner.direction;
                _rotation = MathHelper.Pi - _rotation;
            }
            Projectile.Center = _hand;
        }

        private Vector2 ToWorld(Vector2 pixel)
        {
            Vector2 local = pixel - GripPixel;
            local.X *= Projectile.direction;
            return _hand + local.RotatedBy(_rotation);
        }

        // ---------- вид и звук ----------

        private void Ring()
        {
            if (Main.dedServ)
                return;
            SoundEngine.PlaySound(Toll, Projectile.Center);
            _sway.Velocity += TollKick;
            // Звон расходится кольцом капель
            for (int i = 0; i < RingDrops; i++)
            {
                Vector2 way = (MathHelper.TwoPi * i / RingDrops).ToRotationVector2();
                SoAParticles.SpawnBloodDrop(Mouth + way * 14f, way * RingSpeed, i % 3 == 0 ? DrownedHauler.BloodFoam : DrownedHauler.BloodWater,
                    i % 2 == 0 ? 4f : 2f, RingLife, gravity: 0f, drag: 0.93f);
            }
        }

        // Капли летят в чашу со всех, из кого колокол пьёт
        private void DrawBlood(Player owner)
        {
            if (_age % 2 != 0)
                return;
            Vector2 mouth = Mouth;
            foreach (NPC npc in Main.ActiveNPCs)
                if (npc.CanBeChasedBy() && InReach(npc.Hitbox))
                    Pull(Main.rand.NextVector2FromRectangle(npc.Hitbox), mouth, owner.velocity);
        }

        private static void Pull(Vector2 from, Vector2 to, Vector2 carried)
            => SoAParticles.SpawnBloodDrop(from, (to - from) / DropTravel + carried, Spray, SprayStep, DropTravel, gravity: 0f, drag: 1f);

        public override bool PreDraw(ref Color lightColor)
        {
            Texture2D tex = TextureAssets.Projectile[Type].Value;
            int frame = (int)MathF.Round(_fill * (FrameCount - 1));
            Rectangle source = tex.Frame(1, FrameCount, 0, frame);
            bool left = Projectile.direction < 0;
            Vector2 origin = left ? new Vector2(source.Width - GripPixel.X, GripPixel.Y) : GripPixel;
            Main.EntitySpriteDraw(tex, _hand + new Vector2(0f, Owner.gfxOffY) - Main.screenPosition, source,
                Lighting.GetColor(_hand.ToTileCoordinates()), _rotation, origin, 1f, left ? SpriteEffects.FlipHorizontally : SpriteEffects.None);
            return false;
        }
    }
}
