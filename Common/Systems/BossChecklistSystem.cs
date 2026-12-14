using System.Collections.Generic;
using Terraria.Localization;
using Terraria.ModLoader;
using SoA.Content.Items.Armor;
using SoA.Content.Items.Consumables;
using SoA.Content.Items.Placeables;
using SoA.Content.NPCs.Bosses;
using SoA.Content.NPCs.Bosses.KingCrab;

namespace SoA.Common.Systems
{
    // Запись боссов в Boss Checklist, если он установлен. Мягкая зависимость: без него — тишина.
    // Порядок у Boss Checklist: Королева пчёл 4, Скелетрон 5. Король-краб — между ними.
    public class BossChecklistSystem : ModSystem
    {
        private const float KingCrabProgression = 4.5f;
        private const float DrownedElderProgression = 1.8f;   // первая кровавая луна, до Глаза Ктулху

        public override void PostSetupContent()
        {
            if (!ModLoader.TryGetMod("BossChecklist", out Mod checklist))
                return;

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
                    ["spawnInfo"] = Language.GetText("Mods.SoA.BossChecklist.KingCrab.SpawnInfo"),
                    ["despawnMessage"] = Language.GetText("Mods.SoA.BossChecklist.KingCrab.Despawn"),
                });

            checklist.Call("LogMiniBoss", Mod, "DrownedElder", DrownedElderProgression,
                () => DownedBossSystem.downedDrownedElder,
                ModContent.NPCType<DrownedElder>(),
                new Dictionary<string, object>
                {
                    ["spawnInfo"] = Language.GetText("Mods.SoA.BossChecklist.DrownedElder.SpawnInfo"),
                    ["despawnMessage"] = Language.GetText("Mods.SoA.BossChecklist.DrownedElder.Despawn"),
                });
        }
    }
}
