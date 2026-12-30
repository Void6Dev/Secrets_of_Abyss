using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Systems;
using SoADev.Common.Utils;
using SoADev.Common.Weapons;

namespace SoADev.Content.Projectiles
{
    // МЕТАЛЛОИСКАТЕЛЬ В РУКАХ: снаряд-держатель живёт, пока прибор выбран.
    //   поиск    — герой водит катушкой над землёй; чем ближе находка (BuriedFindSystem), тем чаще и выше
    //              писк. Экран прибора вспыхивает в такт, цвет — от зелёного к красному;
    //   захват   — катушка над самой находкой: сплошной сигнал. Герой постоял LockTicks — достаёт лопату;
    //   раскопки — Strokes ударов лопатой, после последнего находка вылетает из песка (BuriedFindLoot).
    //              Шаг, прыжок, крюк или другой предмет в руках прерывают работу, копать придётся заново.
    // Писк слышит только владелец. По сети идёт одно состояние: ai[0] — 1, пока герой копает
    public class TreasureDetectorHoldout : ModProjectile
    {
        public override string Texture => "SoADev/Content/Projectiles/TreasureDetector/TreasureDetectorHoldout";

        // ---------- поиск ----------
        private const float RangePx = 30f * 16f;
        private const float LockX = 20f, LockY = 40f;
        private const float SlowBeepTicks = 75f, FastBeepTicks = 7f;
        private const float BeepCurve = 1.5f;
        private const float LowPitch = -0.35f, HighPitch = 0.35f;
        private const int LockTicks = 42;
        private const int RestTicks = 45;               // после ямы прибор молчит: находка уже летит из песка
        private const float StandingSpeed = 0.1f;

        // ---------- раскопки ----------
        private const int DrawShovelTicks = 14;
        private const int Strokes = 4;
        private const int StrokeTicks = 30;
        private const int DigTicks = DrawShovelTicks + Strokes * StrokeTicks;
        private const float PlungeAt = 0.3f;            // доли удара: замах, укол, рычаг, бросок
        private const float PryAt = 0.42f;
        private const float TossAt = 0.62f;
        private const float TossEnd = 0.8f;
        private const float RaisedAxis = 0.75f, PlungedAxis = 0.82f, PriedAxis = 0.35f, TossedAxis = -0.45f;
        private const float RaisedArm = 0.1f, PlungedArm = 0.55f, PriedArm = 0.6f, TossedArm = -0.1f;

        // ---------- поза прибора ----------
        private const float DetectorArm = 0.55f;
        private const float SwayArm = 0.07f, SwayTilt = 0.05f;
        private const float SwaySpeed = 0.05f;
        private const int BlendTicks = 8;

        // Точки спрайтов (пиксели, взгляд вправо)
        private static readonly Vector2 DetectorGrip = new(9f, 13f);
        private static readonly Vector2 CoilPixel = new(36f, 24f);
        private static readonly Rectangle ScreenPixels = new(14, 4, 6, 4);
        private static readonly Vector2 ShovelGrip = new(22f, 10f);
        private static readonly Vector2 ShovelHandle = new(4f, 10f);
        private static readonly Vector2 ShovelTip = new(50f, 10f);

        private static readonly Color FarLight = new(120, 235, 130);
        private static readonly Color MidLight = new(255, 214, 90);
        private static readonly Color NearLight = new(255, 84, 60);
        private static readonly Color SandColor = new(214, 184, 118);
        private static readonly Color GoldGlint = new(255, 226, 130);

        private static readonly SoundStyle Beep = new("SoADev/Assets/Sounds/Detector/Beep") { Volume = 0.55f, MaxInstances = 2 };
        private static readonly SoundStyle Lock = new("SoADev/Assets/Sounds/Detector/Lock") { Volume = 0.6f, MaxInstances = 1 };
        private static readonly SoundStyle Found = new("SoADev/Assets/Sounds/Detector/Find") { Volume = 0.7f, MaxInstances = 2 };

        private static Asset<Texture2D> _shovel;

        private float _beepTimer;
        private int _lockTicks;
        private int _rest;
        private float _signal;          // 0..1, у владельца
        private float _screenFlash;
        private float _sway;
        private int _digTick;
        private bool _wasDigging;
        private BuriedFind _target;

