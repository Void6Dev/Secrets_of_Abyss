using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.GameContent.Bestiary;
using Terraria.GameContent.ItemDropRules;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Systems;
using SoADev.Common.Utils;
using SoADev.Content.Buffs;
using SoADev.Content.Items.Materials.FishingDrops;
using SoADev.Content.NPCs.Bosses;
using SoADev.Content.Projectiles;

namespace SoADev.Content.NPCs.Enemies
{
    // Утонувший тягун: житель, которого подняла кровавая луна. Ходит и кидает сеть, как обычный
    // (DrownedVillager), но быстрее, и сеть у него на швартове:
    //   выход: вода кипит красным (BoilTicks — предупреждение), он выпрыгивает на берег или мостки;
    //   накрыл — пятится к ближайшей воде и тащит игрока за собой (MooringLine), уходит под неё:
    //     в сети не всплыть. Вырваться: порвать сеть рывками (NettedPlayer), перерубить швартов
    //     или снять HaulBreakShare здоровья самому тягуну — его шатает;
    //   воды рядом нет — упирается и подтягивает к себе.
    // Свалился в воду сам — не бредёт по дну, а уходит вглубь и выпрыгивает у игрока (тот же выход).
    // Зов старосты (Moor): после выхода цепляет швартов к нему и держит, пока верёвка цела.
    // Появляется только из воды: BloodTideSystem. Спрайт рисованный, смотрит влево; кадры 0–7 — раскладка
    // жителя, 8–9 тянет, 10 прыжок из воды. Исходник — Docs/art_sources/DrownedHauler.aseprite;
    // кадр 0 нарисован пользователем, остальные кадры, свечение и горы выведены из него (~/.cache/soa-art/bloodmoon/hauler3.py)
    internal class DrownedHauler : DrownedVillager, INetThrower, ILineHolder, IStunReactive
    {
        private enum Mode : byte
        {
            Roam,
            Rise,     // кипит вода, потом прыжок по дуге
            Haul,     // тащит игрока
            Moor,     // держит старосту
            Dazed
        }

        private const int FrameCount = 11;
        private const int FrameHaulFirst = 8;
        private const int FrameRise = 10;
        private const int HaulStepTicks = 14;

        private const float WalkSpeed = 1.75f;
        private const int BoilTicks = 55;
        private const int HopTicks = 34;
        private const float HopHeight = 70f;
        private const float BoilDropSpacing = 16f;    // капля за тик на столько px полуширины
        private const float BoilDepth = 70f;          // ждёт прыжка на этой глубине
        private const int DiveFadeTicks = 14;
        private const int SwimTicks = 50;             // столько пробыл в воде — выныривает у игрока
        private const int SwimRetry = 60;             // берега не нашлось: снова ищет через столько
        private const int SiteMin = 9;
        private const int SiteMax = 46;

        private const float HaulSpeed = 1.25f;
        private const float HaulSink = 1.1f;
        private const float HopVelocity = -6f;
        private const int HaulHopDelay = 12;          // пока не тронулся, «упёрся в стену» не считается
        private const int HaulMaxTicks = 420;
        private const int HaulOvershoot = 2;          // тайлов за кромку: иначе встанет на краю берега
        private const int FirstThrowMin = 20;
        private const int FirstThrowMax = 60;
        private const float HaulBreakShare = 0.24f;   // доля здоровья
        private const int DazeTicks = 80;
        private const int StumbleTicks = 35;
        private const int AfterHaulCooldown = 240;
        private const int ZombieArmGore = 4;          // ванильные куски зомби
        private const int ZombieLegGore = 5;

        private static readonly Vector3 EyeLight = new(0.32f, 0.05f, 0.04f);
        internal static readonly Color BloodWater = new(150, 26, 36);
        internal static readonly Color BloodFoam = new(255, 176, 150);

        private static Asset<Texture2D> _glow;

