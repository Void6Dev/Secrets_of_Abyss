using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Utilities;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Utils;
using SoADev.Common.Weapons;

namespace SoADev.Content.Projectiles
{
    // Осколочное копьё в руках. Одна кнопка, решает длина нажатия:
    //  — клик: от клинка отлетает осколок и повисает под курсором (ShardedSpearShard);
    //    если осколков в клинке не осталось — вода стягивает их назад;
    //  — зажатие: копьё разворачивается к первому осколку, копит заряд и пускает луч,
    //    который проходит через все осколки (ShardedSpearBeam);
    //  — отпустил струю: осколки возвращаются и собирают клинок.
    // ПКМ зовёт осколки назад в любой момент (ShardedSpear.HoldItem); если копья в руках нет,
    // держатель поднимает его, чтобы поймать их.
    // Между кликами копьё остаётся в руках: держатель сам ловит новые нажатия, поэтому серия
    // бросков не прерывается подъёмом и опусканием.
    public class ShardedSpearHoldout : ModProjectile
    {
        private const int TapTicks = 10;                // дольше — это уже зажатие
        private const int TapGraceTicks = 18;           // чуть передержал клик — всё равно бросок
        private const int MaxCharge = 60;
        private const int LingerTicks = 40;             // сколько копьё ждёт следующего клика
        private const int ManaDrainInterval = 20;
        private const int ManaDrainAmount = 3;
        public const float CatchMode = 1f;              // ai[1]: копьё подняли поймать осколки

        private const int RaiseTicks = 10;
        private const int LowerTicks = 10;
        private const float ChargePullback = 6f;        // на сколько px копьё оттягивается к телу к полному заряду
        private const float ChargeTremble = 0.025f;
        private const float FiringVibration = 0.012f;
        private const float RecoilKick = 0.16f;         // рад: насколько выстрел подбрасывает копьё
        private const float ThrowLunge = 18f;           // px: выпад копья на броске осколка
        private const float ThrowFlick = 0.22f;         // рад: хлёсткое движение кисти на броске
        private const float BackArmSupport = 0.32f;     // вторая рука держит древко чуть ниже
        private const float BackStretch = 0.75f;
        private const float RestArm = 0.4f;             // поворот руки в покое (вниз-вперёд)

        // Лист клинка: столбцы — осколков в клинке, строки — течение воды в трещинах
        private const int FlowFrames = 8;
        private const int FlowFrameTicks = 6;
        private const int FiringFlowFrameTicks = 3;
        private const int VeinFrames = 8;
        private const int GatherDrops = 6;
        private static readonly Vector2 Grip = new(42f, 64f);
        private static readonly float[] TipByShards = { 23f, 34f, 36f, 50f, 51f, 63f, 85f }; // px от кулака
        private const string BladeSheet = "SoADev/Content/Projectiles/ShardedSpear/ShardedSpearHeld";
        private const string VeinSheet = "SoADev/Content/Projectiles/ShardedSpear/ShardedSpearVein";

        private static readonly SoundStyle StartupSound =
            new("SoADev/Assets/Sounds/Weapons/ShardedSpearStartup") { Pitch = 0.2f };

        private int _age;
        private int _held;              // тиков с начала нажатия, 0 — отпущено
        private int _idle;
        private int _charge;
        private int _manaTimer;
        private int _lowerTimer;        // > 0 — копьё опускают
        private bool _paid = true;      // первое нажатие оплатила ваниль при взмахе
        private bool _throwQueued;
        private bool _exhausted;        // мана кончилась — ждём, пока кнопку отпустят
        private int _beam = -1;
        private bool _fired;
        private float _fireFlash;
        private float _throwKick;
        private int _shards = ShardedSpearShard.Count;
        private float _dockFlash;
        private Vector2 _aim;
        private float _sentAim;         // угол, который знают остальные: снаряд рождается с нулём
        private float _armRotation;     // абсолютный поворот передней руки
        private float _lowerFromArm;
        private SlotId _startupSlot;

        private float Power => _charge / (float)MaxCharge;
        private bool Charged => _charge >= MaxCharge;
        private bool Lowering => _lowerTimer > 0;
        private float RaiseProgress => Math.Min(_age / (float)RaiseTicks, 1f);
        private float LowerProgress => Math.Min(_lowerTimer / (float)LowerTicks, 1f);
        private Player Owner => Main.player[Projectile.owner];
        private bool IsMine => Projectile.owner == Main.myPlayer;

