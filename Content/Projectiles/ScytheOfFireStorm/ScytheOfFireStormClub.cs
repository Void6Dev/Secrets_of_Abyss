using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Weapons;
using SoADev.Content.Items.Weapons;

namespace SoADev.Content.Projectiles
{
    // Коса огненной бури в руке. Цикл замах → зарядка → взмах — в ClubProjectile; здесь:
    //  - жар ползёт по лезвию от древка к кончику, за ним поднимаются языки пламени (ScytheFireFx);
    //  - взмах тянет за лезвием огненный серп, после удара он догорает в воздухе;
    //  - на середине взмаха с кончика лезвия срывается то, на что хватило заряда и маны:
    //    без ступени — огненный серп, дальше торнадо всё крупнее;
    //  - лезвие, прошедшее сквозь своё торнадо, подпитывает его и разворачивает к курсору
    public class ScytheOfFireStormClub : ClubProjectile
    {
        // Доля взмаха, на которой лезвие впереди игрока — отсюда и летит заряд
        private const float ReleaseAt = 0.45f;
        private const float FeedLineWidth = 24f;
        private const float CrescentSpeed = 13f;
        private const float CrescentDamageMult = 0.7f;
        private const float MinTornadoSpeed = 4.5f;
        private const float MaxTornadoSpeed = 12f;
        private const float MinTornadoDamageMult = 0.6f;
        private const float MaxTornadoDamageMult = 1.5f;

        // Сверх маны за клик: цена ступени. Не хватает маны — выходит ступень пониже
        private static readonly int[] StageManaCost = { 0, 6, 10, 14 };
        // Заряд торнадо (его размер и сила) по ступени
        private static readonly float[] StageTornadoCharge = { 0f, 0.25f, 0.6f, 1f };

        private static readonly Color Ember = new(150, 35, 10);
        private static readonly Color Flame = new(255, 120, 25);
        private static readonly Color WhiteHot = new(255, 235, 170);
        private static readonly Color AshColor = new(74, 52, 46);

        // Серп взмаха: за сколько тиков собирается хвост и до какой длины
        private const int SweepTicks = 11;
        private const float MaxSweep = 2.5f;
        // Языки на лезвии: длина без заряда, на полном заряде и во взмахе
        private const float IdleReach = 5f;
        private const float ChargeReach = 26f;
        private const float SwingReach = 30f;
        private const float WindTurn = 0.35f;    // как быстро языки ложатся по ветру
        private const float StrainMotion = 5f;   // сдвиг лезвия за тик, который ещё дрожь от натуги, а не ход

        private int _releaseStage;
        private bool _released;
        private readonly HashSet<int> _fedThisSwing = new();
        private Vector2 _wind = -Vector2.UnitY;
        private Vector2 _lastBlade;

        public override string Texture => "SoADev/Content/Items/Weapons/ScytheOfFireStorm";

        // Спрайт 112×112: хват на нижней трети древка, стык лезвия с древком, кончик лезвия
        protected override Vector2 GripPixel => new(36f, 72f);
        protected override Vector2 HeadPixel => new(70f, 14f);
        protected override Vector2 TipPixel => new(108f, 50f);
        protected override float DrawScale => 0.85f;
        protected override float HitWidth => 30f;
        protected override bool SmashesGround => false;
        // Слабее, чем у дубин: крупная дрожь рябит в огне на лезвии
        protected override float StrainShake => 0.01f;

        protected override int WindupTicks => 14;
        protected override int ChargeTicks => 60;
        protected override int ChargeStages => 3;
        protected override int SwingTicks => 16;
        protected override float MinDamageMult => 0.5f;
        protected override float FullDamageMult => 1f;

        protected override Color ChargeColor => HeatColor(Charge);
        // Накал и вспышку ступени рисует свой шейдер: ровная засветка съедала рисунок лезвия
        protected override float RimStrength => 0f;
        protected override float FlashStrength => 0f;
        protected override Color SmashDustColor => AshColor;
        protected override SoundStyle SwingSound => SoundID.Item71 with { Pitch = -0.2f };

        protected override void SafeSetDefaults() => Projectile.DamageType = DamageClass.Magic;

        // Светится только лезвие (и навершие): тёплые пиксели. Древко остаётся под светом мира
        protected override Texture2D GlowMask(Texture2D texture)
            => SilhouetteCache.Get(texture, "ScytheBlade", static c => c.R > 150);

