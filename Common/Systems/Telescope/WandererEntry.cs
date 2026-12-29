using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using Terraria.UI;
using SoADev.Content.NPCs.Bosses;

namespace SoADev.Common.Systems.Telescope
{
    // Запись Пустотного скитальца в Boss Checklist. Её там нет, пока герой не посмотрит в телескоп на ночное
    // небо (или мир уже не победил его). Увидел — приходит уведомление (WandererNotice), а когда он откроет
    // чеклист, ночь заливает страницы, на левой загорается созвездие и из него проступает портрет.
    // Рисунок — .Draw.cs. Окно чеклиста закрытое (internal), всё через отражение: если оно изменится,
    // запись просто появится без сцены.
    public partial class WandererEntry : ModSystem
    {
        internal const string EntryName = "VoidWanderer";

        // Ход сцены, тики
        private const int FallFrom = 14, FallTo = 40;               // звезда падает на страницу
        private const int NightTo = 92;                             // ночь закрыла книгу: под ней листаем на его страницу
        private const int LitFrom = 92;
        private const float LitStep = 3f;
        private const int LinesFrom = 126, LinesTo = 160;
        private const int FleshFrom = 164, FleshTo = 200;
        private const int LeaveFrom = 218, LeaveTo = 276;

        private static int _time = -1;                              // -1 — сцены нет

        private static WandererEntryPlayer Hero => Main.LocalPlayer.GetModPlayer<WandererEntryPlayer>();

        private static bool Known => DownedBossSystem.downedVoidWanderer || !Main.gameMenu && Hero.Seen;

        // Есть ли он в списке. До сцены — ещё нет: первым его показывает она
        internal static bool Listed => Known && (_log == null || Hero.Unveiled || _time >= NightTo);

        // Герой смотрит в телескоп на ночное небо
        internal static void Sight()
        {
            if (Hero.Seen)
                return;
            Hero.Seen = true;
            if (Hero.Unveiled || !ModLoader.HasMod("BossChecklist"))
                return;
            InGameNotificationsTracker.AddNotification(new WandererNotice());
            SoundEngine.PlaySound(SoundID.Item29 with { Pitch = -0.2f, Volume = 0.6f });
        }

        // ---------- окно Boss Checklist ----------

        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private static UIElement _log, _book, _leftPage;
        private static PropertyInfo _visible, _page, _nextPage;
        private static FieldInfo _tab, _hovered;
        private static int _index;

        private delegate bool OrigVisible(object entry);

        public override void PostAddRecipes()
        {
            if (Main.dedServ || !ModLoader.TryGetMod("BossChecklist", out Mod checklist))
                return;
            try
            {
                Bind(checklist);
            }
            catch (Exception e)
            {
                _log = null;
                Mod.Logger.Warn("Boss Checklist has changed, the Void Wanderer's entry will open without its scene: " + e.Message);
            }
        }

        private static void Bind(Mod checklist)
        {
            static T Need<T>(T found, string name) where T : class => found ?? throw new MissingMemberException(name);

            Assembly code = checklist.Code;
            Type entry = Need(code.GetType("BossChecklist.EntryInfo"), "EntryInfo");
            PropertyInfo key = Need(entry.GetProperty("Key", Any), "Key");
            object tracker = Need(checklist.GetType().GetField("bossTracker", Any), "bossTracker").GetValue(null);
            var entries = (IList)Need(tracker.GetType().GetField("SortedEntries", Any), "SortedEntries").GetValue(tracker);
            string name = nameof(SoADev) + " " + EntryName;

            // Без этого строка видна серой, если недоступных боссов не прячут, и в списке скрытых
            MethodInfo shown = Need(entry.GetMethod("VisibleOnChecklist", Any), "VisibleOnChecklist");
            MonoModHooks.Add(shown, (OrigVisible orig, object self) => orig(self) && (Listed || (string)key.GetValue(self) != name));

            Type system = Need(code.GetType("BossChecklist.Systems.BossLogSystem"), "BossLogSystem");
            object instance = Need(system.GetProperty("Instance", Any), "Instance").GetValue(null);
            var log = (UIElement)Need(Need(system.GetField("BossLog", Any), "BossLog").GetValue(instance), "BossLog");
            Type ui = log.GetType();
            _visible = Need(ui.GetProperty("BossLogVisible", Any), "BossLogVisible");
            _page = Need(ui.GetProperty("PageNum", Any), "PageNum");
            _nextPage = Need(ui.GetProperty("PendingPageNum", Any), "PendingPageNum");
            _tab = Need(ui.GetField("SelectedSubPage", Any), "SelectedSubPage");
            _hovered = Need(ui.GetField("headNum", Any), "headNum");
            _book = (UIElement)Need(ui.GetField("BookArea", Any), "BookArea").GetValue(log);
            _leftPage = (UIElement)Need(ui.GetField("LeftPage", Any), "LeftPage").GetValue(log);
            _index = -1;
            for (int i = 0; i < entries.Count; i++)
            {
                if ((string)key.GetValue(entries[i]) == name)
                    _index = i;
            }
            _log = Need(_index < 0 || _book == null || _leftPage == null ? null : log, "entry");
        }

