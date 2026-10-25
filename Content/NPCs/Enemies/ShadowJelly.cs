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
            Spent
        }

        // Спрайт — Docs/art_refs/shadowjelly/make_shadowjelly.py. Кадры — один цикл колокола:
        // 0 расслаблен, 1 сжимается, 2 сжат, 3 расслабляется. Под колоколом висят щупальца,
        // поэтому кадр выше хитбокса: центр хитбокса — центр колокола
        private const int FrameCount = 4;
        private const float BellCenterFrameY = 11f;

        // Дрейф: скорость тянется к течению, сверху — толчки колокола
        private const float Drag = 0.972f;
        private const int PulsePeriod = 60;
        private const float PulseImpulse = 2.8f;
        private const float ApproachImpulse = 2.3f;   // к игроку — слабее: подплывает, а не гонится
        private const float ApproachJitter = 0.6f;
        private const float WanderUpBias = 1.1f;      // разброс вокруг «вверх»: медузы всплывают и тонут
        private const float NoticeRange = 340f;
        private const float BobAmplitude = 0.025f;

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

        // Стайка: при обычном спавне рядом появляются ещё 1–2
        private const int SchoolMin = 1;
        private const int SchoolMax = 2;
        private const float SchoolSpread = 48f;

        private static readonly Color GlowColor = new(150, 90, 255);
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
            NPC.width = 24;
            NPC.height = 28;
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

            EmitLight();
        }

        private void UpdateDrift(Player target)
        {
            Drift();

            // Толчок колокола: направление случайное, поэтому решает сервер и шлёт скорость
            PulseTimer++;
            if (PulseTimer >= PulsePeriod)
            {
                PulseTimer = 0f;
                if (Main.netMode != NetmodeID.MultiplayerClient)
                {
                    NPC.velocity += PulseDirection(target);
                    NPC.netUpdate = true;
                }
                PlayPulseEffects();
            }

            bool targetValid = target.active && !target.dead;
            if (!targetValid)
            {
                NPC.EncourageDespawn(300);
                return;
            }

            if (Cooldown <= 0f && Main.netMode != NetmodeID.MultiplayerClient
                && Vector2.Distance(NPC.Center, target.Center) < TriggerRange
                && Collision.CanHitLine(NPC.position, NPC.width, NPC.height, target.position, target.width, target.height))
            {
                State = JellyState.Charge;
                Timer = ChargeTicks;
                NPC.netUpdate = true;
            }
        }

        private Vector2 PulseDirection(Player target)
        {
            bool notice = target.active && !target.dead
                && Vector2.Distance(NPC.Center, target.Center) < NoticeRange
                && Collision.CanHitLine(NPC.position, NPC.width, NPC.height, target.position, target.width, target.height);

            if (notice)
            {
                Vector2 toward = (target.Center - NPC.Center).SafeNormalize(-Vector2.UnitY);
                return toward.RotatedBy(Main.rand.NextFloat(-ApproachJitter, ApproachJitter)) * ApproachImpulse;
            }

            // Блуждание: в основном вверх-вниз, у поверхности — только вниз
            float angle = -MathHelper.PiOver2 + Main.rand.NextFloat(-WanderUpBias, WanderUpBias);
            Vector2 direction = angle.ToRotationVector2();
            if (Main.rand.NextBool(3) || NearSurface())
                direction.Y = Math.Abs(direction.Y);
            return direction * PulseImpulse;
        }

        // Скорость тянется к течению Прилива; поверх — лёгкое покачивание
        private void Drift()
        {
            Vector2 current = TideCurrents.At(NPC.Center);
            NPC.velocity = NPC.velocity * Drag + current * (1f - Drag);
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
                    Dust spark = Dust.NewDustPerfect(from, DustID.PurpleTorch, (NPC.Center - from) * 0.08f);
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

        private void PlayPulseEffects()
        {
            if (Main.netMode == NetmodeID.Server)
                return;

            // Колокол выталкивает воду вниз — пара пузырьков из-под юбки
            for (int i = 0; i < 2; i++)
            {
                Dust bubble = Dust.NewDustPerfect(NPC.Bottom + new Vector2(Main.rand.NextFloat(-8f, 8f), -4f),
                    DustID.BreatheBubble, new Vector2(Main.rand.NextFloat(-0.3f, 0.3f), Main.rand.NextFloat(0.5f, 1.2f)));
                bubble.scale = 0.7f;
            }
        }

        // Кадр следует за толчком: сжатие ровно в момент толчка, а не по своему таймеру
        public override void FindFrame(int frameHeight)
        {
            int frame;
            if (State == JellyState.Charge)
                frame = (int)(Main.GameUpdateCount / 3 % FrameCount);   // на заряде колокол трепещет
            else if (State == JellyState.Spent)
                frame = 0;
            else if (PulseTimer < 8f)
                frame = 2;
            else if (PulseTimer < 18f)
                frame = 3;
            else if (PulseTimer > PulsePeriod - 8f)
                frame = 1;
            else
                frame = 0;
            NPC.frame.Y = frame * frameHeight;
        }

        public override bool PreDraw(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            Texture2D texture = TextureAssets.Npc[Type].Value;
            float glow = GlowIntensity();
            Vector2 origin = new(NPC.frame.Width / 2f, BellCenterFrameY);
            Vector2 at = NPC.Center - screenPos;
            float scale = NPC.scale;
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
            spriteBatch.Draw(texture, at, NPC.frame, NPC.GetAlpha(NPC.GetNPCColorTintedByBuffs(body)), 0f,
                origin, scale, SpriteEffects.None, 0f);

            // Органы, кромка и кончики щупалец светятся сами и разгораются вместе с зарядом
            _glowMask ??= ModContent.Request<Texture2D>(Texture + "_Glow");
            spriteBatch.Draw(_glowMask.Value, at, NPC.frame, SoAVfx.Additive(Color.White * MathHelper.Clamp(0.7f * glow, 0f, 1f)),
                0f, origin, scale, SpriteEffects.None, 0f);

            if (glow > 1f)
            {
                spriteBatch.Draw(texture, at, NPC.frame, SoAVfx.Additive(ArcColor * (0.5f * (glow - 1f))), 0f,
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
