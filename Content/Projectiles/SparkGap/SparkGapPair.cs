using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.Utilities;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Content.Buffs;

namespace SoADev.Content.Projectiles
{
    // Пара медуз-теней Разрядника. Обе медузы и дуга между ними — один снаряд: пара не может
    // распасться, а место миньона у неё одно. Центр снаряда — середина дуги.
    // Повадки — «невод» дикой медузы: встают по бокам от врага, разгораются, жгут его дугой,
    // потом гаснут и отдыхают. Бьёт только горящая дуга, касание медуз безвредно.
    // Дуга медленно поворачивается вокруг цели и задевает тех, кто рядом.
    //
    // Сеть: движение считается у всех, а цель, наклон дуги и смену состояния решает владелец
    // и шлёт netUpdate. ai[0] — состояние, ai[1] — тики в нём, ai[2] — цель (whoAmI + 1, 0 — нет)
    public class SparkGapPair : ModProjectile
    {
        public override string Texture => "SoADev/Content/Projectiles/SparkGap/SparkGapPair";

        private enum PairState
        {
            Follow,    // у хозяина или летит к врагу
            Kindle,    // встали по бокам, свет нарастает
            Burn,      // дуга горит
            Rest       // погасли
        }

        // Лист: 0–3 дрейф, 4–6 заряд, 7 погасшая. Генератор ~/.cache/soa-art/spark_gap/gen.py
        private const int FrameCount = 8;
        private const int DriftFrames = 4;
        private const int ChargeFrame = 4;
        private const int ChargeFrames = 3;
        private const int SpentFrame = 7;
        private const int DriftFrameTicks = 9;
        private const int ChargeFrameTicks = 4;
        private const float BellCenterY = 13f;       // центр купола от верха кадра

        private const int KindleTicks = 24;
        private const int BurnTicks = 90;
        private const int RestTicks = 36;
        private const int HitCooldown = 15;
        private const float ArcHitWidth = 10f;
        private const float BurnTurn = 0.008f;       // поворот дуги за тик, рад

        private const float TargetRange = 700f;      // от хозяина
        private const float KeepRange = 900f;
        private const float MarkedRange = 1200f;     // цель, указанная хлыстом
        private const int RetargetInterval = 8;
        private const float LeashRange = 1500f;      // дальше от хозяина — возвращаются мгновенно

        private const float SideGap = 34f;           // от края цели до медузы
        private const float MinHalf = 44f, MaxHalf = 150f;
        private const float HalfStep = 24f;          // каждая следующая пара встаёт шире
        private const float MaxCarry = 24f;          // телепорт цели — не скорость
        private const float ArriveDistance = 22f;
        private const float ArriveSlack = 0.5f;      // за быстрой целью не угнаться точно: допуск растёт с каждым тиком
        private const float MaxSpeed = 11f;
        private const float CatchUp = 0.14f;
        private const float Steer = 0.16f;

        private const float IdleSide = 34f, IdleSideStep = 20f;
        private const float IdleHeight = 40f, IdleHeightStep = 16f;
        private const float BobAmplitude = 5f;

        // Наклоны дуги к горизонтали, градусы: годится первый, где обе медузы не в стене
        private static readonly float[] AxisTries = { 0f, 60f, -60f, 30f, -30f, 90f };

        private static readonly Color CoreColor = new(235, 255, 245);
        private static readonly Color EdgeColor = new(170, 70, 225);
        private static readonly Color HaloColor = new(180, 80, 230);
        private static readonly Color SparkColor = new(146, 220, 186);
        private const int FlickTicks = 4;

        private static readonly SoundStyle IgniteSound = new("SoADev/Assets/Sounds/Tide/ShadowJellyTether")
        {
            Volume = 0.22f, PitchVariance = 0.15f, MaxInstances = 1,
        };

        private static Asset<Texture2D> _glow;

        private Vector2 _left, _right;               // центры куполов
        private Vector2 _leftVelocity, _rightVelocity;
        private float _axis;
        private int _pairIndex;                      // которая по счёту у хозяина
        private bool _placed;
        private PairState _shownState;

