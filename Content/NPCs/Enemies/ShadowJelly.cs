using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.GameContent.Bestiary;
using Terraria.GameContent.ItemDropRules;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Common.Graphics;
using SoA.Common.Systems;
using SoA.Content.Biomes;
using SoA.Content.Buffs;
using SoA.Content.Items.Materials;
using SoA.Content.Projectiles;

namespace SoA.Content.NPCs.Enemies
{
    // Медуза-тень: светящаяся мина. Не гонится — дрейфует по течениям Прилива и толкается
    // редкими сокращениями колокола, держится стайкой. Подплыл близко — свет гаснет,
    // потом нарастает (предупреждение), и бьёт разряд по радиусу. После разряда медуза
    // пустая: тёмная, без защиты и без контактного урона — окно для ответа.
    // Честная схема: подплыть, ударить, отплыть до заряда или переждать разряд снаружи
    internal class ShadowJelly : ModNPC, IStunReactive
    {
        private enum JellyState
        {
            Drift,
            Charge,
            Discharge,
            Spent,
            Hunt
        }

        // Спрайт — Docs/art_refs/shadowjelly/build_shadowjelly.py из листа PixelLab.
        // Кадры: 0–3 дрейф (щупальца колышутся), 4–7 заряд (колокол светлеет, мятные искры),
        // 8 пустая (тёмная). Замах и сжатие колокола при толчке — масштабом в PreDraw.
        // Под колоколом висят щупальца, поэтому кадр выше хитбокса: центр хитбокса — центр колокола
        private const int FrameCount = 9;
        private const int DriftFrames = 4;
        private const int ChargeFrame = 4;
        private const int SpentFrame = 8;
        private const float BellCenterFrameY = 28f;
        private const int PulseSquashTicks = 14;
        private const float PulseSquash = 0.14f;
        private const float WindupSpread = 0.16f;

        // Дрейф: скорость тянется к течению, сверху — толчки колокола
        private const float Drag = 0.972f;
        private const int PulsePeriod = 60;
        private const float PulseImpulse = 2.8f;
        private const float WanderUpBias = 1.1f;      // разброс вокруг «вверх»: медузы всплывают и тонут
        private const float NoticeRange = 340f;
        private const float BobAmplitude = 0.025f;

        // Охота: заметив игрока, бросается рывками. Колокол раскрывается (замах — видно, когда
        // уходить в сторону), рывок, скольжение до почти полной остановки, снова замах
        private const int HuntPeriod = 42;
        private const int WindupTicks = 14;
        private const float DashSpeed = 8f;
        private const float DashJitter = 0.15f;
        private const float HuntDrag = 0.95f;
        private const float LoseRange = 480f;

        // Заряд и разряд
        private const float TriggerRange = 110f;
        public const float DischargeRadius = 125f;
        private const int ChargeTicks = 54;
        private const int DimTicks = 18;              // первая треть заряда — свет гаснет
        public const int DischargeTicks = 90;         // поле держится полторы секунды
        private const int SpentTicks = 100;
        private const int CooldownTicks = 140;

        private const int ContactDamage = 14;
        private const int DischargeDamage = 22;
        private const int TetherDamage = 12;

        // Стайка связана током: соседки ближе LinkRange соединяются дугой (ShadowJellyTether),
        // пересёк — получил разряд. Дуга сама рвётся, если растянуть её дальше BreakRange
        private const float LinkRange = 150f;
        public const float BreakRange = 220f;
        private const int MaxLinks = 2;
        private const int LinkCheckTicks = 15;

        // Стайка: при обычном спавне рядом появляются ещё 1–2
        private const int SchoolMin = 1;
        private const int SchoolMax = 2;
        private const float SchoolSpread = 48f;

        private static readonly Color GlowColor = new(180, 80, 230);
        private static readonly Color SparkColor = new(146, 220, 186);
        private static readonly Color ArcColor = new(190, 170, 255);
        private static Asset<Texture2D> _glowMask;

        // NPC.ai синхронизирует ваниль
        private JellyState State
        {
            get => (JellyState)NPC.ai[0];
            set => NPC.ai[0] = (float)value;
        }