        public override string Texture => BladeSheet;

        // ---------- спрашивают осколки и луч ----------

        private static ShardedSpearHoldout Find(Player player)
        {
            int type = ModContent.ProjectileType<ShardedSpearHoldout>();
            foreach (Projectile projectile in Main.ActiveProjectiles)
                if (projectile.type == type && projectile.owner == player.whoAmI)
                    return projectile.ModProjectile as ShardedSpearHoldout;
            return null;
        }

        public static bool IsFiring(Player player) => Find(player) is { Charged: true, Lowering: false };
        public static float ChargeOf(Player player) => Find(player)?.Power ?? 0f;
        public static float AimOf(Player player) => Find(player)?._aim.ToRotation() ?? 0f;

        // Конец того, что осталось от клинка
        public static Vector2 SpearTip(Player player)
            => Find(player) is { } spear ? spear.Along(TipByShards[spear._shards]) : player.MountedCenter;

        // Место осколка в клинке. Копья в руках нет — осколок возвращается в самого героя
        public static Vector2 ShardSlot(Player player, int index)
            => Find(player) is { } spear ? spear.Along(TipByShards[index]) : player.MountedCenter;

        // Осколки позвали, а копьё уже опущено: поднять его, чтобы клинок собрался в руке
        public static void RaiseToCatch(Player player)
        {
            if (player.HeldItem.type != ModContent.ItemType<Items.Weapons.ShardedSpear>() || Find(player) is { Lowering: false })
                return;
            if (Find(player) is { } lowering)
                lowering._lowerTimer = 0;
            else
                Projectile.NewProjectile(player.GetSource_ItemUse(player.HeldItem), player.MountedCenter, Vector2.Zero,
                    ModContent.ProjectileType<ShardedSpearHoldout>(), player.GetWeaponDamage(player.HeldItem),
                    player.GetWeaponKnockback(player.HeldItem), player.whoAmI, 0f, CatchMode);
        }

        private Vector2 Hand => Owner.GetFrontHandPosition(Player.CompositeArmStretchAmount.Full, _armRotation);
        private Vector2 DrawAim => (_armRotation + MathHelper.PiOver2).ToRotationVector2();
        private Vector2 Along(float distance) => Hand + DrawAim * (distance + SpearShift);

        // Сдвиг копья вдоль оси: замах на зарядке, выпад на броске
        private float SpearShift => ThrowLunge * _throwKick
            - (Charged || Lowering ? 0f : ChargePullback * SoAEasing.QuadIn(Power));

        // ---------- жизнь ----------

        public override void SetDefaults()
        {
            Projectile.width = Projectile.height = 30;
            Projectile.friendly = false;
            Projectile.DamageType = DamageClass.Magic;
            Projectile.ignoreWater = true;
            Projectile.tileCollide = false;
            Projectile.timeLeft = 60;
            Projectile.penetrate = -1;
        }

        public override bool ShouldUpdatePosition() => false;

        public override void AI()
        {
            Player player = Owner;
            if (player.dead || !player.active)
            {
                StopFiring();
                Projectile.Kill();
                return;
            }

            if (_age++ == 0 && Projectile.ai[1] == CatchMode)
                _paid = false; // копьё подняли ради возврата: первый бросок ещё не оплачен
            Projectile.timeLeft = 60;
            // Бонусы героя меняются и посреди стрельбы (бустеры туманности, зелья), как у Last Prism
            if (IsMine)
                Projectile.damage = player.GetWeaponDamage(player.HeldItem);
            _fireFlash *= 0.93f;
            _throwKick *= 0.8f;
            _dockFlash *= 0.85f;
            TrackShards(player);

            bool pressed = !player.CCed && !player.noItems && player.controlUseItem
                && !(IsMine && player.mouseInterface && _held == 0);
            _exhausted &= pressed;
            pressed &= !_exhausted;
            UpdateAim(player);

            Projectile.Center = player.MountedCenter;
            Projectile.rotation = _aim.ToRotation();
            player.itemTime = player.itemAnimation = 2;
            player.ChangeDir(_aim.X >= 0f ? 1 : -1);

            if (pressed)
                Press(player);
            else if (_held > 0)
                Release(player);
            else if (ShardedSpearShard.AnyReturning(player))
                _idle = 0; // ждёт, пока клинок соберётся
            else if (!Lowering && ++_idle > LingerTicks)
                StartLowering();

            if (_throwQueued && !ShardedSpearShard.AnyReturning(player))
            {
                _throwQueued = false;
                ThrowShard(player);
            }

            if (Lowering)
            {
                LowerSpear(player);
                return;
            }

            UpdateArms(player);
            if (!Main.dedServ)
            {
                Vector2 tip = SpearTip(player);
                Lighting.AddLight(tip, 0.05f, 0.3f + Power * 0.5f, 0.8f);
                if (_charge > 0)
                    SpawnChargeDust(tip);
            }
            if (Charged)
                UpdateBeam(player);
        }