        public override void Unload()
        {
            _log = _book = _leftPage = null;
            _visible = _page = _nextPage = null;
            _tab = _hovered = null;
            _effect = null;
            _noise = _paper = null;
        }

        public override void ClearWorld() => Stop();

        // ---------- ход сцены ----------

        // Пока она идёт, книга под ночью не слышит мышь
        private static void Freeze(bool on)
        {
            if (_log == null)
                return;
            foreach (UIElement child in _log.Children)
                child.IgnoresMouseInteraction = on;
        }

        private static void Stop()
        {
            if (_time < 0)
                return;
            _time = -1;
            Freeze(false);
        }

        public override void UpdateUI(GameTime gameTime)
        {
            if (_log == null || Main.gameMenu)
                return;
            bool open = (bool)_visible.GetValue(_log);
            if (_time < 0)
            {
                const int prompt = -3;                              // самое первое открытие: чеклист спрашивает о режиме
                if (!open || !Known || Hero.Unveiled || TelescopeView.Showing || (int)_page.GetValue(_log) == prompt)
                    return;
                _time = 0;
                Freeze(true);
            }
            else if (!open)
            {
                // Захлопнул раньше времени: в следующий раз — сначала, с оглавления
                if (!Hero.Unveiled)
                    _nextPage.SetValue(_log, -1);
                Stop();
                return;
            }

            _time++;
            _hovered.SetValue(null, -1);
            Main.LocalPlayer.mouseInterface = true;
            // Щелчок — не ждать
            if (_time > NightTo + 2 && _time < LeaveFrom && Main.mouseLeft && Main.mouseLeftRelease)
                _time = LeaveFrom;
            if (_time == NightTo)
            {
                _tab.SetValue(_log, Enum.Parse(_tab.FieldType, "SpawnInfo"));
                _nextPage.SetValue(_log, _index);
            }
            if (_time == LeaveFrom)
                Hero.Unveiled = true;
            Sounds(_time);
            if (_time >= LeaveTo)
                Stop();
        }

        private static void Sounds(int t)
        {
            if (t == FallFrom)
                SoundEngine.PlaySound(SoundID.Item9 with { Pitch = -0.2f, Volume = 0.7f });
            else if (t == FallTo)
                SoundEngine.PlaySound(SoundID.DD2_BetsyWindAttack with { Pitch = -0.5f, Volume = 0.55f });
            else if (t == FleshFrom)
                SoundEngine.PlaySound(SoundID.Item29 with { Pitch = -0.55f, Volume = 0.7f });
            else if (t == LeaveFrom)
                SoundEngine.PlaySound(SoundID.DD2_EtherianPortalOpen with { Pitch = 0.1f, Volume = 0.5f });
            for (int i = 0; i < VoidWanderer.SkyStars; i += 2)
            {
                if (t == LitFrom + (int)(i * LitStep))
                    SoundEngine.PlaySound(SoundID.Item25 with { Volume = 0.4f, Pitch = -0.6f + i * 0.06f, MaxInstances = 4 });
            }
        }

        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            if (_time < 0)
                return;
            int index = layers.FindIndex(layer => layer.Name == "BossChecklist: Boss Log UI");
            if (index < 0)
                return;
            layers.Insert(index + 1, new LegacyGameInterfaceLayer("SoADev: Void Wanderer Entry", () =>
            {
                Draw(Main.spriteBatch);
                return true;
            }, InterfaceScaleType.UI));
        }
    }

    // Что герой знает о Скитальце: помнит персонаж, а не мир
    public class WandererEntryPlayer : ModPlayer
    {
        public bool Seen;           // видел ночное небо в телескоп
        public bool Unveiled;       // сцена в чеклисте показана

        public override void SaveData(TagCompound tag)
        {
            if (Seen)
                tag["wandererSeen"] = true;
            if (Unveiled)
                tag["wandererUnveiled"] = true;
        }

        public override void LoadData(TagCompound tag)
        {
            Seen = tag.ContainsKey("wandererSeen");
            Unveiled = tag.ContainsKey("wandererUnveiled");
        }
    }
}