        private Mode _mode;
        private int _modeTimer;
        private ArcHop _hop;
        private Vector2 _swimFrom;     // откуда плывёт к месту прыжка; ноль — сразу там
        private int _wetTicks;
        private int _prey = -1;        // кого тащит
        private int _elder = -1;       // кого пришёл держать
        private int _lifeAtHaul;

        protected override float MinThrowRange => 44f;
        protected override Vector2 BundleOffset => new(-16f, -60f);
        protected override Vector2 HandOffset => new(20f, -42f);

        // Верёвка в руках в кадрах 8–9
        public Vector2 LineHand => BodyPoint(new Vector2(14f, -32f));

        protected override float VoicePitch => -0.25f;

        public override void Load() => _glow = ModContent.Request<Texture2D>(Texture + "_Glow");
        public override void Unload() => _glow = null;

        public override void SetStaticDefaults()
        {
            Main.npcFrameCount[Type] = FrameCount;
            NPCID.Sets.SpecificDebuffImmunity[Type][BuffID.Confused] = true;
            NPCID.Sets.NPCBestiaryDrawOffset.Add(Type, new NPCID.Sets.NPCBestiaryDrawModifiers { Velocity = 1f });
        }

        public override void SetDefaults()
        {
            base.SetDefaults();
            NPC.width = 22;
            NPC.height = 46;
            bool grown = BloodTideSystem.Grown;
            NPC.damage = grown ? 30 : 19;
            NPC.defense = grown ? 12 : 6;
            NPC.lifeMax = grown ? 170 : 90;
            NPC.value = 250f;
            NPC.knockBackResist = 0.25f;
            AIType = NPCID.BloodZombie;
        }

        public override void SetBestiary(BestiaryDatabase database, BestiaryEntry bestiaryEntry)
        {
            bestiaryEntry.Info.AddRange(
            [
                BestiaryDatabaseNPCsPopulator.CommonTags.SpawnConditions.Events.BloodMoon,
                BestiaryDatabaseNPCsPopulator.CommonTags.SpawnConditions.Times.NightTime,
                new FlavorTextBestiaryInfoElement("Mods.SoADev.NPCs.DrownedHauler.Bestiary")
            ]);
        }

        // Только из воды — BloodTideSystem
        public override float SpawnChance(NPCSpawnInfo spawnInfo) => 0f;

        public override void ModifyNPCLoot(NPCLoot npcLoot)
        {
            npcLoot.Add(ItemDropRule.Common(ModContent.ItemType<SunkenTackle>(), 1, 1, 3));
            npcLoot.Add(ItemDropRule.Common(ItemID.Rope, 2, 12, 24));
            npcLoot.Add(ItemDropRule.Common(ItemID.BloodMoonStarter, 100));
        }

        // Сервер. elder — номер старосты, который позвал, или -1
        public static NPC RiseFrom(Terraria.DataStructures.IEntitySource source, WaterShore.Site site, int elder = -1)
        {
            Vector2 below = site.Water + new Vector2(0f, BoilDepth);
            int index = NPC.NewNPC(source, (int)below.X, (int)below.Y, ModContent.NPCType<DrownedHauler>());
            if (index >= Main.maxNPCs)
                return null;
            NPC npc = Main.npc[index];
            var hauler = (DrownedHauler)npc.ModNPC;
            hauler._hop = new ArcHop { From = below, To = site.Land, Height = HopHeight, Ticks = HopTicks };
            hauler._elder = elder;
            hauler.SetMode(Mode.Rise);
            npc.Bottom = below;
            if (Main.netMode == NetmodeID.Server)
                NetMessage.SendData(MessageID.SyncNPC, number: index);
            return npc;
        }

        private void SetMode(Mode mode)
        {
            _mode = mode;
            _modeTimer = 0;
            if (Server)
                NPC.netUpdate = true;
        }

