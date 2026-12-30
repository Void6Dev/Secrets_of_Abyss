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
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Players;
using SoADev.Common.Utils;
using SoADev.Content.Buffs;

namespace SoADev.Content.Projectiles
{
    // Бросок Королевского копья (ПКМ). Летит по дуге и остаётся там, куда воткнулось.
    // Вернуть его можно двумя путями: подойти и выдернуть руками или, держа ПКМ,
    // пересобрать песком прямо в руке (RoyalRegaliaReforge).
    // Фазы через ai[0]:
    //   0 — полёт по дуге: втыкается в первую цель или в тайл
    //   1 — стоит воткнутым: едет на цели и режет её, ждёт, когда за ним придут
    //   2 — возврат: прыгает в руку с расстояния вытянутой руки
    // Пока копьё не в руке, ЛКМ недоступна — оружия у игрока буквально нет.
    //
    // Приливный рывок (полная шкала): копьё запускается сверху, с точки, куда
    // долетел рывок игрока (RoyalRegaliaPlayer.LaunchDive), и оглушает цель, в которую вошло.
    public class RoyalRegaliaThrown : ModProjectile
    {
        private const float PhaseFlight = 0f;
        private const float PhaseAnchored = 1f;
        private const float PhaseReturn = 2f;

        private const int AnchoredTicks = 1800;
        private const int CatchRadius = 28;

        // На таком расстоянии игрок дотягивается до древка и выдёргивает копьё.
        // Меньше половины ширины экрана быть обязано: это подбор, а не притягивание
        private const float PickupRadius = 64f;

        // Копьё, брошенное и забытое за краем экрана, растворяется само: иначе игрок,
        // закинувший его в лаву или за спину боссу, остаётся без оружия навсегда
        private const float AbandonDistance = 1400f;

        // Отпущенная пересборка возвращает песок не мгновенно — за ~12 тиков
        private const float ReforgeRestoreSpeed = 0.08f;

        private const int SpearWidth = 20;
        private const int SpearHeight = 20;

        // Дуга пологая: брошенное копьё должно доставать через экран, а не втыкаться
        // под ноги. Разгон гасит просадку ещё сильнее — быстрый бросок летит почти прямо
        private const float FlightGravity = 0.11f;
        private const float FlightMaxFall = 14f;
        private const float SlamGravity = 0.05f; // удар сверху идёт почти по прямой

        // Насколько скорость выпрямляет дугу: на пороге шлейфа гравитация уже вдвое слабее
        private const float SpeedGravityRelief = 0.55f;

        // Порог разгона: обычный бросок сюда не дотягивает, заряженный — да. За ним вокруг
        // наконечника держится водяной бур замаха, ниже — только короткий хвост воды
        private const float SpeedFxThreshold = 15f;
        private const float SpeedFxFull = 27f;

        // Хвост: длина и полуширина на пороге и на пределе разгона. Растёт из копья первые тики
        private const float WakeLength = 170f;
        private const float WakeLengthFull = 290f;
        private const float WakeWidth = 14f;
        private const float WakeWidthFull = 23f;
        private const float WakeMinSpeed = 7f;
        private const int WakeGrowTicks = 6;
        private const float SheathSpinPerTick = 0.055f;
        private const float SpriteHalfLength = RoyalRegaliaProjectile.SpriteLength * 0.5f;

        // Возврат в руку быстрый: копьё уже у игрока под рукой, ждать нечего
        private const float ReturnAccel = 3f;
        private const float ReturnMaxSpeed = 28f;

        private const float PlantTilt = 0.35f;

        // Прыжок цели больше этого за один тик — телепорт, а не бег: 120 px/тик обычным
        // движением не набирает никто, так что ложных срабатываний быть не должно
        private const float TeleportJump = 120f;

        private const float ReturnDamageMultiplier = 0.8f;
        private const float StuckDamageMultiplier = 0.4f;

        // Бросок приливного рывка: оглушает цель, в которую вошёл
        private bool slam;