        // Что нарисовать в этом кадре (считается в AI)
        private Vector2 _grip;
        private float _rotation;
        private int _dir = 1;

        private Player Owner => Main.player[Projectile.owner];

        public bool Digging => Projectile.ai[0] == 1f;

        public override void Load()
        {
            if (!Main.dedServ)
                _shovel = ModContent.Request<Texture2D>(Texture + "_Shovel");
        }

        public override void Unload() => _shovel = null;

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

        public override void AI()
        {
            Player owner = Owner;
            if (!owner.active || owner.dead || owner.HeldItem.ModItem is not Items.Tools.TreasureDetector)
            {
                Projectile.Kill();
                return;
            }
            Projectile.timeLeft = 10;
            owner.heldProj = Projectile.whoAmI;
            _dir = owner.direction;

            if (Projectile.owner == Main.myPlayer)
            {
                if (Digging && !CanDig(owner))
                    SetDigging(false);
                else if (!Digging)
                    Search(owner);
            }
            if (Digging != _wasDigging)
            {
                _wasDigging = Digging;
                _digTick = 0;
                WeaponPose.Blend(owner, BlendTicks);
            }

            if (Digging)
                Dig(owner);
            else
                HoldDetector(owner);
            _screenFlash *= 0.86f;
            Projectile.Center = _grip;
            Projectile.direction = Projectile.spriteDirection = _dir;
        }

        // ---------- поиск (только владелец) ----------

        private void Search(Player owner)
        {
            if (_rest > 0)
            {
                _rest--;
                _signal = 0f;
                return;
            }
            Vector2 coil = new(owner.Center.X + CoilReach * owner.direction, owner.Bottom.Y);
            if (!BuriedFindSystem.TryFindNearest(coil, out BuriedFind find, out float distance) || distance > RangePx)
            {
                _signal = 0f;
                _lockTicks = 0;
                _beepTimer = 0f;
                return;
            }

            Vector2 off = find.Surface - coil;
            if (MathF.Abs(off.X) <= LockX && MathF.Abs(off.Y) <= LockY)
            {
                _signal = 1f;
                HoldLock(owner, find);
                return;
            }
            _lockTicks = 0;
            _signal = 1f - distance / RangePx;
            if (--_beepTimer > 0f)
                return;
            _beepTimer = MathHelper.Lerp(FastBeepTicks, SlowBeepTicks, MathF.Pow(1f - _signal, BeepCurve));
            _screenFlash = 1f;
            SoundEngine.PlaySound(Beep with { Pitch = MathHelper.Lerp(LowPitch, HighPitch, _signal) });
        }

        private static float CoilReach => CoilPixel.X - DetectorGrip.X + 8f;

        private void HoldLock(Player owner, BuriedFind find)
        {
            if (_lockTicks == 0)
                SoundEngine.PlaySound(Lock);
            _lockTicks++;
            _beepTimer = FastBeepTicks;
            _screenFlash = 1f;
            // Идёт мимо — сигнал звучит, но лопату герой достаёт, только когда встал
            if (_lockTicks < LockTicks || !CanDig(owner))
                return;
            _target = find;
            SetDigging(true);
        }

        private static bool CanDig(Player owner)
            => !owner.controlLeft && !owner.controlRight && !owner.controlJump && !owner.controlHook
               && owner.velocity.LengthSquared() < StandingSpeed * StandingSpeed
               && !owner.CCed && !owner.mount.Active && !owner.pulley && owner.grappling[0] < 0;

        private void SetDigging(bool on)
        {
            Projectile.ai[0] = on ? 1f : 0f;
            Projectile.netUpdate = true;
            _lockTicks = 0;
        }

        // ---------- прибор ----------

        private void HoldDetector(Player owner)
        {
            // Над находкой катушка замирает, на ходу качается быстрее
            float speed = _signal >= 1f ? 0f : SwaySpeed * (1f + MathF.Min(1f, MathF.Abs(owner.velocity.X) / 4f));
            _sway += speed;
            float sway = MathF.Sin(_sway);
            ArmPose shown = WeaponPose.Apply(owner, ArmPose.FrontOnly(WeaponPose.ArmToward(DetectorArm + sway * SwayArm)));
            _grip = FrontHand(owner, shown);
            _rotation = sway * SwayTilt * _dir;
        }

