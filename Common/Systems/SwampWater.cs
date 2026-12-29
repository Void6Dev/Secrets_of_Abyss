using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.GameContent.Liquid;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.NPCs.Critters;
using SoADev.Common.Graphics.Atmosphere;
using SoADev.Common.Systems.JungleLake;
using SoADev.Content.NPCs.Bosses;
using SoADev.Content.NPCs.Enemies;
using SoADev.Content.Water;

namespace SoADev.Common.Systems
{
    // Вода озера у деревни — вязкая болотная жижа, а не обычная вода.
    //   Растекание: жидкость озера обновляется раз в FlowDelay тиков, как лава (у мёда 10) —
    //     выкопанная яма заполняется медленно, пролитое тянется. При генерации мира
    //     (quickFall) задержки нет, иначе озеро осаживалось бы вечно.
    //   Вид: толщу, муть и всё, что в ней плавает, рисует шейдер дымки (SwampHaze.fx). Снаружи
    //     вода глухая; нырнул — мутная, но прозрачная (SwampHazeFx.Dive): ванильная передняя вода (поверх рыб и игрока, LiquidRenderer.DEFAULT_OPACITY, обычно
    //     0.6) у озера ему не мешает — прозрачная, и шейдер видит, что в воде. Задник болота
    //     (SwampBackdrop) рисуется поверх ванильной задней воды — сквозь толщу был бы виден
    //     лес. Поэтому сразу за задником, перед стенами (DrawLakeMurk), озеро заливается сплошь
    //     цветом толщи BackMurk, освещённым миром: сквозь фильтр шейдера это и есть толща.
    //     Без шейдера (выключен, ретро-освещение) вода — обычная ванильная, болотного цвета.
    //     Действует на всю воду в кадре, но у деревни другой нет. Подмена — вокруг Main.DrawWaters: LiquidRenderer.DrawNormalLiquids
    //     вшит в вызывающий код в предкомпилированной сборке, хуки на нём самом не срабатывают.
    //   Цвет: у озера всегда болотный стиль воды (SwampWaterStyle). Ванильный выбор стиля
    //     по фону джунглей отвечает раньше стилей модов, поэтому подменяется сам выбор.
    //   Движение: игрока держит SwampWaterPlayer, мобов — SwampWaterNPC.
    // Озеро — его прямоугольник из JungleLakeWorldData с запасом Margin
    public class SwampWater : ModSystem
    {
        private const int FlowDelay = 5;
        private const int Margin = 6;
        private const int StyleReach = 60;              // тайлов от озера до игрока — вода болотная
        private const float FrontOpacity = 0f;         // передняя вода, пока толщу рисует шейдер
        private static readonly Vector3 BackMurk = new(0.2f, 0.19f, 0.08f);  // = WaterTop в SwampHazeFx

        public static bool Contains(int tileX, int tileY) => JungleLakeWorldData.IsNear(tileX, tileY, Margin);

        public static bool Contains(Vector2 world) => Contains((int)(world.X / 16f), (int)(world.Y / 16f));

        public override void Load()
        {
            On_Liquid.Update += SlowFlow;
            On_Main.DrawWaters += MurkyLakeWater;
            On_Main.CalculateWaterStyle += SwampStyle;
        }

        // Задний проход — за стенами и блоками, передний — над всем, что в воде
        private static void MurkyLakeWater(On_Main.orig_DrawWaters orig, Main self, bool isBackground)
        {
            if (!LakeOnScreen())
            {
                orig(self, isBackground);
                return;
            }

            if (isBackground)
            {
                orig(self, isBackground);
                return;
            }

            float vanilla = LiquidRenderer.DEFAULT_OPACITY[LiquidID.Water];
            LiquidRenderer.DEFAULT_OPACITY[LiquidID.Water] = MathHelper.Lerp(vanilla, FrontOpacity, SwampHazeFx.SeeThrough);
            try
            {
                orig(self, isBackground);
            }
            finally
            {
                LiquidRenderer.DEFAULT_OPACITY[LiquidID.Water] = vanilla;
            }
        }

        // Заливка за всем, что в воде: по тайлам с водой озера, по уровню воды в тайле. Зовёт
        // SwampBackdrop перед стенами, когда задник уже лёг (spriteBatch открыт с Main.Transform)
        public static void DrawLakeMurk(SpriteBatch sb)
        {
            float shown = SwampHazeFx.SeeThrough;
            if (shown <= 0.001f || !LakeOnScreen())
                return;

            Texture2D pixel = TextureAssets.MagicPixel.Value;
            Vector2 offset = -Main.screenPosition;
            int left = Math.Max((int)(Main.screenPosition.X / 16f) - 1, JungleLakeWorldData.LeftX - Margin);
            int right = Math.Min((int)((Main.screenPosition.X + Main.screenWidth) / 16f) + 1, JungleLakeWorldData.RightX + Margin);
            int top = Math.Max((int)(Main.screenPosition.Y / 16f) - 1, JungleLakeWorldData.WaterTopY - Margin * 3);
            int bottom = Math.Min((int)((Main.screenPosition.Y + Main.screenHeight) / 16f) + 1, JungleLakeWorldData.BedY + Margin);
            for (int x = Math.Max(left, 1); x <= Math.Min(right, Main.maxTilesX - 2); x++)
            {
                for (int y = Math.Max(top, 1); y <= Math.Min(bottom, Main.maxTilesY - 2); y++)
                {
                    Tile tile = Main.tile[x, y];
                    if (tile.LiquidAmount == 0 || tile.LiquidType != LiquidID.Water)
                        continue;
                    // Тайл под полным тайлом воды — заливаем целиком, верхний — по уровню
                    int height = Main.tile[x, y - 1].LiquidAmount > 0 ? 16 : Math.Max(1, tile.LiquidAmount * 16 / 255);
                    Color color = new Color(BackMurk * Lighting.GetColor(x, y).ToVector3()) * shown;
                    sb.Draw(pixel, new Rectangle((int)(x * 16 + offset.X), (int)(y * 16 + 16 - height + offset.Y), 16, height), color);
                }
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
            Natives.Add(ModContent.NPCType<DrownedHauler>());
            Natives.Add(ModContent.NPCType<DrownedElder>());
            Natives.Add(ModContent.NPCType<Heron>());           // бродит по мелководью и взлетает с него
            Natives.Add(ModContent.NPCType<SwampPiranha>());    // густоту считает сама, в своём AI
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
