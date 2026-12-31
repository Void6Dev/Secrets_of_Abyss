using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.Graphics.Shaders;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Utils;
using SoADev.Content.Buffs;

namespace SoADev.Content.Projectiles
{
    // Огненное торнадо Scythe of Fire Storm: летит по траектории запуска,
    // притягивает и жжёт врагов, плавно затухает; об блоки не проходит.
    // Коснувшись земли, едет по ней в сторону полёта, уступы до двух блоков перешагивает;
    // стена гасит вихрь. Коснувшись воды, превращается в паровой гейзер: не жжёт,
    // зато мощно подбрасывает врагов и живёт меньше.
    // Взмах Косы сквозь вихрь подпитывает его (Feed): жизнь продлевается, вихрь
    // разворачивается к курсору. Размер от подпитки не растёт.
    // ai[0]: сила заряда 0..1 — масштаб вихря и радиус притяжения.
    // ai[1]: 0 — полёт, ±1 — едет по земле в эту сторону.
    public class FireTornadoProjectile : ModProjectile
    {
        // Спрайт лежит рядом с кодом в папке владельца, а не по пути пространства имён
        public override string Texture => "SoADev/Content/Projectiles/ScytheOfFireStorm/FireTornadoProjectile";

        public const int PhysicalSize = 36;

        private const int Lifetime = 300;
        private const int WallFadeTicks = 45; // остаток жизни после удара в стену
        private const float MaxStepUp = 34f;  // уступ, который вихрь на земле перешагивает
        private const int SteamLifetimeCap = 200;   // пар живёт меньше огня
        private const float SteamLiftMultiplier = 2.2f;
        private const float SteamMaxLiftSpeed = 8f;
        private const float SteamPullRadiusFactor = 0.8f;

        private const int HitCooldownTicks = 12;
        private const float CruiseSpeed = 1.4f;   // крейсерский дрейф после броска
        private const float LaunchDecay = 0.94f;  // торможение стартового рывка
        private const float BasePullRadius = 210f;
        private const float PullStrength = 0.55f;
        private const float CoreSpinStrength = 0.35f; // закрутка внутри воронки
        private const float CoreLift = 0.45f;         // подъёмная сила против гравитации
        private const float MaxLiftSpeed = 3.5f;      // потолок скорости подъёма
        private const float MaxPulledSpeed = 9f;
        private const int BaseVortexWidth = 130;
        private const int BaseVortexHeight = 190;
        private const float BaseDrawWidth = 190f;
        private const float BaseDrawHeight = 215f;

        // Общий множитель размера на всех ступенях заряда: тело, зона урона, притяжение
        private const float SizeScale = 0.65f;
        private const int BirthTicks = 14;          // вихрь вырастает из взмаха, а не появляется целым
        private const int FeedLifeBonus = 90;
        private const float FeedLaunchSpeed = 7f;

        private const int BurnTicks = 50;           // последние тики: витки худеют и рвутся
        private const float FlashDecay = 0.92f;     // накал после подпитки
        private const float LeanPerSpeed = 3.2f;    // на сколько px макушка отстаёт на 1 px/тик хода
        private const float MaxLean = 30f;

        private static readonly Color EmberColor = new(254, 121, 10);
        private static readonly Color AshColor = new(74, 52, 46);

        private bool _steam;
        // Счётчик подпиток приходит по сети; его рост — сигнал всем клиентам показать вспышку
        private byte _feedCount;
        private byte _shownFeedCount;
        private float _flash;
        private float _lean;
        private float _grounded;    // 0 — летит, 1 — едет по земле, с плавным переходом

        private float ChargeRatio => Projectile.ai[0];
        private ref float GroundDir => ref Projectile.ai[1];
        private ref float Age => ref Projectile.localAI[0];

        private float Birth => SoAEasing.BackOut(Math.Min(Age / BirthTicks, 1f));
        private float Scale => MathHelper.Lerp(0.65f, 1.15f, ChargeRatio) * SizeScale * Birth;
        private float LifeProgress => 1f - Projectile.timeLeft / (float)Lifetime;
        // 0 — горит в полную силу, 1 — догорел. Виден вихрь целиком, пока бьёт: гаснет только в конце
        private float Burn => 1f - Math.Min(Projectile.timeLeft / (float)BurnTicks, 1f);