        // Куда воткнулось: -1 — в грунт, иначе индекс NPC и смещение от его центра.
        // Ездит в ExtraAI, потому что следовать за целью должны все клиенты.
        private int stuckNpc = -1;
        private int stuckNpcType;
        private Vector2 stuckOffset;

        // Где цель была в прошлом тике — по этому ловим телепорт
        private Vector2 lastTargetCenter;

        // Насколько копьё утекло песком в руку хозяина: 0 — целое, 1 — рассыпалось
        private float reforgeProgress;

        // Скорость в последнем тике полёта: от неё сила всплеска, когда копьё воткнётся
        private float lastFlightSpeed;

        // Тики текущего полёта; dropped — копьё сорвалось с цели и просто падает, рука ни при чём
        private int flightTicks;
        private bool dropped;

        // Где копьё в руке хозяина во время пересборки (смещение от него — едет с ним)
        private bool hasHandPose;
        private Vector2 handOffset;
        private float handRotation;
        private float handScale = 1.2f;

        public override string Texture => "SoADev/Content/Projectiles/RoyalRegalia/RoyalRegaliaProjectile";

        private float Phase => Projectile.ai[0];

        // Копьё стоит воткнутым — только такое можно позвать песком: летящее ещё
        // никуда не воткнулось, а возвращающееся и так в руке
        public bool Stuck => Phase == PhaseAnchored;

        public bool InFlight => Phase == PhaseFlight;

        // Своё брошенное копьё — одно на игрока, но перебираем честно: после
        // смерти/перезахода индекс снаряда не сохраняется
        public static RoyalRegaliaThrown FindOwned(Player player, bool stuckOnly = false)
        {
            int type = ModContent.ProjectileType<RoyalRegaliaThrown>();
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile proj = Main.projectile[i];
                if (proj.active && proj.type == type && proj.owner == player.whoAmI
                    && proj.ModProjectile is RoyalRegaliaThrown thrown && (!stuckOnly || thrown.Stuck))
                    return thrown;
            }
            return null;
        }

        // 0 — копьё идёт обычным броском, 1 — предел разгона. Считается по фактической
        // скорости, поэтому заряд не нужно синхронизировать отдельно: у всех клиентов
        // скорость снаряда одна и та же
        private float SpeedIntensity => MathHelper.Clamp(
            (Projectile.velocity.Length() - SpeedFxThreshold) / (SpeedFxFull - SpeedFxThreshold),
            0f, 1f);

        private bool SpeedFxActive => Phase == PhaseFlight && Projectile.velocity.Length() > SpeedFxThreshold;

        public override void SetDefaults()
        {
            Projectile.width = SpearWidth;
            Projectile.height = SpearHeight;
            Projectile.aiStyle = -1;
            Projectile.friendly = true;
            Projectile.DamageType = DamageClass.Melee;
            Projectile.penetrate = -1;
            Projectile.tileCollide = true;
            Projectile.ignoreWater = true;
            Projectile.scale = 1.2f;
            Projectile.timeLeft = AnchoredTicks;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = 14;
            Projectile.knockBack = 0f;
        }

