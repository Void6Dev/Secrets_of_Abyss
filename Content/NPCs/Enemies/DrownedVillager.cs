using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent.Bestiary;
using Terraria.GameContent.ItemDropRules;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Systems;
using SoADev.Common.Systems.JungleLake;
using SoADev.Common.Utils;
using SoADev.Common.Players;
using SoADev.Content.Items.Consumables.Keys;
using SoADev.Content.Items.Materials.FishingDrops;
using SoADev.Content.Projectiles;

namespace SoADev.Content.NPCs.Enemies
{
    // Утонувший житель: ночью деревня возвращается к своим сваям, а дождливой ночью утонувшие
    // бредут по всей поверхности, в любом биоме (как ванильные зомби в дождь). Ходит ванильным ИИ зомби,
    // своё — рыбацкая сеть. Раз в ThrowCooldown, если игрок виден в 5–20 блоках, встаёт и замахивается:
    // дальняя рука с мокрым комом сети над плечом (кадр замаха — и есть предупреждение), потом
    // бросает сеть по дуге туда, где игрок будет. Накрыло — игрок в сетях (NettedPlayer):
    // еле идёт и не прыгает, а житель бредёт к нему. Сбили в воздух посреди замаха — бросок сорван.
    // Пока бросает, ванильный ИИ не крутится (PreAI); состояние броска — свои поля, их шлёт SendExtraAI:
    // ai[] занят ванильным бойцом.
    // Рассвет (днём на поверхности, когда ванильный зомби бросает цель и уходит): житель бредёт к
    // ближайшей глубокой воде — у деревни это озеро — и уходит под неё: медленно тонет и тает.
    // Над водой держит шаг и проваливается сквозь мостки, с палубы сходит с края. Воды рядом нет —
    // уходит, как ванильный зомби.
    // Спрайт по раскладке ванильного зомби, смотрит влево. Кадр 38x56: над головой 8 px пустоты
    // под ком сети в замахе, рисуется от низа, так что ходьба не сдвигается.
    // Кадры: 0 стоит / 0–5 ход / 2 в прыжке / 6 замах / 7 бросок.
    // Исходник — Docs/art_sources/DrownedVillager.aseprite.
    // Вариант кровавой луны — DrownedHauler: наследник со своим выходом из воды и сетью на верёвке
    internal class DrownedVillager : ModNPC
    {
        private const int FrameCount = 8;
        private const int WalkFrames = 6;
        private const int AirFrame = 2;
        private const int WindupFrame = 6;
        private const int ThrowFrame = 7;
        private const double WalkFrameSpeed = 7.0;
        private const int DripChanceDenominator = 14;

        // Сеть
        private const int WindupTicks = 40;
        private const int ThrowPoseTicks = 18;
        private const int FirstThrowMin = 90;
        private const int FirstThrowMax = 200;
        private const int ThrowCooldownMin = 260;
        private const int ThrowCooldownMax = 380;
        private const int InterruptCooldown = 90;
        private const float MaxThrowRange = 320f;
        private const float MaxRise = 160f;      // игрок выше на столько — не докинуть
        private const float MaxDrop = 140f;
        private const float NetSpeedX = 6.5f;
        private const int MinFlightTicks = 18;
        private const int MaxFlightTicks = 48;
        private const float MaxNetLift = 10.5f;
        private const int NetDamage = 5;
        private const int NetDamageExpert = 4;

        // Спавн
        private const float VillageChance = 0.5f;
        private const float RainChance = 0.15f;

        // Ключи домов деревни: 1 из N
        private const int NetmakerKeyChance = 6;
        private const int SpareKeyChance = 30;

        // Рассвет: уход под воду
        private const int WaterSearchTiles = 120;  // дальше воды не ищет
        private const int WaterSearchUp = 15;
        private const int WaterSearchDown = 25;
        private const int DeepWaterTiles = 3;      // лужа — не вода, в неё не уходят
        private const int WaterBelowTiles = 30;
        private const int MaxDeckTiles = 3;        // настил толще — уже грунт
        private const int SinkTicks = 90;
        private const float SinkSpeed = 0.8f;

        // Ком сети в кадре замаха и рука в кадре броска: мировые px от центра хитбокса по X
        // (вперёд — по взгляду) и от низа хитбокса по Y
        protected virtual float MinThrowRange => 80f;
        protected virtual Vector2 BundleOffset => new(-12f, -46f);
        protected virtual Vector2 HandOffset => new(17f, -28f);

