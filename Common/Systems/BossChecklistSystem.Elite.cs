using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Localization;
using Terraria.ModLoader;
using SoADev.Content.NPCs.Bosses;
using SoADev.Content.NPCs.Critters;

namespace SoADev.Common.Systems
{
    // Шлакоед — элитный враг, а не мини-босс. Boss Checklist знает только боссов, мини-боссов и события,
    // поэтому запись заведена как мини-босс, а подпись у неё своя: на странице и на закладке «Следующий».
    // Фильтр и цвет строки остаются от мини-боссов
    public partial class BossChecklistSystem
    {
        private const string LavaWormEntry = "LavaWorm";
        private const string LavaWormTexture = "SoADev/Content/NPCs/Bosses/LavaWorm/LavaWorm";
        private static readonly Vector2 KindOffset = new(5f, 55f);     // третья строка, под именем и модом
        private const int PaperEdge = 34;                              // на столько бумага кончается выше низа страницы
        private static readonly Color KindColor = new(255, 150, 70);

        private static LocalizedText EliteName => Language.GetText("Mods.SoADev.BossChecklist.Elite");

        private void LogLavaWorm(Mod checklist)
        {
            checklist.Call("LogMiniBoss", Mod, LavaWormEntry, LavaWormProgression,
                () => DownedBossSystem.downedLavaWorm,
                // Тело тоже: добить могут и по нему
                new List<int> { ModContent.NPCType<LavaWorm>(), ModContent.NPCType<LavaWormBody>() },
                new Dictionary<string, object>
                {
                    ["displayName"] = ModContent.GetInstance<LavaWorm>().DisplayName,
                    ["spawnItems"] = ModContent.ItemType<FriedWorm>(),
                    ["spawnInfo"] = Language.GetText("Mods.SoADev.BossChecklist.LavaWorm.SpawnInfo"),
                    ["overrideHeadTextures"] = LavaWormTexture + "_Icon",
                    ["customPortrait"] = (Action<SpriteBatch, Rectangle, Color>)DrawLavaWormPage,
                });
        }

        private static void DrawLavaWormPage(SpriteBatch sb, Rectangle page, Color color)
        {
            Texture2D worm = ModContent.Request<Texture2D>(LavaWormTexture, AssetRequestMode.ImmediateLoad).Value;
            // Шея на рисунке обрезана: низ — ровно по краю бумаги
            OnPage(sb, page, 1f, SamplerState.PointClamp,
                () => sb.Draw(worm, new Vector2(0f, page.Height / 2 - PaperEdge), null, color, 0f, new Vector2(worm.Width / 2, worm.Height), 1f, SpriteEffects.None, 0f));
            Terraria.Utils.DrawBorderString(sb, EliteName.Value, page.TopLeft() + KindOffset, KindColor);
        }

        // ---------- закладка «Следующий мини-босс» ----------

        private delegate void OrigSetAnchor(object tab, int? anchor);

        // Окно чеклиста закрытое (internal): если оно изменится, закладка просто скажет «мини-босс»
        private void NameEliteTab()
        {
            if (Main.dedServ || !ModLoader.TryGetMod("BossChecklist", out Mod checklist))
                return;
            try
            {
                const BindingFlags any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
                static T Need<T>(T found, string name) where T : class => found ?? throw new MissingMemberException(name);

                Type tab = Need(checklist.Code.GetType("BossChecklist.UIElements.BossLogUIElements+LogTab"), "LogTab");
                MethodInfo setAnchor = Need(tab.GetProperty("Anchor", any)?.SetMethod, "Anchor");
                FieldInfo words = Need(tab.GetField("hoverTextParams", any), "hoverTextParams");
                PropertyInfo key = Need(checklist.Code.GetType("BossChecklist.EntryInfo")?.GetProperty("Key", any), "Key");
                object tracker = Need(checklist.GetType().GetField("bossTracker", any), "bossTracker").GetValue(null);
                FieldInfo sorted = Need(tracker.GetType().GetField("SortedEntries", any), "SortedEntries");
                string name = Mod.Name + " " + LavaWormEntry;
                string miniBoss = "Mods.BossChecklist.Log.Common.MiniBoss";

                MonoModHooks.Add(setAnchor, (OrigSetAnchor orig, object self, int? anchor) =>
                {
                    orig(self, anchor);
                    // В режиме прохождения вслепую там стоит безликое «Запись» — его не трогаем
                    if (anchor is int i && sorted.GetValue(tracker) is IList entries && i >= 0 && i < entries.Count
                        && (string)key.GetValue(entries[i]) == name
                        && words.GetValue(self) is object[] { Length: 2 } shown && Equals(shown[0], Language.GetTextValue(miniBoss)))
                        shown[0] = EliteName.Value;
                });
            }
            catch (Exception e)
            {
                Mod.Logger.Warn("Boss Checklist has changed, the Slag Eater's tab will call it a mini-boss: " + e.Message);
            }
        }
    }
}