        // Режим рывка задаётся при спавне и не меняется — гоняем его отдельным полем,
        // потому что ванильная синхронизация снаряда возит только ai
        public void MarkSlam()
        {
            slam = true;
            Projectile.netUpdate = true;
        }

        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.Write(slam);
            writer.Write((short)stuckNpc);
            writer.Write(stuckNpcType);
            writer.WriteVector2(stuckOffset);
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            slam = reader.ReadBoolean();
            stuckNpc = reader.ReadInt16();
            stuckNpcType = reader.ReadInt32();
            stuckOffset = reader.ReadVector2();
        }

        // Цель, в которой сидит копьё. Слот мог освободиться или достаться другому
        // NPC — сверяем ещё и с запомненным типом
        private NPC StuckTarget
        {
            get
            {
                if (stuckNpc < 0)
                    return null;
                NPC candidate = Main.npc[stuckNpc];
                return candidate.active && candidate.type == stuckNpcType ? candidate : null;
            }
        }

        public override void AI()
        {
            Player owner = Main.player[Projectile.owner];
            if (!owner.active || owner.dead)
            {
                Projectile.Kill();
                return;
            }

            UpdateReforge(owner);

            if (Phase == PhaseReturn)
                UpdateReturn(owner);
            else if (Phase == PhaseAnchored)
                UpdateAnchored(owner);
            else
                UpdateFlight();

            Lighting.AddLight(Projectile.Center, 0.18f, 0.32f, 0.45f);
        }

        // Пересборка переливает копьё песком в руку хозяина (SpearForge): пока он держит
        // ПКМ, пиксели древка отрываются и рекой летят каждый в свой пиксель копья в руке;
        // отпустил — шкала идёт назад, и та же река течёт обратно сюда
        private void UpdateReforge(Player owner)
        {
            Projectile forge = RoyalRegaliaReforge.FindFor(owner);
            float target = forge?.ModProjectile is RoyalRegaliaReforge reforge ? reforge.Progress : 0f;
            bool rising = target > reforgeProgress;
            reforgeProgress = rising
                ? target
                : MathHelper.Max(reforgeProgress - ReforgeRestoreSpeed, 0f);

            // Поза копья в руке — от игрока: после отпускания река бежит назад из той же руки
            if (forge != null)
            {
                handOffset = forge.Center - owner.MountedCenter;
                handRotation = forge.rotation;
                handScale = forge.scale;
                hasHandPose = true;
            }

            if (Main.dedServ || reforgeProgress <= 0f || !hasHandPose)
                return;

            Texture2D tex = TextureAssets.Projectile[Type].Value;
            SpearForge.LightStream(reforgeProgress, SourcePose(tex), HandPose(tex));
            if (rising && Main.rand.NextBool(2))
                SpearForge.EmitCrumble(tex, reforgeProgress, SourcePose(tex));
        }

        private SpearForge.Pose SourcePose(Texture2D tex)
            => new(Projectile.Center, Projectile.rotation, tex.Size() / 2f, Projectile.scale);

        private SpearForge.Pose HandPose(Texture2D tex)
        {
            Player owner = Main.player[Projectile.owner];
            return new SpearForge.Pose(owner.MountedCenter + handOffset + new Vector2(0f, owner.gfxOffY), handRotation,
                new Vector2(tex.Width / 2f, tex.Height - RoyalRegaliaProjectile.GripOffset), handScale);
        }

        public bool Returning => reforgeProgress > 0.001f && hasHandPose;

        // Река песка между копьями и, когда пересборку бросили, тающее копьё в руке.
        // Из хука TideSpearFx после ванильной пыли: река тянется через весь мир и должна
        // лежать поверх всего. Батч открыт (Deferred)
        public void DrawReturn(SpriteBatch sb)
        {
            Texture2D tex = TextureAssets.Projectile[Type].Value;
            SpearForge.Pose hand = HandPose(tex);
            SpearForge.DrawStream(sb, tex, reforgeProgress, SourcePose(tex), hand);

            // Пока пересборка жива, копьё в руке рисует она сама — в слое игрока
            Player owner = Main.player[Projectile.owner];
            if (RoyalRegaliaReforge.FindFor(owner) == null)
            {
                Color light = Lighting.GetColor(hand.Center.ToTileCoordinates());
                SpearForge.DrawSprite(tex, hand, reforgeProgress, true, light, 0f, false);
            }
        }

        // Копьё утекло в руку хозяина. Зовётся с клиента владельца, остальным смерть
        // снаряда приходит пакетом
        public override void OnKill(int timeLeft)
        {
            // Последнее зерно ушло в руку: на месте копья — облачко сухого песка
            if (Main.dedServ || reforgeProgress < 0.85f)
                return;
            for (int i = 0; i < 4; i++)
            {
                SoAParticles.SpawnPuff(Projectile.Center + Main.rand.NextVector2Circular(14f, 22f),
                    new Vector2(Main.rand.NextFloatDirection() * 0.5f, -Main.rand.NextFloat(0.2f, 0.8f)),
                    new Color(214, 192, 142), 2, 0.8f, Main.rand.Next(26, 40));
            }
            for (int i = 0; i < 10; i++)
            {
                SoAParticles.SpawnGrain(Projectile.Center + Main.rand.NextVector2Circular(8f, 24f),
                    new Vector2(Main.rand.NextFloatDirection() * 1.5f, -Main.rand.NextFloat(0.5f, 2.5f)),
                    new Color(176, 152, 108), Main.rand.Next(24, 40), 0.2f);
            }
        }

        public void CrumbleAway()
        {
            if (!Main.dedServ)
                SoundEngine.PlaySound(SoundID.Dig with { Pitch = -0.3f }, Projectile.Center);

            Projectile.Kill();
        }

        private void UpdateFlight()
        {
            lastFlightSpeed = Projectile.velocity.Length();
            flightTicks++;
            PoseOwner();

            // Дуга: копьё теряет высоту, а не летит по линейке. Разогнанное копьё
            // просаживается медленнее — заряд читается как настильная траектория
            float gravity = (slam ? SlamGravity : FlightGravity)
                * (1f - SpeedGravityRelief * SpeedIntensity);
            Projectile.velocity.Y = MathHelper.Min(Projectile.velocity.Y + gravity, FlightMaxFall);
            // Сорвалось с цели — доворачивается остриём вниз, а не перещёлкивает
            float wanted = Projectile.velocity.ToRotation() + MathHelper.PiOver2;
            Projectile.rotation = dropped ? Projectile.rotation.AngleLerp(wanted, 0.15f) : wanted;

            if (Main.netMode == NetmodeID.Server)
                return;

            // Острие режет воздух: капли срываются назад и падают, у разогнанного — ещё струи
            Vector2 dir = Projectile.velocity.SafeNormalize(Vector2.UnitY);
            Vector2 tip = Projectile.Center + dir * 30f;
            if (Main.rand.NextBool(2))
            {
                SoAParticles.SpawnDroplet(tip + Main.rand.NextVector2Circular(4f, 4f),
                    Projectile.velocity * 0.12f + dir.RotatedBy(MathHelper.PiOver2) * Main.rand.NextFloatDirection(),
                    TideSpearFx.SprayColor(), Main.rand.NextBool(4) ? 4f : 2f, Main.rand.Next(20, 36));
            }
            if (SpeedFxActive && Main.rand.NextBool(2))
            {
                SoAParticles.SpawnStreak(Projectile.Center - dir * 20f + Main.rand.NextVector2Circular(8f, 8f),
                    -Projectile.velocity * 0.15f, TideSpearFx.Crest, 2f, gravity: 0f, life: 10, lengthPerSpeed: 3f);
            }
        }

        // Рука хозяина: бросок доводит движение, в пике держится за древко
        private void PoseOwner()
        {
            Player owner = Main.player[Projectile.owner];
            if (dropped || owner.HeldItem.type != ModContent.ItemType<Items.Weapons.RoyalRegalia>())
                return;

            Vector2 direction = Projectile.velocity.SafeNormalize(Vector2.UnitY);
            if (slam)
                RoyalRegaliaPlayer.ReachAlong(owner, direction);
            else if (flightTicks <= RoyalRegaliaPlayer.ThrowFollowTicks && direction.X * owner.direction >= 0f)
                RoyalRegaliaPlayer.FollowThrow(owner, direction, flightTicks);
        }

        // Воткнутое копьё стоит на месте, едет на цели и продолжает резать её:
        // урон идёт сам по себе, хитбокс сидит внутри врага, а localNPCHitCooldown
        // задаёт частоту тиков. Забрать его можно, придя за ним или пересобрав песком
        private void UpdateAnchored(Player owner)
        {
            Projectile.velocity = Vector2.Zero;

            // Пока хозяин в пределах разумного — копьё торчит сколько угодно долго.
            // Уехал далеко и забыл — таймер идёт своим ходом и вернёт ему оружие
            if (Vector2.DistanceSquared(owner.MountedCenter, Projectile.Center) < AbandonDistance * AbandonDistance)
                Projectile.timeLeft = AnchoredTicks;

            if (!FollowStuckTarget())
                return;

            if (TryPickup(owner))
                return;

            if (Main.netMode == NetmodeID.Server || !Main.rand.NextBool(StuckTarget != null ? 4 : 12))
                return;

            SoAParticles.SpawnDroplet(Projectile.Center + Main.rand.NextVector2Circular(8f, 10f),
                new Vector2(Main.rand.NextFloatDirection() * 0.3f, 0.5f), TideSpearFx.SprayColor(), 2f, 40);
        }

        // Игрок дошёл и выдернул копьё: решает клиент владельца, остальные узнают о смене
        // фазы пакетом. Дальше короткий рывок в руку — расстояние тут уже вытянутой руки
        private bool TryPickup(Player owner)
        {
            if (Projectile.owner != Main.myPlayer)
                return false;
            if (Vector2.DistanceSquared(owner.MountedCenter, Projectile.Center) > PickupRadius * PickupRadius)
                return false;

            EnterReturn();
            SoundEngine.PlaySound(SoundID.Item8 with { Pitch = 0.5f }, Projectile.Center);
            return true;
        }

        private void UpdateReturn(Player owner)
        {
            Projectile.tileCollide = false;

            Vector2 toOwner = owner.MountedCenter - Projectile.Center;
            if (toOwner.Length() < CatchRadius)
            {
                Catch(owner);
                return;
            }

            float speed = MathHelper.Min(Projectile.velocity.Length() + ReturnAccel, ReturnMaxSpeed);
            Projectile.velocity = Vector2.Normalize(toOwner) * speed;
            Projectile.rotation = Projectile.velocity.ToRotation() + MathHelper.PiOver2;

            if (Main.netMode == NetmodeID.Server || !Main.rand.NextBool(2))
                return;

            SoAParticles.SpawnStreak(Projectile.Center + Main.rand.NextVector2Circular(6f, 6f),
                -Projectile.velocity * 0.12f, TideSpearFx.Crest, 2f, gravity: 0f, life: 9, lengthPerSpeed: 2f);
        }

        // Едет на цели, сохраняя точку входа. Возвращает false, если цель кончилась и
        // копьё сорвалось — вызывающему в этот тик делать больше нечего.
        private bool FollowStuckTarget()
        {
            if (stuckNpc < 0)
                return true; // сидит в грунте, ехать не за кем

            NPC target = StuckTarget;
            if (target == null)
            {
                // Цель кончилась — копьё падает там, где было
                DropFromTarget(Projectile.Center);
                return false;
            }

            // Телепорт цели: копьё физически не может уехать вместе с ней, оно
            // остаётся там, откуда враг исчез. Решает клиент владельца, остальные
            // получат новое состояние пакетом
            if (lastTargetCenter != Vector2.Zero
                && Vector2.DistanceSquared(target.Center, lastTargetCenter) > TeleportJump * TeleportJump)
            {
                if (Projectile.owner == Main.myPlayer)
                {
                    DropFromTarget(lastTargetCenter + stuckOffset);
                    return false;
                }
                return true;
            }

            lastTargetCenter = target.Center;
            Projectile.Center = target.Center + stuckOffset;
            return true;
        }

        // Сорвалось с цели: дальше просто падает и втыкается в землю
        private void DropFromTarget(Vector2 dropAt)
        {
            stuckNpc = -1;
            stuckNpcType = 0;
            lastTargetCenter = Vector2.Zero;
            Projectile.ai[0] = PhaseFlight;
            Projectile.ai[1] = 0f;
            Projectile.Center = dropAt;
            Projectile.friendly = true;
            Projectile.tileCollide = true;
            Projectile.velocity = new Vector2(0f, 1f);
            dropped = true;
            Array.Clear(Projectile.localNPCImmunity);
            Projectile.netUpdate = true;
        }

        private void EnterAnchored(bool plantInGround)
        {
            if (Phase != PhaseFlight)
                return;

            float impactAngle = Projectile.rotation - MathHelper.PiOver2;

            // Воткнувшееся в землю копьё доворачиваем остриём вниз: сохранённый угол
            // плоского броска читается как бревно, лежащее на траве
            if (plantInGround)
            {
                float flightAngle = Projectile.rotation - MathHelper.PiOver2;
                Projectile.rotation = flightAngle.AngleLerp(MathHelper.PiOver2, PlantTilt) + MathHelper.PiOver2;
            }

            Projectile.ai[0] = PhaseAnchored;
            Projectile.ai[1] = 0f;
            Projectile.velocity = Vector2.Zero;
            Projectile.tileCollide = false;
            Array.Clear(Projectile.localNPCImmunity);
            Projectile.netUpdate = true;

            if (Main.dedServ)
                return;

            SoundEngine.PlaySound(SoundID.Item21 with { Pitch = -0.2f, Volume = 0.6f }, Projectile.Center);

            // Пробой там, куда вошло острие; брызги отлетают назад, навстречу броску
            Vector2 dir = impactAngle.ToRotationVector2();
            Vector2 tip = Projectile.Center + dir * 26f;
            float power = slam ? 1f : 0.5f + 0.5f * SpeedIntensityAt(lastFlightSpeed);
            TideSpearFx.Hit(tip, impactAngle, 46f + 40f * power, slam, slam ? 20 : 14);
            TideSpearFx.SpraySplash(tip, -dir, (int)(8 + 12 * power), (int)(6 + 10 * power), 5f + 4f * power, 0.9f);
            SoAParticles.SpawnGlow(tip, Vector2.Zero, TideSpearFx.Crest * 0.55f, 20f, 60f + 50f * power, 10);
            SoAParticles.AddLight(tip, TideSpearFx.Crest, 1f + power, 10);

            if (slam && Projectile.owner == Main.myPlayer)
                ScreenShake.Punch(tip, dir, 6f, 7f, 12, 1000f, "RoyalRegaliaSlam");
        }

        private float SpeedIntensityAt(float speed) => MathHelper.Clamp(
            (speed - SpeedFxThreshold) / (SpeedFxFull - SpeedFxThreshold), 0f, 1f);

        private void EnterReturn()
        {
            Projectile.ai[0] = PhaseReturn;
            Projectile.ai[1] = 0f;
            Projectile.friendly = true;
            Projectile.tileCollide = false;
            Projectile.timeLeft = AnchoredTicks;
            Array.Clear(Projectile.localNPCImmunity);
            Projectile.netUpdate = true;
        }

        private void Catch(Player owner)
        {
            if (Projectile.owner == Main.myPlayer)
                SoundEngine.PlaySound(SoundID.Item1 with { Pitch = 0.3f }, owner.Center);

            // Копьё легло в руку: короткий плеск и блик
            if (!Main.dedServ)
            {
                TideSpearFx.RingBurst(owner.MountedCenter, 10, 3.5f, 6f);
                SoAParticles.SpawnGlint(owner.MountedCenter, TideSpearFx.Foam, 14f, 10);
            }
            Projectile.Kill();
        }

        public override bool OnTileCollide(Vector2 oldVelocity)
        {
            // Влетело в потолок снизу — там доворот вниз выглядел бы нелепо
            bool plant = oldVelocity.Y > -0.5f;
            Projectile.Center -= Vector2.Normalize(oldVelocity) * 4f;
            EnterAnchored(plant);
            return false;
        }

        public override void ModifyHitNPC(NPC target, ref NPC.HitModifiers modifiers)
        {
            if (Phase == PhaseReturn)
                modifiers.FinalDamage *= ReturnDamageMultiplier;
            else if (Phase == PhaseAnchored)
                modifiers.FinalDamage *= StuckDamageMultiplier;

            // Пока копьё сидит в цели, тики урона не должны её пинать: иначе враг
            // отлетает каждые 14 тиков и катается по экрану вместе с копьём.
            // Отбрасывание остаётся только у самого входа (полёт) и у возврата.
            if (Phase == PhaseAnchored)
                modifiers.Knockback *= 0f;

            SoACombat.ApplySoakBonus(target, ref modifiers);
        }

        public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone)
        {
            SoACombat.Soak(target);

            if (Projectile.owner == Main.myPlayer)
                Main.player[Projectile.owner].GetModPlayer<RoyalRegaliaPlayer>().AddSlamDamage(damageDone);

            if (Phase != PhaseFlight)
            {
                // Сидящее в цели копьё режет её тиками, возврат бьёт навылет: всплеск поменьше
                if (!Main.dedServ)
                {
                    float angle = Phase == PhaseReturn ? Projectile.velocity.ToRotation() : Projectile.rotation - MathHelper.PiOver2;
                    TideSpearFx.Hit(Projectile.Center, angle, Phase == PhaseReturn ? 40f : 26f, false, 10);
                    TideSpearFx.SpraySplash(Projectile.Center, angle.ToRotationVector2(), 3, 3, 5f, 0.9f);
                }
                return;
            }

            // Первая же цель на пути принимает копьё: оно входит в неё и дальше едет
            // вместе с ней. Удар приливного рывка вдобавок вбивает цель на месте
            StickInto(target);
            if (slam)
                TideStunDebuff.Apply(target);
            EnterAnchored(false);
        }

        // Точку входа запоминаем смещением от центра цели: так копьё сидит в той же
        // части туши, а не съезжает в середину
        private void StickInto(NPC target)
        {
            stuckNpc = target.whoAmI;
            stuckNpcType = target.type;
            stuckOffset = Projectile.Center - target.Center;
            lastTargetCenter = target.Center;

            // Слишком глубоко внутрь крупной туши уходить не даём, иначе копьё пропадает
            float maxOffset = Math.Max(target.width, target.height) * 0.5f;
            if (stuckOffset.Length() > maxOffset)
                stuckOffset = Vector2.Normalize(stuckOffset) * maxOffset;
        }

        public override Color? GetAlpha(Color lightColor)
        {
            return Color.Lerp(lightColor, new Color(200, 235, 255), 0.35f);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            if (Phase == PhaseFlight)
                DrawFlightWater(front: false);

            Texture2D tex = TextureAssets.Projectile[Type].Value;
            Vector2 drawPos = Projectile.Center - Main.screenPosition;

            // Копьё уходит песком: по древку идёт фронт, пиксели за ним уже в полёте
            if (reforgeProgress > 0.001f)
            {
                SpearForge.DrawSprite(tex, SourcePose(tex), reforgeProgress, false, Projectile.GetAlpha(lightColor), 0f, false);
                return false;
            }

            Main.EntitySpriteDraw(tex, drawPos, null, Projectile.GetAlpha(lightColor),
                Projectile.rotation, tex.Size() / 2f, Projectile.scale, SpriteEffects.None, 0);
            if (Phase == PhaseFlight)
                DrawFlightWater(front: true);
            return false;
        }

        // Вода летящего копья: хвост позади (WakePass) и, на разгоне, бур вокруг наконечника
        // (SheathPass). Всё держится на фактической скорости: теряет её копьё — опадает и вода
        private void DrawFlightWater(bool front)
        {
            float speed = Projectile.velocity.Length();
            bool sheath = SpeedFxActive;
            if (speed < WakeMinSpeed || (front && !sheath))
                return;

            float intensity = SpeedIntensity;
            float angle = Projectile.velocity.ToRotation();
            Vector2 tip = Projectile.Center + Projectile.velocity.SafeNormalize(Vector2.UnitX)
                * (SpriteHalfLength * Projectile.scale);
            float seed = Projectile.identity * 0.6180339f % 1f;

            SpriteBatch sb = Main.spriteBatch;
            SoAVfx.BeginPixelImmediate(sb);
            if (!front)
            {
                float grow = MathHelper.Clamp(flightTicks / (float)WakeGrowTicks, 0f, 1f)
                    * MathHelper.Clamp(speed / SpeedFxThreshold, 0f, 1f);
                TideSpearFx.DrawWake(tip, angle, MathHelper.Lerp(WakeLength, WakeLengthFull, intensity) * grow,
                    MathHelper.Lerp(WakeWidth, WakeWidthFull, intensity), intensity, seed);
            }
            if (sheath)
                TideSpearFx.DrawSheath(tip, angle, 0.45f + 0.55f * intensity, flightTicks * SheathSpinPerTick, intensity >= 0.9f, front, seed);
            SoAVfx.EndPixelBatch(sb);
        }
    }
}