        // 0 — ходит; 1..WindupTicks — замах; дальше ThrowPoseTicks — поза броска
        private int _throwTimer;
        private bool _heaved;         // звук замаха уже был: у каждого клиента свой, первый тик броска до него не доходит
        private int _cooldown = -1;   // -1 — ещё не задан (первый тик на сервере)

        // Рассвет: столбец воды, к которому идёт (-1 — ещё не искал, -2 — воды рядом нет)
        protected int _waterX = -1;
        protected bool _overWater;
        private int _sinkTimer;

        // Голос (ElevenLabs, out/drowned_el1). Стон звучит там же и так же часто, где ванильный ИИ зомби
        // стонал бы своим голосом (1 к 1000 тиков, у тягуна как у кровавого зомби 1 к 800): пока идёт
        // ванильный ИИ, хук глушит его стон и подставляет наш. Тягун говорит тем же голосом, ниже
        private const string SoundPath = "SoADev/Assets/Sounds/Tide/";
        protected static readonly SoundStyle MoanSound = new(SoundPath + "DrownedMoan", 1, 2) { Volume = 0.45f, PitchVariance = 0.15f, MaxInstances = 3 };
        private static readonly SoundStyle HeaveSound = new(SoundPath + "DrownedHeave", 1, 2) { Volume = 0.4f, PitchVariance = 0.1f, MaxInstances = 3 };
        private static readonly SoundStyle DeathGurgle = new(SoundPath + "DrownedDeath", 1, 2) { Volume = 0.6f, PitchVariance = 0.1f };
        private const int LegacyZombieMoan = 14;        // SoundEngine.PlaySound(14, x, y[, style]) в AI_003_Fighters
        protected virtual float VoicePitch => 0f;
        private static DrownedVillager _vanillaAiRunning;

        public override void Load() => On_SoundEngine.PlaySound_int_int_int_int_float_float += SwapZombieMoan;

        private static SoundEffectInstance SwapZombieMoan(On_SoundEngine.orig_PlaySound_int_int_int_int_float_float orig,
            int type, int x, int y, int style, float volumeScale, float pitchOffset)
        {
            if (_vanillaAiRunning == null || type != LegacyZombieMoan)
                return orig(type, x, y, style, volumeScale, pitchOffset);
            SoundEngine.PlaySound(MoanSound with { Pitch = _vanillaAiRunning.VoicePitch }, _vanillaAiRunning.NPC.Top);
            return null;
        }

        protected bool Server => Main.netMode != NetmodeID.MultiplayerClient;
        protected bool Throwing => _throwTimer > 0;

        // Ровно когда ванильный зомби перестаёт выбирать цель: день на поверхности, но не в
        // затмение и не на кладбище. Ванильный ИИ при этом ведёт его по direction — его и задаём
        // (проверка смотрит в Main.player[target] — до первой цели его там нет)
        protected bool Leaving => NPC.target >= 0 && NPC.target <= Main.maxPlayers
            && !NPC.DespawnEncouragement_AIStyle3_Fighters_NotDiscouraged(NPCID.Zombie, NPC.position, NPC);

        public override void SetStaticDefaults()
        {
            Main.npcFrameCount[Type] = FrameCount;
        }

        public override void SetDefaults()
        {
            NPC.width = 18;
            NPC.height = 40;
            NPC.damage = 22;
            NPC.defense = 8;
            NPC.lifeMax = 80;
            NPC.HitSound = SoundID.NPCHit1;
            NPC.DeathSound = DeathGurgle with { Pitch = VoicePitch };
            NPC.value = 120f;
            NPC.knockBackResist = 0.35f;
            NPC.aiStyle = NPCAIStyleID.Fighter;
            AIType = NPCID.Zombie;
        }

        public override void SetBestiary(BestiaryDatabase database, BestiaryEntry bestiaryEntry)
        {
            bestiaryEntry.Info.AddRange(
            [
                BestiaryDatabaseNPCsPopulator.CommonTags.SpawnConditions.Biomes.Jungle,
                BestiaryDatabaseNPCsPopulator.CommonTags.SpawnConditions.Times.NightTime,
                BestiaryDatabaseNPCsPopulator.CommonTags.SpawnConditions.Events.Rain,
                new FlavorTextBestiaryInfoElement("Mods.SoADev.NPCs.DrownedVillager.Bestiary")
            ]);
        }

        public override float SpawnChance(NPCSpawnInfo spawnInfo)
        {
            // Ночью — у своей деревни
            if (!Main.dayTime && JungleLakeWorldData.IsNear(spawnInfo.SpawnTileX, spawnInfo.SpawnTileY, 30))
                return VillageChance;

            // Дождливой ночью — где угодно на поверхности
            if (!Main.dayTime && Main.raining && spawnInfo.SpawnTileY <= Main.worldSurface && !spawnInfo.Water
                && !spawnInfo.Sky && !spawnInfo.Invasion)
                return RainChance;

            return 0f;
        }