        private PairState State
        {
            get => (PairState)(int)Projectile.ai[0];
            set
            {
                Projectile.ai[0] = (int)value;
                Projectile.ai[1] = 0f;
            }
        }

        private ref float Timer => ref Projectile.ai[1];

        private NPC Target
        {
            get
            {
                int index = (int)Projectile.ai[2] - 1;
                return index >= 0 && index < Main.maxNPCs && Main.npc[index].CanBeChasedBy(Projectile) ? Main.npc[index] : null;
            }
            set => Projectile.ai[2] = value == null ? 0f : value.whoAmI + 1;
        }

        private bool IsOwner => Projectile.owner == Main.myPlayer;

        public override void SetStaticDefaults()
        {
            Main.projFrames[Type] = FrameCount;
            Main.projPet[Type] = true;
            ProjectileID.Sets.MinionTargettingFeature[Type] = true;
            ProjectileID.Sets.MinionSacrificable[Type] = true;
            ProjectileID.Sets.CultistIsResistantTo[Type] = true;
            if (!Main.dedServ)
                _glow = ModContent.Request<Texture2D>(Texture + "_Glow");
        }

        public override void Unload() => _glow = null;

        public override void SetDefaults()
        {
            Projectile.width = 16;
            Projectile.height = 16;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.friendly = true;
            Projectile.minion = true;
            Projectile.DamageType = DamageClass.Summon;
            Projectile.minionSlots = 1f;
            Projectile.penetrate = -1;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = HitCooldown;
            Projectile.netImportant = true;
        }

        public override bool MinionContactDamage() => true;

        public override bool? CanDamage() => State == PairState.Burn ? null : false;

        public override bool? CanCutTiles() => false;

        public override bool? Colliding(Rectangle projHitbox, Rectangle targetHitbox)
        {
            float point = 0f;
            return Collision.CheckAABBvLineCollision(targetHitbox.TopLeft(), targetHitbox.Size(), _left, _right, ArcHitWidth, ref point);
        }

        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.WriteVector2(_left);
            writer.WriteVector2(_right);
            writer.Write(_axis);
            writer.Write(_placed);
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            _left = reader.ReadVector2();
            _right = reader.ReadVector2();
            _axis = reader.ReadSingle();
            _placed = reader.ReadBoolean();
        }

        public override void AI()
        {
            Player owner = Main.player[Projectile.owner];
            if (!CheckActive(owner))
                return;
            if (!_placed)
                Place(Projectile.Center);

            Timer++;
            _pairIndex = PairIndex();
            if (IsOwner)
                Decide(owner);
            Move(owner);
            Projectile.Center = (_left + _right) / 2f;

            if (Main.dedServ)
                return;
            if (State != _shownState)
                OnStateShown(State);
            _shownState = State;
            Glow();
        }

        private bool CheckActive(Player owner)
        {
            if (owner.dead || !owner.active)
            {
                owner.ClearBuff(ModContent.BuffType<SparkGapBuff>());
                return false;
            }
            if (owner.HasBuff(ModContent.BuffType<SparkGapBuff>()))
                Projectile.timeLeft = 2;
            return true;
        }

        // Обе медузы выплёскиваются из одной точки
        private void Place(Vector2 at)
        {
            _placed = true;
            _left = at - new Vector2(10f, 0f);
            _right = at + new Vector2(10f, 0f);
            _leftVelocity = new Vector2(-3f, -1f);
            _rightVelocity = new Vector2(3f, -1f);
            if (Main.dedServ)
                return;
            SoAParticles.SpawnGlow(at, Vector2.Zero, HaloColor * 0.5f, 14f, 76f, 16);
            for (int i = 0; i < 12; i++)
            {
                Vector2 direction = Main.rand.NextVector2Unit();
                SoAParticles.SpawnStreak(at + direction * 8f, direction * Main.rand.NextFloat(1.5f, 4f), i % 3 == 0 ? SparkColor : HaloColor, 2f,
                    gravity: 0f, life: Main.rand.Next(10, 18), lengthPerSpeed: 3f);
            }
        }

        // --- Решения владельца ---

