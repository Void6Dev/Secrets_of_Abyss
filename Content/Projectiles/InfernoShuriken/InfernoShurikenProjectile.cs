using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Players;
using SoADev.Common.Utils;
using SoADev.Content.Buffs;
using SoADev.Content.Items.Weapons;

namespace SoADev.Content.Projectiles
{
    public enum ShurikenThrow
    {
        Light,      // отпущен до окна
        Perfect,    // отпущен в окне
        Overheat,   // передержан
    }

    // Инферно-сюрикен. Вид броска задаёт InfernoShurikenHeld:
    //   Light    — дугой; рикошетит между врагами (1–3 прыжка по заряду), от стен отскакивает;
    //   Perfect  — почти прямо; вгрызается в первую цель, пилит её, вырывается со взрывом,
    //              падает и катится по земле огненным колесом, поджигая грунт за собой,
    //              потом летит обратно. Пойманный сбрасывает откат;
    //   Overheat — прямо, пробивает врагов насквозь, у стены взрывается.
    // Первое попадание броска выбивает из врага уголёк (InfernoEmber): раскалённый добела — целый, остальные —
    // половину. Рикошеты, пила, колесо и взрывы того же броска новых не дают.
    // Решения (попадание, вырывание, конец качения, поимка) принимает владелец и рассылает через netUpdate.
    //   ai[0] — ShurikenThrow, ai[1] — доля заряда лёгкого броска
    public class InfernoShurikenProjectile : ModProjectile
    {
        public const string TexturePath = "SoADev/Content/Projectiles/InfernoShuriken/InfernoShurikenProjectile";
        public const string ActiveTexturePath = TexturePath + "_active";
        public override string Texture => TexturePath;

        private enum Phase : byte
        {
            Flying,
            HitStop,    // замер в момент идеального попадания — удар ощущается тяжелее
            Grinding,   // застрял в цели и пилит её
            Rolling,    // огненное колесо по земле
            Returning,
        }

        // ---------- Полёт ----------
        private const float MaxRange = 1500f;
        private const float MaxFallSpeed = 18f;
        private const float LightMaxGravity = 0.35f;
        private const float LightMinGravity = 0.12f;
        private const float PerfectGravity = 0.04f;
        private const int TrailLength = 6;

        // ---------- Лёгкий бросок: рикошеты и отскоки ----------
        private const float RicochetRange = 250f;
        private const float RicochetSpeed = 15f;
        private const float RicochetSteer = 0.25f;
        private const int LightTileBounces = 2;
        private const int PerfectTileBounces = 1;
        private const float BounceDamping = 0.8f;

        // ---------- Идеальный бросок ----------
        private const int HitStopTicks = 3;
        private const int GrindTicks = 30;              // 5 укусов по цели при откате 6
        private const int GrindHitCooldown = 6;
        private const int DefaultHitCooldown = 10;
        private const float EmbedDepth = 0.5f;          // доля полуразмера цели: сюрикен сидит в теле, а не на краю
        private const float ReturnStartSpeed = 8f;
        private const float ReturnMaxSpeed = 26f;
        private const float ReturnAcceleration = 0.4f;
        private const float ReturnSteer = 0.14f;
        private const float CatchDistance = 40f;
        private const int ReturnMaxTicks = 180;
        private const float ReturnGiveUpDistance = 2000f;

        // ---------- Огненное колесо ----------
        private const float RollHopSpeed = 3f;          // подскок при вырывании
        private const float RollSpeed = 6.5f;
        private const float RollAccel = 0.3f;
        private const float RollGravity = 0.4f;
        private const float RollRadius = 14f;           // радиус спрайта: колесо крутится без проскальзывания
        private const int RollTicks = 45;               // тиков качения по земле: ~300 px
        private const int RollAirTicks = 60;            // запас на полёт до земли и падения с уступов
        private const int RollHitCooldown = 12;
        private const float FireSpacing = 14f;          // язык огня через столько пикселей пути по земле
        private const int FireTicks = 90;

        // ---------- Передержка ----------
        private const int OverheatPierce = 5;