        // Осколок вернулся — клинок вспыхивает
        private void TrackShards(Player player)
        {
            int inHand = ShardedSpearShard.InHand(player);
            if (inHand > _shards)
                _dockFlash = 1f;
            else if (inHand < _shards && !IsMine)
                _throwKick = 1f; // чужой клиент узнаёт о броске по убывшему осколку
            _shards = inHand;
        }

        // ---------- кнопка ----------

        private void Press(Player player)
        {
            if (Lowering)
            {
                _lowerTimer = 0;
                WeaponPose.Blend(player, WeaponPose.SwapBlendTicks);
            }

            _idle = 0;
            if (_held == 0 && !_paid && IsMine && !player.CheckMana(player.HeldItem, pay: true))
            {
                _exhausted = true;
                StartLowering();
                return;
            }
            _paid = false;
            _held++;
            if (_held <= TapTicks)
                return;

            if (_charge == 0)
                _startupSlot = SoundEngine.PlaySound(StartupSound, player.Center);
            if (_charge < MaxCharge)
                _charge++;

            if (++_manaTimer >= ManaDrainInterval)
            {
                _manaTimer = 0;
                if (IsMine && !player.CheckMana(ManaDrainAmount, pay: true))
                {
                    _exhausted = true;
                    Release(player);
                }
            }
        }

        private void Release(Player player)
        {
            bool tap = _held <= TapGraceTicks;
            bool fired = _fired;
            _held = 0;
            StopFiring();
            if (!IsMine)
                return;

            if (fired)
                ShardedSpearShard.RecallAll(player);
            else if (tap && _shards > 0)
                _throwQueued = true;
            else if (tap)
                ShardedSpearShard.RecallAll(player);
        }

        private void ThrowShard(Player player)
        {
            if (_shards <= 0)
                return;
            Vector2 target = Main.MouseWorld;
            _aim = (target - player.MountedCenter).SafeNormalize(Vector2.UnitX);
            _throwKick = 1f;
            Projectile.netUpdate = true;
            ShardedSpearShard.Throw(player, player.MountedCenter + _aim * TipByShards[_shards], target,
                Projectile.damage, Projectile.knockBack);
            SoundEngine.PlaySound(SoundID.Item28 with { Pitch = 0.35f + 0.08f * (ShardedSpearShard.Count - _shards), Volume = 0.55f }, player.Center);
        }

        // ---------- наведение и руки ----------

        // Курсор читает только владелец и рассылает направление через ai[0]. На зарядке и
        // стрельбе копьё смотрит на первый осколок ломаной, а не на курсор
        private void UpdateAim(Player player)
        {
            if (!IsMine)
            {
                Vector2 synced = Projectile.ai[0].ToRotationVector2();
                _aim = _aim == Vector2.Zero ? synced : Vector2.Lerp(_aim, synced, 0.3f).SafeNormalize(synced);
                return;
            }

            Vector2 goal = Main.MouseWorld;
            if (_charge > 0)
            {
                ShardedSpearShard node = Array.FindLast(ShardedSpearShard.Of(player), shard => shard is { IsNode: true });
                if (node != null)
                    goal = node.Projectile.Center;
            }
            Vector2 target = (goal - player.MountedCenter).SafeNormalize(Vector2.UnitX);
            if (_aim == Vector2.Zero)
                _aim = target;
            // При стрельбе луч доворачивается тяжелее
            Vector2 next = Vector2.Lerp(_aim, target, Charged ? 0.08f : _charge > 0 ? 0.15f : 0.35f).SafeNormalize(target);
            _aim = next;
            Projectile.ai[0] = _aim.ToRotation();
            // Сравниваем с отправленным, а не с прошлым тиком: иначе плавный поворот не доходит
            if (Math.Abs(MathHelper.WrapAngle(Projectile.ai[0] - _sentAim)) > 0.02f)
            {
                _sentAim = Projectile.ai[0];
                Projectile.netUpdate = true;
            }
        }

