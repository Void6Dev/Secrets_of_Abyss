using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Common.Utils
{
    // Куски тела при смерти — по образцу гарпунщика: каждый вылетает с того места, где был на кадре,
    // в сторону от середины тела и по направлению удара. Куски вырезаны из кадра 0 и лежат
    // атласом (GoreAtlases), у каждого есть зеркальный двойник с суффиксом L: гор не отражается.
    // Порядок в таблице = порядок ячеек атласа.
    // Таблицы ниже — координаты кусков на кадре, их пишет генератор ~/.cache/soa-art/gores/cut.py
    public static class BodyGores
    {
        public readonly record struct Piece(string Name, int X, int Y, int W, int H);

        // anchor — мировая точка, где на экране стоит origin кадра; origin — в координатах неотражённого
        // кадра; mirrored — кадр нарисован отражённым относительно PNG
        public static void Burst(NPC npc, string prefix, Piece[] pieces, Vector2 anchor, Vector2 origin, int frameW,
            bool mirrored, NPC.HitInfo hit, float rotation = 0f, float force = 1f)
        {
            if (Main.netMode == NetmodeID.Server)
                return;

            Mod mod = ModContent.GetInstance<global::SoADev.SoADev>();
            if (mirrored)
                origin.X = frameW - origin.X;

            Vector2 middle = Vector2.Zero;
            foreach (Piece piece in pieces)
                middle += PieceCenter(piece, frameW, mirrored) - origin;
            middle /= pieces.Length;

            foreach (Piece piece in pieces)
            {
                if (!mod.TryFind(prefix + piece.Name + (mirrored ? "L" : ""), out ModGore found) || found is not AtlasGore gore)
                    continue;

                Vector2 local = PieceCenter(piece, frameW, mirrored) - origin;
                Vector2 away = (local - middle).SafeNormalize(-Vector2.UnitY).RotatedBy(rotation);
                Vector2 center = anchor + local.RotatedBy(rotation);
                Vector2 velocity = npc.velocity * 0.4f
                    + (away * Main.rand.NextFloat(1f, 2f)
                    + new Vector2(hit.HitDirection * Main.rand.NextFloat(0.5f, 1.8f), -Main.rand.NextFloat(1f, 2.5f))) * force;
                Gore g = Gore.NewGorePerfect(npc.GetSource_Death(), center - gore.Size / 2f, velocity, gore.Type);
                g.rotation = rotation;
            }
        }

        private static Vector2 PieceCenter(Piece piece, int frameW, bool mirrored)
        {
            float x = mirrored ? frameW - piece.X - piece.W : piece.X;
            return new Vector2(x + piece.W / 2f, piece.Y + piece.H / 2f);
        }

        public static readonly Piece[] DrownedVillager = { new("ArmBack", 0, 26, 14, 12), new("ArmFront", 24, 30, 12, 14), new("Hat", 8, 10, 24, 16), new("Head", 6, 18, 22, 12), new("LegBack", 10, 40, 10, 14), new("LegFront", 16, 42, 10, 12), new("Torso", 10, 26, 18, 18) };
        public static readonly Piece[] TideCrab = { new("Claw", 56, 42, 16, 16), new("LegsBack", 10, 54, 36, 12), new("LegsFront", 42, 54, 30, 12), new("ShellBack", 10, 34, 30, 24), new("ShellFront", 36, 36, 24, 22) };
        public static readonly Piece[] BarnacleCannoneer = { new("Cap", 6, 4, 12, 8), new("ShellBack", 0, 12, 16, 20), new("ShellFront", 12, 8, 16, 24) };
        public static readonly Piece[] Fibber = { new("Jaw", 4, 38, 42, 32), new("Head", 4, 6, 52, 44), new("Belly", 38, 46, 48, 30), new("Back", 52, 2, 34, 48), new("Tail", 82, 26, 30, 38) };
        public static readonly Piece[] AirHog = { new("Head", 4, 22, 52, 38), new("Body", 52, 0, 50, 64), new("Leaf", 68, 60, 34, 32), new("Tail", 98, 46, 48, 58) };
        public static readonly Piece[] GorgonStar = { new("Disc", 60, 60, 40, 40), new("ArmTop", 6, 8, 96, 60), new("ArmRight", 98, 36, 46, 54), new("ArmLeft", 12, 58, 56, 32), new("ArmLow", 44, 92, 110, 66) };
        public static readonly Piece[] ShadowJelly = { new("BellLeft", 0, 2, 32, 36), new("BellRight", 26, 2, 38, 38), new("RibbonLeft", 6, 34, 26, 68), new("RibbonRight", 32, 34, 30, 74) };
        public static readonly Piece[] SwampPiranha = { new("Belly", 18, 32, 24, 14), new("Body", 26, 10, 26, 26), new("Fin", 22, 0, 22, 14), new("Head", 0, 8, 30, 34), new("Tail", 48, 8, 20, 28) };
        public static readonly Piece[] Stingray = { new("Head", 46, 74, 24, 28), new("Body", 70, 66, 46, 34), new("WingBack", 54, 54, 50, 34), new("WingFront", 74, 82, 50, 48), new("Tail", 116, 48, 64, 34), new("Sting", 174, 42, 28, 18) };
        public static readonly Piece[] CrabKnight = { new("Body", 42, 42, 28, 18), new("Claw", 62, 32, 28, 24), new("Helmet", 32, 20, 36, 24), new("LegsBack", 24, 60, 18, 8), new("LegsFront", 52, 58, 20, 10), new("Shield", 22, 36, 24, 26) };
        public static readonly Piece[] CrabMage = { new("Body", 38, 54, 40, 16), new("Cape", 18, 54, 24, 20), new("Hood", 20, 30, 50, 24), new("LegsBack", 20, 68, 14, 8), new("LegsFront", 50, 68, 20, 8), new("Staff", 66, 36, 18, 40) };
        public static readonly Piece[] LighthouseKeeper = { new("Arm", 24, 28, 8, 14), new("Hat", 6, 2, 30, 22), new("Head", 12, 18, 26, 14), new("Robe", 10, 28, 30, 26) };
    }
}