        // ---------- Урон: доли урона оружия ----------
        private const float PerfectImpactMult = 1.5f;
        private const float GrindMult = 0.6f;
        private const float RollMult = 0.42f;
        private const float FireMult = 0.21f;
        private const float ReturnMult = 0.6f;
        private const float OverheatMult = 1.2f;
        private const float LightBurstMult = 0.42f;
        private const float OverheatBurstMult = 0.67f;
        private const float PerfectBurstMult = 0.84f;
        private const float LightBurstRadius = 48f;
        private const float OverheatBurstRadius = 64f;
        private const float PerfectBurstRadius = 72f;
        private const int HellFireTicks = 300;

        private static readonly Vector3 TorchLight = new(1f, 0.45f, 0.1f);

        // Синхронизируются через ExtraAI; меняет только владелец (кроме хода времени и отскоков от стен)
        private Phase _phase;
        private int _phaseTimer;
        private int _targetNPC = -1;       // в кого вгрызся / к кому летит рикошетом
        private Vector2 _embedOffset;
        private int _ricochetsLeft;
        private int _tileBounces;
        private int _pierceLeft;
        private int _rollDir = 1;

        // Локальные
        private bool _initialized;
        private Vector2 _spawn;
        private Phase _seenPhase;          // смену фазы отыгрывают эффектами все клиенты
        private float _spin;               // угловая скорость этого тика
        private float _spinDir = 1f;
        private bool _grounded;            // колесо коснулось земли на прошлом тике
        private float _rollDistance;       // путь по земле с последнего языка огня (только у владельца)
        private int _groundTicks;          // сколько колесо уже катится по земле (только у владельца)
        private bool _gaveEmber;           // только у владельца
        private bool _caught;              // только у владельца
        private bool _dropped;             // только у владельца

        private ShurikenThrow Kind => (ShurikenThrow)(int)Projectile.ai[0];
        private float LightCharge => Projectile.ai[1];
        private bool IsOwner => Projectile.owner == Main.myPlayer;
        private Player Owner => Main.player[Projectile.owner];
        private bool Hot => Kind != ShurikenThrow.Light;

        public override void SetStaticDefaults()
        {
            ProjectileID.Sets.TrailCacheLength[Type] = TrailLength;
            ProjectileID.Sets.TrailingMode[Type] = 2;   // позиции и повороты: шлейф копий крутится вместе со спрайтом
        }

        public override void SetDefaults()
        {
            Projectile.width = 26;
            Projectile.height = 26;
            Projectile.friendly = true;
            Projectile.hostile = false;
            Projectile.DamageType = DamageClass.Ranged;
            Projectile.penetrate = -1;
            Projectile.ignoreWater = true;
            Projectile.tileCollide = true;
            Projectile.aiStyle = 0;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = DefaultHitCooldown;
        }

        #region Поведение

        public override void AI()
        {
            if (!_initialized)
                Initialize();

            if (_phase != _seenPhase)
            {
                _seenPhase = _phase;
                if (!Main.dedServ)
                    OnPhaseEntered(_phase);
            }

            _phaseTimer++;
            switch (_phase)
            {
                case Phase.Flying:
                    FlyTick();
                    break;
                case Phase.HitStop:
                    HitStopTick();
                    break;
                case Phase.Grinding:
                    GrindTick();
                    break;
                case Phase.Rolling:
                    RollTick();
                    break;
                case Phase.Returning:
                    ReturnTick();
                    break;
            }

            Projectile.rotation += _spin;

            if (!Main.dedServ)
            {
                EmitParticles();
                Lighting.AddLight(Projectile.Center, TorchLight * (Hot ? 1f : 0.6f));
            }
        }

        private void Initialize()
        {
            _initialized = true;
            _spawn = Projectile.Center;
            _spinDir = Projectile.velocity.X < 0f ? -1f : 1f;
            _ricochetsLeft = Kind == ShurikenThrow.Light ? 1 + (int)(LightCharge * 2.99f) : 0;
            _pierceLeft = Kind == ShurikenThrow.Overheat ? OverheatPierce : 0;

            if (!Main.dedServ)
                OnThrown();
        }

        private void SetPhase(Phase phase)
        {
            _phase = phase;
            _phaseTimer = 0;
            if (IsOwner)
                Projectile.netUpdate = true;
        }

