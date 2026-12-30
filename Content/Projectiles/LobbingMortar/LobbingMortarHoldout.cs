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
using SoADev.Common.Utils;
using SoADev.Common.Weapons;

namespace SoADev.Content.Projectiles.LobbingMortar
{
    // НАВЕСНАЯ МОРТИРА В РУКАХ: снаряд-держатель живёт, пока мортира выбрана, сам рисует её
    // и ведёт обе руки (WeaponPose). Ванильная отрисовка предмета выключена (noUseGraphic).
    //   покой     — передняя рука держит мортиру за рукоять у пояса, задняя подпирает ствол
    //               у обода; ствол смотрит вверх и клонится к курсору (LobbingMortar.BarrelAxis);
    //   выстрел   — ствол отдаёт назад вдоль оси и запрокидывается, рука проседает; из жерла
    //               вспышка, искры и клуб дыма, потом жерло ещё дымит;
    //   заряжание — задняя рука с ядром тянется вверх к жерлу и подбрасывает его: ядро дугой
    //               перелетает через край и опускается в ствол (стук), рука возвращается на ствол.
    //               Укладывается в паузу между выстрелами.
    // Сеть: прицел есть только у владельца — он пишет ось ствола в velocity (сервер разносит).
    // Выстрел все клиенты видят по ванильному itemAnimation владельца
    public class LobbingMortarHoldout : ModProjectile
    {
        public override string Texture => "SoADev/Content/Items/Weapons/LobbingMortar";

        // Точки на спрайте (пиксели, ствол вправо)
        private static readonly Vector2 GripPixel = new(10f, 20f);
        private static readonly Vector2 MuzzlePixel = new(42f, 11f);
        private static readonly Vector2 BandPixel = new(27f, 11f);

        private const float FrontArmFacing = 0.3f;     // рука у пояса: вперёд и чуть вниз
        private const float FrontArmStretch = 0.5f;
        private const float BackArmStretch = 1f;
        private const float AimOmega = 0.3f;           // жёсткость пружины прицела
        private const float AimResync = 0.999f;
        private const float KickPush = 6f;             // отдача вдоль оси, px
        private const float KickTilt = 0.22f;          // запрокидывание ствола, рад
        private const float KickArm = 0.35f;           // рука проседает, рад
        private const float KickDecayTicks = 7f;
        private const float ReachStart = 0.36f;        // доли паузы между выстрелами
        private const float ReachLength = 0.18f;
        private const float TossLength = 0.14f;
        private const float ReturnLength = 0.16f;
        private const float TossSinkShare = 0.3f;      // последняя доля броска: ядро опускается в жерло
        private const float TossHeight = 10f;          // ядро взлетает над жерлом, px
        private const float ShellAboveMuzzle = 10f;
        private const float ShellInBarrel = 6f;
        private const int MinPhaseTicks = 6;
        private const int SmokeTicks = 40;
        private const int ReloadBlendTicks = 5;

        private static readonly Color FlashCore = new(255, 226, 170);
        private static readonly Color FlashRim = new(255, 140, 50);
        private static readonly Color SparkColor = new(255, 196, 110);
        private static readonly Color SmokeColor = new(196, 190, 182);

        private bool _started;
        private float _aimFacing;
        private float _aimVelocity;
        private int _fireClock = -1;
        private int _lastItemAnimation;
        private bool _dropped;
        private bool _shotPending;     // выстрел замечен — вспышку дать в TickEffects, когда известна поза

        // Что нарисовать в этом кадре (считается в AI)
        private Vector2 _grip;
        private float _rotation;
        private int _dir = 1;
        private Vector2 _shellPosition;
        private bool _shellShown;
        private bool _shellBehind;     // опускается в жерло — рисуется под мортирой

        public Vector2 Muzzle { get; private set; }

        private Player Owner => Main.player[Projectile.owner];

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
            if (!owner.active || owner.dead || owner.HeldItem.ModItem is not Items.Weapons.LobbingMortar)
            {
                Projectile.Kill();
                return;
            }
            Projectile.timeLeft = 10;
            owner.heldProj = Projectile.whoAmI;

            if (Projectile.owner == Main.myPlayer)
            {
                Vector2 axis = Items.Weapons.LobbingMortar.BarrelAxis(owner, Main.MouseWorld);
                if (Vector2.Dot(axis, Projectile.velocity.SafeNormalize(Vector2.Zero)) < AimResync)
                    Projectile.netUpdate = true;
                Projectile.velocity = axis;
            }
            Vector2 aim = Projectile.velocity.SafeNormalize(-Vector2.UnitY);
            if (MathF.Abs(aim.X) > 0.05f)
                owner.ChangeDir(aim.X > 0f ? 1 : -1);

            DetectShot(owner);
            float aimFacing = WeaponPose.Facing(aim, owner.direction);
            if (!_started || _dir != owner.direction)
            {
                _aimFacing = aimFacing;
                _aimVelocity = 0f;
                _started = true;
            }
            _aimFacing = WeaponPose.Spring(_aimFacing, ref _aimVelocity, aimFacing, AimOmega);