        public override void ModifyNPCLoot(NPCLoot npcLoot)
        {
            npcLoot.Add(ItemDropRule.Common(ModContent.ItemType<SunkenTackle>(), 2, 1, 2));
            // Справочник рыбака — вещь, которую житель носил при себе
            npcLoot.Add(ItemDropRule.Common(ItemID.FishermansGuide, 60));
            npcLoot.Add(ItemDropRule.ByCondition(new ResidentKeyDrop(VillageResident.Netmaker),
                ModContent.ItemType<NetmakerKey>(), NetmakerKeyChance));
            npcLoot.Add(ItemDropRule.ByCondition(new ResidentKeyDrop(VillageResident.Diver, spare: true),
                ModContent.ItemType<DiverKey>(), SpareKeyChance));
        }

        public override bool PreAI()
        {
            bool vanilla = PreAIOwn();
            _vanillaAiRunning = vanilla ? this : null;    // снимается в AI(), сразу после ванильного ИИ
            return vanilla;
        }

        private bool PreAIOwn()
        {
            bool leaving = Leaving || _sinkTimer > 0;
            if (Server)
            {
                if (_cooldown < 0)
                    _cooldown = Main.rand.Next(FirstThrowMin, FirstThrowMax);
                else if (_cooldown > 0 && !Throwing)
                    _cooldown--;

                if (!Throwing && !leaving && _cooldown == 0 && CanStartThrow())
                {
                    _throwTimer = 1;
                    NPC.netUpdate = true;
                }
            }

            if (Throwing)
            {
                UpdateThrow();
                return false;
            }
            _heaved = false;

            if (!leaving)
            {
                _waterX = -1;
                _overWater = false;
                return true;
            }
            return UpdateLeaving();
        }

        // Ванильный ИИ продолжает ходьбу и прыжки, мы только выбираем сторону
        private bool UpdateLeaving()
        {
            if (_sinkTimer > 0 || DeepInWater())
            {
                Sink();
                return false;
            }

            // Над водой — держит шаг: с палубы сойдёт с края, мостки (платформы) пропустят вниз,
            // в стену хижины упрётся — ванильный боец сам развернётся
            _overWater = OverWater();
            if (_overWater)
                return true;

            if (_waterX == -1)
                _waterX = FindWaterColumn();
            if (_waterX >= 0)
            {
                float dx = _waterX * 16 + 8 - NPC.Center.X;
                // Дошёл, а воды под ногами нет (она глубже, под землёй) — уходит, как зомби
                if (Math.Abs(dx) < 16f)
                    _waterX = -2;
                else
                    NPC.direction = dx > 0f ? 1 : -1;
            }
            return true;
        }

        public override bool? CanFallThroughPlatforms() => _overWater ? true : null;

        // Вода по пояс: середина хитбокса уже в воде
        protected bool DeepInWater()
        {
            Point mid = NPC.Center.ToTileCoordinates();
            return NPC.wet && !NPC.lavaWet && !NPC.honeyWet && !NPC.shimmerWet
                && WorldGen.InWorld(mid.X, mid.Y, 1) && WaterShore.IsWater(mid.X, mid.Y);
        }

        // Под ногами озеро: вода у ног или ниже, по пути — самое большее тонкий настил
        // (палуба, пол хижины). Толща грунта — уже не «над водой»
        protected bool OverWater()
        {
            int x = (int)(NPC.Center.X / 16f);
            int feet = (int)((NPC.Bottom.Y - 1f) / 16f);
            int solid = 0;
            for (int y = feet; y < feet + WaterBelowTiles; y++)
            {
                if (!WorldGen.InWorld(x, y, 1))
                    return false;
                if (WaterShore.IsWater(x, y))
                    return true;
                if (WaterShore.BlocksFall(x, y) && ++solid > MaxDeckTiles)
                    return false;
            }
            return false;
        }