        private void Decide(Player owner)
        {
            if (Vector2.Distance(owner.Center, Projectile.Center) > LeashRange)
            {
                Target = null;
                State = PairState.Follow;
                Place(owner.Center);
                Projectile.netUpdate = true;
                return;
            }

            NPC target = Target;
            bool lost = target == null || owner.Distance(target.Center) > MarkedRange;
            bool justLost = lost && Projectile.ai[2] != 0f;
            if (justLost || State == PairState.Follow && (int)Timer % RetargetInterval == 0)
            {
                NPC found = FindTarget(owner);
                if (found != target || justLost)
                {
                    Target = found;
                    if (State != PairState.Rest)
                        State = PairState.Follow;
                    if (found != null)
                        AimAt(found);
                    target = found;
                    Projectile.netUpdate = true;
                }
            }

            switch (State)
            {
                case PairState.Follow when target != null && Arrived(target):
                    Switch(PairState.Kindle);
                    break;
                case PairState.Kindle when Timer >= KindleTicks:
                    Switch(PairState.Burn);
                    break;
                case PairState.Burn when Timer >= BurnTicks:
                    Switch(PairState.Rest);
                    break;
                case PairState.Rest when Timer >= RestTicks:
                    if (target != null)
                        AimAt(target);
                    Switch(PairState.Follow);
                    break;
            }
        }

        private void Switch(PairState state)
        {
            State = state;
            Projectile.netUpdate = true;
        }

        private bool Arrived(NPC target)
        {
            Vector2 side = SideOf(target);
            float reach = ArriveDistance + Timer * ArriveSlack;
            return Vector2.Distance(_left, target.Center - side) < reach && Vector2.Distance(_right, target.Center + side) < reach;
        }

        private NPC FindTarget(Player owner)
        {
            if (owner.HasMinionAttackTargetNPC)
            {
                NPC marked = Main.npc[owner.MinionAttackTargetNPC];
                if (marked.CanBeChasedBy(Projectile) && owner.Distance(marked.Center) < MarkedRange)
                    return marked;
            }

            NPC current = Target;
            if (current != null && owner.Distance(current.Center) < KeepRange)
                return current;

            NPC best = null;
            float bestDistance = float.MaxValue;
            foreach (NPC npc in Main.ActiveNPCs)
            {
                float distance = Projectile.Distance(npc.Center);
                if (distance >= bestDistance || !npc.CanBeChasedBy(Projectile) || owner.Distance(npc.Center) > TargetRange)
                    continue;
                if (!Collision.CanHitLine(owner.position, owner.width, owner.height, npc.position, npc.width, npc.height)
                    && !Collision.CanHitLine(Projectile.position, Projectile.width, Projectile.height, npc.position, npc.width, npc.height))
                    continue;
                best = npc;
                bestDistance = distance;
            }
            return best;
        }

        // Наклон дуги: у каждой пары свой, чтобы дуги нескольких пар легли звездой, а не друг на друга
        private void AimAt(NPC target)
        {
            _axis = MathHelper.ToRadians(AxisTries[_pairIndex % AxisTries.Length]);
            for (int i = 0; i < AxisTries.Length; i++)
            {
                float angle = MathHelper.ToRadians(AxisTries[(_pairIndex + i) % AxisTries.Length]);
                if (!Fits(target, angle))
                    continue;
                _axis = angle;
                break;
            }

            // Концы меняются местами, если так лететь ближе
            Vector2 chosen = SideOf(target);
            float straight = Vector2.Distance(_left, target.Center - chosen) + Vector2.Distance(_right, target.Center + chosen);
            float crossed = Vector2.Distance(_left, target.Center + chosen) + Vector2.Distance(_right, target.Center - chosen);
            if (crossed < straight)
                _axis += MathHelper.Pi;
        }

        private bool Fits(NPC target, float angle)
        {
            Vector2 side = angle.ToRotationVector2() * HalfLength(target);
            return Free(target, side) && Free(target, -side);
        }

        private static bool Free(NPC target, Vector2 side)
            => !Collision.SolidCollision(target.Center + side - new Vector2(8f), 16, 16)
                && Collision.CanHitLine(target.Center, 1, 1, target.Center + side, 1, 1);