            ApplyPose(owner);
            TickEffects(owner);
        }

        // Новый выстрел: ванильный itemAnimation вырос (автоповтор тоже)
        private void DetectShot(Player owner)
        {
            if (owner.itemAnimation > _lastItemAnimation)
            {
                _fireClock = 0;
                _dropped = false;
                if (!Main.dedServ)
                    _shotPending = true;
            }
            else if (_fireClock >= 0)
            {
                _fireClock++;
            }
            _lastItemAnimation = owner.itemAnimation;
            if (_fireClock > owner.itemAnimationMax + ReloadBlendTicks)
                _fireClock = -1;
        }

        // ---------- поза ----------

        private void ApplyPose(Player owner)
        {
            int dir = owner.direction;
            int cycle = Math.Max(owner.itemAnimationMax, 1);
            float kick = _fireClock >= 0 ? MathF.Exp(-_fireClock / KickDecayTicks) : 0f;

            // Заряжание: задняя рука уходит со ствола вверх к жерлу с ядром (reach), подбрасывает его —
            // ядро дугой перелетает в жерло и опускается внутрь (toss), рука возвращается на ствол
            float reach = 0f;
            float toss = -1f;
            if (_fireClock >= 0)
            {
                float reachStart = cycle * ReachStart;
                int reachTicks = WeaponPose.PhaseTicks(cycle, ReachLength, MinPhaseTicks);
                int tossTicks = WeaponPose.PhaseTicks(cycle, TossLength, MinPhaseTicks);
                int returnTicks = WeaponPose.PhaseTicks(cycle, ReturnLength, MinPhaseTicks);
                float tossStart = reachStart + reachTicks;
                float dropTick = tossStart + tossTicks;
                float up = SoAEasing.SmoothStep(WeaponPose.Phase(_fireClock, reachStart, reachTicks));
                float down = SoAEasing.SmoothStep(WeaponPose.Phase(_fireClock, tossStart, returnTicks));
                reach = up * (1f - down);
                if (_fireClock >= reachStart && _fireClock < dropTick)
                    toss = WeaponPose.Phase(_fireClock, tossStart, tossTicks);
                if (!_dropped && _fireClock >= dropTick)
                {
                    _dropped = true;
                    OnShellLoaded();
                }
            }

            float barrelFacing = _aimFacing - KickTilt * kick;
            float frontFacing = FrontArmFacing + KickArm * kick;

            ArmPose arms = ArmPose.FrontOnly(WeaponPose.ArmToward(frontFacing), FrontArmStretch);
            // Задняя рука: на обод ствола, на заряжании — к жерлу. Целимся от ванильного плеча
            Vector2 axisWorld = World(barrelFacing, dir).ToRotationVector2();
            Vector2 handGuess = owner.GetFrontHandPosition(WeaponPose.StretchOf(FrontArmStretch),
                WeaponPose.World(owner, WeaponPose.ArmToward(frontFacing)));
            Vector2 band = PointOnSprite(handGuess, axisWorld, BandPixel, dir);
            Vector2 muzzleGuess = PointOnSprite(handGuess, axisWorld, MuzzlePixel, dir) - axisWorld * 4f;
            Vector2 backShoulder = owner.MountedCenter + new Vector2(6f * dir, -2f);
            Vector2 backTarget = Vector2.Lerp(band, muzzleGuess, reach);
            arms.Back = WeaponPose.ArmToward(WeaponPose.Facing(backTarget - backShoulder, dir));
            arms.BackStretch = BackArmStretch;
            arms.BackOn = true;

            ArmPose shown = WeaponPose.Apply(owner, arms);
            Vector2 hand = owner.GetFrontHandPosition(WeaponPose.StretchOf(shown.FrontStretch),
                WeaponPose.World(owner, shown.Front));
            Vector2 backHand = owner.GetBackHandPosition(WeaponPose.StretchOf(shown.BackStretch),
                WeaponPose.World(owner, shown.Back));

            _grip = hand - axisWorld * (KickPush * kick);
            _rotation = axisWorld.ToRotation();
            _dir = dir;
            Muzzle = PointOnSprite(_grip, axisWorld, MuzzlePixel, dir);
            PlaceShell(toss, backHand, axisWorld);
            Projectile.Center = _grip;
            Projectile.rotation = _rotation;
            Projectile.direction = Projectile.spriteDirection = dir;
            // Ванильный itemRotation — как у предметов useStyle 5, для чужого кода
            owner.itemRotation = MathF.Atan2(axisWorld.Y * dir, axisWorld.X * dir);
        }

