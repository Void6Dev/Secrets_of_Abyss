using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent.Bestiary;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using Terraria.Utilities;
using SoADev.Common.Players;
using SoADev.Common.Systems;
using SoADev.Common.Utils;
using SoADev.Content.Items.Armor;
using SoADev.Content.Items.Consumables.Potions;
using SoADev.Content.Items.Placeables;
using SoADev.Content.Items.Tools;
using SoADev.Content.NPCs.Critters;
using SoADev.Content.Projectiles;

namespace SoADev.Content.NPCs.Town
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
    // LighthouseKeeper.Flute.cs (дуэт на флейте), LighthouseKeeper.Ask.cs (темы «Спросить»), LighthouseKeeper.Fx.cs (часы на шляпе, сияние под
    // колыбельной, огонёк в руке у лампы). Колыбельная в кровавую луну — KeeperLullabySystem
    [AutoloadHead]
    public partial class LighthouseKeeper : ModNPC
    {
        private const string Loc = "Mods.SoADev.NPCs.LighthouseKeeper.";

        // Колокольчик отдан. Пока предмета нет, всегда false; потом — флаг мира в LighthouseKeeperSystem
        public static bool HasBell => false;

        private static readonly Condition AfterKingCrab = new(Loc + "Conditions.AfterKingCrab", () => DownedBossSystem.downedKingCrab);
        private static readonly Condition SealOpened = new(Loc + "Conditions.SealOpened", () => TideSealSystem.IsOpened(TideGate.Step));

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
            return !RunErrand() && !RunFlute();
        }

        public override void FindFrame(int frameHeight)
        {
            ErrandFrame(frameHeight);
            if (PlaysFlute)
                NPC.frame.Y = FluteFrame * frameHeight;
        }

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

        private static bool Has(string key) => Language.Exists(Loc + key);

        // Что она сказала в прошлый раз: два раза подряд одно и то же не говорит
        private static string _lastLine;

        // Повод для реплики: строка Dialogue.<повод> и её варианты <повод>1, 2, 3… подряд в Localization.
        // Вариантов сколько угодно, вес повода делится между ними. Строк нет — повода как не было
        private static void Occasion(WeightedRandom<string> chat, string key, double weight = 1.0)
        {
            List<string> lines = Variants("Dialogue." + key);
            foreach (string line in lines)
                chat.Add(line, weight / lines.Count);
        }

        private static List<string> Variants(string key)
        {
            var lines = new List<string>();
            if (Has(key))
                lines.Add(key);
            for (int n = 1; Has(key + n); n++)
                lines.Add(key + n);
            return lines;
        }

        private static string AnyOf(string key)
        {
            List<string> lines = Variants(key);
            if (lines.Count > 1)
                lines.Remove(_lastLine);
            return lines.Count > 0 ? Line(_lastLine = Main.rand.Next(lines)) : "";
        }

        public override string GetChat()
        {
            LighthouseKeeperPlayer keeper = Main.LocalPlayer.GetModPlayer<LighthouseKeeperPlayer>();
            if (!keeper.Met)
            {
                keeper.Met = true;
                return Line("Dialogue.FirstMeet");
            }

            if (_errand != Errand.None)
                return AnyOf(_tendLit ? "Dialogue.GoingToLight" : "Dialogue.GoingToDouse");

            // Часы на шляпе идут, когда глаз шевелится. В кровавую луну она больше ни о чём не говорит
            if (Main.bloodMoon)
                return AnyOf("Dialogue.BloodMoon");

            var chat = new WeightedRandom<string>(Main.rand);
            Occasion(chat, "Common", 5.0);

            if (Main.dayTime && Main.time >= LightAt)
                Occasion(chat, "Dusk", 2.0);
            else if (Main.dayTime)
                Occasion(chat, "Day");
            else
                Occasion(chat, "Night", 2.0);

            if (Main.raining)
                Occasion(chat, Math.Abs(Main.windSpeedCurrent) >= KeeperWeatherSystem.StrongWind && Variants("Dialogue.Storm").Count > 0 ? "Storm" : "Rain", 2.0);

            int angler = NPC.FindFirstNPC(NPCID.Angler);
            if (angler >= 0)
                Occasion(chat, "Angler");

            Occasion(chat, DownedBossSystem.downedKingCrab ? "AfterKingCrab" : "BeforeKingCrab", 1.5);
            if (TideSealSystem.IsOpened(1))
                Occasion(chat, "SealOpened", 1.5);
            if (DownedBossSystem.downedDrownedElder)
                Occasion(chat, "AfterElder", 1.5);
            if (DownedBossSystem.slainVoidWanderer)
                Occasion(chat, "AfterWanderer", 1.5);
            else if (DownedBossSystem.downedVoidWanderer)
                Occasion(chat, "SparedWanderer", 1.5);      // пока строк нет, молчит

            if (chat.elements.Count > 1)
                chat.elements.RemoveAll(line => line.Item1 == _lastLine);
            chat.needsRefresh = true;
            _lastLine = chat.Get();
            return angler >= 0 && _lastLine.StartsWith("Dialogue.Angler")
                ? Language.GetTextValue(Loc + _lastLine, Main.npc[angler].GivenName)
                : Line(_lastLine);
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

        // Наживка в лавке одна и растёт вместе с рыбаком: сколько уловов нужно, что она тогда даёт
        // и почём в серебре: каждая новая на 20 дороже, мастерская — полтора золотых.
        // Дешевле продажной цены не ставить: рака сдают за 5, червя за 20
        private static (int Catches, int Bait, int Silver)[] BaitSteps => new (int, int, int)[]
        {
            (0, ItemID.ApprenticeBait, 5),
            (5, ModContent.ItemType<HermitCrabItem>(), 25),
            (10, ItemID.JourneymanBait, 45),
            (20, ItemID.EnchantedNightcrawler, 65),
            (45, ItemID.MasterBait, 150),
        };

        private static Condition WashedAshore(int find) => new(Loc + "Conditions.WashedAshore", () => KeeperFindSystem.Today == find);

        private static Condition BaitStep(int step)
        {
            int from = BaitSteps[step].Catches;
            int until = step + 1 < BaitSteps.Length ? BaitSteps[step + 1].Catches : int.MaxValue;
            return new Condition(Language.GetOrRegister(Loc + "Conditions.Catches").WithFormatArgs(from), () =>
            {
                int catches = Main.LocalPlayer.GetModPlayer<FishingFightPlayer>().Catches;
                return catches >= from && catches < until;
            });
        }

        // Зелья, в серебре: везут их издалека, а ниже первой печати лишний воздух дорог
        private const int FishingPotionSilver = 50, SonarPotionSilver = 75, CratePotionSilver = 150, DeepBreathingSilver = 300;

        private static Item Priced(int type, int silver) => new(type) { shopCustomPrice = Item.buyPrice(silver: silver) };

        public override void AddShops()
        {
            var shop = new NPCShop(Type)
                // свет
                .Add(ModContent.ItemType<Ttorch>())
                .Add(ItemID.Glowstick)
                .Add(ModContent.ItemType<LighthouseLamp>())
                .Add(ModContent.ItemType<LighthouseChain>())
                // снасти
                .Add(ModContent.ItemType<KeepersLogbook>());

            for (int step = 0; step < BaitSteps.Length; step++)
                shop.Add(Priced(BaitSteps[step].Bait, BaitSteps[step].Silver), BaitStep(step));

            shop
                .Add(Priced(ItemID.FishingPotion, FishingPotionSilver))
                .Add(Priced(ItemID.SonarPotion, SonarPotionSilver), AfterKingCrab)
                .Add(Priced(ItemID.CratePotion, CratePotionSilver), Condition.Hardmode)
                // здешнюю воду пить нельзя, поэтому пресная у неё своя
                .Add(ItemID.BottledWater)
                .Add(Priced(ModContent.ItemType<DeepBreathingTechniquePotion>(), DeepBreathingSilver), SealOpened)
                // для себя: ночью она смотрит на звёзды, играет на флейте и носит бабушкину шляпу
                .Add(ModContent.ItemType<Telescope>(), Condition.TimeNight)
                .Add(ModContent.ItemType<ReedFlute>())
                .Add(ModContent.ItemType<AlmostGrandmasHat>());

            // Находка с берега: на полке одна, какая — решает KeeperFindSystem
            foreach (int find in KeeperFindSystem.Usual)
                shop.Add(find, WashedAshore(find));
            foreach (int find in KeeperFindSystem.AfterStorm)
                shop.Add(find, WashedAshore(find));

            shop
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