        public override bool PreAI()
        {
            _modeTimer++;
            NPC.noGravity = NPC.noTileCollide = _mode == Mode.Rise;
            NPC.waterMovementSpeed = _mode == Mode.Rise ? 1f : 0.5f;   // из-под воды по дуге — без вязкости
            NPC.dontTakeDamage = Hidden;
            // Связанного бьёт вполсилы: ему грозит вода, а не лапы
            NPC.damage = Hidden ? 0 : _mode == Mode.Haul ? NPC.defDamage / 2 : NPC.defDamage;
            Lighting.AddLight(NPC.Top + new Vector2(0f, 10f), EyeLight);

            switch (_mode)
            {
                case Mode.Rise:
                    UpdateRise();
                    return false;
                case Mode.Haul:
                    UpdateHaul();
                    return false;
                case Mode.Moor:
                    UpdateMoor();
                    return false;
                case Mode.Dazed:
                    if (_modeTimer == 1 && Main.netMode != NetmodeID.Server) // отбили добычу: охнул и шатается
                        SoundEngine.PlaySound(MoanSound with { Pitch = VoicePitch + 0.2f, Volume = 0.55f }, NPC.Top);
                    NPC.velocity.X *= 0.85f;
                    if (Server && _modeTimer >= DazeTicks)
                        SetMode(Mode.Roam);
                    return false;
                default:
                    if (Server && !Leaving && TrySwim())
                        return false;
                    return base.PreAI();
            }
        }

        private bool TrySwim()
        {
            _wetTicks = DeepInWater() ? _wetTicks + 1 : 0;
            if (_wetTicks < SwimTicks || NPC.target < 0 || NPC.target >= Main.maxPlayers)
                return false;
            _wetTicks = SwimTicks - SwimRetry;
            Player target = Main.player[NPC.target];
            if (!target.active || target.dead || target.wet
                || !WaterShore.TryFindSite(target.Center, SiteMin, SiteMax, 2, 3, out WaterShore.Site site))
                return false;
            _wetTicks = 0;
            _swimFrom = NPC.Bottom;
            _hop = new ArcHop { From = site.Water + new Vector2(0f, BoilDepth), To = site.Land, Height = HopHeight, Ticks = HopTicks };
            SetMode(Mode.Rise);
            return true;
        }

        public override void AI()
        {
            base.AI();
            NPC.velocity.X = MathHelper.Clamp(NPC.velocity.X, -WalkSpeed, WalkSpeed);
        }

        // ---------- выход из воды ----------

        private void UpdateRise()
        {
            if (_modeTimer <= BoilTicks)
            {
                NPC.velocity = Vector2.Zero;
                NPC.Bottom = _swimFrom == Vector2.Zero ? _hop.From
                    : Vector2.Lerp(_swimFrom, _hop.From, SoAEasing.SmoothStep(_modeTimer / (float)BoilTicks));
                NPC.direction = NPC.spriteDirection = _hop.To.X >= _hop.From.X ? 1 : -1;
                Boil(_hop.From - new Vector2(0f, BoilDepth), _modeTimer / (float)BoilTicks, 18f);
                return;
            }

            int t = _modeTimer - BoilTicks;
            if (t == 1)
                Breach(_hop.From - new Vector2(0f, BoilDepth), 1f);
            _hop.Move(NPC, t);
            if (t < HopTicks)
                return;

            NPC.velocity = Vector2.Zero;
            NPC.Bottom = _hop.To;
            bool swam = _swimFrom != Vector2.Zero;
            _swimFrom = Vector2.Zero;
            if (Server)
            {
                EndThrow(swam ? AfterHaulCooldown / 2 : Main.rand.Next(FirstThrowMin, FirstThrowMax));
                SetMode(_elder >= 0 ? Mode.Moor : Mode.Roam);
            }
            if (Main.netMode != NetmodeID.Server && t == HopTicks)
            {
                SoundEngine.PlaySound(SoundID.NPCHit18 with { Pitch = -0.5f, Volume = 0.5f }, NPC.Center);
                SoundEngine.PlaySound(MoanSound with { Pitch = VoicePitch, Volume = 0.65f }, NPC.Top);  // выбрался — рык
                for (int i = 0; i < 8; i++)
                    SoAParticles.SpawnDroplet(NPC.Bottom, new Vector2(Main.rand.NextFloat(-2.5f, 2.5f), -Main.rand.NextFloat(0.5f, 2.5f)), BloodWater);
            }
        }