        // Ядро заряжания: toss < 0 — не видно, 0 — в руке, дальше дугой над жерлом и вниз в ствол
        private void PlaceShell(float toss, Vector2 backHand, Vector2 axis)
        {
            _shellShown = toss >= 0f;
            _shellBehind = false;
            if (!_shellShown)
                return;
            Vector2 above = Muzzle + axis * ShellAboveMuzzle;
            float fly = 1f - TossSinkShare;
            if (toss < fly)
            {
                float t = SoAEasing.QuadOut(toss / fly);
                _shellPosition = Vector2.Lerp(backHand, above, t) - Vector2.UnitY * (MathF.Sin(t * MathHelper.Pi) * TossHeight);
                return;
            }
            float sink = SoAEasing.QuadIn((toss - fly) / TossSinkShare);
            _shellPosition = Vector2.Lerp(above, Muzzle - axis * ShellInBarrel, sink);
            _shellBehind = true;
        }

        private static float World(float facing, int dir) => MathF.Atan2(MathF.Sin(facing), MathF.Cos(facing) * dir);

        private static Vector2 PointOnSprite(Vector2 grip, Vector2 axis, Vector2 pixel, int dir)
            => HeldProjectiles.PointOnSprite(grip, axis, GripPixel, pixel, dir);

        // ---------- эффекты (клиент) ----------

        private void TickEffects(Player owner)
        {
            if (Main.dedServ)
                return;
            Vector2 axis = _rotation.ToRotationVector2();
            if (_shotPending)
            {
                _shotPending = false;
                MuzzleBlast(Muzzle, axis);
            }
            // Жерло ещё дымит после выстрела
            if (_fireClock >= 2 && _fireClock < SmokeTicks && Main.rand.NextBool(3))
            {
                float fade = 1f - _fireClock / (float)SmokeTicks;
                SoAParticles.SpawnPuff(Muzzle + axis * 2f, axis * 0.4f + new Vector2(0f, -0.5f), SmokeColor,
                    2, 0.35f * fade, 26, drag: 0.95f, gravity: -0.02f);
            }
        }

        private static void MuzzleBlast(Vector2 muzzle, Vector2 axis)
        {
            bool wet = Collision.WetCollision(muzzle - new Vector2(4f), 8, 8);
            SoAImpactFx.Burst(muzzle + axis * 4f, 34f, wet ? Color.White : FlashCore, wet ? new Color(120, 200, 255) : FlashRim, 7);
            for (int i = 0; i < 3; i++)
            {
                Vector2 v = axis.RotatedByRandom(0.4f) * Main.rand.NextFloat(1.6f, 3f);
                SoAParticles.SpawnPuff(muzzle + axis * 6f, v, SmokeColor, 2, 0.7f, 28, drag: 0.9f);
            }
            if (wet)
            {
                for (int i = 0; i < 8; i++)
                    SoAParticles.SpawnBubble(muzzle, axis.RotatedByRandom(0.7f) * Main.rand.NextFloat(1f, 3f),
                        Main.rand.NextFloat(2f, 5f), new Color(200, 230, 255));
                return;
            }
            for (int i = 0; i < 6; i++)
                SoAParticles.SpawnStreak(muzzle, axis.RotatedByRandom(0.45f) * Main.rand.NextFloat(3f, 6f), SparkColor,
                    2f, 0.12f, Main.rand.Next(10, 18), 2f);
            Lighting.AddLight(muzzle, 0.9f, 0.6f, 0.25f);
        }

        // Ядро опустилось в жерло: глухой стук и щепоть известковой крошки
        private void OnShellLoaded()
        {
            if (Main.dedServ)
                return;
            SoundEngine.PlaySound(SoundID.Tink with { Pitch = -0.6f, Volume = 0.45f }, Muzzle);
            Vector2 axis = _rotation.ToRotationVector2();
            for (int i = 0; i < 3; i++)
                SoAParticles.SpawnGrain(Muzzle, axis * Main.rand.NextFloat(0.5f, 1.2f) + Main.rand.NextVector2Circular(0.6f, 0.6f),
                    LimeShellProjectile.ChalkColor, 24, 0.2f);
        }

        // ---------- рисование ----------

        public override bool PreDraw(ref Color lightColor)
        {
            if (_shellShown && _shellBehind)
                DrawShell();
            Texture2D tex = TextureAssets.Projectile[Type].Value;
            SpriteEffects fx = _dir == -1 ? SpriteEffects.FlipVertically : SpriteEffects.None;
            Vector2 origin = new(GripPixel.X, _dir == -1 ? tex.Height - GripPixel.Y : GripPixel.Y);
            Color light = Lighting.GetColor(_grip.ToTileCoordinates());
            Main.EntitySpriteDraw(tex, (_grip + new Vector2(0f, Owner.gfxOffY) - Main.screenPosition).Floor(), null, light, _rotation, origin, 1f, fx, 0);
            if (_shellShown && !_shellBehind)
                DrawShell();
            return false;
        }

        private void DrawShell()
        {
            Texture2D shell = TextureAssets.Projectile[ModContent.ProjectileType<LimeShellProjectile>()].Value;
            Color light = Lighting.GetColor(_shellPosition.ToTileCoordinates());
            Main.EntitySpriteDraw(shell, (_shellPosition + new Vector2(0f, Owner.gfxOffY) - Main.screenPosition).Floor(), null, light, 0f,
                shell.Size() / 2f, 1f, SpriteEffects.None, 0);
        }
    }
}