        // Рука поднимает копьё из покоя к прицелу; дальше держит его с натугой и вибрацией.
        // Вторая рука подхватывает древко чуть ниже
        private void UpdateArms(Player player)
        {
            int dir = player.direction;
            float aimArm = _aim.ToRotation() - MathHelper.PiOver2;
            _armRotation = (RestArm * -dir).AngleLerp(aimArm, SoAEasing.CubicOut(RaiseProgress));
            _armRotation += Charged
                ? Main.rand.NextFloatDirection() * FiringVibration
                : MathF.Sin(_age * 1.7f) * ChargeTremble * Power;
            _armRotation -= ThrowFlick * _throwKick * (1f - _throwKick) * 4f * dir;

            ArmPose shown = WeaponPose.Apply(player, ArmPose.Both(HeldProjectiles.Mirror(_armRotation, dir),
                HeldProjectiles.Mirror(_armRotation + BackArmSupport * dir, dir), 1f, BackStretch));
            _armRotation = WeaponPose.World(player, shown.Front);
        }

        private void StartLowering()
        {
            StopFiring();
            _held = 0;
            _lowerTimer = 1;
            _lowerFromArm = _armRotation;
        }

        // Копьё опускается к покою и тает, потом держатель исчезает. Осколки остаются висеть
        private void LowerSpear(Player player)
        {
            _lowerTimer++;
            _armRotation = _lowerFromArm.AngleLerp(RestArm * -player.direction, SoAEasing.QuadIn(LowerProgress));
            ArmPose shown = WeaponPose.Apply(player, ArmPose.FrontOnly(HeldProjectiles.Mirror(_armRotation, player.direction)));
            _armRotation = WeaponPose.World(player, shown.Front);
            if (_lowerTimer >= LowerTicks)
                Projectile.Kill();
        }

        // ---------- луч ----------

        private void UpdateBeam(Player player)
        {
            if (_fired)
                return;
            _fired = true;
            Fire(player);
        }

        private void Fire(Player player)
        {
            SoundEngine.PlaySound(SoundID.Item21 with { Pitch = -0.3f, Volume = 1.1f }, player.Center);
            SoundEngine.PlaySound(SoundID.Splash with { Pitch = -0.2f }, player.Center);
            _fireFlash = 1f;

            if (IsMine)
            {
                _beam = Projectile.NewProjectile(Projectile.GetSource_FromThis(), player.MountedCenter, Vector2.Zero,
                    ModContent.ProjectileType<ShardedSpearBeam>(), Projectile.damage, Projectile.knockBack, Projectile.owner,
                    0f, _aim.ToRotation());
                // Отдача подбрасывает само наведение: копьё и луч уходят вверх и тяжело
                // возвращаются к цели сглаживанием прицела
                _aim = _aim.RotatedBy(-RecoilKick * player.direction);
                Projectile.ai[0] = _aim.ToRotation();
                Projectile.netUpdate = true;
                ScreenShake.Punch(player.MountedCenter, _aim, 8f, 8f, 20, 1000f, "SoADev:ShardedSpear");
            }

            if (Main.dedServ)
                return;
            Vector2 tip = SpearTip(player);
            for (int i = 0; i < 12; i++)
            {
                Dust burst = Dust.NewDustPerfect(tip, DustID.DungeonWater,
                    (MathHelper.TwoPi * i / 12f).ToRotationVector2() * Main.rand.NextFloat(3f, 8f));
                burst.noGravity = true;
                burst.scale = Main.rand.NextFloat(0.8f, 1.2f);
            }
        }

        private void StopFiring()
        {
            if (_beam >= 0 && _beam < Main.maxProjectiles && Main.projectile[_beam] is { active: true } beam
                && beam.owner == Projectile.owner && beam.ModProjectile is ShardedSpearBeam spearBeam)
                spearBeam.FadeOut();
            _beam = -1;
            _fired = false;
            _charge = 0;
            _manaTimer = 0;
            if (SoundEngine.TryGetActiveSound(_startupSlot, out ActiveSound startup))
                startup.Stop();
        }

        public override void OnKill(int timeLeft) => StopFiring();