        private float HalfLength(NPC target)
            => MathHelper.Clamp(Math.Max(target.width, target.height) / 2f + SideGap, MinHalf, MaxHalf) + HalfStep * _pairIndex;

        private Vector2 SideOf(NPC target) => _axis.ToRotationVector2() * HalfLength(target);

        private int PairIndex()
        {
            int index = 0;
            foreach (Projectile other in Main.ActiveProjectiles)
            {
                if (other.type == Type && other.owner == Projectile.owner && other.identity < Projectile.identity)
                    index++;
            }
            return index;
        }

        // --- Движение ---

        private void Move(Player owner)
        {
            NPC target = Target;
            Vector2 leftGoal, rightGoal, carrier;
            if (target != null)
            {
                // Поворот останавливается, когда медуза упёрлась в землю или стену
                if (State == PairState.Burn && Fits(target, _axis + BurnTurn))
                    _axis += BurnTurn;
                Vector2 side = SideOf(target);
                leftGoal = target.Center - side;
                rightGoal = target.Center + side;
                carrier = Step(target);
            }
            else
            {
                // Без врага — по обе стороны от головы хозяина, следующие пары шире и выше
                float bob = Main.GameUpdateCount * 0.045f + _pairIndex * 1.7f;
                Vector2 head = owner.MountedCenter - new Vector2(0f, (IdleHeight + IdleHeightStep * _pairIndex) * owner.gravDir);
                float x = IdleSide + IdleSideStep * _pairIndex;
                leftGoal = head + new Vector2(-x, MathF.Sin(bob) * BobAmplitude);
                rightGoal = head + new Vector2(x + 6f, MathF.Sin(bob + 2.1f) * BobAmplitude - 8f);
                carrier = Step(owner);
            }
            Swim(ref _left, ref _leftVelocity, leftGoal, carrier);
            Swim(ref _right, ref _rightVelocity, rightGoal, carrier);
        }

        // Сколько прошёл за тик на деле: в воде это меньше, чем velocity
        private static Vector2 Step(Entity entity)
        {
            Vector2 step = entity.position - entity.oldPosition;
            return step.Length() > MaxCarry ? Vector2.Zero : step;
        }

        // Скорость цели добавлена к поправке: за бегущим врагом медузы не отстают на дугу
        private static void Swim(ref Vector2 at, ref Vector2 velocity, Vector2 goal, Vector2 carrier)
        {
            Vector2 toGoal = goal - at;
            float limit = MaxSpeed + toGoal.Length() * 0.02f;
            Vector2 desired = toGoal * CatchUp;
            if (desired.Length() > limit)
                desired = desired.SafeNormalize(Vector2.Zero) * limit;
            velocity = Vector2.Lerp(velocity, desired + carrier, Steer);
            at += velocity;
        }

        // --- Показ ---

        private void OnStateShown(PairState state)
        {
            if (state == PairState.Burn)
            {
                SoundEngine.PlaySound(IgniteSound, Projectile.Center);
                SoAParticles.SpawnGlint(_left, CoreColor, 14f, 12, () => _left);
                SoAParticles.SpawnGlint(_right, CoreColor, 14f, 12, () => _right);
            }
            else if (_shownState == PairState.Burn)
            {
                for (int i = 0; i < 8; i++)
                {
                    SoAParticles.SpawnStreak(Vector2.Lerp(_left, _right, Main.rand.NextFloat(0.05f, 0.95f)), Main.rand.NextVector2Circular(2.5f, 2.5f),
                        i % 3 == 0 ? CoreColor : HaloColor, 2f, gravity: 0.03f, life: Main.rand.Next(12, 24), lengthPerSpeed: 2.5f);
                }
            }
        }

        private void Glow()
        {
            float strength = State switch
            {
                PairState.Rest => 0.02f,
                PairState.Follow => 0.1f,
                _ => 0.2f,
            };
            Vector3 light = HaloColor.ToVector3() * strength;
            Lighting.AddLight(_left, light);
            Lighting.AddLight(_right, light);
            if (State != PairState.Burn)
                return;
            Lighting.AddLight(Projectile.Center, light * 1.5f);
            if (Main.rand.NextBool(12))
            {
                Dust spark = Dust.NewDustPerfect(Vector2.Lerp(_left, _right, Main.rand.NextFloat()), DustID.Electric, Main.rand.NextVector2Circular(1f, 1f));
                spark.noGravity = true;
                spark.scale = 0.5f;
            }
        }

