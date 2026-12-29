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
        public static readonly Piece[] TideCrab = { new("Claw", 46, 20, 16, 16), new("LegsBack", 0, 32, 36, 12), new("LegsFront", 32, 32, 30, 12), new("ShellBack", 0, 12, 30, 24), new("ShellFront", 26, 14, 24, 22) };
        public static readonly Piece[] BarnacleCannoneer = { new("Cap", 6, 4, 12, 8), new("ShellBack", 0, 12, 16, 20), new("ShellFront", 12, 8, 16, 24) };
        public static readonly Piece[] SwampPiranha = { new("Belly", 18, 32, 24, 14), new("Body", 26, 10, 26, 26), new("Fin", 22, 0, 22, 14), new("Head", 0, 8, 30, 34), new("Tail", 48, 8, 20, 28) };
        public static readonly Piece[] CrabKnight = { new("Body", 20, 22, 28, 18), new("Claw", 40, 12, 28, 24), new("Helmet", 10, 0, 36, 24), new("LegsBack", 2, 40, 18, 8), new("LegsFront", 30, 38, 20, 10), new("Shield", 0, 16, 24, 26) };
        public static readonly Piece[] CrabMage = { new("Body", 18, 18, 34, 20), new("Cape", 2, 18, 20, 20), new("Hood", 8, 4, 40, 18), new("LegsBack", 4, 34, 20, 12), new("LegsFront", 32, 34, 16, 12), new("Staff", 48, 4, 16, 42) };
        public static readonly Piece[] LighthouseKeeper = { new("Arm", 24, 28, 8, 14), new("Hat", 6, 2, 30, 22), new("Head", 12, 18, 26, 14), new("Robe", 10, 28, 30, 26) };
    }
}