        private static Vector2 FrontHand(Player owner, in ArmPose shown)
            => owner.GetFrontHandPosition(WeaponPose.StretchOf(shown.FrontStretch), WeaponPose.World(owner, shown.Front));

        // ---------- лопата ----------

        private void Dig(Player owner)
        {
            int tick = _digTick++;
            int work = tick - DrawShovelTicks;
            float stroke = work < 0 ? 0f : work % StrokeTicks / (float)StrokeTicks;
            float axis = StrokeCurve(stroke, RaisedAxis, PlungedAxis, PriedAxis, TossedAxis);
            float arm = StrokeCurve(stroke, RaisedArm, PlungedArm, PriedArm, TossedArm);

            ArmPose pose = ArmPose.FrontOnly(WeaponPose.ArmToward(arm));
            Vector2 axisWorld = new(MathF.Cos(axis) * _dir, MathF.Sin(axis));
            Vector2 handGuess = owner.GetFrontHandPosition(Player.CompositeArmStretchAmount.Full,
                WeaponPose.World(owner, WeaponPose.ArmToward(arm)));
            Vector2 handle = HeldProjectiles.PointOnSprite(handGuess, axisWorld, ShovelGrip, ShovelHandle, _dir);
            Vector2 backShoulder = owner.MountedCenter + new Vector2(6f * _dir, -2f);
            pose.Back = WeaponPose.ArmToward(WeaponPose.Facing(handle - backShoulder, _dir));
            pose.BackStretch = 0.6f;
            pose.BackOn = true;

            _grip = FrontHand(owner, WeaponPose.Apply(owner, pose));
            _rotation = axisWorld.ToRotation();

            if (work >= 0)
            {
                Vector2 tip = HeldProjectiles.PointOnSprite(_grip, axisWorld, ShovelGrip, ShovelTip, _dir);
                int phase = work % StrokeTicks;
                if (phase == (int)(StrokeTicks * PryAt))
                    OnPlunge(owner, tip);
                else if (phase == (int)(StrokeTicks * (TossAt + 0.08f)))
                    OnToss(owner, tip);
            }
            if (_digTick < DigTicks)
                return;
            // Чужие клиенты ждут ai[0] от владельца на последнем кадре
            _digTick = DigTicks - 1;
            if (Projectile.owner == Main.myPlayer)
                Finish(owner);
        }

        // Замах — укол — рычаг — бросок — назад к замаху
        private static float StrokeCurve(float t, float raised, float plunged, float pried, float tossed)
        {
            if (t < PlungeAt)
                return raised;
            if (t < PryAt)
                return MathHelper.Lerp(raised, plunged, SoAEasing.QuadIn((t - PlungeAt) / (PryAt - PlungeAt)));
            if (t < TossAt)
                return MathHelper.Lerp(plunged, pried, SoAEasing.SmoothStep((t - PryAt) / (TossAt - PryAt)));
            if (t < TossEnd)
                return MathHelper.Lerp(pried, tossed, SoAEasing.CubicOut((t - TossAt) / (TossEnd - TossAt)));
            return MathHelper.Lerp(tossed, raised, SoAEasing.SmoothStep((t - TossEnd) / (1f - TossEnd)));
        }

        // Точка на земле под лезвием
        private static Vector2 Ground(Player owner, Vector2 tip) => new(tip.X, owner.Bottom.Y);

        private void OnPlunge(Player owner, Vector2 tip)
        {
            if (Main.dedServ)
                return;
            Vector2 ground = Ground(owner, tip);
            SoundEngine.PlaySound(SoundID.Dig with { Pitch = -0.3f, PitchVariance = 0.15f, Volume = 0.8f }, ground);
            for (int i = 0; i < 5; i++)
                SoAParticles.SpawnGrain(ground, new Vector2(Main.rand.NextFloat(-1.6f, 1.6f), Main.rand.NextFloat(-2.4f, -0.8f)), SandColor);
        }