        public bool CanBeFed => !_steam;

        // Воронка «стоит» на нижней кромке хитбокса: центр визуала и зоны урона выше точки касания
        private Vector2 VortexCenter => Projectile.Bottom - new Vector2(0f, BaseVortexHeight * Scale / 2f);

        public override void SetDefaults()
        {
            // Физический хитбокс маленький: им вихрь цепляется за тайлы,
            // а зона урона задаётся отдельно в Colliding
            Projectile.width = PhysicalSize;
            Projectile.height = PhysicalSize;
            Projectile.friendly = true;
            Projectile.hostile = false;
            Projectile.DamageType = DamageClass.Magic;
            Projectile.penetrate = -1;
            Projectile.tileCollide = true;
            Projectile.ignoreWater = true;
            Projectile.timeLeft = Lifetime;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = HitCooldownTicks;
        }

        public override void AI()
        {
            Age++;
            // Рождение видят и слышат все; вошедший в мир посреди полёта (timeLeft придёт по сети) — нет
            if (Age == 1f && Projectile.timeLeft > Lifetime - BirthTicks)
                BirthEffects();
            if (_feedCount != _shownFeedCount)
            {
                _shownFeedCount = _feedCount;
                FeedEffects();
            }

            if (!_steam && TouchesWater())
                ConvertToSteam();

            if (GroundDir != 0f)
            {
                // Едет по земле в сторону полёта; гравитация прижимает и ведёт по склонам вниз
                Projectile.velocity.X = GroundDir * CruiseSpeed;
                Projectile.velocity.Y += 0.5f;
            }
            else if (Projectile.velocity.Length() > CruiseSpeed)
            {
                // Резкий бросок быстро гаснет до медленного дрейфа:
                // иначе торнадо убегает от собственного притяжения
                Projectile.velocity *= LaunchDecay;
            }

            _flash *= FlashDecay;
            _grounded = MathHelper.Lerp(_grounded, GroundDir != 0f || _steam ? 1f : 0f, 0.2f);
            _lean = MathHelper.Lerp(_lean, MathHelper.Clamp(Projectile.velocity.X * LeanPerSpeed, -MaxLean, MaxLean), 0.12f);

            PullEnemies();
            SpawnVortexDust();
            if (_steam)
                SpawnSteamPuffs();
            else
                SpawnFireDetails();

            float glow = _steam ? 1f - LifeProgress * 0.7f : 1f - Burn * 0.8f;
            if (_steam)
                Lighting.AddLight(VortexCenter, 0.35f * glow, 0.55f * glow, 0.7f * glow);
            else
                Lighting.AddLight(VortexCenter, 1.4f * glow, 0.6f * glow, 0.1f * glow);
        }

        private void BirthEffects()
        {
            if (Main.dedServ)
                return;

            int stage = ChargeRatio < 0.4f ? 1 : ChargeRatio < 0.8f ? 2 : 3;
            Vector2 aim = Projectile.velocity.SafeNormalize(Vector2.UnitX);
            SoundEngine.PlaySound(SoundID.Item74 with { Volume = 0.9f, Pitch = -0.2f }, Projectile.Center);
            for (int i = 0; i < 10 + 4 * stage; i++)
            {
                Dust d = Dust.NewDustPerfect(Projectile.Center, DustID.InfernoFork, aim.RotatedByRandom(0.5f) * Main.rand.NextFloat(2f, 7f));
                d.noGravity = true;
                d.scale = 1f + 0.3f * stage;
            }
        }

        #region Вода

        private bool TouchesWater()
        {
            if (Projectile.wet && !Projectile.lavaWet && !Projectile.honeyWet)
                return true;

            Point bottom = Projectile.Bottom.ToTileCoordinates();
            Tile tile = Framing.GetTileSafely(bottom.X, bottom.Y);
            return tile.LiquidAmount > 32 && tile.LiquidType == LiquidID.Water;
        }

