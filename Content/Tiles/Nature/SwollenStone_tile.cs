using Microsoft.Xna.Framework;
using SoADev.Common.Graphics.Particles;
using SoADev.Content.Items.Placeables;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Tiles.Nature
{
    // Вздутая порода: пузыри в камне держат давление и лопаются от чужого — от струи жемчужины глубины.
    // Кирка и взрывчатка её не берут, как печатный камень. Лопает и растит SwollenWalls
    public class SwollenStone_tile : ZoneStoneTile
    {
        private static readonly Color Pulp = new(128, 96, 122), Bubble = new(190, 230, 255);

        protected override Color MapColor => new(104, 74, 104);
        protected override Color GapColor => new(14, 10, 20);
        protected override int StoneDust => DustID.Obsidian;
        protected override float Resist => 4f;
        protected override int PickPower => 350;
        protected override int StoneItem => ModContent.ItemType<SwollenStone>();

        public override bool KillSound(int i, int j, bool fail) => fail;

        public override void KillTile(int i, int j, ref bool fail, ref bool effectOnly, ref bool noItem)
        {
            if (fail || effectOnly || Main.dedServ || WorldGen.gen)
                return;

            Vector2 center = new(i * 16 + 8, j * 16 + 8);
            SoundEngine.PlaySound(SoundID.Item54 with { Volume = 0.8f, Pitch = -0.5f, PitchVariance = 0.4f, MaxInstances = 5 }, center);
            for (int k = 0; k < 2; k++)
                SoAParticles.SpawnTileChunk(center + Main.rand.NextVector2Circular(5f, 5f), Main.rand.NextVector2Circular(3.4f, 3.4f) - new Vector2(0f, 1f), i, j, Pulp);
            for (int k = 0; k < 3; k++)
                SoAParticles.SpawnBubble(center + Main.rand.NextVector2Circular(7f, 7f), Main.rand.NextVector2Circular(2.5f, 2.5f), Main.rand.NextFloat(3f, 7f), Bubble, Main.rand.Next(40, 80));
            SoAParticles.SpawnCloud(center, Main.rand.NextVector2Circular(1.6f, 1.6f), Pulp, 2, 0.5f, Main.rand.Next(30, 60));
        }

        // Наросла заново
        public static void SpawnGrowth(int i, int j)
        {
            if (Main.dedServ)
                return;
            Vector2 center = new(i * 16 + 8, j * 16 + 8);
            SoundEngine.PlaySound(SoundID.Item85 with { Volume = 0.35f, Pitch = -0.6f, PitchVariance = 0.3f, MaxInstances = 3 }, center);
            SoAParticles.SpawnCloud(center, Main.rand.NextVector2Circular(0.8f, 0.8f), Pulp, 2, 0.4f, 26);
            SoAParticles.SpawnBubble(center, Main.rand.NextVector2Circular(1.4f, 1.4f), Main.rand.NextFloat(3f, 5f), Bubble, 40);
        }
    }
}
