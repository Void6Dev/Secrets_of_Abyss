using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // Корона Короля-краба на голове игрока (King_crab.CrownWar.cs). Свой спрайт по размеру головы:
    // королевская вдвое шире плеч. Слой, а не рисунок босса: корона лежит поверх волос, качается
    // вместе с головой при ходьбе и видна на голове носителя на карте
    public class WornCrownLayer : PlayerDrawLayer
    {
        private const float CenterX = 14f;     // px спрайта, что ложится на середину кадра героя (лицо вправо)
        private const float BandY = 22f;       // низ спрайта в кадре героя: корона набекрень, спереди край на лбу, сзади ниже
        private const float WalkBobBase = 2f;  // Main.OffsetsPlayerHeadgear в покое; на подскоке — 0

        private static Asset<Texture2D> _texture;

        public override bool IsHeadLayer => true;

        public override Position GetDefaultPosition() => new AfterParent(PlayerDrawLayers.FaceAcc);

        public override bool GetDefaultVisibility(PlayerDrawSet drawInfo)
            => drawInfo.shadow == 0f && !drawInfo.drawPlayer.dead && !Main.gameMenu
                && King_crab.FindCrownWar() is { } king && king.ShowsCrown(drawInfo.drawPlayer);

        protected override void Draw(ref PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            _texture ??= ModContent.Request<Texture2D>("SoADev/Content/NPCs/Bosses/KingCrab/KingCrabCrownWorn", AssetRequestMode.ImmediateLoad);
            Texture2D tex = _texture.Value;
            Rectangle frame = player.bodyFrame;

            // То же место и та же ось поворота, что у ванильного шлема
            Vector2 at = drawInfo.helmetOffset + new Vector2(
                (int)(drawInfo.Position.X - Main.screenPosition.X - frame.Width / 2 + player.width / 2),
                (int)(drawInfo.Position.Y - Main.screenPosition.Y + player.height - frame.Height + 4f))
                + player.headPosition + drawInfo.headVect;
            int step = frame.Y / frame.Height;
            if (step < Main.OffsetsPlayerHeadgear.Length)
                at.Y += (Main.OffsetsPlayerHeadgear[step].Y - WalkBobBase) * player.gravDir;

            bool left = drawInfo.playerEffect.HasFlag(SpriteEffects.FlipHorizontally);
            bool upsideDown = drawInfo.playerEffect.HasFlag(SpriteEffects.FlipVertically);
            Vector2 origin = new(
                (left ? tex.Width - CenterX : CenterX) + drawInfo.headVect.X - frame.Width / 2f,
                drawInfo.headVect.Y - (upsideDown ? frame.Height - BandY : BandY - tex.Height));

            drawInfo.DrawDataCache.Add(new DrawData(tex, at, null, King_crab.LooseCrownLight(drawInfo.colorArmorHead),
                player.headRotation, origin, 1f, drawInfo.playerEffect));
        }
    }
}