        private void FlyTick()
        {
            Projectile.friendly = true;
            Projectile.tileCollide = true;

            bool homing = Kind == ShurikenThrow.Light && TryGetNPC(_targetNPC, out _);
            float gravity = Kind switch
            {
                ShurikenThrow.Light => homing ? 0f : MathHelper.Lerp(LightMaxGravity, LightMinGravity, LightCharge),
                ShurikenThrow.Perfect => PerfectGravity,
                _ => 0f,
            };
            Projectile.velocity.Y = Math.Min(Projectile.velocity.Y + gravity, MaxFallSpeed);

            // Рикошет доводится к цели: иначе дуга гравитации проносит мимо
            if (homing && TryGetNPC(_targetNPC, out NPC prey))
            {
                Vector2 want = (prey.Center - Projectile.Center).SafeNormalize(Vector2.Zero) * RicochetSpeed;
                Projectile.velocity = Vector2.Lerp(Projectile.velocity, want, RicochetSteer);
            }

            if (Projectile.velocity.X != 0f)
                _spinDir = Math.Sign(Projectile.velocity.X);
            _spin = (Kind == ShurikenThrow.Light ? 0.3f : 0.45f) * _spinDir;

            if (IsOwner && Vector2.DistanceSquared(Projectile.Center, _spawn) > MaxRange * MaxRange)
                Projectile.Kill();
        }

        private void HitStopTick()
        {
            Projectile.friendly = false;
            Projectile.tileCollide = false;
            _spin = 0f;
            StickToTarget();

            if (_phaseTimer >= HitStopTicks)
                SetPhase(Phase.Grinding);
        }

        private void GrindTick()
        {
            Projectile.friendly = true;
            Projectile.tileCollide = false;
            Projectile.localNPCHitCooldown = GrindHitCooldown;
            _spin = 0.7f * _spinDir;
            bool targetAlive = StickToTarget();

            // Цель погибла — владелец вырывает сюрикен сразу, остальные дождутся его решения
            if (IsOwner && (_phaseTimer >= GrindTicks || !targetAlive))
                RipOut();
        }

        // Вырвался со взрывом и спрыгнул на землю колесом — катится туда же, куда летел
        private void RipOut()
        {
            _rollDir = _spinDir < 0f ? -1 : 1;
            Projectile.velocity = new Vector2(_rollDir * 3f, -RollHopSpeed);
            _rollDistance = 0f;
            _groundTicks = 0;
            SetPhase(Phase.Rolling);

            SpawnBurst(PerfectBurstMult, PerfectBurstRadius, 0.3f);
        }

        private const int RollDuration = RollTicks;

        private void RollTick()
        {
            Projectile.friendly = true;
            Projectile.tileCollide = true;
            Projectile.localNPCHitCooldown = RollHitCooldown;

            bool grounded = _grounded;
            _grounded = false;
            Projectile.velocity.Y = Math.Min(Projectile.velocity.Y + RollGravity, MaxFallSpeed);
            if (grounded)
            {
                Projectile.velocity.X = MathHelper.Lerp(Projectile.velocity.X, _rollDir * RollSpeed, RollAccel);
                // Уступ в блок колесо переезжает, а не упирается
                float stepSpeed = 1f, gfxOffY = 0f;
                Collision.StepUp(ref Projectile.position, ref Projectile.velocity, Projectile.width, Projectile.height,
                    ref stepSpeed, ref gfxOffY);
            }
            _spinDir = _rollDir;
            _spin = Projectile.velocity.X / RollRadius;

            if (!IsOwner)
                return;

            if (grounded)
            {
                _groundTicks++;
                _rollDistance += Math.Abs(Projectile.velocity.X);
                while (_rollDistance >= FireSpacing)
                {
                    _rollDistance -= FireSpacing;
                    SpawnGroundFire();
                }
            }
            if (_groundTicks >= RollDuration || _phaseTimer >= RollDuration + RollAirTicks)
                EndRoll();
        }

        private void EndRoll()
        {
            Projectile.velocity = new Vector2(0f, -6f);
            SetPhase(Phase.Returning);
        }

        private void SpawnGroundFire()
        {
            Vector2 at = new(Projectile.Center.X, Projectile.Bottom.Y - 10f);
            Projectile.NewProjectile(Projectile.GetSource_FromThis(), at, Vector2.Zero,
                ModContent.ProjectileType<InfernoGroundFire>(), (int)(Projectile.damage * FireMult), 0f, Projectile.owner,
                FireTicks, Main.rand.Next(4));
        }

