using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.UI;
using Terraria.UI.Chat;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // Игрок с короной Короля-краба (King_crab.CrownWar.cs): бросок клавишей выброса предмета
    // и потеря короны от удара. Кто носитель, решает сервер, здесь этого не хранят
    public class CrownBearerPlayer : ModPlayer
    {
        private bool _throwHeld;

        public override void SetControls()
        {
            if (Player.whoAmI != Main.myPlayer)
                return;
            bool pressed = Player.controlThrow && !_throwHeld;
            _throwHeld = Player.controlThrow;
            if (King_crab.FindCrownWar() is not { } king || !king.WearsCrown(Player))
                return;

            Player.controlThrow = false; // бросают корону, а не предмет из рук
            if (!pressed || Main.drawingPlayerChat || king.ClashHolder == Player.whoAmI)
                return;
            Vector2 aim = Main.MouseWorld - Player.Center;
            if (Main.netMode != NetmodeID.MultiplayerClient)
            {
                king.ThrowCrown(Player.whoAmI, aim);
                return;
            }
            ModPacket packet = Mod.GetPacket();
            packet.Write((byte)SoAPacketType.CrabCrownThrow);
            packet.Write(aim.X);
            packet.Write(aim.Y);
            packet.Send();
        }

        // Шлем под короной не виден: иначе она торчала бы из него
        public override void FrameEffects()
        {
            if (King_crab.FindCrownWar() is { } king && king.WearsCrown(Player))
                Player.head = -1;
        }

        public override void OnHurt(Player.HurtInfo info)
        {
            if (Main.netMode != NetmodeID.MultiplayerClient)
                King_crab.FindCrownWar()?.OnBearerHurt(Player, info.DamageSource);
        }
    }

    // Клавиша броска над своей короной
    public class CrownThrowHint : ModSystem
    {
        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            int at = layers.FindIndex(l => l.Name == "Vanilla: Entity Health Bars");
            if (at < 0)
                return;
            layers.Insert(at + 1, new LegacyGameInterfaceLayer("SoADev: Crown Throw Hint", () =>
            {
                Draw(Main.spriteBatch);
                return true;
            }, InterfaceScaleType.Game));
        }

        private static void Draw(SpriteBatch sb)
        {
            if (Main.gameMenu || King_crab.FindCrownWar() is not { } king || !king.WearsCrown(Main.LocalPlayer)
                || king.ClashHolder == Main.myPlayer)
                return;
            string key = PlayerInput.GenerateInputTag_ForCurrentGamemode(true, TriggerNames.Throw);
            if (string.IsNullOrEmpty(key))
                return;
            var font = FontAssets.MouseText.Value;
            Vector2 size = ChatManager.GetStringSize(font, key, Vector2.One);
            Vector2 at = Main.LocalPlayer.Top - Main.screenPosition - new Vector2(size.X / 2f, 46f);
            ChatManager.DrawColorCodedStringWithShadow(sb, font, key, at.Floor(), new Color(255, 214, 110), 0f, Vector2.Zero, Vector2.One);
        }
    }
}
