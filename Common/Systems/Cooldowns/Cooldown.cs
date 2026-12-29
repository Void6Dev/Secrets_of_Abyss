using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Localization;
using Terraria.ModLoader;

namespace SoADev.Common.Systems.Cooldowns
{
    // ПЕРЕЗАРЯДКА — не бафф: не занимает его место, её не снимают медсестра, смерть и перезаход.
    // Наследник (Content/Cooldowns, рядом его значок) — это только вид; отсчёт у игрока — CooldownPlayer,
    // ряд значков под баффами — CooldownRack. Имя и описание — Mods.SoADev.Cooldowns
    public abstract class Cooldown : ModType, ILocalizedModType
    {
        public string LocalizationCategory => "Cooldowns";
        public LocalizedText DisplayName => this.GetLocalization(nameof(DisplayName), PrettyPrintName);
        public LocalizedText Description => this.GetLocalization(nameof(Description), () => "");

        // Цвет оставшегося времени на кольце
        public abstract Color RingColor { get; }

        public Asset<Texture2D> Icon { get; private set; }

        protected sealed override void Register() => ModTypeLookup<Cooldown>.Register(this);

        public sealed override void SetupContent()
        {
            _ = DisplayName;
            _ = Description;
            if (!Main.dedServ)
                Icon = ModContent.Request<Texture2D>(GetType().FullName.Replace('.', '/'));
            SetStaticDefaults();
        }
    }
}
