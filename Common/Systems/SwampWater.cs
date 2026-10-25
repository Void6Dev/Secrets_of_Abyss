using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent.Liquid;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Common.Systems.JungleLake;
using SoA.Content.NPCs.Enemies;
using SoA.Content.Water;

namespace SoA.Common.Systems
{
    // Вода озера у деревни — вязкая болотная жижа, а не обычная вода.
    //   Растекание: жидкость озера обновляется раз в FlowDelay тиков, как лава (у мёда 10) —
    //     выкопанная яма заполняется медленно, пролитое тянется. При генерации мира
    //     (quickFall) задержки нет, иначе озеро осаживалось бы вечно.
    //   Вид: непрозрачная — ванильная вода рисуется с прозрачностью 0.6
    //     (LiquidRenderer.DEFAULT_OPACITY), пока озеро в кадре — во весь цвет: дна, стен и
    //     задника за ней не видно. Действует на всю воду в кадре, но у деревни другой нет.
    //     Подмена — вокруг Main.DrawWaters: LiquidRenderer.DrawNormalLiquids вшит в вызывающий
    //     код в предкомпилированной сборке, хуки на нём самом не срабатывают.
    //     Только новая система освещения; в ретро-режиме вода рисуется по-старому.
    //   Цвет: у озера всегда болотный стиль воды (SwampWaterStyle). Ванильный выбор стиля
    //     по фону джунглей отвечает раньше стилей модов, поэтому подменяется сам выбор.
    //   Движение: игрока держит SwampWaterPlayer, мобов — SwampWaterNPC.
    // Озеро — его прямоугольник из JungleLakeWorldData с запасом Margin
    public class SwampWater : ModSystem
    {
        private const int FlowDelay = 5;
        private const int Margin = 6;
        private const int StyleReach = 60;              // тайлов от озера до игрока — вода болотная

        public static bool Contains(int tileX, int tileY) => JungleLakeWorldData.IsNear(tileX, tileY, Margin);

        public static bool Contains(Vector2 world) => Contains((int)(world.X / 16f), (int)(world.Y / 16f));

        public override void Load()
        {
            On_Liquid.Update += SlowFlow;
            On_Main.DrawWaters += OpaqueLakeWater;
            On_Main.CalculateWaterStyle += SwampStyle;
        }

        // Задний проход воды (за блоками) и так непрозрачный; передний — над всем, что в воде
        private static void OpaqueLakeWater(On_Main.orig_DrawWaters orig, Main self, bool isBackground)
        {
            if (isBackground || !LakeOnScreen())
            {
                orig(self, isBackground);
                return;
            }

            float vanilla = LiquidRenderer.DEFAULT_OPACITY[LiquidID.Water];
            LiquidRenderer.DEFAULT_OPACITY[LiquidID.Water] = 1f;
            try
            {
                orig(self, isBackground);
            }
            finally
            {
                LiquidRenderer.DEFAULT_OPACITY[LiquidID.Water] = vanilla;
            }
        }

        private static bool LakeOnScreen()
        {
            if (!JungleLakeWorldData.Exists)
                return false;
            int left = (int)(Main.screenPosition.X / 16f) - Margin;
            int top = (int)(Main.screenPosition.Y / 16f) - Margin;
            int right = left + Main.screenWidth / 16 + Margin * 2;
            int bottom = top + Main.screenHeight / 16 + Margin * 2;
            return right >= JungleLakeWorldData.LeftX && left <= JungleLakeWorldData.RightX
                && bottom >= JungleLakeWorldData.WaterTopY && top <= JungleLakeWorldData.BedY;
        }

        // Фонтаны и кровавая луна по-прежнему красят воду по-своему
        private static int SwampStyle(On_Main.orig_CalculateWaterStyle orig, bool ignoreFountains)
        {
            int style = orig(ignoreFountains);
            if (Main.dedServ || (!ignoreFountains && Main.SceneMetrics.ActiveFountainColor >= 0) || (Main.bloodMoon && !Main.dayTime))
                return style;
            Point p = Main.LocalPlayer.Center.ToTileCoordinates();
            return JungleLakeWorldData.IsNear(p.X, p.Y, StyleReach) ? ModContent.GetInstance<SwampWaterStyle>().Slot : style;
        }

        private static void SlowFlow(On_Liquid.orig_Update orig, Liquid self)
        {
            if (!Liquid.quickFall && !WorldGen.gen && Contains(self.x, self.y))
            {
                Tile tile = Main.tile[self.x, self.y];
                if (tile.LiquidAmount > 0 && tile.LiquidType == LiquidID.Water)
                {
                    if (self.delay < FlowDelay)
                    {
                        self.delay++;
                        return;
                    }
                    self.delay = 0;
                }
            }
            orig(self);
        }
    }

    // Мобы в болотной воде вязнут: ход вбок тает, тонут медленно, всплывают тяжело.
    // Боссы и местные обитатели болота к ней привыкли
    public class SwampWaterNPC : GlobalNPC
    {
        private const float HorizontalDrag = 0.92f;
        private const float RiseDrag = 0.95f;
        private const float MaxSink = 3f;

        private static readonly HashSet<int> Natives = new();

        public override void SetStaticDefaults()
        {
            Natives.Add(ModContent.NPCType<MireLeech>());
            Natives.Add(ModContent.NPCType<DrownedVillager>());
        }

        public override void Unload() => Natives.Clear();

        public override void PostAI(NPC npc)
        {
            if (!npc.wet || npc.lavaWet || npc.honeyWet || npc.shimmerWet || npc.boss || Natives.Contains(npc.type)
                || !SwampWater.Contains(npc.Center))
                return;

            npc.velocity.X *= HorizontalDrag;
            if (npc.velocity.Y > MaxSink)
                npc.velocity.Y = MaxSink;
            else if (npc.velocity.Y < 0f)
                npc.velocity.Y *= RiseDrag;
        }
    }
}