        private void ConvertToSteam()
        {
            _steam = true;
            if (Projectile.timeLeft > SteamLifetimeCap)
                Projectile.timeLeft = SteamLifetimeCap;
            Projectile.netUpdate = true;

            SoundEngine.PlaySound(SoundID.SplashWeak with { Volume = 1f, Pitch = -0.4f }, Projectile.Center);
            SoundEngine.PlaySound(SoundID.Item34 with { Volume = 0.6f, Pitch = 0.5f }, Projectile.Center);

            if (Main.netMode == NetmodeID.Server)
                return;

            // Всплеск у самого устья: тело гейзера рисует шейдер,
            // поэтому пыль лишь подчёркивает удар о воду
            for (int i = 0; i < 24; i++)
            {
                Vector2 pos = Projectile.Bottom + new Vector2(
                    Main.rand.NextFloatDirection() * BaseVortexWidth * Scale * 0.4f,
                    Main.rand.NextFloat(-8f, 8f));
                Dust steam = Dust.NewDustPerfect(pos, Main.rand.NextBool(3) ? DustID.Water : DustID.Smoke);
                steam.color = Color.White;
                steam.velocity = new Vector2(Main.rand.NextFloatDirection() * 2.2f, -Main.rand.NextFloat(2.5f, 6f));
                steam.scale = Main.rand.NextFloat(1.2f, 2f);
                steam.alpha = 60;
                steam.noGravity = Main.rand.NextBool();
            }
        }

        #endregion

        #region Подпитка

        // Вся воронка: зона урона и цель подпитки взмахом Косы
        public Rectangle VortexArea
        {
            get
            {
                int w = (int)(BaseVortexWidth * Scale);
                int h = (int)(BaseVortexHeight * Scale);
                Vector2 center = VortexCenter;
                return new Rectangle((int)(center.X - w / 2f), (int)(center.Y - h / 2f), w, h);
            }
        }

        // Только у владельца (его взмах); остальные узнают по netUpdate и счётчику подпиток
        public void Feed(Vector2 swingDirection)
        {
            Projectile.timeLeft = Math.Min(Projectile.timeLeft + FeedLifeBonus, Lifetime);

            // Взмах задаёт новый курс: по земле — сторону, в полёте — новый бросок
            if (GroundDir != 0f)
                GroundDir = swingDirection.X >= 0f ? 1f : -1f;
            else
                Projectile.velocity = swingDirection.SafeNormalize(Vector2.UnitX) * FeedLaunchSpeed;

            _feedCount++;
            Projectile.netUpdate = true;
        }

        private void FeedEffects()
        {
            if (Main.dedServ)
                return;

            SoundEngine.PlaySound(SoundID.Item74 with { Volume = 0.7f, Pitch = 0.2f }, VortexCenter);
            SoundEngine.PlaySound(SoundID.Item34 with { Volume = 0.8f, Pitch = -0.3f }, VortexCenter);
            SoAParticles.AddLight(VortexCenter, new Color(255, 140, 40), 2.5f, 20);
            _flash = 1f; // сам вихрь раскаляется до белого и остывает

            // Огонь срывается с краёв воронки по всей высоте
            for (int i = 0; i < 26; i++)
            {
                float side = Main.rand.NextBool() ? 1f : -1f;
                float h = Main.rand.NextFloat();
                Vector2 from = Projectile.Bottom + new Vector2(side * FunnelHalfWidth(h), -BaseDrawHeight * Scale * h);
                Vector2 velocity = new(side * Main.rand.NextFloat(2f, 6f), -Main.rand.NextFloat(1f, 4f));
                if (i % 2 == 0)
                {
                    SoAParticles.SpawnEmber(from, velocity, EmberColor, 4f, Main.rand.Next(30, 50));
                    continue;
                }
                Dust d = Dust.NewDustPerfect(from, DustID.Torch, velocity);
                d.noGravity = true;
                d.scale = Main.rand.NextFloat(1.2f, 1.8f);
            }
        }

        #endregion

