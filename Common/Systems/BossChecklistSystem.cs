using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using SoADev.Common.Systems.Telescope;
using SoADev.Content.Items.Armor;
using SoADev.Content.Items.Consumables;
using SoADev.Content.Items.Placeables;
using SoADev.Content.NPCs.Bosses;
using SoADev.Content.NPCs.Bosses.KingCrab;

namespace SoADev.Common.Systems
{
    // Запись боссов в Boss Checklist, если он установлен. Мягкая зависимость: без него — тишина.
    // Порядок у Boss Checklist: Королева пчёл 4, Скелетрон 5, Близнецы 9, Уничтожитель 10.
    // Портреты свои: сам он взял бы первый кадр листа — панцирь без ног, старосту без руки и сваи.
    public partial class BossChecklistSystem : ModSystem
    {
        private const float KingCrabProgression = 4.5f;       // между Королевой пчёл и Скелетроном
        private const float DrownedElderProgression = 1.8f;   // первая кровавая луна, до Глаза Ктулху
        private const float VoidWandererProgression = 9.5f;   // здоровья как у Близнецов
        private const float LavaWormProgression = 3.01f;      // сразу за Пожирателем миров (3)

        private const float KingCrabPortraitScale = 0.7f;     // с клешнями шире страницы

        public override void PostSetupContent()
        {
            if (!ModLoader.TryGetMod("BossChecklist", out Mod checklist))
                return;

            ShowMiniBossBags(true);

            checklist.Call("LogBoss", Mod, "KingCrab", KingCrabProgression,
                () => DownedBossSystem.downedKingCrab,
                ModContent.NPCType<King_crab>(),
                new Dictionary<string, object>
                {
                    ["spawnItems"] = ModContent.ItemType<CrabRoyalBait>(),
                    ["collectibles"] = new List<int>
                    {
                        ModContent.ItemType<KingCrabRelic>(),
                        ModContent.ItemType<KingCrabTrophy>(),
                        ModContent.ItemType<KingCrabMask>(),
                    },
                    ["spawnInfo"] = Language.GetText("Mods.SoADev.BossChecklist.KingCrab.SpawnInfo"),
                    ["despawnMessage"] = Language.GetText("Mods.SoADev.BossChecklist.KingCrab.Despawn"),
                    ["customPortrait"] = NpcPortrait(ModContent.NPCType<King_crab>(), KingCrabPortraitScale),
                });

            checklist.Call("LogMiniBoss", Mod, "DrownedElder", DrownedElderProgression,
                () => DownedBossSystem.downedDrownedElder,
                ModContent.NPCType<DrownedElder>(),
                new Dictionary<string, object>
                {
                    ["collectibles"] = new List<int> { ModContent.ItemType<DrownedElderRelic>() },
                    ["spawnInfo"] = Language.GetText("Mods.SoADev.BossChecklist.DrownedElder.SpawnInfo"),
                    ["despawnMessage"] = Language.GetText("Mods.SoADev.BossChecklist.DrownedElder.Despawn"),
                    ["customPortrait"] = NpcPortrait(ModContent.NPCType<DrownedElder>(), 1f),
                });

            checklist.Call("LogBoss", Mod, WandererEntry.EntryName, VoidWandererProgression,
                () => DownedBossSystem.downedVoidWanderer,
                ModContent.NPCType<VoidWanderer>(),
                new Dictionary<string, object>
                {
                    ["spawnItems"] = ModContent.ItemType<Content.Items.Placeables.Telescope>(),
                    ["collectibles"] = new List<int> { ModContent.ItemType<VoidWandererRelic>() },
                    ["spawnInfo"] = Language.GetText("Mods.SoADev.BossChecklist.VoidWanderer.SpawnInfo"),
                    ["despawnMessage"] = Language.GetText("Mods.SoADev.BossChecklist.VoidWanderer.Despawn"),
                    // Секретный: в списке только у того, кто видел ночное небо в телескоп
                    ["availability"] = () => WandererEntry.Listed,
                    ["customPortrait"] = (Action<SpriteBatch, Rectangle, Color>)((sb, page, color) => OnPage(sb, page, 1f, SamplerState.PointClamp,
                        () => VoidWanderer.DrawPortrait(sb, Vector2.Zero, color))),
                });

            LogLavaWorm(checklist);
        }

        // Boss Checklist собирает лут в своём AddRecipes и заглядывает внутрь только предметов из набора BossBag.
        // Мешкам мини-боссов этот набор в игре не нужен (фиолетовый ореол, броня разработчиков), поэтому
        // они состоят в нём лишь на время загрузки
        public override void PostAddRecipes()
        {
            if (ModLoader.HasMod("BossChecklist"))
                ShowMiniBossBags(false);
            NameEliteTab();
        }

        private void ShowMiniBossBags(bool asBossBags)
        {
            foreach (MiniBossBag bag in Mod.GetContent<MiniBossBag>())
                ItemID.Sets.BossBag[bag.Type] = asBossBags;
        }

        // Манекен, как в бестиарии: рисует себя сам, со всеми частями
        private static Action<SpriteBatch, Rectangle, Color> NpcPortrait(int type, float scale)
        {
            NPC dummy = null;
            return (sb, page, color) =>
            {
                if (dummy == null)
                {
                    Main.instance.LoadNPC(type);        // без листа SetDefaults оставит пустой кадр
                    dummy = new NPC { IsABestiaryIconDummy = true };
                    dummy.SetDefaults(type);
                    dummy.Center = new Vector2(1000f);
                }
                dummy.FindFrame();
                OnPage(sb, page, scale, SamplerState.LinearClamp, () => dummy.ModNPC.PreDraw(sb, dummy.Center, color));
            };
        }

        // Ноль координат — середина страницы; потом батч интерфейса возвращается как был
        private static void OnPage(SpriteBatch sb, Rectangle page, float scale, SamplerState sampler, Action draw)
        {
            sb.End();
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, sampler, DepthStencilState.None, RasterizerState.CullCounterClockwise, null,
                Matrix.CreateScale(scale, scale, 1f) * Matrix.CreateTranslation(page.Center.X, page.Center.Y, 0f) * Main.UIScaleMatrix);
            draw();
            sb.End();
            sb.Begin(SpriteSortMode.Deferred, null, null, null, null, null, Main.UIScaleMatrix);
        }
    }
}
