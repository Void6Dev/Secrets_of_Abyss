using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent.Bestiary;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using Terraria.Utilities;
using SoA.Common.Players;
using SoA.Common.Systems;
using SoA.Common.Utils;
using SoA.Content.Items.Placeables;
using SoA.Content.Items.Tools;
using SoA.Content.Projectiles;

namespace SoA.Content.NPCs.Town
{
    // Смотрительница маяка (Docs/Story.md, «Девочка»): выросла, живёт на маяке у Ничьего берега
    // Теней. Шляпа с часами — бабушкина.
    //
    // Колокольчика у неё пока нет: бабушкин колокольчик игрок найдёт в Горле и отдаст ей,
    // тогда появится её версия с колокольчиком (свой лист) и звон KeeperBellChime. До тех пор
    // она не дерётся: увидев тварь, уходит от неё, как ванильные жители без атаки.
    //
    // Жильё у игрока ей не нужно: как ванильный Старик у входа в Темницу, она каждый тик
    // прибита домом к маяку (LighthouseKeeperSystem.Home), а из меню жилья её не переселить.
    // Сама по условиям города не появляется: её ставит и после смерти возвращает к рассвету
    // LighthouseKeeperSystem.
    //
    // Лист — как у Принцессы (платье в пол): 23 кадра 40x56. 0 стоит, 1 прыжок, 2-15 ход,
    // 16-17 рука вперёд, 18 сидит, 19 говорит, 20 моргает, 21-22 магическая атака — без
    // колокольчика не показываются. Кадр 0 нарисован вручную, остальные собирает из него
    // Docs/art_refs/lighthouse_keeper/animate_keeper.py; исходник — Docs/art_sources/LighthouseKeeper.aseprite
    //
    // Остальное — в частях класса: LighthouseKeeper.Lamp.cs (вечером зажигает лампу, утром гасит),
    // LighthouseKeeper.Ask.cs (темы «Расспросить»), LighthouseKeeper.Fx.cs (часы на шляпе, сияние под
    // колыбельной, огонёк в руке у лампы). Колыбельная в кровавую луну — KeeperLullabySystem
    [AutoloadHead]
    public partial class LighthouseKeeper : ModNPC
    {
        private const string Loc = "Mods.SoA.NPCs.LighthouseKeeper.";

        // Колокольчик отдан. Пока предмета нет, всегда false; потом — флаг мира в LighthouseKeeperSystem
        public static bool HasBell => false;

        private static readonly Condition AfterKingCrab = new(Loc + "Conditions.AfterKingCrab", () => DownedBossSystem.downedKingCrab);

        public override void SetStaticDefaults()
        {
            Main.npcFrameCount[Type] = 23;
            NPCID.Sets.ExtraFramesCount[Type] = 7;
            NPCID.Sets.AttackFrameCount[Type] = 2;
            NPCID.Sets.DangerDetectRange[Type] = 340;
            NPCID.Sets.AttackType[Type] = HasBell ? 2 : -1; // с колокольчиком — магия: стоит и звонит; без него — уходит
            NPCID.Sets.AttackTime[Type] = 36;
            NPCID.Sets.AttackAverageChance[Type] = 15;
            NPCID.Sets.MagicAuraColor[Type] = new Color(120, 170, 255, 127);
            NPCID.Sets.HatOffsetY[Type] = 2;
            NPCID.Sets.NoTownNPCHappiness[Type] = true; // ей всё равно, кто рядом: она живёт одна
            NPCID.Sets.SpawnsWithCustomName[Type] = false;

            NPCID.Sets.NPCBestiaryDrawOffset[Type] = new NPCID.Sets.NPCBestiaryDrawModifiers
            {
                Velocity = 1f,
                Direction = -1
            };
        }

        public override void SetDefaults()
        {
            NPC.townNPC = true;
            NPC.friendly = true;
            NPC.width = 18;
            NPC.height = 40;
            NPC.aiStyle = NPCAIStyleID.Passive;
            NPC.damage = 10;
            NPC.defense = 15;
            NPC.lifeMax = 250;
            NPC.HitSound = SoundID.NPCHit1;
            NPC.DeathSound = SoundID.NPCDeath1;
            NPC.knockBackResist = 0.5f;
            AnimationType = NPCID.Princess;
        }

        public override void SetBestiary(BestiaryDatabase database, BestiaryEntry bestiaryEntry)
        {
            bestiaryEntry.Info.AddRange(new IBestiaryInfoElement[]
            {
                BestiaryDatabaseNPCsPopulator.CommonTags.SpawnConditions.Biomes.Ocean,
                new FlavorTextBestiaryInfoElement(Loc + "Bestiary")
            });
        }

        // Появляется только на маяке, город для неё не проверяется
        public override bool CanTownNPCSpawn(int numTownNPCs) => false;

        public override List<string> SetNPCNameList() => new();

        // Пока игрок не спросил «Кто ты?», вместо звания — «???»
        public override void ModifyTypeName(ref string typeName)
        {
            if (!Main.dedServ && !Main.gameMenu && !Main.LocalPlayer.GetModPlayer<LighthouseKeeperPlayer>().Introduced)
                typeName = Line("Unknown");
        }

        public override bool PreAI()
        {
            UpdateFx();

            // Дом — маяк, что бы ни решило меню жилья. Как у Старика: только на сервере,
            // клиенту дом приходит пакетом
            if (Main.netMode != NetmodeID.MultiplayerClient && LighthouseKeeperSystem.HasHome)
            {
                Point home = LighthouseKeeperSystem.Home;
                NPC.UpdateHomeTileState(false, home.X, home.Y);
            }

            // Сцена первой встречи: камера едет к ней — она стоит и смотрит на игрока
            if (KeeperGreetingSystem.Keeper == NPC.whoAmI && _errand == Errand.None)
            {
                NPC.velocity.X = 0f;
                NPC.direction = NPC.spriteDirection = Main.LocalPlayer.Center.X > NPC.Center.X ? 1 : -1;
                NPC.ai[0] = 0f;
                return false;
            }

            if (Main.netMode != NetmodeID.MultiplayerClient && _errand == Errand.None)
                CheckLampDuty();
            return !RunErrand();
        }