        private void PullEnemies()
        {
            float pullRadius = BasePullRadius * Scale * (_steam ? SteamPullRadiusFactor : 1f);
            float lift = _steam ? CoreLift * SteamLiftMultiplier : CoreLift;
            float maxLift = _steam ? SteamMaxLiftSpeed : MaxLiftSpeed;
            float coreRadius = BaseVortexWidth * Scale * 0.5f;
            float fade = 1f - LifeProgress * 0.5f; // затухающий вихрь тянет слабее

            foreach (NPC npc in Main.npc)
            {
                if (!npc.active || npc.friendly || npc.dontTakeDamage || npc.knockBackResist <= 0f)
                    continue;

                float dist = Vector2.Distance(npc.Center, VortexCenter);
                if (dist > pullRadius)
                    continue;

                float grip = fade * npc.knockBackResist;
                Vector2 toCenter = (VortexCenter - npc.Center).SafeNormalize(Vector2.Zero);

                // Радиальное притяжение, у края слабее
                float pullT = 1f - dist / pullRadius;
                if (dist > 20f)
                    npc.velocity += toCenter * PullStrength * (0.6f + pullT) * grip;

                if (dist < coreRadius)
                {
                    // Отрыв от земли: без него наземных врагов держит трение
                    npc.velocity.Y -= lift * grip;
                    if (npc.velocity.Y < -maxLift)
                        npc.velocity.Y = -maxLift;

                    // Закрутка по спирали и перенос вместе с торнадо
                    Vector2 tangent = new(-toCenter.Y, toCenter.X);
                    npc.velocity += tangent * CoreSpinStrength * grip;
                    npc.position += Projectile.velocity * 0.6f;
                }

                if (npc.velocity.Length() > MaxPulledSpeed)
                    npc.velocity *= 0.94f;
            }
        }

        #region Частицы

        private void SpawnVortexDust()
        {
            if (Main.netMode == NetmodeID.Server)
                return;

            float vortexHeight = BaseVortexHeight * Scale;
            float dustFade = _steam ? 1f - LifeProgress : 1f - Burn;
            int perTick = 1;

            // Тело гейзера рисует шейдер — пыль оставляем лишь редкими клубами-обрывками
            if (_steam)
                perTick = Main.rand.NextBool() ? 1 : 0;

            float spin = Main.GameUpdateCount * 0.25f;
            for (int i = 0; i < perTick; i++)
            {
                float h = Main.rand.NextFloat(); // 0 — низ воронки, 1 — верх
                float radius = _steam ? MathHelper.Lerp(10f, 64f, h) * Scale : FunnelHalfWidth(h);
                float angle = spin * (2.2f - h) + i * MathHelper.TwoPi / 3f;
                float offY = MathHelper.Lerp(vortexHeight / 2f - 10f, -vortexHeight / 2f + 10f, h);

                Vector2 dustPos = VortexCenter + new Vector2((float)Math.Cos(angle) * radius, offY);
                Dust d;
                if (_steam)
                {
                    d = Dust.NewDustPerfect(dustPos, Main.rand.NextBool(3) ? DustID.Water : DustID.Smoke);
                    d.color = Color.White;
                    d.alpha = 50;
                    d.velocity = new Vector2(-(float)Math.Sin(angle) * 1.6f + Projectile.velocity.X * 0.4f, -2.6f);
                }
                else
                {
                    d = Dust.NewDustPerfect(dustPos, DustID.Torch);
                    d.velocity = new Vector2(-(float)Math.Sin(angle) * 2.2f + Projectile.velocity.X * 0.4f, -1.6f);
                }
                d.noGravity = true;
                d.scale = Main.rand.NextFloat(0.9f, 1.6f) * (0.5f + 0.5f * dustFade);
            }

            if (Main.rand.NextBool(4))
            {
                Dust smoke = Dust.NewDustDirect(Projectile.position, Projectile.width, 20, DustID.Smoke);
                if (_steam)
                    smoke.color = Color.White;
                smoke.velocity = new Vector2(Main.rand.NextFloatDirection() * 0.5f, -Main.rand.NextFloat(2f, 4f));
                smoke.alpha = 130;
            }
        }

        // Полуширина воронки на высоте h (0 — земля, 1 — устье), px: тот же профиль, что RadiusAt в шейдере
        private float FunnelHalfWidth(float h) => BaseDrawWidth * Scale * (0.085f + 0.19f * h + 0.155f * h * h);