        private void SpawnChargeDust(Vector2 tip)
        {
            // Частицы стягиваются к наконечнику, чем ближе к полному заряду — тем плотнее
            if (!Charged && Main.rand.NextFloat() < 0.35f + Power * 0.55f)
            {
                Vector2 offset = Main.rand.NextVector2Unit() * Main.rand.NextFloat(30f, 60f);
                Dust converge = Dust.NewDustPerfect(tip + offset, DustID.DungeonWater);
                converge.velocity = -offset * 0.11f;
                converge.scale = 0.6f + Power * 0.8f;
                converge.noGravity = true;
                converge.noLight = true;
            }
        }

        // ---------- рисунок ----------

        public override bool PreDraw(ref Color lightColor)
        {
            Player player = Owner;
            Texture2D tex = TextureAssets.Projectile[Type].Value;
            Texture2D vein = ModContent.Request<Texture2D>(VeinSheet).Value;

            int flow = _age / (Charged ? FiringFlowFrameTicks : FlowFrameTicks) % FlowFrames;
            Rectangle src = tex.Frame(ShardedSpearShard.Count + 1, FlowFrames, _shards, flow);
            // Свет в жиле древка: заряд, а в покое — сколько осколков на месте
            int veinLevel = (int)MathF.Round(Math.Max(Power, _shards / (float)ShardedSpearShard.Count * 0.5f) * VeinFrames);

            bool flipped = player.direction == -1;
            Vector2 origin = flipped ? new Vector2(Grip.X, src.Height - Grip.Y) : Grip;
            SpriteEffects fx = flipped ? SpriteEffects.FlipVertically : SpriteEffects.None;
            float rotation = DrawAim.ToRotation() + MathHelper.PiOver4 * player.direction;
            float fade = 1f - (Lowering ? LowerProgress : 0f);
            float scale = SoAEasing.BackOut(RaiseProgress) * MathHelper.Lerp(0.7f, 1f, fade);
            Vector2 gfx = new(0f, player.gfxOffY);
            Vector2 drawPos = Hand + DrawAim * SpearShift + gfx - Main.screenPosition;

            Main.EntitySpriteDraw(tex, drawPos, src, lightColor * fade, rotation, origin, scale, fx, 0);
            if (veinLevel > 0)
                Main.EntitySpriteDraw(vein, drawPos, vein.Frame(1, VeinFrames, 0, veinLevel - 1), Color.White * fade, rotation, origin, scale, fx, 0);

            // Свечение клинка на заряде, белая вспышка на выстреле и на вернувшемся осколке
            float pulse = Power * fade * (0.3f + 0.15f * MathF.Sin(Main.GameUpdateCount * 0.45f));
            if (pulse > 0.02f)
                Main.EntitySpriteDraw(tex, drawPos, src, SoAVfx.Additive(new Color(110, 180, 255)) * pulse, rotation, origin, scale, fx, 0);
            float flash = Math.Max(_fireFlash * 0.9f, _dockFlash * 0.45f) * fade;
            if (flash > 0.03f)
                Main.EntitySpriteDraw(SilhouetteCache.Get(tex), drawPos, src, SoAVfx.Additive(Color.White) * flash, rotation, origin, scale, fx, 0);

            if (_charge > 0 && !Lowering)
                DrawGather(SpearTip(player) + gfx);
            return false;
        }

        // Вода, собранная зарядом на конце клинка: мягкое сияние и капли, которые её обегают
        private void DrawGather(Vector2 tip)
        {
            float power = Power;
            SoAVfx.DrawTintedGlow(Main.spriteBatch, tip, new Vector2(30f + 50f * power + 90f * _fireFlash),
                SoAVfx.Additive(new Color(50, 110, 255)) * (0.5f * power + 0.5f * _fireFlash));
            if (Charged)
                return;
            for (int i = 0; i < GatherDrops; i++)
            {
                float angle = _age * 0.16f + MathHelper.TwoPi * i / GatherDrops;
                Vector2 at = tip + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * MathHelper.Lerp(34f, 9f, power);
                at = new Vector2(MathF.Floor(at.X / 2f), MathF.Floor(at.Y / 2f)) * 2f - Main.screenPosition;
                float size = i % 2 == 0 ? 1.5f : 1f; // Quad — 4 px
                Main.EntitySpriteDraw(SoAVfx.Quad, at, null, (i % 2 == 0 ? new Color(99, 155, 255) : new Color(203, 219, 252)) * power,
                    0f, Vector2.Zero, size, SpriteEffects.None, 0);
            }
        }
    }
}