        private static Color HeatColor(float heat)
            => heat < 0.5f
                ? Color.Lerp(Ember, Flame, heat * 2f)
                : Color.Lerp(Flame, WhiteHot, (heat - 0.5f) * 2f);

        // Только на той части лезвия, до которой дошёл жар
        private Vector2 RandomBladePoint()
            => PixelToWorld(Vector2.Lerp(HeadPixel, TipPixel, Main.rand.NextFloat() * MathHelper.Clamp(Charge * 1.5f, 0.1f, 1f)));

        // Земля под ногами; в прыжке её нет — огонь взмаха идёт целиком
        private float FireFloor
            => Collision.SolidCollision(Owner.BottomLeft, Owner.width, 6, true) ? Owner.Bottom.Y : Owner.Bottom.Y + 1000f;

        private float FireSeed => Projectile.identity * 0.137f % 1f;

        #region Зарядка

        protected override void OnChargeTick(Player owner)
        {
            if (Main.dedServ || Charge <= 0f)
                return;

            Vector2 blade = RandomBladePoint();
            Lighting.AddLight(blade, HeatColor(Charge).ToVector3() * (0.4f + 0.8f * Charge));

            // Угли срываются с лезвия и уходят вверх
            if (Main.rand.NextFloat() < 0.08f + 0.27f * Charge)
            {
                var velocity = new Vector2(Main.rand.NextFloat(-0.8f, 0.8f), -Main.rand.NextFloat(1.2f, 2.8f));
                SoAParticles.SpawnEmber(blade, velocity, HeatColor(Charge * 0.7f), Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(26, 44));
            }
        }

        protected override void OnChargeStage(Player owner, int stage)
        {
            if (Main.dedServ)
                return;

            SoundEngine.PlaySound(SoundID.Item20 with { Volume = 0.6f, Pitch = -0.3f + 0.2f * stage }, Projectile.Center);
            for (int i = 0; i < 5 + 4 * stage; i++)
            {
                Dust d = Dust.NewDustPerfect(RandomBladePoint(), DustID.Torch, Main.rand.NextVector2Circular(2.5f, 2.5f) - Vector2.UnitY);
                d.noGravity = true;
                d.scale = 1f + 0.2f * stage;
            }
            for (int i = 0; i < 2 + 2 * stage; i++)
            {
                SoAParticles.SpawnEmber(RandomBladePoint(), Main.rand.NextVector2Circular(3f, 2f) - Vector2.UnitY * 1.5f,
                    HeatColor(0.6f), 4f, Main.rand.Next(30, 50));
            }
        }

        #endregion

        #region Взмах

        protected override void OnSwingStart(Player owner)
        {
            _released = false;
            _fedThisSwing.Clear();
            if (Projectile.owner != Main.myPlayer)
                return;

            // Ступень оплачивается при отпускании; на что не хватило маны — то и выйдет
            _releaseStage = ChargeStage;
            while (_releaseStage > 0 && !owner.CheckMana(owner.HeldItem, StageManaCost[_releaseStage], pay: true))
                _releaseStage--;
        }

        protected override void OnSwingTick(Player owner, float progress)
        {
            SwingEffects(progress);
            if (Projectile.owner != Main.myPlayer)
                return;

            if (!_released && progress >= ReleaseAt)
            {
                _released = true;
                Release(owner);
            }
            FeedTornadoes(owner);
        }

        // На середине взмаха кончик лезвия бывает уже в земле. Вихрь, рождённый в блоке,
        // первым же столкновением принимал его за стену и гас под ногами игрока —
        // поэтому идём от игрока к кончику и берём последнюю точку, где хитбокс вихря свободен
        private static Vector2 ClearSpawnPoint(Vector2 from, Vector2 to)
        {
            const int steps = 8;
            float half = FireTornadoProjectile.PhysicalSize / 2f;
            Vector2 clear = from;
            for (int i = 1; i <= steps; i++)
            {
                Vector2 point = Vector2.Lerp(from, to, i / (float)steps);
                if (Collision.SolidCollision(point - new Vector2(half), FireTornadoProjectile.PhysicalSize,
                        FireTornadoProjectile.PhysicalSize))
                {
                    break;
                }
                clear = point;
            }
            return clear;
        }