        private void ReturnTick()
        {
            Projectile.friendly = true;
            Projectile.tileCollide = false;

            Player owner = Owner;
            float speed = Math.Min(ReturnStartSpeed + _phaseTimer * ReturnAcceleration, ReturnMaxSpeed);
            Vector2 want = (owner.Center - Projectile.Center).SafeNormalize(Vector2.Zero) * speed;
            Projectile.velocity = Vector2.Lerp(Projectile.velocity, want, ReturnSteer);
            _spin = 0.5f * _spinDir;

            if (!IsOwner)
                return;

            float distance = Vector2.Distance(owner.Center, Projectile.Center);
            if (!owner.active || owner.dead || _phaseTimer > ReturnMaxTicks || distance > ReturnGiveUpDistance)
            {
                _dropped = true;
                Projectile.Kill();
                return;
            }
            if (distance < CatchDistance || Projectile.Hitbox.Intersects(owner.Hitbox))
            {
                _caught = true;
                owner.GetModPlayer<InfernoShurikenPlayer>().OnShurikenCaught();
                Projectile.Kill();
            }
        }

        // Держится в теле цели; false — цели больше нет
        private bool StickToTarget()
        {
            Projectile.velocity = Vector2.Zero;
            if (!TryGetNPC(_targetNPC, out NPC npc))
                return false;
            Projectile.Center = npc.Center + _embedOffset;
            return true;
        }

        private static bool TryGetNPC(int whoAmI, out NPC npc)
        {
            npc = whoAmI >= 0 && whoAmI < Main.maxNPCs ? Main.npc[whoAmI] : null;
            return npc != null && npc.active && npc.life > 0;
        }

        public override bool OnTileCollide(Vector2 oldVelocity)
        {
            if (_phase == Phase.Rolling)
            {
                if (Projectile.velocity.Y != oldVelocity.Y && oldVelocity.Y > 0f)
                {
                    _grounded = true;
                    Projectile.velocity.Y = 0f;
                }
                // Стена выше уступа: колесо отскакивает, владелец отзывает его в руку
                if (Projectile.velocity.X != oldVelocity.X && Math.Abs(oldVelocity.X) > 1f)
                {
                    Projectile.velocity.X = -oldVelocity.X * 0.3f;
                    if (!Main.dedServ)
                        SpawnBounceSparks(new Vector2(-_rollDir, -0.5f));
                    if (IsOwner)
                        EndRoll();
                }
                return false;
            }

            if (_phase != Phase.Flying)
                return false;

            int allowed = Kind switch
            {
                ShurikenThrow.Light => LightTileBounces,
                ShurikenThrow.Perfect => PerfectTileBounces,
                _ => 0,
            };
            if (_tileBounces >= allowed)
                return true; // OnKill взорвёт

            if (Projectile.velocity.X != oldVelocity.X)
                Projectile.velocity.X = -oldVelocity.X * BounceDamping;
            if (Projectile.velocity.Y != oldVelocity.Y)
                Projectile.velocity.Y = -oldVelocity.Y * BounceDamping;
            _tileBounces++;
            _targetNPC = -1; // рикошет в стену сбивает наведение

            if (!Main.dedServ)
                SpawnBounceSparks(Projectile.velocity);
            return false;
        }

        public override bool? CanHitNPC(NPC target)
        {
            if (_phase == Phase.HitStop)
                return false;
            if (_phase == Phase.Grinding)
                return target.whoAmI == _targetNPC ? null : false;
            return null;
        }

        public override void ModifyHitNPC(NPC target, ref NPC.HitModifiers modifiers)
        {
            float mult = _phase switch
            {
                Phase.Grinding => GrindMult,
                Phase.Rolling => RollMult,
                Phase.Returning => ReturnMult,
                _ => Kind switch
                {
                    ShurikenThrow.Perfect => PerfectImpactMult,
                    ShurikenThrow.Overheat => OverheatMult,
                    _ => 1f,
                },
            };
            modifiers.SourceDamage *= mult;

            if (_phase == Phase.Grinding)
                modifiers.Knockback *= 0f; // пилит на месте, а не отталкивает
        }

