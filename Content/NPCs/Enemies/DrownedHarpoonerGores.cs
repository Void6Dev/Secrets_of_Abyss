using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Common.Graphics;
using SoA.Common.Utils;
using SoA.Content.Projectiles.Harpooner;

namespace SoA.Content.NPCs.Enemies
{
    // Куски утонувшего гарпунщика. Баллон, торс и ноги — простые горы из Assets/Gores (их tML
    // подхватывает сам). Шлем — свой: свет в иллюминаторе ещё горит, потом гаснет с перебоями,
    // из горловины выливается вода, под водой уходит последний воздух. Ружьё и гарпун летят
    // теми же текстурами, что в руках, — перерисованные, они и в смерти новые
    public abstract class DiverHelmetGore : ModGore
    {
        private const int SteadyTicks = 45;      // столько свет горит ровно
        internal const int GlowTicks = 210;      // к этому тику гаснет совсем
        private const int PourTicks = 70;        // столько из горловины льётся вода
        private const int LastBreathTicks = 150; // столько под водой из шлема идёт воздух

        private static readonly int[] Age = new int[Main.gore.Length];

        public override void OnSpawn(Gore gore, IEntitySource source)
        {
            int index = Array.IndexOf(Main.gore, gore);
            if (index >= 0)
                Age[index] = 0;
        }

        public override bool Update(Gore gore)
        {
            int index = Array.IndexOf(Main.gore, gore);
            if (index < 0)
                return true;
            int age = ++Age[index];

            Texture2D texture = TextureAssets.Gore[Type].Value;
            Vector2 half = texture.Size() / 2f * gore.scale;
            Vector2 center = gore.position + half;
            float glow = Glow(index);
            if (glow > 0f)
                Lighting.AddLight(center, DrownedHarpooner.PortholeLight * glow);

            // Горловина — низ шлема, крутится вместе с ним
            Vector2 down = Vector2.UnitY.RotatedBy(gore.rotation);
            Vector2 neck = center + down * (half.Y - 2f);
            if (SoACombat.IsUnderLiquidSurface(center))
            {
                if (age < LastBreathTicks && age % 5 == 0)
                {
                    Dust bubble = Dust.NewDustPerfect(neck, DustID.BreatheBubble,
                        new Vector2(Main.rand.NextFloat(-0.4f, 0.4f), -Main.rand.NextFloat(0.6f, 1.6f)));
                    bubble.scale = Main.rand.NextFloat(0.6f, 1f) * (1f - age / (float)LastBreathTicks * 0.5f);
                }
            }
            else if (age < PourTicks && age % 2 == 0)
            {
                Dust water = Dust.NewDustPerfect(neck, DustID.Water, down * Main.rand.NextFloat(0.5f, 1.8f)
                    + new Vector2(Main.rand.NextFloat(-0.4f, 0.4f), 0f));
                water.scale = Main.rand.NextFloat(0.8f, 1.1f) * (1f - age / (float)PourTicks * 0.5f);
            }
            return true;
        }

        // Ровно горит, потом тускнеет и пропадает всё чаще — как лампа, у которой садится батарея.
        // Перебои от номера тика и гора, без Main.rand: рисование и свет видят одно и то же
        internal static float Glow(int index)
        {
            int age = Age[index];
            if (age >= GlowTicks)
                return 0f;
            if (age < SteadyTicks)
                return 0.9f;
            float fade = 1f - (age - SteadyTicks) / (float)(GlowTicks - SteadyTicks);
            int hash = ((age / 3) * 7919 + index * 104729) & 1023;
            bool dropout = hash % 100 < (1f - fade) * 75f;
            return dropout ? 0.04f * fade : 0.15f + 0.75f * fade;
        }

        internal static void DrawGlows(SpriteBatch spriteBatch)
        {
            for (int i = 0; i < Main.gore.Length; i++)
            {
                Gore gore = Main.gore[i];
                if (!gore.active || gore.ModGore is not DiverHelmetGore)
                    continue;
                float glow = Glow(i) * (1f - gore.alpha / 255f);
                if (glow <= 0f)
                    continue;
                Texture2D texture = TextureAssets.Gore[gore.type].Value;
                Texture2D mask = RuntimeGlowMask.Get(texture, "porthole", DrownedHarpooner.IsPortholeGlass, minCluster: 8);
                if (mask == null)
                    continue;
                // Как ваниль рисует однокадровый гор: центр текстуры в position + половина размера
                Vector2 half = texture.Size() / 2f;
                spriteBatch.Draw(mask, gore.position + half + gore.drawOffset - Main.screenPosition, null,
                    Color.White * glow, gore.rotation, half, gore.scale, SpriteEffects.None, 0f);
            }
        }
    }

    public class DrownedHarpoonerHelmet : DiverHelmetGore
    {
        public override string Texture => "SoA/Assets/Gores/DrownedHarpoonerHelmet";
    }

    public class DrownedHarpoonerHelmetL : DiverHelmetGore
    {
        public override string Texture => "SoA/Assets/Gores/DrownedHarpoonerHelmetL";
    }

    public class DrownedHarpoonerGunGore : ModGore
    {
        public override string Texture => DrownedHarpooner.GunTexture;
    }

    public class DrownedHarpoonerSpearGore : ModGore
    {
        public override string Texture => HarpoonerHarpoon.TexturePath;
    }

    // Свет в иллюминаторе упавшего шлема рисуется сразу после ванильных горов, в том же батче
    public class DiverHelmetGlowSystem : ModSystem
    {
        public override void Load()
        {
            if (!Main.dedServ)
                On_Main.DrawGore += DrawGoreWithGlows;
        }

        private static void DrawGoreWithGlows(On_Main.orig_DrawGore orig, Main self)
        {
            orig(self);
            DiverHelmetGore.DrawGlows(Main.spriteBatch);
        }
    }
}