        // Лопата швыряет песок через плечо: пыль того блока, что под ней
        private void OnToss(Player owner, Vector2 tip)
        {
            if (Main.dedServ)
                return;
            Vector2 ground = Ground(owner, tip);
            Point tile = (ground + new Vector2(0f, 8f)).ToTileCoordinates();
            SoundEngine.PlaySound(SoundID.Item1 with { Pitch = -0.4f, Volume = 0.35f }, tip);
            for (int i = 0; i < 3; i++)
                SoAParticles.SpawnTileChunk(tip, TossVelocity(3.2f, 5.2f), tile.X, tile.Y, SandColor, 60);
            SoAParticles.SpawnPuff(tip, new Vector2(-_dir * 0.8f, -0.6f), SandColor, 2, 0.5f, 26);
            Tile under = Framing.GetTileSafely(tile);
            if (!under.HasTile)
                return;
            for (int i = 0; i < 8; i++)
            {
                int index = WorldGen.KillTile_MakeTileDust(tile.X, tile.Y, under);
                if (index < 0 || index >= Main.maxDust)
                    continue;
                Main.dust[index].position = tip;
                Main.dust[index].velocity = TossVelocity(2f, 5f);
            }
        }

        private Vector2 TossVelocity(float min, float max)
            => new Vector2(-_dir * 0.55f, -1f).RotatedByRandom(0.3f) * Main.rand.NextFloat(min, max);

        private void Finish(Player owner)
        {
            SetDigging(false);
            _rest = RestTicks;
            SoundEngine.PlaySound(Found);
            Vector2 hole = _target.Surface;
            SoAParticles.SpawnPuff(hole - new Vector2(0f, SoAParticles.PuffLift), new Vector2(0f, -0.4f), SandColor, 2, 0.8f, 34);
            for (int i = 0; i < 12; i++)
                SoAParticles.SpawnGrain(hole, new Vector2(Main.rand.NextFloat(-2.2f, 2.2f), Main.rand.NextFloat(-5f, -2f)), SandColor);
            for (int i = 0; i < 4; i++)
                SoAParticles.SpawnGlint(hole + new Vector2(Main.rand.NextFloat(-14f, 14f), Main.rand.NextFloat(-30f, -6f)),
                    GoldGlint, Main.rand.NextFloat(8f, 14f), Main.rand.Next(12, 22));
            BuriedFindSystem.RequestDig(owner, _target);
        }

        // ---------- рисование ----------

        public override bool PreDraw(ref Color lightColor)
        {
            Color light = Lighting.GetColor(_grip.ToTileCoordinates());
            Vector2 at = (_grip + new Vector2(0f, Owner.gfxOffY) - Main.screenPosition).Floor();
            if (Digging)
            {
                Texture2D shovel = _shovel.Value;
                bool left = _dir == -1;
                Vector2 grip = new(ShovelGrip.X, left ? shovel.Height - ShovelGrip.Y : ShovelGrip.Y);
                Main.EntitySpriteDraw(shovel, at, null, light, _rotation, grip, 1f,
                    left ? SpriteEffects.FlipVertically : SpriteEffects.None, 0);
                return false;
            }
            Texture2D tex = TextureAssets.Projectile[Type].Value;
            SpriteEffects flip = _dir == -1 ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
            Vector2 origin = new(_dir == -1 ? tex.Width - DetectorGrip.X : DetectorGrip.X, DetectorGrip.Y);
            Main.EntitySpriteDraw(tex, at, null, light, _rotation, origin, 1f, flip, 0);
            if (_screenFlash > 0.05f)
                DrawScreen(at, tex.Width, origin);
            return false;
        }

        // Экран прибора: кусок спрайта поверх темноты и мягкое пятно света
        private void DrawScreen(Vector2 at, int width, Vector2 origin)
        {
            Color color = _signal < 0.5f
                ? Color.Lerp(FarLight, MidLight, _signal * 2f)
                : Color.Lerp(MidLight, NearLight, _signal * 2f - 1f);
            float left = _dir == -1 ? width - ScreenPixels.Right : ScreenPixels.X;
            Vector2 corner = at + (new Vector2(left, ScreenPixels.Y) - origin).RotatedBy(_rotation);
            Main.EntitySpriteDraw(TextureAssets.MagicPixel.Value, corner, new Rectangle(0, 0, 1, 1), color * _screenFlash,
                _rotation, Vector2.Zero, ScreenPixels.Size(), SpriteEffects.None, 0);
            Texture2D glow = SoAVfx.SoftGlow;
            Main.EntitySpriteDraw(glow, corner + ScreenPixels.Size() / 2f, null, SoAVfx.Additive(color) * (0.45f * _screenFlash),
                0f, glow.Size() / 2f, 34f / glow.Width, SpriteEffects.None, 0);
        }
    }
}
