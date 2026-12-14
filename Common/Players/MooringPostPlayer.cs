using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Common.Graphics.Particles;
using SoA.Content.Items.Weapons;
using SoA.Content.NPCs.Enemies;

namespace SoA.Common.Players
{
    // Перезарядка ПКМ причальной сваи. На игроке, а не на предмете: вторая свая в сумке её не обходит
    public class MooringPostPlayer : ModPlayer
    {
        private const int PlantCooldown = 600;

        private int _cooldown;

        public bool CanPlant => _cooldown <= 0;

        public void StartCooldown() => _cooldown = PlantCooldown;

        public override void PostUpdateMiscEffects()
        {
            if (_cooldown <= 0 || --_cooldown > 0)
                return;
            if (Player.whoAmI != Main.myPlayer || Player.HeldItem.ModItem is not MooringPost)
                return;
            // Готово: блик у руки и тихий звон
            SoAParticles.SpawnGlint(Player.MountedCenter + new Vector2(Player.direction * 10f, 2f), DrownedHauler.BloodFoam, 22f, 14);
            SoundEngine.PlaySound(SoundID.MaxMana with { Volume = 0.45f, Pitch = -0.4f }, Player.Center);
        }
    }
}