        private ref float Timer => ref NPC.ai[1];
        private ref float PulseTimer => ref NPC.ai[2];
        private ref float Cooldown => ref NPC.ai[3];

        private float ChargeProgress => State == JellyState.Charge ? 1f - Timer / ChargeTicks : 0f;

        public override void SetStaticDefaults()
        {
            Main.npcFrameCount[Type] = FrameCount;
        }

        public override void SetDefaults()
        {
            NPC.width = 40;
            NPC.height = 32;
            NPC.damage = ContactDamage;
            NPC.defense = 4;
            NPC.lifeMax = 60;
            NPC.HitSound = SoundID.NPCHit25;
            NPC.DeathSound = SoundID.NPCDeath28;
            NPC.value = 55f;
            NPC.knockBackResist = 0.6f;
            NPC.aiStyle = -1;
            NPC.noGravity = true;

            SpawnModBiomes = [ModContent.GetInstance<TideOfShadowsBiome>().Type];
        }

        public override void SetBestiary(BestiaryDatabase database, BestiaryEntry bestiaryEntry)
        {
            bestiaryEntry.Info.AddRange(
            [
                BestiaryDatabaseNPCsPopulator.CommonTags.SpawnConditions.Biomes.Ocean,
                new FlavorTextBestiaryInfoElement("Mods.SoA.NPCs.ShadowJelly.Bestiary")
            ]);
        }

        public override float SpawnChance(NPCSpawnInfo spawnInfo)
        {
            if (!spawnInfo.Player.InModBiome<TideOfShadowsBiome>() || !spawnInfo.Water)
                return 0f;
            // Медуза приходит стайкой — шанс ниже прежнего, чтобы воды не забивало
            return 0.25f;
        }

        public override void OnSpawn(IEntitySource source)
        {
            // Толчки у членов стайки не в такт
            PulseTimer = Main.rand.Next(PulsePeriod);

            // Стайку порождает только «вожак» — сами члены стайки новых не зовут
            if (Main.netMode == NetmodeID.MultiplayerClient
                || source is EntitySource_Parent { Entity: NPC parent } && parent.type == Type)
                return;

            int count = Main.rand.Next(SchoolMin, SchoolMax + 1);
            for (int i = 0; i < count; i++)
            {
                Vector2 at = NPC.Center + Main.rand.NextVector2Circular(SchoolSpread, SchoolSpread);
                if (!Collision.WetCollision(at - new Vector2(8f), 16, 16) || Collision.SolidCollision(at - new Vector2(12f), 24, 24))
                    continue;
                NPC.NewNPC(NPC.GetSource_FromThis(), (int)at.X, (int)at.Y, Type);
            }
        }

        public override void AI()
        {
            NPC.defense = State == JellyState.Spent ? 0 : NPC.defDefense;
            NPC.damage = State == JellyState.Spent ? 0 : ContactDamage;
            NPC.TargetClosest(faceTarget: false);
            Player target = Main.player[NPC.target];
            UpdateRotation(target);

            if (!NPC.wet)
            {
                // Вне воды не плавает: шлёпается обратно, заряд срывается
                NPC.velocity.Y = Math.Min(NPC.velocity.Y + 0.25f, 8f);
                NPC.velocity.X *= 0.95f;
                if (State == JellyState.Charge)
                {
                    State = JellyState.Drift;
                    Timer = 0f;
                }
                EmitLight();
                return;
            }

            if (Cooldown > 0f)
                Cooldown--;

            switch (State)
            {
                case JellyState.Drift:
                    UpdateDrift(target);
                    break;
                case JellyState.Hunt:
                    UpdateHunt(target);
                    break;
                case JellyState.Charge:
                    UpdateCharge();
                    break;
                case JellyState.Discharge:
                    UpdateDischarge();
                    break;
                case JellyState.Spent:
                    UpdateSpent();
                    break;
            }

            LinkSchool();
            EmitLight();
        }

        // Пустая медуза и медуза на суше току не проводят — так сеть и рвут: разряд или молот
        public bool CanTether => NPC.wet && State != JellyState.Spent;

