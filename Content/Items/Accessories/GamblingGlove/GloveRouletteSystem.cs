using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using MonoMod.Cil;
using Terraria;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.UI;

namespace SoA.Content.Items.Accessories
{
    // Остановка времени и ввод Перчатки азарта.
    // В одиночной игре время останавливает сама ваниль: пока колесо раскрыто, игра стоит на паузе, как при
    // автопаузе, — замирают враги, снаряды, пыль, вода, таймеры баффов, и чужие моды тоже это понимают.
    // В сети паузы нет, поэтому замирают мобы и снаряды вокруг игрока (FreezeRadius); ранить их и
    // получить от них урон в это время нельзя
    public class GloveRouletteSystem : ModSystem
    {
        private const float FreezeRadius = 1100f;

        public static ModKeybind ActivateKey { get; private set; }

        private static bool _anyBet;
        private static bool _eatInventoryKey;

        public override void Load()
        {
            ActivateKey = KeybindLoader.RegisterKeybind(Mod, "GamblingGlove", Keys.V);
            IL_Main.DoUpdate += PauseForBet;
            On_NPC.UpdateNPC += SkipFrozenNpc;
            On_Projectile.Update += SkipFrozenProjectile;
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

        // ---------- остановка времени ----------

        // Ответ CanPauseGame правится в месте вызова: перехват самого метода через пару секунд молча
        // переставал срабатывать (вероятно, JIT встраивает его в DoUpdate)
        private void PauseForBet(ILContext il)
        {
            var cursor = new ILCursor(il);
            if (!cursor.TryGotoNext(MoveType.After, i => i.MatchCall<Main>("CanPauseGame")))
            {
                Mod.Logger.Warn("GamblingGlove: Main.CanPauseGame call not found, the bet will not stop time");
                return;
            }
            cursor.EmitDelegate((bool paused) => paused || Main.netMode == NetmodeID.SinglePlayer && LocalBet);
        }

        public override void PreUpdatePlayers()
        {
            _anyBet = false;
            if (Main.netMode == NetmodeID.SinglePlayer)
                return;
            foreach (Player player in Main.ActivePlayers)
                _anyBet |= player.GetModPlayer<GamblingGlovePlayer>().Betting;
        }

        public static bool IsFrozen(Vector2 at)
        {
            if (!_anyBet)
                return false;
            foreach (Player player in Main.ActivePlayers)
            {
                if (player.DistanceSQ(at) < FreezeRadius * FreezeRadius && player.GetModPlayer<GamblingGlovePlayer>().Betting)
                    return true;
            }
            return false;
        }

        // Червь замирает целиком, если в круге его голова
        public static bool IsFrozen(NPC npc)
            => _anyBet && IsFrozen(npc.realLife >= 0 ? Main.npc[npc.realLife].Center : npc.Center);

        private static void SkipFrozenNpc(On_NPC.orig_UpdateNPC orig, NPC self, int i)
        {
            if (!self.active || !IsFrozen(self))
                orig(self, i);
        }

        private static void SkipFrozenProjectile(On_Projectile.orig_Update orig, Projectile self, int i)
        {
            if (!self.active || !IsFrozen(self.Center))
                orig(self, i);
        }

        private class FrozenNpc : GlobalNPC
        {
            public override bool CanHitPlayer(NPC npc, Player target, ref int cooldownSlot) => !IsFrozen(npc);
            public override bool? CanBeHitByItem(NPC npc, Player player, Item item) => IsFrozen(npc) ? false : null;
            public override bool? CanBeHitByProjectile(NPC npc, Projectile projectile) => IsFrozen(npc) ? false : null;
        }

        // ---------- ввод ----------

        // На паузе игрок не обновляется, и клавиши ставки читаются здесь. «Инвентарь» (Esc) снимает ставку,
        // а не открывает сумку поверх колеса
        public override void PostUpdateInput()
        {
            if (Main.dedServ || Main.gameMenu)
                return;
            bool inventoryKey = PlayerInput.Triggers.Current.Inventory;
            if (LocalBet)
            {
                var glove = Main.LocalPlayer.GetModPlayer<GamblingGlovePlayer>();
                bool again = Main.netMode == NetmodeID.SinglePlayer && ActivateKey.JustPressed;
                if (again || inventoryKey && !_eatInventoryKey)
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
            => layer.StartsWith("Vanilla: Interface Logic") || layer.StartsWith("SoA: Glove")
                || layer is "Vanilla: Cursor" or "Vanilla: Player Chat" or "Vanilla: Resource Bars" or "Vanilla: Ingame Options" or "Vanilla: Fancy UI"
                    or "Vanilla: Hide UI Toggle" or "Vanilla: Capture Manager Check";

        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            if (LocalBet)
            {
                foreach (GameInterfaceLayer layer in layers)
                {
                    if (!Keeps(layer.Name))
                        layer.Active = false;
                }
            }
            if (!GloveRouletteDraw.Needed)
                return;
            int index = layers.FindIndex(layer => layer.Name == "Vanilla: Entity Health Bars");
            layers.Insert(Math.Max(index, 0), new LegacyGameInterfaceLayer("SoA: Glove Roulette", () =>
            {
                GloveRouletteDraw.Draw(Main.spriteBatch);
                return true;
            }, InterfaceScaleType.Game));
        }

        // Тикает и на паузе: монеты и осколки летят, пока время стоит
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
