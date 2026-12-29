using System;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;
using SoADev.Common.Players;

namespace SoADev.Common.UI
{
    // Звёзды маны загораются по мере съеденных Тлеющих кристаллов: при всех пяти горит вся своя мана,
    // синими остаются только звёзды от снаряжения. Работает во всех трёх стилях полосок игры
    public class CinderManaOverlay : ModResourceOverlay
    {
        private const string Folder = "SoADev/Assets/Textures/UI/";

        private Asset<Texture2D> _classicStar, _fancyStar, _bar;

        public override void SetStaticDefaults()
        {
            _classicStar = ModContent.Request<Texture2D>(Folder + "ManaStar_Classic");
            _fancyStar = ModContent.Request<Texture2D>(Folder + "ManaStar_Fancy");
            _bar = ModContent.Request<Texture2D>(Folder + "ManaBar");
        }

        public override bool PreDrawResource(ResourceOverlayDrawContext context)
        {
            int crystals = Main.LocalPlayer.GetModPlayer<CinderCrystalPlayer>().Crystals;
            if (crystals == 0)
                return true;

            Asset<Texture2D> burning = BurningVersion(context.texture);
            if (burning == null || context.resourceNumber >= BurningStars(context, crystals))
                return true;

            context.texture = burning;
            context.Draw();
            return false;
        }

        private static int BurningStars(ResourceOverlayDrawContext context, int crystals)
        {
            float ownStars = Main.LocalPlayer.statManaMax / context.snapshot.ManaPerSegment;
            return (int)MathF.Round(ownStars * crystals / CinderCrystalPlayer.MaxCrystals);
        }

        // null — это не заливка маны: сердце, рамка или чужой набор
        private Asset<Texture2D> BurningVersion(Asset<Texture2D> texture)
        {
            if (texture == TextureAssets.Mana)
                return _classicStar;
            if (texture.Name.EndsWith("Star_Fill", StringComparison.Ordinal))
                return _fancyStar;
            return texture.Name.EndsWith("MP_Fill", StringComparison.Ordinal) ? _bar : null;
        }
    }
}