        // Красная вода кипит над тем, кто сейчас вынырнет: progress 0..1 — чем ближе, тем сильнее
        internal static void Boil(Vector2 surface, float progress, float halfWidth)
        {
            if (Main.netMode == NetmodeID.Server)
                return;
            Lighting.AddLight(surface, EyeLight * (0.6f + progress));
            if (Main.rand.NextFloat() < 0.35f + 0.65f * progress)
            {
                float x = Main.rand.NextFloat(-halfWidth, halfWidth);
                Dust bubble = Dust.NewDustPerfect(surface + new Vector2(x, Main.rand.NextFloat(4f, 30f)), DustID.BreatheBubble,
                    new Vector2(0f, -Main.rand.NextFloat(0.8f, 2f)), 60, new Color(255, 150, 140));
                bubble.scale = Main.rand.NextFloat(0.8f, 1.4f);
            }
            // Всё читаемое — над поверхностью: в болотной воде пузырей не видно
            float drops = halfWidth / BoilDropSpacing * (0.35f + 0.65f * progress);
            for (; drops > 0f; drops--)
            {
                if (Main.rand.NextFloat() >= drops)
                    break;
                float side = Main.rand.NextFloat(-1f, 1f);
                SoAParticles.SpawnDroplet(surface + new Vector2(side * halfWidth, 0f),
                    new Vector2(side * 0.6f, -Main.rand.NextFloat(1f, 2f + 2.5f * progress) * (1.2f - Math.Abs(side))),
                    Main.rand.NextBool(3) ? BloodFoam : BloodWater, Main.rand.NextBool(3) ? 4f : 2f);
            }
            // Кромка пены во всю ширину: видно, где именно и какого он размера
            for (int i = 0; i < 2; i++)
            {
                Dust foam = Dust.NewDustPerfect(surface + new Vector2(Main.rand.NextFloat(-halfWidth, halfWidth), -2f),
                    DustID.RedTorch, new Vector2(0f, -Main.rand.NextFloat(0.2f, 0.6f + progress)));
                foam.noGravity = true;
                foam.scale = Main.rand.NextFloat(0.8f, 1.1f + 0.5f * progress);
            }
            if (Main.rand.NextBool(12))
                SoundEngine.PlaySound(SoundID.Drown with { Volume = 0.25f + 0.25f * progress, Pitch = -0.6f, MaxInstances = 3 }, surface);
        }

        internal static void Breach(Vector2 surface, float size)
        {
            if (Main.netMode == NetmodeID.Server)
                return;
            SoundEngine.PlaySound(SoundID.Splash with { Pitch = -0.5f, Volume = Math.Min(1f, 0.6f + 0.2f * size) }, surface);
            int drops = (int)(22 * size);
            for (int i = 0; i < drops; i++)
            {
                float side = Main.rand.NextFloat(-1f, 1f);
                SoAParticles.SpawnDroplet(surface + new Vector2(side * 16f * size, 0f),
                    new Vector2(side * 3.5f * size, -Main.rand.NextFloat(2f, 5f + 2f * size)),
                    Main.rand.NextBool(4) ? BloodFoam : BloodWater, Main.rand.NextBool(3) ? 4f : 2f, 50);
            }
            for (int i = 0; i < drops / 2; i++)
                Dust.NewDust(surface - new Vector2(20f * size, 8f), (int)(40f * size), 8, DustID.Water_BloodMoon, 0f, -4f * size, 0, default, 1.3f);
        }

        // ---------- тащит игрока ----------

        public void OnNetCaught(Player player)
        {
            if (_mode != Mode.Roam || MooringLine.HoldingPlayer(player.whoAmI) != null)
                return;
            if (MooringLine.Attach(NPC, MooringLine.KindPlayer, player.whoAmI, Vector2.Distance(player.Center, NPC.Center)) == null)
                return;
            EndThrow(AfterHaulCooldown);
            _prey = player.whoAmI;
            _lifeAtHaul = NPC.life;
            _waterX = -1;
            SetMode(Mode.Haul);
        }