        // Ближайший столбец с открытой глубокой водой, в обе стороны. open — только там, где между
        // ногами и водой нет настила
        protected int FindWaterColumn(bool open = false)
        {
            Point at = NPC.Center.ToTileCoordinates();
            for (int d = 0; d <= WaterSearchTiles; d++)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    if (d == 0 && side > 0)
                        continue;
                    int x = at.X + d * side;
                    if (WaterShore.TryGetSurface(x, at.Y, WaterSearchUp, WaterSearchDown, out int top, DeepWaterTiles)
                        && (!open || OpenDown(x, at.Y, top)))
                        return x;
                }
            }
            return -2;
        }

        private static bool OpenDown(int x, int from, int to)
        {
            for (int y = from; y < to; y++)
            {
                if (WaterShore.BlocksFall(x, y))
                    return false;
            }
            return true;
        }

        // Уходит под воду: медленно тонет, тает и исчезает без добычи
        protected void Sink()
        {
            if (_sinkTimer == 0)
            {
                if (Main.netMode != NetmodeID.Server)
                    SoundEngine.PlaySound(SoundID.SplashWeak with { Volume = 0.6f, Pitch = -0.5f }, NPC.Center);
                if (Server)
                    NPC.netUpdate = true;
            }
            _sinkTimer++;

            NPC.velocity.X *= 0.9f;
            NPC.velocity.Y = Math.Min(NPC.velocity.Y, SinkSpeed);
            NPC.alpha = Math.Min(255, _sinkTimer * 255 / SinkTicks);

            if (Main.netMode != NetmodeID.Server && Main.rand.NextBool(4))
            {
                Dust bubble = Dust.NewDustDirect(NPC.position, NPC.width, NPC.height / 2, DustID.BreatheBubble);
                bubble.velocity = new Vector2(Main.rand.NextFloat(-0.3f, 0.3f), -Main.rand.NextFloat(0.8f, 1.6f));
            }

            if (_sinkTimer >= SinkTicks && Server)
            {
                NPC.active = false;
                if (Main.netMode == NetmodeID.Server)
                    NetMessage.SendData(MessageID.SyncNPC, -1, -1, null, NPC.whoAmI);
            }
        }

        // Ванильный зомби поворачивает спрайт в своей анимации (VanillaFindFrame), а у нас свой
        // FindFrame — без этого житель всегда смотрит в одну сторону. Как у зомби: только на земле
        public override void AI()
        {
            _vanillaAiRunning = null;
            if (NPC.velocity.Y == 0f && NPC.direction != 0)
                NPC.spriteDirection = NPC.direction;
        }

        private bool CanStartThrow()
        {
            if (NPC.velocity.Y != 0f || NPC.wet || NPC.confused || NPC.target < 0 || NPC.target >= Main.maxPlayers)
                return false;
            Player target = Main.player[NPC.target];
            if (!target.active || target.dead || target.HasBuff<Content.Buffs.NettedDebuff>())
                return false;

            Vector2 to = target.Center - NPC.Center;
            float dx = Math.Abs(to.X);
            if (dx < MinThrowRange || dx > MaxThrowRange || to.Y < -MaxRise || to.Y > MaxDrop)
                return false;
            return Collision.CanHitLine(NPC.Top + new Vector2(0f, 8f), 1, 1, target.Center, 1, 1);
        }

        private void UpdateThrow()
        {
            Player target = Main.player[NPC.target];
            bool targetValid = target.active && !target.dead;

            NPC.velocity.X *= 0.8f;
            if (targetValid && _throwTimer <= WindupTicks)
                NPC.direction = NPC.spriteDirection = target.Center.X > NPC.Center.X ? 1 : -1;

            // Сбили с ног посреди замаха — бросок сорван
            if (_throwTimer <= WindupTicks && NPC.velocity.Y != 0f)
            {
                EndThrow(InterruptCooldown);
                return;
            }

            if (!_heaved && _throwTimer < WindupTicks && Main.netMode != NetmodeID.Server)
            {
                _heaved = true;
                SoundEngine.PlaySound(SoundID.SplashWeak with { Volume = 0.55f, Pitch = -0.4f }, NPC.Center);
                SoundEngine.PlaySound(HeaveSound with { Pitch = VoicePitch }, NPC.Top);
            }

            // Мокрый ком сети капает, пока житель замахивается
            if (_throwTimer < WindupTicks && Main.netMode != NetmodeID.Server && Main.rand.NextBool(3))
            {
                Dust drip = Dust.NewDustPerfect(BodyPoint(BundleOffset) + Main.rand.NextVector2Circular(6f, 4f), DustID.Water);
                drip.velocity = new Vector2(0f, Main.rand.NextFloat(0.5f, 1.5f));
            }

            if (_throwTimer == WindupTicks)
            {
                if (Main.netMode != NetmodeID.Server)
                    SoundEngine.PlaySound(SoundID.Item1 with { Volume = 0.8f, Pitch = -0.5f }, NPC.Center);
                if (Server && targetValid)
                    ThrowNet(target);
            }

            _throwTimer++;
            if (_throwTimer > WindupTicks + ThrowPoseTicks)
                EndThrow(Main.rand.Next(ThrowCooldownMin, ThrowCooldownMax));
        }

        protected void EndThrow(int cooldown)
        {
            _throwTimer = 0;
            if (Server)
            {
                _cooldown = cooldown;
                NPC.netUpdate = true;
            }
        }

        // Точка в кадре: X — вперёд по взгляду, Y — от низа хитбокса
        protected Vector2 BodyPoint(Vector2 offset)
            => new(NPC.Center.X + offset.X * NPC.spriteDirection, NPC.Bottom.Y + offset.Y + NPC.gfxOffY);

        // По дуге с упреждением на половину полёта: стоящего накрывает, бегущего — если не свернёт
        private void ThrowNet(Player target)
        {
            Vector2 from = BodyPoint(HandOffset);
            float flightGuess = Math.Abs(target.Center.X - from.X) / NetSpeedX;
            Vector2 aim = target.Center + target.velocity * flightGuess * 0.5f;
            Vector2 to = aim - from;
            float t = MathHelper.Clamp(Math.Abs(to.X) / NetSpeedX, MinFlightTicks, MaxFlightTicks);
            Vector2 velocity = new(to.X / t, (to.Y - 0.5f * VillagerNet.Gravity * t * t) / t);
            velocity.Y = Math.Max(velocity.Y, -MaxNetLift);

            int damage = NPC.GetAttackDamage_ForProjectiles(NetDamage, NetDamageExpert);
            Projectile.NewProjectile(NPC.GetSource_FromAI(), from, velocity,
                ModContent.ProjectileType<VillagerNet>(), damage, 0f, Main.myPlayer, ai0: NPC.whoAmI + 1);
        }

        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.Write((byte)Math.Min(_throwTimer, 255));
            writer.Write((byte)Math.Min(_sinkTimer, 255));
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            _throwTimer = reader.ReadByte();
            _sinkTimer = reader.ReadByte();
        }

        // С жителя постоянно течёт вода: без этого он читается просто зомби
        public override void PostAI()
        {
            if (Main.netMode == NetmodeID.Server || !Main.rand.NextBool(DripChanceDenominator))
                return;

            Dust drip = Dust.NewDustDirect(NPC.position, NPC.width, NPC.height, DustID.Water);
            drip.velocity = new Vector2(0f, Main.rand.NextFloat(0.4f, 1.2f));
            drip.scale = Main.rand.NextFloat(0.7f, 1.1f);
        }

        public override void FindFrame(int frameHeight)
        {
            if (Throwing)
            {
                NPC.frame.Y = frameHeight * (_throwTimer <= WindupTicks ? WindupFrame : ThrowFrame);
                NPC.frameCounter = 0.0;
                return;
            }

            // Уходит под воду стоя
            if (_sinkTimer > 0)
            {
                NPC.frame.Y = 0;
                NPC.frameCounter = 0.0;
                return;
            }

            // В прыжке — широкий шаг, как у ванильного зомби
            if (NPC.velocity.Y != 0f)
            {
                NPC.frame.Y = frameHeight * AirFrame;
                NPC.frameCounter = 0.0;
                return;
            }

            if (Math.Abs(NPC.velocity.X) < 0.1f)
            {
                NPC.frame.Y = 0;
                NPC.frameCounter = 0.0;
                return;
            }

            NPC.frameCounter += 1.0 + Math.Abs(NPC.velocity.X) * 0.35;
            if (NPC.frameCounter < WalkFrameSpeed)
                return;

            NPC.frameCounter = 0.0;
            NPC.frame.Y = (NPC.frame.Y + frameHeight) % (frameHeight * WalkFrames);
        }

        public override void HitEffect(NPC.HitInfo hit)
        {
            if (Main.netMode == NetmodeID.Server)
                return;

            int count = NPC.life <= 0 ? 14 : 4;
            for (int i = 0; i < count; i++)
            {
                Dust.NewDust(NPC.position, NPC.width, NPC.height, DustID.Water,
                    hit.HitDirection, -1f, 0, default, 1f);
            }

            // Кадр рисует ваниль: по центру по X, низ на 4 px ниже ступней, PNG смотрит влево
            if (NPC.life <= 0)
                BodyGores.Burst(NPC, "DrownedVillager", BodyGores.DrownedVillager,
                    new Vector2(NPC.Center.X, NPC.Bottom.Y + 4f + NPC.gfxOffY), new Vector2(19f, 56f), 38,
                    NPC.spriteDirection == 1, hit);
        }
    }
}