        // Зовётся только у владельца
        public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone)
        {
            target.AddBuff(ModContent.BuffType<HellFireDebuff>(), HellFireTicks);
            if (!_gaveEmber)
                KnockOutEmber(target);

            if (_phase != Phase.Flying)
                return;

            switch (Kind)
            {
                case ShurikenThrow.Perfect:
                    EmbedInto(target);
                    break;
                case ShurikenThrow.Light:
                    RicochetFrom(target);
                    break;
                case ShurikenThrow.Overheat:
                    if (--_pierceLeft <= 0)
                        Projectile.Kill();
                    else
                        Projectile.netUpdate = true;
                    break;
            }
        }

        // На один бар с уже летящими угольками: лишний не вылетает
        private void KnockOutEmber(NPC target)
        {
            if (target.friendly || NPCID.Sets.CountsAsCritter[target.type])
                return;
            _gaveEmber = true;

            int emberType = ModContent.ProjectileType<InfernoEmber>();
            int room = InfernoShurikenPlayer.MaxHalves - Owner.GetModPlayer<InfernoShurikenPlayer>().halves;
            foreach (Projectile p in Main.ActiveProjectiles)
            {
                if (p.type == emberType && p.owner == Projectile.owner)
                    room -= (int)p.ai[0];
            }
            int halves = Math.Min(room, Kind == ShurikenThrow.Perfect ? InfernoShurikenPlayer.HalvesPerEmber : 1);
            if (halves <= 0)
                return;

            Projectile.NewProjectile(Projectile.GetSource_OnHit(target), target.Center,
                new Vector2(Main.rand.NextFloatDirection() * 2f, -4.5f), emberType, 0, 0f, Projectile.owner, halves);
        }

        private void EmbedInto(NPC target)
        {
            _targetNPC = target.whoAmI;
            Vector2 half = target.Size * 0.5f * EmbedDepth;
            _embedOffset = Vector2.Clamp(Projectile.Center - target.Center, -half, half);
            Projectile.velocity = Vector2.Zero;
            SetPhase(Phase.HitStop);
        }

        private void RicochetFrom(NPC target)
        {
            NPC next = _ricochetsLeft > 0
                ? SoACombat.FindClosestNPC(target.Center, RicochetRange, requireLineOfSight: true, excludeWhoAmI: target.whoAmI)
                : null;
            if (next == null)
            {
                Projectile.Kill();
                return;
            }

            _ricochetsLeft--;
            _targetNPC = next.whoAmI;
            Projectile.velocity = (next.Center - Projectile.Center).SafeNormalize(Vector2.UnitX) * RicochetSpeed;
            Projectile.netUpdate = true;
        }

        public override void OnKill(int timeLeft)
        {
            if (!Main.dedServ)
                OnKillVisuals();

            if (!IsOwner)
                return;

            // Идеальный уже взорвался при вырывании
            if (_caught || _dropped || _phase == Phase.Returning || _phase == Phase.Rolling)
                return;

            switch (Kind)
            {
                case ShurikenThrow.Light:
                    SpawnBurst(LightBurstMult, LightBurstRadius, 0.05f);
                    break;
                case ShurikenThrow.Overheat:
                    SpawnBurst(OverheatBurstMult, OverheatBurstRadius, 0.2f);
                    break;
                default:
                    SpawnBurst(PerfectBurstMult, PerfectBurstRadius, 0.3f);
                    break;
            }
        }