        public override void FindFrame(int frameHeight) => ErrandFrame(frameHeight);

        public override void HitEffect(NPC.HitInfo hit)
        {
            int count = NPC.life > 0 ? 3 : 20;
            for (int i = 0; i < count; i++)
                Dust.NewDust(NPC.position, NPC.width, NPC.height, DustID.Blood, hit.HitDirection, -1f);

            // Шляпа, голова, рука и мантия — как у ванильных жителей. Кадр: по центру, низ на 4 px ниже ступней
            if (NPC.life <= 0)
                BodyGores.Burst(NPC, "LighthouseKeeper", BodyGores.LighthouseKeeper,
                    new Vector2(NPC.Center.X, NPC.Bottom.Y + 4f + NPC.gfxOffY), new Vector2(20f, 56f), 40,
                    NPC.spriteDirection == 1, hit);
        }

        // ---------- Разговор ----------

        private static string Line(string key) => Language.GetTextValue(Loc + key);

        public override string GetChat()
        {
            var chat = new WeightedRandom<string>();

            LighthouseKeeperPlayer keeper = Main.LocalPlayer.GetModPlayer<LighthouseKeeperPlayer>();
            if (!keeper.Met)
            {
                keeper.Met = true;
                return Line("Dialogue.FirstMeet");
            }

            if (_errand != Errand.None)
                return Line(_tendLit ? "Dialogue.GoingToLight" : "Dialogue.GoingToDouse");

            if (Main.bloodMoon)
            {
                // Часы на шляпе идут, когда глаз шевелится. В кровавую луну она больше ни о чём не говорит
                chat.Add(Line("Dialogue.BloodMoon1"));
                chat.Add(Line("Dialogue.BloodMoon2"));
                chat.Add(Line("Dialogue.BloodMoon3"));
                return chat;
            }

            chat.Add(Line("Dialogue.Common1"));
            chat.Add(Line("Dialogue.Common2"));
            chat.Add(Line("Dialogue.Common3"));
            chat.Add(Line("Dialogue.Common4"));
            chat.Add(Line("Dialogue.Common5"));

            if (Main.dayTime && Main.time >= LightAt)
                chat.Add(Line("Dialogue.Dusk"), 2.0);
            else if (Main.dayTime)
                chat.Add(Line("Dialogue.Day"));
            else
                chat.Add(Line("Dialogue.Night"), 2.0);

            if (Main.raining)
                chat.Add(Line("Dialogue.Rain"), 2.0);

            int angler = NPC.FindFirstNPC(NPCID.Angler);
            if (angler >= 0)
                chat.Add(Language.GetTextValue(Loc + "Dialogue.Angler", Main.npc[angler].GivenName));

            if (!DownedBossSystem.downedKingCrab)
                chat.Add(Line("Dialogue.BeforeKingCrab"), 1.5);
            else
                chat.Add(Line("Dialogue.AfterKingCrab"), 1.5);

            if (TideSealSystem.IsOpened(1))
                chat.Add(Line("Dialogue.SealOpened"), 1.5);

            return chat;
        }

        public override void SetChatButtons(ref string button, ref string button2)
        {
            button = Language.GetTextValue("LegacyInterface.28"); // «Купить»
            button2 = Line("Ask.Button");
        }

        public override void OnChatButtonClicked(bool firstButton, ref string shopName)
        {
            if (firstButton)
            {
                shopName = "Shop";
                return;
            }

            // Сюда попадает только ванильное окно: своё (KeeperDialogue) показывает выбор темы само
            Main.npcChatText = TellNext();
        }

        public override void AddShops()
        {
            new NPCShop(Type)
                // свет
                .Add(ModContent.ItemType<Ttorch>())
                .Add(ItemID.Glowstick)
                .Add(ModContent.ItemType<LighthouseLamp>())
                .Add(ModContent.ItemType<LighthouseChain>())
                // снасти
                .Add(ModContent.ItemType<KeepersLogbook>())
                .Add(ItemID.ApprenticeBait)
                .Add(ItemID.JourneymanBait, AfterKingCrab)
                .Add(ItemID.FishingPotion)
                .Add(ItemID.SonarPotion, AfterKingCrab)
                .Add(ItemID.CratePotion, Condition.Hardmode)
                .Register();
        }

        // ---------- Колокольчик (работает только при HasBell: без него ваниль атаку не начинает) ----------

        public override void TownNPCAttackStrength(ref int damage, ref float knockback)
        {
            damage = Main.hardMode ? 30 : 12;
            knockback = 7f;
        }

        public override void TownNPCAttackCooldown(ref int cooldown, ref int randExtraCooldown)
        {
            cooldown = 40;
            randExtraCooldown = 20;
        }

        public override void TownNPCAttackProj(ref int projType, ref int attackDelay)
        {
            projType = ModContent.ProjectileType<KeeperBellChime>();
            attackDelay = 1;
        }

        // Звон не летит к цели: круг расходится от неё самой
        public override void TownNPCAttackProjSpeed(ref float multiplier, ref float gravityCorrection, ref float randomOffset)
        {
            multiplier = 0f;
            gravityCorrection = 0f;
            randomOffset = 0f;
        }

        public override void TownNPCAttackMagic(ref float auraLightMultiplier)
        {
            auraLightMultiplier = 0.6f;
        }
    }
}