        public void OnLineLost(bool cut)
        {
            if (_mode is not (Mode.Haul or Mode.Moor))
                return;
            _elder = -1;
            SetMode(Mode.Dazed);
            if (!cut)
                _modeTimer = DazeTicks - StumbleTicks;   // сеть порвана — только споткнулся
            NPC.velocity = new Vector2(-NPC.direction * 2.5f, -2.5f);
        }

        private void UpdateHaul()
        {
            Player prey = _prey >= 0 ? Main.player[_prey] : null;
            if (prey == null || !prey.active || prey.dead)
            {
                if (Server)
                    SetMode(Mode.Roam);
                return;
            }

            // Пятится: лицом к добыче, ногами к воде
            NPC.direction = NPC.spriteDirection = prey.Center.X > NPC.Center.X ? 1 : -1;
            if (_waterX == -1)
            {
                _waterX = FindWaterColumn(open: true);
                if (_waterX >= 0)
                    _waterX += Math.Sign(_waterX - (int)(NPC.Center.X / 16f)) * HaulOvershoot;
            }

            _overWater = OverWater();
            if (DeepInWater())
            {
                NPC.velocity.X *= 0.9f;
                NPC.velocity.Y = Math.Min(NPC.velocity.Y, HaulSink);
            }
            else if (_waterX >= 0)
            {
                float dx = _waterX * 16f + 8f - NPC.Center.X;
                float goal = Math.Abs(dx) < 6f ? 0f : Math.Sign(dx) * HaulSpeed;
                NPC.velocity.X = MathHelper.Lerp(NPC.velocity.X, goal, 0.15f);
                if (NPC.collideX && NPC.velocity.Y == 0f && _modeTimer > HaulHopDelay)
                    NPC.velocity.Y = HopVelocity;
            }
            else
            {
                NPC.velocity.X *= 0.8f;
            }

            if (Main.netMode != NetmodeID.Server && _modeTimer % HaulStepTicks == 1)
                SoundEngine.PlaySound(SoundID.Item10 with { Pitch = -0.8f, Volume = 0.3f }, NPC.Center);

            if (!Server)
                return;
            if (_lifeAtHaul - NPC.life >= NPC.lifeMax * HaulBreakShare || _modeTimer > HaulMaxTicks)
            {
                bool beaten = _modeTimer <= HaulMaxTicks;
                MooringLine.HeldBy(NPC.whoAmI)?.LetGo();
                OnLineLost(beaten);
            }
            else if (_modeTimer > 2 && MooringLine.HeldBy(NPC.whoAmI) == null)
            {
                OnLineLost(false);
            }
        }

        // ---------- держит старосту ----------

        private void UpdateMoor()
        {
            NPC elder = _elder >= 0 ? Main.npc[_elder] : null;
            if (elder == null || !elder.active || elder.ModNPC is not DrownedElder)
            {
                if (Server)
                {
                    _elder = -1;
                    SetMode(Mode.Roam);
                }
                return;
            }
            NPC.velocity.X *= 0.8f;
            NPC.direction = NPC.spriteDirection = elder.Center.X > NPC.Center.X ? 1 : -1;
            if (Server && _modeTimer == 8)
                MooringLine.Attach(NPC, MooringLine.KindElder, _elder, 0f);
        }

        // Держит верёвку — стоит на мостках, а не проваливается к цели
        public override bool? CanFallThroughPlatforms() => _mode == Mode.Moor ? false : base.CanFallThroughPlatforms();

        internal bool Serves(int elder) => _elder == elder;

        // Староста вырвался или пал: верёвка больше не нужна
        internal void LeaveElder()
        {
            MooringLine.HeldBy(NPC.whoAmI)?.LetGo();
            _elder = -1;
            SetMode(Mode.Roam);
        }

        public bool TryEnterStun(int ticks)
        {
            if (_mode == Mode.Rise)
                return false;
            if (Server)
                MooringLine.HeldBy(NPC.whoAmI)?.LetGo();
            EndThrow(AfterHaulCooldown);
            _elder = -1;
            SetMode(Mode.Dazed);
            _modeTimer = DazeTicks - ticks;
            return true;
        }