        // Угли с макушки и пепел, который вихрь поднимает с земли
        private void SpawnFireDetails()
        {
            if (Main.dedServ)
                return;

            float fade = 1f - Burn;
            if (Main.rand.NextFloat() < 0.15f + 0.35f * ChargeRatio * fade)
            {
                Vector2 from = Projectile.Bottom + new Vector2(Main.rand.NextFloatDirection() * FunnelHalfWidth(1f) - _lean,
                    -BaseDrawHeight * Scale);
                Vector2 velocity = new(Main.rand.NextFloat(-2.5f, 2.5f), -Main.rand.NextFloat(1.5f, 4f));
                SoAParticles.SpawnEmber(from, velocity, EmberColor, Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(30, 55));
            }

            if (GroundDir != 0f && Main.rand.NextFloat() < 0.16f)
            {
                Vector2 from = Projectile.Bottom + new Vector2(Main.rand.NextFloatDirection() * 24f * Scale, -6f);
                SoAParticles.SpawnPuff(from, new Vector2(-GroundDir * Main.rand.NextFloat(0.5f, 1.6f), -Main.rand.NextFloat(0.3f, 0.9f)),
                    AshColor, 2, 0.55f, 34);
            }

            // Догорает — вместо огня с воронки поднимается гарь
            if (Burn > 0f && Main.rand.NextFloat() < 0.35f)
            {
                float h = Main.rand.NextFloat(0.2f, 1f);
                Vector2 from = Projectile.Bottom + new Vector2(Main.rand.NextFloatDirection() * FunnelHalfWidth(h), -BaseDrawHeight * Scale * h);
                SoAParticles.SpawnPuff(from, new Vector2(Main.rand.NextFloatDirection() * 0.8f, -Main.rand.NextFloat(0.6f, 1.6f)),
                    AshColor, 2, 0.6f, 40);
            }
        }

        // Погашен раньше срока (новый вихрь сверх лимита): рассыпается углями, а не исчезает
        public override void OnKill(int timeLeft)
        {
            if (Main.dedServ || _steam || Burn > 0.6f)
                return;
            SoundEngine.PlaySound(SoundID.Item20 with { Volume = 0.45f, Pitch = -0.6f }, Projectile.Center);
            for (int i = 0; i < 22; i++)
            {
                float h = Main.rand.NextFloat();
                Vector2 from = Projectile.Bottom + new Vector2(Main.rand.NextFloatDirection() * FunnelHalfWidth(h), -BaseDrawHeight * Scale * h);
                Vector2 velocity = new(Main.rand.NextFloatDirection() * 2.5f, -Main.rand.NextFloat(0.5f, 3f));
                SoAParticles.SpawnEmber(from, velocity, EmberColor, 4f, Main.rand.Next(30, 55));
                if (i % 4 == 0)
                    SoAParticles.SpawnPuff(from, velocity * 0.4f, AshColor, 2, 0.6f, 40);
            }
        }

        // Клубящийся султан пара над колонной: пухлые облака всходят с макушки
        // шейдерной колонны, расходятся вширь и тают — то, чего не даёт плоский квад
        private void SpawnSteamPuffs()
        {
            if (Main.netMode == NetmodeID.Server)
                return;

            float vortexHeight = BaseVortexHeight * Scale;
            float crownWidth = BaseDrawWidth * Scale * 0.5f;
            Vector2 crown = VortexCenter - new Vector2(0f, vortexHeight * 0.5f);
            float puffFade = 0.4f + 0.6f * (1f - LifeProgress); // к концу жизни пара меньше

            int puffs = Main.rand.NextBool() ? 2 : 1;
            for (int i = 0; i < puffs; i++)
            {
                Vector2 spawn = crown + new Vector2(
                    Main.rand.NextFloatDirection() * crownWidth,
                    Main.rand.NextFloat(-10f, 18f));
                // Пухлые белые облака расходятся вверх-вширь
                Dust cloud = Dust.NewDustPerfect(spawn, DustID.Cloud);
                cloud.velocity = new Vector2(
                    Main.rand.NextFloatDirection() * 1.6f + Projectile.velocity.X * 0.3f,
                    -Main.rand.NextFloat(1.5f, 4f));
                cloud.scale = Main.rand.NextFloat(1.3f, 2.3f) * puffFade;
                cloud.alpha = 90;
                cloud.noGravity = true;
                cloud.color = Color.Lerp(Color.White, new Color(200, 220, 235), Main.rand.NextFloat());
            }

            // Редкие серые клубы дыма добавляют глубины султану
            if (Main.rand.NextBool(3))
            {
                Vector2 spawn = crown + new Vector2(Main.rand.NextFloatDirection() * crownWidth * 0.6f,
                    Main.rand.NextFloat(-4f, 12f));
                Dust smoke = Dust.NewDustPerfect(spawn, DustID.Smoke);
                smoke.velocity = new Vector2(Main.rand.NextFloatDirection() * 1f, -Main.rand.NextFloat(2f, 4.5f));
                smoke.scale = Main.rand.NextFloat(1.2f, 2f) * puffFade;
                smoke.alpha = 120;
                smoke.noGravity = true;
                smoke.color = new Color(180, 190, 200);
            }
        }