        // Дугу заводит медуза с меньшим whoAmI — у пары она одна
        private void LinkSchool()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient || (Main.GameUpdateCount + NPC.whoAmI) % LinkCheckTicks != 0
                || !CanTether || ShadowJellyTether.LinksOf(NPC.whoAmI) >= MaxLinks)
                return;

            for (int i = NPC.whoAmI + 1; i < Main.maxNPCs; i++)
            {
                NPC other = Main.npc[i];
                if (!other.active || other.ModNPC is not ShadowJelly jelly || !jelly.CanTether
                    || Vector2.Distance(NPC.Center, other.Center) > LinkRange
                    || !Collision.CanHitLine(NPC.Center, 1, 1, other.Center, 1, 1)
                    || ShadowJellyTether.Linked(NPC.whoAmI, i) || ShadowJellyTether.LinksOf(i) >= MaxLinks)
                    continue;

                int damage = NPC.GetAttackDamage_ForProjectiles(TetherDamage, TetherDamage * 0.75f);
                Projectile.NewProjectile(NPC.GetSource_FromAI(), (NPC.Center + other.Center) / 2f, Vector2.Zero,
                    ModContent.ProjectileType<ShadowJellyTether>(), damage, 0f, Main.myPlayer, ai0: NPC.whoAmI, ai1: i);
                if (ShadowJellyTether.LinksOf(NPC.whoAmI) >= MaxLinks)
                    return;
            }
        }

        private void UpdateDrift(Player target)
        {
            Drift(Drag);

            // Толчок колокола: направление случайное, поэтому решает сервер и шлёт скорость
            PulseTimer++;
            if (PulseTimer >= PulsePeriod)
            {
                PulseTimer = 0f;
                if (Main.netMode != NetmodeID.MultiplayerClient)
                {
                    NPC.velocity += WanderDirection();
                    NPC.netUpdate = true;
                }
                PlayPulseEffects(false);
            }

            if (!target.active || target.dead)
            {
                NPC.EncourageDespawn(300);
                return;
            }

            if (TryStartCharge(target) || Main.netMode == NetmodeID.MultiplayerClient || !CanSee(target, NoticeRange))
                return;

            // Заметила — сразу замах, без долгой паузы
            State = JellyState.Hunt;
            PulseTimer = HuntPeriod - WindupTicks - 6;
            NPC.netUpdate = true;
        }

        // Рывки к игроку. Направление — в момент рывка, с небольшим разбросом: от рывка уходят вбок
        private void UpdateHunt(Player target)
        {
            Drift(HuntDrag);

            PulseTimer++;
            if (PulseTimer >= HuntPeriod)
            {
                PulseTimer = 0f;
                if (Main.netMode != NetmodeID.MultiplayerClient)
                {
                    Vector2 toward = (target.Center - NPC.Center).SafeNormalize(-Vector2.UnitY);
                    NPC.velocity = toward.RotatedBy(Main.rand.NextFloat(-DashJitter, DashJitter)) * DashSpeed;
                    NPC.netUpdate = true;
                }
                PlayPulseEffects(true);
            }

            if (TryStartCharge(target) || Main.netMode == NetmodeID.MultiplayerClient)
                return;

            if (!target.active || target.dead || !CanSee(target, LoseRange))
            {
                State = JellyState.Drift;
                PulseTimer = 0f;
                NPC.netUpdate = true;
            }
        }

        private bool TryStartCharge(Player target)
        {
            if (Cooldown > 0f || Main.netMode == NetmodeID.MultiplayerClient || !CanSee(target, TriggerRange))
                return false;

            State = JellyState.Charge;
            Timer = ChargeTicks;
            NPC.netUpdate = true;
            return true;
        }

        private bool CanSee(Player target, float range)
        {
            return target.active && !target.dead
                && Vector2.Distance(NPC.Center, target.Center) < range
                && Collision.CanHitLine(NPC.position, NPC.width, NPC.height, target.position, target.width, target.height);
        }

        // Блуждание: в основном вверх-вниз, у поверхности — только вниз
        private Vector2 WanderDirection()
        {
            float angle = -MathHelper.PiOver2 + Main.rand.NextFloat(-WanderUpBias, WanderUpBias);
            Vector2 direction = angle.ToRotationVector2();
            if (Main.rand.NextBool(3) || NearSurface())
                direction.Y = Math.Abs(direction.Y);
            return direction * PulseImpulse;
        }

        // Охотясь, плывёт колоколом вперёд и на замахе разворачивается к цели;
        // в остальное время держится почти прямо. Только картинка — у каждого своя
        private void UpdateRotation(Player target)
        {
            float goal;
            if (State == JellyState.Hunt && PulseTimer > HuntPeriod - WindupTicks)
                goal = (target.Center - NPC.Center).ToRotation() + MathHelper.PiOver2;
            else if (State == JellyState.Hunt && NPC.velocity.Length() > 1f)
                goal = NPC.velocity.ToRotation() + MathHelper.PiOver2;
            else
                goal = MathHelper.Clamp(NPC.velocity.X * 0.08f, -0.3f, 0.3f);
            NPC.rotation = NPC.rotation.AngleLerp(goal, 0.15f);
        }

        // Скорость тянется к течению Прилива; поверх — лёгкое покачивание
        private void Drift(float drag)
        {
            Vector2 current = TideCurrents.At(NPC.Center);
            NPC.velocity = NPC.velocity * drag + current * (1f - drag);
            NPC.velocity.Y += (float)Math.Sin((Main.GameUpdateCount + NPC.whoAmI * 53) * 0.05f) * BobAmplitude;

            // Обычным дрейфом из воды не выходит
            if (NPC.velocity.Y < 0f && NearSurface())
                NPC.velocity.Y *= 0.8f;
        }

        // Замирает, свет гаснет, потом разгорается с дрожью, искры стягиваются к колоколу
        private void UpdateCharge()
        {
            Timer--;
            NPC.velocity *= 0.9f;

            if (Main.netMode != NetmodeID.Server)
            {
                if (Timer == ChargeTicks - 1)
                    SoundEngine.PlaySound(SoundID.DD2_LightningBugZap with { Volume = 0.6f, Pitch = -0.5f }, NPC.Center);

                if (ChargeTicks - Timer > DimTicks && Main.rand.NextBool(2))
                {
                    Vector2 from = NPC.Center + Main.rand.NextVector2CircularEdge(DischargeRadius * 0.7f, DischargeRadius * 0.7f);
                    Dust spark = Dust.NewDustPerfect(from, DustID.TintableDustLighted, (NPC.Center - from) * 0.08f,
                        newColor: SparkColor);
                    spark.noGravity = true;
                    spark.scale = 0.9f;
                }
            }

            if (Timer > 0f)
                return;

            State = JellyState.Discharge;
            Timer = DischargeTicks;
            SoundEngine.PlaySound(SoundID.Item94 with { Volume = 0.7f, Pitch = 0.3f }, NPC.Center);

            if (Main.netMode != NetmodeID.MultiplayerClient)
            {
                int damage = NPC.GetAttackDamage_ForProjectiles(DischargeDamage, DischargeDamage * 0.75f);
                // ai0 — медуза: поле держится на ней и гаснет, если её убить
                Projectile.NewProjectile(NPC.GetSource_FromAI(), NPC.Center, Vector2.Zero,
                    ModContent.ProjectileType<ShadowJellyDischarge>(), damage, 3f, Main.myPlayer, ai0: NPC.whoAmI);
                NPC.netUpdate = true;
            }
        }

        // Держит поле: висит на месте, пока оно трещит
        private void UpdateDischarge()
        {
            Timer--;
            NPC.velocity *= 0.85f;
            if (Timer > 0f)
                return;

            State = JellyState.Spent;
            Timer = SpentTicks;
        }

        // Пустая: тёмная, медленно тонет, защиты нет
        private void UpdateSpent()
        {
            Timer--;
            NPC.velocity.X *= 0.96f;
            NPC.velocity.Y = Math.Min(NPC.velocity.Y + 0.02f, 0.7f);

            if (Timer > 0f)
                return;

            State = JellyState.Drift;
            Cooldown = CooldownTicks;
            PulseTimer = PulsePeriod - 10; // первый толчок — сразу, «ожила»
        }

        // Поле разряда держится, только пока медуза в разряде
        public bool Discharging => State == JellyState.Discharge;

        // Оглушение молотом — поза «пустой»: тёмная, тонет, без защиты. Заряд срывается,
        // идущее поле гаснет (ShadowJellyDischarge следит за Discharging)
        public bool TryEnterStun(int ticks)
        {
            State = JellyState.Spent;
            Timer = ticks;
            NPC.netUpdate = true;
            return true;
        }

        private bool NearSurface()
        {
            return !Collision.WetCollision(NPC.position - new Vector2(0f, 24f), NPC.width, 8);
        }

        // Яркость: 1 — обычное свечение. Заряд: гаснет до 0.1, потом разгорается до 1.8 с дрожью
        private float GlowIntensity()
        {
            float time = Main.GlobalTimeWrappedHourly;
            switch (State)
            {
                case JellyState.Charge:
                    float elapsed = ChargeTicks - Timer;
                    if (elapsed < DimTicks)
                        return MathHelper.Lerp(1f, 0.1f, elapsed / DimTicks);
                    float rise = (elapsed - DimTicks) / (ChargeTicks - DimTicks);
                    return 0.1f + rise * rise * 1.7f + 0.25f * rise * (float)Math.Sin(time * 60f);
                case JellyState.Discharge:
                    return 1.6f + 0.4f * (float)Math.Sin(time * 50f);
                case JellyState.Spent:
                    float recover = Math.Max(0f, 1f - Timer / SpentTicks);
                    return 0.05f + recover * recover * 0.5f;
                default:
                    return 0.85f + 0.15f * (float)Math.Sin(time * 2f + NPC.whoAmI);
            }
        }

        private void EmitLight()
        {
            Lighting.AddLight(NPC.Center, GlowColor.ToVector3() * (0.55f * GlowIntensity()));
        }

        private void PlayPulseEffects(bool dash)
        {
            if (Main.netMode == NetmodeID.Server)
                return;

            if (dash)
                SoundEngine.PlaySound(SoundID.SplashWeak with { Volume = 0.6f, Pitch = 0.4f }, NPC.Center);

            // Колокол выталкивает воду назад — пузырьки из-под юбки, с поворотом
            Vector2 back = (NPC.rotation + MathHelper.PiOver2).ToRotationVector2();
            Vector2 side = back.RotatedBy(MathHelper.PiOver2);
            for (int i = 0; i < (dash ? 5 : 2); i++)
            {
                Dust bubble = Dust.NewDustPerfect(NPC.Center + back * 14f + side * Main.rand.NextFloat(-10f, 10f),
                    DustID.BreatheBubble, back * Main.rand.NextFloat(0.5f, dash ? 2.5f : 1.2f) + side * Main.rand.NextFloat(-0.3f, 0.3f));
                bubble.scale = 0.7f;
            }
        }

        public override void FindFrame(int frameHeight)
        {
            int frame;
            switch (State)
            {
                case JellyState.Charge:
                    // Пока свет гаснет — тёмный кадр, дальше искры: сперва слабые, потом колокол горит
                    float elapsed = ChargeTicks - Timer;
                    if (elapsed < DimTicks)
                        frame = SpentFrame;
                    else
                    {
                        bool bright = elapsed - DimTicks > (ChargeTicks - DimTicks) / 2f;
                        frame = ChargeFrame + (bright ? 2 : 0) + (int)(Main.GameUpdateCount / 4 % 2);
                    }
                    break;
                case JellyState.Discharge:
                    frame = ChargeFrame + 2 + (int)(Main.GameUpdateCount / 3 % 2);
                    break;
                case JellyState.Spent:
                    // Под конец оживает чуть раньше первого толчка
                    frame = Timer > 20f ? SpentFrame : 0;
                    break;
                default:
                    frame = (int)((Main.GameUpdateCount + NPC.whoAmI * 7) / 8 % DriftFrames);
                    break;
            }
            NPC.frame.Y = frame * frameHeight;
        }

        // Замах перед рывком — колокол раскрывается вширь; толчок — сжимается и вытягивается
        // вдоль хода (спрайт повёрнут колоколом вперёд, так что «вдоль» — это его Y)
        private Vector2 DrawScale()
        {
            float stretch = 0f;
            if (State == JellyState.Hunt && PulseTimer > HuntPeriod - WindupTicks)
                stretch = -WindupSpread * (PulseTimer - (HuntPeriod - WindupTicks)) / WindupTicks;
            else if ((State == JellyState.Drift || State == JellyState.Hunt) && PulseTimer < PulseSquashTicks)
                stretch = PulseSquash * (1f - PulseTimer / PulseSquashTicks);
            return NPC.scale * new Vector2(1f - stretch, 1f + stretch);
        }

        public override bool PreDraw(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            Texture2D texture = TextureAssets.Npc[Type].Value;
            float glow = GlowIntensity();
            Vector2 origin = new(NPC.frame.Width / 2f, BellCenterFrameY);
            Vector2 at = NPC.Center - screenPos;
            Vector2 scale = DrawScale();
            if (State == JellyState.Charge && ChargeTicks - Timer > DimTicks)
                at += Main.rand.NextVector2Circular(1f, 1f) * (1f + ChargeProgress);

            if (NPC.IsABestiaryIconDummy)
            {
                spriteBatch.Draw(texture, at, NPC.frame, Color.White, 0f, origin, NPC.scale, SpriteEffects.None, 0f);
                return false;
            }

            Texture2D soft = SoAVfx.SoftGlow;

            // Электрическое поле ровно в радиус разряда: всю зарядку видно, куда не соваться
            if (State == JellyState.Charge)
            {
                SoAVfx.BeginAlphaImmediate(spriteBatch);
                SoAVfx.DrawElectricField(spriteBatch, NPC.Center, DischargeRadius * 2f, ChargeProgress, ArcColor);
                SoAVfx.EndAdditive(spriteBatch);
            }

            // Ореол вокруг колокола
            spriteBatch.Draw(soft, at, null, SoAVfx.Additive(GlowColor * (0.3f * glow)), 0f, soft.Size() / 2f,
                (56f + 30f * glow) / soft.Width, SpriteEffects.None, 0f);

            // Медуза светится сама: в чёрной воде её видно силуэтом своего цвета
            Color self = Color.Lerp(Color.Black, GlowColor, MathHelper.Clamp(0.55f * glow, 0f, 1f));
            Color body = new(Math.Max(drawColor.R, self.R), Math.Max(drawColor.G, self.G), Math.Max(drawColor.B, self.B));
            spriteBatch.Draw(texture, at, NPC.frame, NPC.GetAlpha(NPC.GetNPCColorTintedByBuffs(body)), NPC.rotation,
                origin, scale, SpriteEffects.None, 0f);

            // Органы, кромка и кончики щупалец светятся сами и разгораются вместе с зарядом
            _glowMask ??= ModContent.Request<Texture2D>(Texture + "_Glow");
            spriteBatch.Draw(_glowMask.Value, at, NPC.frame, SoAVfx.Additive(Color.White * MathHelper.Clamp(0.7f * glow, 0f, 1f)),
                NPC.rotation, origin, scale, SpriteEffects.None, 0f);

            if (glow > 1f)
            {
                spriteBatch.Draw(texture, at, NPC.frame, SoAVfx.Additive(ArcColor * (0.5f * (glow - 1f))), NPC.rotation,
                    origin, scale, SpriteEffects.None, 0f);
            }

            return false;
        }

        public override void Unload()
        {
            _glowMask = null;
        }

        public override void ModifyNPCLoot(NPCLoot npcLoot)
        {
            npcLoot.Add(ItemDropRule.Common(ModContent.ItemType<DarkLumen>(), 1, 1, 2));
        }

        public override void HitEffect(NPC.HitInfo hit)
        {
            if (Main.netMode == NetmodeID.Server)
                return;

            int count = NPC.life <= 0 ? 18 : 3;
            for (int i = 0; i < count; i++)
            {
                Dust d = Dust.NewDustDirect(NPC.position, NPC.width, NPC.height, DustID.PurpleTorch);
                d.noGravity = true;
                d.velocity *= NPC.life <= 0 ? 1.8f : 0.8f;
            }
        }
    }
}