        // ---------- сеть, кадры, рисунок ----------

        public override void SendExtraAI(BinaryWriter writer)
        {
            base.SendExtraAI(writer);
            writer.Write((byte)_mode);
            writer.Write((short)_modeTimer);
            writer.Write((short)_prey);
            writer.Write((short)_elder);
            if (_mode == Mode.Rise)
            {
                _hop.Write(writer);
                writer.WriteVector2(_swimFrom);
            }
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            base.ReceiveExtraAI(reader);
            _mode = (Mode)reader.ReadByte();
            _modeTimer = reader.ReadInt16();
            _prey = reader.ReadInt16();
            _elder = reader.ReadInt16();
            if (_mode == Mode.Rise)
            {
                _hop = ArcHop.Read(reader);
                _swimFrom = reader.ReadVector2();
            }
        }

        public override void FindFrame(int frameHeight)
        {
            switch (_mode)
            {
                case Mode.Rise:
                    NPC.frame.Y = frameHeight * FrameRise;
                    break;
                case Mode.Haul:
                case Mode.Moor:
                    NPC.frame.Y = frameHeight * (FrameHaulFirst + _modeTimer / HaulStepTicks % 2);
                    break;
                case Mode.Dazed:
                    NPC.frame.Y = frameHeight * FrameHaulFirst;
                    break;
                default:
                    base.FindFrame(frameHeight);
                    break;
            }
        }

        // Пока ждёт под водой — его не видно, только кипение
        private bool Hidden => !NPC.IsABestiaryIconDummy && _mode == Mode.Rise && _modeTimer <= BoilTicks;

        // Нырнул сам — тает на глазах
        public override void DrawEffects(ref Color drawColor)
        {
            if (Hidden && _swimFrom != Vector2.Zero)
                drawColor *= 1f - _modeTimer / (float)DiveFadeTicks;
        }

        public override bool PreDraw(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
            => !Hidden || _swimFrom != Vector2.Zero && _modeTimer < DiveFadeTicks;

        public override void PostDraw(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            if (Hidden)
                return;
            Texture2D glow = _glow.Value;
            Rectangle frame = NPC.frame;
            // То же место, что у ванильного рисунка NPC
            Vector2 at = new(NPC.Center.X - screenPos.X, NPC.Bottom.Y - screenPos.Y - frame.Height * NPC.scale / 2f + 4f + NPC.gfxOffY);
            SpriteEffects fx = NPC.spriteDirection == 1 ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
            spriteBatch.Draw(glow, at, frame, Color.White * NPC.Opacity, NPC.rotation, frame.Size() / 2f, NPC.scale, fx, 0f);
        }

        public override void HitEffect(NPC.HitInfo hit)
        {
            if (Main.netMode == NetmodeID.Server)
                return;
            bool dead = NPC.life <= 0;
            for (int i = 0; i < (dead ? 22 : 5); i++)
                Dust.NewDust(NPC.position, NPC.width, NPC.height, DustID.Water_BloodMoon, hit.HitDirection * 1.5f, -1.5f, 0, default, 1.2f);
            if (!dead)
                return;
            Gore.NewGore(NPC.GetSource_Death(), NPC.Top, new Vector2(hit.HitDirection * 2f, -4f), Mod.Find<ModGore>("DrownedHaulerHat").Type);
            Gore.NewGore(NPC.GetSource_Death(), NPC.Center, new Vector2(-hit.HitDirection * 1.5f, -3f), Mod.Find<ModGore>("DrownedHaulerCoil").Type);
            Gore.NewGore(NPC.GetSource_Death(), NPC.Center, new Vector2(hit.HitDirection * 2f, -2f), ZombieArmGore);
            Gore.NewGore(NPC.GetSource_Death(), NPC.Bottom, new Vector2(hit.HitDirection, -2f), ZombieLegGore);
        }
    }
}