        private void SwingEffects(float progress)
        {
            if (Main.dedServ || !TryGetArc(Vector2.Zero, out ScytheArc arc))
                return;

            // Искры срываются по касательной с последних тиков дуги
            float angle = arc.Angle - Main.rand.NextFloat(0.1f, 0.5f);
            Vector2 radial = new(MathF.Sin(angle) * arc.Direction, -MathF.Cos(angle));
            Vector2 tangent = new(-radial.Y * arc.Direction, radial.X * arc.Direction);
            Vector2 at = arc.Center + radial * (arc.Radius - Main.rand.NextFloat(0f, 16f));
            Lighting.AddLight(at, HeatColor(Charge).ToVector3() * (0.5f + 0.7f * Charge));
            if (progress < 0.9f && Main.rand.NextFloat() < 0.35f + 0.65f * Charge)
            {
                Dust d = Dust.NewDustPerfect(at, DustID.Torch, tangent * Main.rand.NextFloat(2f, 5f) + radial);
                d.noGravity = true;
                d.scale = Main.rand.NextFloat(1f, 1.5f);
                SoAParticles.SpawnEmber(at, tangent * Main.rand.NextFloat(3f, 7f) + radial * 1.5f, HeatColor(0.3f + 0.4f * Charge),
                    Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(24, 44));
            }

            if (progress >= 1f)
                ScytheFireFx.Linger(arc);
        }

        protected override void OnClubHit(NPC target)
        {
            for (int i = 0; i < 6 + 8 * Charge; i++)
            {
                Dust d = Dust.NewDustPerfect(target.Center + Main.rand.NextVector2Circular(12f, 12f), DustID.Torch,
                    new Vector2(Direction * Main.rand.NextFloat(1f, 5f), -Main.rand.NextFloat(0f, 3f)));
                d.noGravity = Main.rand.NextBool(3);
                d.scale = Main.rand.NextFloat(1f, 1.6f);
            }
        }

        private void Release(Player owner)
        {
            Vector2 tip = ClearSpawnPoint(owner.MountedCenter, PixelToWorld(TipPixel));
            Vector2 aim = (Main.MouseWorld - owner.MountedCenter).SafeNormalize(Vector2.UnitX * Direction);
            var source = Projectile.GetSource_FromThis();

            if (_releaseStage == 0)
            {
                Projectile.NewProjectile(source, tip, aim * CrescentSpeed, ModContent.ProjectileType<FireCrescentProjectile>(),
                    (int)(Projectile.damage * CrescentDamageMult), Projectile.knockBack * 0.5f, Projectile.owner);
                return;
            }

            KillOldestTornadoIfFull(owner);
            float tornadoCharge = StageTornadoCharge[_releaseStage];
            int index = Projectile.NewProjectile(source, tip, aim * MathHelper.Lerp(MinTornadoSpeed, MaxTornadoSpeed, tornadoCharge),
                ModContent.ProjectileType<FireTornadoProjectile>(),
                (int)(Projectile.damage * MathHelper.Lerp(MinTornadoDamageMult, MaxTornadoDamageMult, tornadoCharge)),
                Projectile.knockBack, Projectile.owner, tornadoCharge);

            // Только что рождённый вихрь тем же взмахом не подпитываем
            if (index < Main.maxProjectiles)
                _fedThisSwing.Add(Main.projectile[index].identity);

            SoundEngine.PlaySound(SoundID.Item74 with { Volume = 0.9f, Pitch = -0.2f }, tip);
            for (int i = 0; i < 10 + 4 * _releaseStage; i++)
            {
                Dust d = Dust.NewDustPerfect(tip, DustID.InfernoFork, aim.RotatedByRandom(0.5f) * Main.rand.NextFloat(2f, 7f));
                d.noGravity = true;
                d.scale = 1f + 0.3f * _releaseStage;
            }
        }

        // Лимит без блокировки косы: новый вихрь гасит самый старый
        private static void KillOldestTornadoIfFull(Player owner)
        {
            int tornadoType = ModContent.ProjectileType<FireTornadoProjectile>();
            if (owner.ownedProjectileCounts[tornadoType] < ScytheOfFireStorm.MaxActiveTornadoes)
                return;

            Projectile oldest = null;
            foreach (Projectile proj in Main.ActiveProjectiles)
            {
                if (proj.owner == owner.whoAmI && proj.type == tornadoType
                    && (oldest == null || proj.timeLeft < oldest.timeLeft))
                {
                    oldest = proj;
                }
            }
            oldest?.Kill();
        }