        #endregion

        #region Урон и столкновения

        // Зона урона — вся воронка, а не маленький физический хитбокс
        public override bool? Colliding(Rectangle projHitbox, Rectangle targetHitbox) => VortexArea.Intersects(targetHitbox);

        public override bool OnTileCollide(Vector2 oldVelocity)
        {
            bool hitFloor = Projectile.velocity.Y != oldVelocity.Y && oldVelocity.Y > 0f;
            bool hitWall = Projectile.velocity.X != oldVelocity.X;

            // Коснулся земли — дальше едет по ней в сторону полёта
            if (hitFloor && GroundDir == 0f)
            {
                GroundDir = oldVelocity.X != 0f
                    ? Math.Sign(oldVelocity.X)
                    : Main.player[Projectile.owner].direction;
                Projectile.netUpdate = true;
            }

            // Ступенька или угол склона — перешагнуть; стена по ходу — вихрь догорает на месте
            if (hitWall && !SoAPhysics.TryStepUp(Projectile, oldVelocity, MaxStepUp))
            {
                Projectile.velocity = Vector2.Zero;
                GroundDir = 0f;
                if (Projectile.timeLeft > WallFadeTicks)
                    Projectile.timeLeft = WallFadeTicks;
                Projectile.netUpdate = true;
                return false;
            }

            if (Projectile.velocity.Y != oldVelocity.Y)
                Projectile.velocity.Y = 0f;
            return false;
        }

        public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone)
        {
            // Пар ошпаривает, но не поджигает
            if (!_steam)
                target.AddBuff(ModContent.BuffType<HellFireDebuff>(), 120);
        }

        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.Write(_steam);
            writer.Write(_feedCount);
            writer.Write((short)Projectile.timeLeft);   // подпитка продлевает жизнь только у владельца
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            _steam = reader.ReadBoolean();
            _feedCount = reader.ReadByte();
            Projectile.timeLeft = reader.ReadInt16();
        }

        #endregion

        #region Отрисовка

        public override bool PreDraw(ref Color lightColor)
        {
            // И огненная воронка, и паровой гейзер — процедурный шейдер на кваде по сетке арт-пикселей.
            // Наклон сдвигает макушку внутри шейдера: повёрнутый квад сбил бы сетку
            Vector2 body = new(BaseDrawWidth * Scale, BaseDrawHeight * Scale);
            float half = body.X * 0.62f + Math.Abs(_lean) + 8f;
            Vector2 foot = Projectile.Bottom + new Vector2(0f, 2f);
            Vector2 corner = ((foot - new Vector2(half, body.Y * 1.36f)) / 2f).Floor() * 2f;
            Vector2 size = new(MathF.Ceiling(half) * 2f + 4f, MathF.Ceiling(body.Y * 0.68f) * 2f + 12f);

            SoAVfx.BeginPixelImmediate(Main.spriteBatch);
            MiscShaderData shader = GameShaders.Misc[_steam ? "SoADev:SteamGeyser" : "SoADev:FireTornado"];
            shader.UseOpacity(1f);
            EffectParameterCollection parameters = shader.Shader.Parameters;
            parameters["uProgress"]?.SetValue(LifeProgress);
            parameters["uSizePx"]?.SetValue(size);
            parameters["uPivot"]?.SetValue(foot - corner);
            parameters["uBody"]?.SetValue(body);
            parameters["uA"]?.SetValue(new Vector4(ChargeRatio, Burn, _flash, Projectile.identity * 0.137f % 1f));
            parameters["uLean"]?.SetValue(_lean);
            parameters["uGround"]?.SetValue(_grounded);
            shader.Apply();
            SoAVfx.BindNoise();
            Texture2D quad = SoAVfx.Quad;
            Main.spriteBatch.Draw(quad, corner - Main.screenPosition, null, Color.White, 0f, Vector2.Zero,
                size / quad.Size(), SpriteEffects.None, 0f);
            SoAVfx.EndPixelBatch(Main.spriteBatch);
            return false;
        }

        #endregion
    }
}