        private void SpawnBurst(float damageMult, float radius, float intensity)
        {
            Projectile.NewProjectile(Projectile.GetSource_FromThis(), Projectile.Center, Vector2.Zero,
                ModContent.ProjectileType<InfernoShurikenBurst>(), (int)(Projectile.damage * damageMult),
                Projectile.knockBack, Projectile.owner, radius, intensity);
        }

        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.Write((byte)_phase);
            writer.Write((short)_phaseTimer);
            writer.Write((short)_targetNPC);
            writer.WriteVector2(_embedOffset);
            writer.Write((byte)_ricochetsLeft);
            writer.Write((byte)_tileBounces);
            writer.Write((byte)_pierceLeft);
            writer.Write((sbyte)_rollDir);
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            _phase = (Phase)reader.ReadByte();
            _phaseTimer = reader.ReadInt16();
            _targetNPC = reader.ReadInt16();
            _embedOffset = reader.ReadVector2();
            _ricochetsLeft = reader.ReadByte();
            _tileBounces = reader.ReadByte();
            _pierceLeft = reader.ReadByte();
            _rollDir = reader.ReadSByte();
        }

        #endregion

        #region Эффекты

        // Пыль факела — та же, что у ванильного огненного оружия (Огнеранг, огненные стрелы)
        private static Dust Torch(Vector2 at, Vector2 velocity, float scale, bool gravity = false)
        {
            Dust d = Dust.NewDustPerfect(at, DustID.Torch, velocity, 100, default, scale);
            d.noGravity = !gravity;
            return d;
        }

        private void OnThrown()
        {
            Vector2 dir = Projectile.velocity.SafeNormalize(Vector2.UnitX);
            int count = Hot ? 12 : 6;
            for (int i = 0; i < count; i++)
                Torch(Projectile.Center, dir.RotatedByRandom(0.5f) * Main.rand.NextFloat(2f, 6f), Main.rand.NextFloat(1.2f, 2f));

            SoundStyle sound = Kind switch
            {
                ShurikenThrow.Perfect => SoundID.Item73,
                ShurikenThrow.Overheat => SoundID.Item20 with { Pitch = -0.2f },
                _ => SoundID.Item1,
            };
            SoundEngine.PlaySound(sound, Projectile.Center);
        }

        private void OnPhaseEntered(Phase phase)
        {
            Vector2 at = Projectile.Center;
            switch (phase)
            {
                case Phase.HitStop:
                    for (int i = 0; i < 20; i++)
                    {
                        Torch(at, Main.rand.NextVector2Unit() * Main.rand.NextFloat(3f, 8f), Main.rand.NextFloat(1.4f, 2.4f),
                            gravity: Main.rand.NextBool(3));
                    }
                    SoundEngine.PlaySound(SoundID.Tink with { Pitch = -0.5f, Volume = 1f }, at);
                    SoundEngine.PlaySound(SoundID.Item74 with { Pitch = 0.4f, Volume = 0.5f }, at);
                    if (IsOwner)
                        ScreenShake.Punch(at, Main.rand.NextVector2Unit(), 2.5f, 10f, 8, 600f, "SoADev:ShurikenBite");
                    break;

                case Phase.Grinding:
                    SoundEngine.PlaySound(SoundID.Item22 with { Volume = 0.6f, Pitch = 0.3f }, at);
                    break;

                case Phase.Rolling:
                    SoundEngine.PlaySound(SoundID.Item20 with { Volume = 0.7f, Pitch = -0.3f }, at);
                    break;

                case Phase.Returning:
                    SoundEngine.PlaySound(SoundID.Item1 with { Pitch = 0.5f }, at);
                    break;
            }
        }

        private void EmitParticles()
        {
            Vector2 at = Projectile.Center;
            switch (_phase)
            {
                case Phase.HitStop:
                    return;

                case Phase.Grinding:
                    // Пила: искры летят по касательной к вращению и падают
                    for (int i = 0; i < 2; i++)
                    {
                        Vector2 rim = Main.rand.NextVector2Unit();
                        Vector2 tangent = rim.RotatedBy(MathHelper.PiOver2 * _spinDir);
                        Torch(at + rim * 12f, tangent * Main.rand.NextFloat(3f, 7f) - Vector2.UnitY, Main.rand.NextFloat(1f, 1.6f),
                            gravity: true);
                    }
                    return;

                case Phase.Rolling:
                    // Колесо горит: огонь срывается назад и вверх, у земли — искры из-под обода
                    if (Main.rand.NextBool(2))
                        Torch(at + Main.rand.NextVector2Circular(10f, 10f), new Vector2(-_rollDir * 1.5f, -1.5f), Main.rand.NextFloat(1.6f, 2.4f));
                    if (Math.Abs(Projectile.velocity.X) > 2f && Main.rand.NextBool(2))
                    {
                        Torch(Projectile.Bottom, new Vector2(-_rollDir * Main.rand.NextFloat(2f, 4f), -Main.rand.NextFloat(1f, 3f)),
                            Main.rand.NextFloat(0.9f, 1.3f), gravity: true);
                    }
                    return;
            }

            if (Hot || Main.rand.NextBool(2))
            {
                Dust d = Torch(at + Main.rand.NextVector2Circular(8f, 8f), Projectile.velocity * 0.2f, Main.rand.NextFloat(1.2f, 1.8f));
                d.velocity *= 0.5f;
            }
            if (Kind == ShurikenThrow.Overheat && Main.rand.NextBool(4))
                Dust.NewDustPerfect(at, DustID.Smoke, -Projectile.velocity * 0.05f, 120, default, 1.3f);
        }

        // Веер огня по отражённому направлению
        private void SpawnBounceSparks(Vector2 reflected)
        {
            Vector2 dir = reflected.SafeNormalize(-Vector2.UnitY);
            for (int i = 0; i < 10; i++)
                Torch(Projectile.Center, dir.RotatedByRandom(0.6f) * Main.rand.NextFloat(2f, 6f), Main.rand.NextFloat(1f, 1.6f), gravity: true);
            SoundEngine.PlaySound(SoundID.Tink, Projectile.Center);
        }

        private void OnKillVisuals()
        {
            if (_phase != Phase.Returning)
                return; // взрыв рисует InfernoShurikenBurst

            Vector2 at = Projectile.Center;
            bool caught = _caught || Vector2.Distance(Owner.Center, at) < CatchDistance * 2f;
            if (caught)
            {
                for (int i = 0; i < 8; i++)
                    Torch(at, Main.rand.NextVector2Unit() * Main.rand.NextFloat(1.5f, 3.5f), 1.4f);
                SoundEngine.PlaySound(SoundID.Grab with { Pitch = 0.2f }, at);
                SoundEngine.PlaySound(SoundID.Item29 with { Volume = 0.4f, Pitch = -0.3f }, at);
            }
            else
            {
                for (int i = 0; i < 4; i++)
                    Dust.NewDustPerfect(at, DustID.Smoke, new Vector2(Main.rand.NextFloatDirection(), -1f), 100, default, 1.5f);
                SoundEngine.PlaySound(SoundID.Item20 with { Volume = 0.4f, Pitch = -0.6f }, at);
            }
        }

        // Как ванильные метательные: спрайт и шлейф его копий по прошлым положениям.
        // Раскалённый светится сам, холодный — под освещением мира
        public override bool PreDraw(ref Color lightColor)
        {
            Texture2D tex = Hot
                ? ModContent.Request<Texture2D>(ActiveTexturePath).Value
                : TextureAssets.Projectile[Type].Value;
            Vector2 origin = tex.Size() / 2f;
            Color body = Hot ? Color.White : Color.Lerp(lightColor, Color.White, 0.25f);

            if (_phase != Phase.HitStop && _phase != Phase.Grinding)
            {
                for (int i = TrailLength - 1; i >= 1; i--)
                {
                    if (Projectile.oldPos[i] == Vector2.Zero)
                        continue;
                    float fade = (TrailLength - i) / (float)TrailLength;
                    Vector2 pos = Projectile.oldPos[i] + Projectile.Size / 2f - Main.screenPosition;
                    Main.EntitySpriteDraw(tex, pos, null, body * (0.45f * fade), Projectile.oldRot[i], origin,
                        Projectile.scale, SpriteEffects.None, 0);
                }
            }

            // Пилит — дрожит на пиксель сетки
            Vector2 jitter = _phase == Phase.Grinding ? new Vector2(Main.rand.Next(-1, 2), Main.rand.Next(-1, 2)) * 2f : Vector2.Zero;
            Vector2 center = Projectile.Center - Main.screenPosition + jitter;
            Main.EntitySpriteDraw(tex, center, null, body, Projectile.rotation, origin, Projectile.scale, SpriteEffects.None, 0);

            // Укус — силуэт вспыхивает белым
            if (_phase == Phase.HitStop)
            {
                float flash = 1f - _phaseTimer / (float)(HitStopTicks + 1);
                Main.EntitySpriteDraw(SilhouetteCache.Get(tex), center, null, SoAVfx.Additive(Color.White) * flash,
                    Projectile.rotation, origin, Projectile.scale, SpriteEffects.None, 0);
            }
            return false;
        }

        #endregion
    }
}