        private void FeedTornadoes(Player owner)
        {
            Vector2 grip = PixelToWorld(GripPixel);
            Vector2 tip = PixelToWorld(TipPixel);
            int tornadoType = ModContent.ProjectileType<FireTornadoProjectile>();

            foreach (Projectile proj in Main.ActiveProjectiles)
            {
                if (proj.owner != owner.whoAmI || proj.type != tornadoType || _fedThisSwing.Contains(proj.identity)
                    || proj.ModProjectile is not FireTornadoProjectile tornado || !tornado.CanBeFed)
                {
                    continue;
                }

                Rectangle area = tornado.VortexArea;
                float collisionPoint = 0f;
                if (!Collision.CheckAABBvLineCollision(area.TopLeft(), area.Size(), grip, tip, FeedLineWidth, ref collisionPoint))
                    continue;

                _fedThisSwing.Add(proj.identity);
                tornado.Feed(Main.MouseWorld - area.Center.ToVector2());
            }
        }

        #endregion

        #region Огонь

        private bool TryGetArc(Vector2 gfxOffset, out ScytheArc arc)
        {
            arc = default;
            if (!TryGetSwingArc(SweepTicks, out Vector2 shoulder, out Vector2 tip, out float span, fullSize: true))
                return false;
            Vector2 arm = tip - shoulder;
            arc = new ScytheArc
            {
                Center = shoulder + gfxOffset,
                Angle = MathF.Atan2(arm.X * Direction, -arm.Y),
                Span = Math.Min(span, MaxSweep),
                Radius = arm.Length(),
                Charge = Charge,
                Direction = Direction,
                Seed = FireSeed,
                Floor = FireFloor,
            };
            return true;
        }

        protected override void DrawSwingFx(Vector2 gfxOffset, float fade)
        {
            if (!TryGetArc(gfxOffset, out ScytheArc arc))
                return;
            SoAVfx.BeginPixelImmediate(Main.spriteBatch);
            ScytheFireFx.DrawArc(Main.spriteBatch, arc, 0f);
            SoAVfx.EndPixelBatch(Main.spriteBatch, insidePlayer: true);
        }

        private ScytheSprite SpriteAt(in ClubPose pose, Vector2 gfxOffset)
        {
            Texture2D texture = TextureAssets.Projectile[Type].Value;
            return new ScytheSprite
            {
                Texture = texture,
                BladeMask = GlowMask(texture),
                Grip = pose.Grip + gfxOffset,
                Origin = GripPixel,
                BladeFrom = HeadPixel,
                BladeTo = TipPixel,
                Rotation = pose.Rotation,
                Scale = pose.Scale,
                Direction = pose.Direction,
                Floor = FireFloor,
            };
        }

        protected override void DrawUnderWeapon(in ClubPose pose, Vector2 gfxOffset, Color light)
        {
            bool swinging = State == ClubState.Swinging;
            float reach = (swinging ? MathHelper.Lerp(IdleReach, SwingReach, Charge) : MathHelper.Lerp(IdleReach, ChargeReach, Charge))
                + 8f * StageFlash;
            SoAVfx.BeginPixelImmediate(Main.spriteBatch);
            ScytheFireFx.DrawBladeFlames(Main.spriteBatch, SpriteAt(pose, gfxOffset), _wind, reach, swinging ? 1f : Charge, FireSeed);
            SoAVfx.EndPixelBatch(Main.spriteBatch, insidePlayer: true);
        }

        protected override void DrawOverWeapon(in ClubPose pose, Vector2 gfxOffset, Color light)
        {
            SoAVfx.BeginPixelImmediate(Main.spriteBatch);
            ScytheFireFx.DrawBladeHeat(Main.spriteBatch, SpriteAt(pose, gfxOffset), light, Charge, StageFlash);
            SoAVfx.EndPixelBatch(Main.spriteBatch, insidePlayer: true);
        }

        // Огонь тянется вверх, а от быстрого лезвия отстаёт
        public override void PostAI()
        {
            Vector2 blade = PixelToWorld(HeadPixel) - Owner.MountedCenter;
            Vector2 motion = _lastBlade == Vector2.Zero ? Vector2.Zero : blade - _lastBlade;
            _lastBlade = blade;
            // Дрожь заряда ветра не делает: иначе языки каждый тик перекладываются и пламя мигает
            motion -= motion.SafeNormalize(Vector2.Zero) * Math.Min(motion.Length(), StrainMotion);
            Vector2 target = (-Vector2.UnitY * 3f - motion).SafeNormalize(-Vector2.UnitY);
            _wind = Vector2.Lerp(_wind, target, WindTurn).SafeNormalize(target);
        }

        #endregion
    }
}