        public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone)
        {
            if (Main.dedServ)
                return;
            Vector2 at = Vector2.Clamp(Projectile.Center, target.TopLeft, target.BottomRight);
            SoAParticles.SpawnGlint(at, SparkColor, 10f, 9);
            for (int i = 0; i < 4; i++)
                SoAParticles.SpawnStreak(at, Main.rand.NextVector2Unit() * Main.rand.NextFloat(1.5f, 4f), i % 2 == 0 ? SparkColor : HaloColor, 2f, gravity: 0.04f, life: Main.rand.Next(10, 18));
        }

        public override void OnKill(int timeLeft)
        {
            if (Main.dedServ || !_placed)
                return;
            foreach (Vector2 at in new[] { _left, _right })
            {
                SoAParticles.SpawnGlow(at, Vector2.Zero, HaloColor * 0.45f, 50f, 14f, 14);
                for (int i = 0; i < 5; i++)
                    SoAParticles.SpawnStreak(at, Main.rand.NextVector2Unit() * Main.rand.NextFloat(1f, 3f), i % 2 == 0 ? SparkColor : HaloColor, 2f, gravity: 0.03f, life: Main.rand.Next(12, 20));
            }
        }

        public override bool PreDraw(ref Color lightColor)
        {
            DrawArc();
            DrawJelly(_left, _leftVelocity, 0);
            DrawJelly(_right, _rightVelocity, 1);
            return false;
        }

        // Форма дуги перескакивает каждые FlickTicks. Разгорается бледной и через раз пропадает,
        // горит — изредка гаснет на один перескок
        private void DrawArc()
        {
            if (State != PairState.Kindle && State != PairState.Burn)
                return;
            int seed = Projectile.identity * 7919 + (int)Timer / FlickTicks;
            var rand = new UnifiedRandom(seed);
            float opacity = 1f;
            if (State == PairState.Kindle)
            {
                if (rand.NextBool(2))
                    return;
                opacity = 0.3f + 0.4f * Math.Min(1f, Timer / KindleTicks);
            }
            else if (rand.NextBool(8))
                return;
            PixelLightning.Draw(_left, _right, seed, CoreColor * opacity, EdgeColor * opacity);
        }

        private void DrawJelly(Vector2 at, Vector2 velocity, int which)
        {
            Texture2D texture = TextureAssets.Projectile[Type].Value;
            int frameHeight = texture.Height / FrameCount;
            var frame = new Rectangle(0, FrameOf(which) * frameHeight, texture.Width, frameHeight);
            var origin = new Vector2(texture.Width / 2f, BellCenterY);
            Vector2 screen = at - Main.screenPosition;
            float tilt = MathHelper.Clamp(velocity.X * 0.04f, -0.4f, 0.4f);
            Main.EntitySpriteDraw(texture, screen, frame, Lighting.GetColor(at.ToTileCoordinates()), tilt, origin, 1f, SpriteEffects.None);
            Main.EntitySpriteDraw(_glow.Value, screen, frame, SoAVfx.Additive(Color.White) * 0.8f, tilt, origin, 1f, SpriteEffects.None);
        }

        private int FrameOf(int which)
        {
            switch (State)
            {
                case PairState.Kindle:
                    return ChargeFrame + Math.Min(ChargeFrames - 1, (int)Timer * ChargeFrames / KindleTicks);
                case PairState.Burn:
                    return ChargeFrame + 1 + ((int)Timer / ChargeFrameTicks + which) % 2;
                case PairState.Rest:
                    return SpentFrame;
                default:
                    // Вторая медуза пульсирует не в такт первой
                    return (int)((Main.GameUpdateCount + which * 14 + Projectile.identity * 5) / DriftFrameTicks % DriftFrames);
            }
        }
    }
}
