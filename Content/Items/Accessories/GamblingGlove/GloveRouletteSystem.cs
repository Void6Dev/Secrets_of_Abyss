using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;
using Terraria.ModLoader;
using Terraria.UI;
using SoADev.Common.UI;

namespace SoADev.Content.Items.Accessories
{
    // Клавиша, ввод и слой интерфейса Перчатки азарта. Игра при раскрытом колесе идёт, рядом с игроком
    // вязнут только снаряды врагов (GloveSlowField)
    public class GloveRouletteSystem : ModSystem
    {
        public static ModKeybind ActivateKey { get; private set; }

        private static bool _eatInventoryKey;

        public override void Load()
        {
            ActivateKey = KeybindLoader.RegisterKeybind(Mod, "GamblingGlove", Keys.V);
        }

        public override void Unload() => ActivateKey = null;

        // Клавиша, назначенная сейчас, — для подсказки
        public static string KeyName()
        {
            List<string> keys = ActivateKey?.GetAssignedKeys();
            return keys is { Count: > 0 } ? keys[0] : "-";
        }

        private static bool LocalBet => !Main.gameMenu && !Main.dedServ && Main.LocalPlayer.active
            && Main.LocalPlayer.GetModPlayer<GamblingGlovePlayer>().Betting;

        public override void PreUpdatePlayers() => GloveSlowField.FindBets();

        // ---------- ввод ----------

        // «Инвентарь» (Esc) снимает ставку, а не открывает сумку поверх колеса
        public override void PostUpdateInput()
        {
            if (Main.dedServ || Main.gameMenu)
                return;
            bool inventoryKey = PlayerInput.Triggers.Current.Inventory;
            if (LocalBet)
            {
                var glove = Main.LocalPlayer.GetModPlayer<GamblingGlovePlayer>();
                if (inventoryKey && !_eatInventoryKey)
                    glove.TryCancel();
                _eatInventoryKey |= inventoryKey;
                // Колесо мыши меняет ставку, а не предмет в руке
                if (PlayerInput.ScrollWheelDelta != 0)
                    glove.ChangeStake(Math.Sign(PlayerInput.ScrollWheelDelta));
                PlayerInput.ScrollWheelDelta = 0;
            }
            _eatInventoryKey &= inventoryKey;
            if (_eatInventoryKey)
                PlayerInput.Triggers.Current.Inventory = PlayerInput.Triggers.JustPressed.Inventory = false;
        }

        // ---------- интерфейс ----------

        // У своего колеса лишнее с экрана уходит
        private static bool Keeps(string layer)
            => layer.StartsWith("Vanilla: Interface Logic") || layer.StartsWith("SoADev: Glove")
                || layer is "Vanilla: Cursor" or "Vanilla: Player Chat" or "Vanilla: Resource Bars" or "Vanilla: Ingame Options" or "Vanilla: Fancy UI"
                    or "Vanilla: Hide UI Toggle" or "Vanilla: Capture Manager Check";

        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            if (LocalBet)
                layers.HideExcept(Keeps);
            if (!GloveRouletteDraw.Needed)
                return;
            int index = layers.FindIndex(layer => layer.Name == "Vanilla: Entity Health Bars");
            layers.Insert(Math.Max(index, 0), new LegacyGameInterfaceLayer("SoADev: Glove Roulette", () =>
            {
                GloveRouletteDraw.Draw(Main.spriteBatch);
                return true;
            }, InterfaceScaleType.Game));
        }

        // Тикает и на паузе: монеты и осколки летят, пока игра на паузе
        public override void UpdateUI(GameTime gameTime)
        {
            GloveParticles.Update();
            GloveTimeFx.Update();
        }

        public override void ClearWorld()
        {
            GloveParticles.Clear();
            GloveTimeFx.Reset();
        }
    }
}
