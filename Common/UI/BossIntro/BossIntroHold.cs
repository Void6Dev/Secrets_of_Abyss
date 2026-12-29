using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Common.UI
{
    // Пока на экране заставка босса, игрок замер: висит там, где его застали (хоть в прыжке),
    // ни одна кнопка не работает и ничто его не ранит. Чат остаётся — его игра читает мимо
    // PlayerInput. Боссы на это же время неуязвимы, каждый считает его сам (BossIntro.LengthTicks):
    // сервер заставки не видит.
    public class BossIntroInput : ModSystem
    {
        // Клавиши гасятся до того, как их увидит кто угодно: ваниль, интерфейс, клавиши модов.
        // На паузе не трогаем: заставка стоит вместе с игрой, и снять паузу было бы нечем
        public override void PostUpdateInput()
        {
            if (Main.gameMenu || Main.gamePaused || !BossIntroHoldPlayer.Holds(Main.LocalPlayer))
                return;

            CloseWindows(Main.LocalPlayer);
            PlayerInput.Triggers.Current.Reset();
            PlayerInput.Triggers.JustPressed.Reset();
            PlayerInput.Triggers.JustReleased.Reset();
            PlayerInput.ScrollWheelDelta = PlayerInput.ScrollWheelDeltaForUI = 0;
            Main.mouseLeft = Main.mouseRight = Main.mouseMiddle = Main.mouseXButton1 = Main.mouseXButton2 = false;
        }

        // Как Escape: по окну за раз, пока не закроются все
        private static void CloseWindows(Player player)
        {
            for (int i = 0; i < 8 && (Main.playerInventory || Main.mapFullscreen || Main.ingameOptionsWindow
                || Main.inFancyUI || player.talkNPC >= 0 || player.sign >= 0); i++)
                player.ToggleInv();
        }
    }

    public class BossIntroHoldPlayer : ModPlayer
    {
        private const int ImmuneAfter = 40;         // мог стоять вплотную к боссу: дать отойти
        private const float TeleportDistance = 160f; // унесло дальше — это телепорт, держим на новом месте
        private const int SyncEvery = 10;

        private bool _held;
        private int _ticks;
        private Vector2 _spot;
        private bool _airborne;
        private Rectangle _legFrame, _bodyFrame;

        public static bool Holds(Player player)
            => player.whoAmI == Main.myPlayer && !Main.dedServ && BossIntro.LocksPlayer && !player.dead && !player.ghost;

        public override void PreUpdate()
        {
            if (Player.whoAmI != Main.myPlayer)
                return;
            bool held = Holds(Player);
            if (held && !_held)
                Freeze();
            else if (!held && _held && !Player.dead)
                Player.SetImmuneTimeForAllTypes(ImmuneAfter);
            _held = held;
            if (_held)
                Player.breathCD = 0;
        }

        private void Freeze()
        {
            _ticks = 0;
            _spot = Player.position;
            _airborne = Player.velocity.Y != 0f;
            _legFrame = Player.legFrame;
            _bodyFrame = Player.bodyFrame;
            Player.RemoveAllGrapplingHooks();
        }

        public override void PreUpdateMovement()
        {
            if (_held)
                Stop();
        }

        public override void PostUpdate()
        {
            if (!_held)
                return;
            // Конвейер, течение, рывок оружия — всё, что сдвинуло мимо скорости
            if (Vector2.Distance(Player.position, _spot) > TeleportDistance)
                _spot = Player.position;
            Player.position = _spot;
            Stop();

            // Без скорости игра рисует его стоящим; в воздухе оставляем позу прыжка
            if (_airborne)
            {
                Player.legFrame = _legFrame;
                if (Player.itemAnimation <= 0)
                    Player.bodyFrame = _bodyFrame;
            }

            // У остальных его тянет вниз их собственная физика
            if (Main.netMode == NetmodeID.MultiplayerClient && _ticks++ % SyncEvery == 0)
                NetMessage.SendData(MessageID.PlayerControls, number: Player.whoAmI);
        }

        private void Stop()
        {
            Player.velocity = Vector2.Zero;
            Player.fallStart = Player.fallStart2 = (int)(Player.position.Y / 16f);
        }

        public override void UpdateLifeRegen()
        {
            if (_held)
                Player.lifeRegen = Math.Max(Player.lifeRegen, 0);
        }

        public override bool ImmuneTo(PlayerDeathReason damageSource, int cooldownCounter, bool dodgeable) => _held;
    }
}
