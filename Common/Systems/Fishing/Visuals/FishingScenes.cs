using System.Collections.Generic;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ModLoader;

namespace SoADev.Common.Systems.Fishing
{
    // Все схватки, которые видно этому клиенту. Поплавок каждый тик подтверждает свою сцену
    // (Keep), а доживает она сама: волны расходятся и после того, как поплавка не стало.
    // Рисуется вокруг слоя снарядов: рыба — под поплавком, волны — поверх него, и всё это
    // под передней водой
    public class FishingScenes : ModSystem
    {
        private static readonly List<FishingScene> Active = new();

        public override void Load()
        {
            if (!Main.dedServ)
                On_Main.DrawProjectiles += DrawAround;
        }

        public override void Unload()
        {
            Active.Clear();
            WaterPalette.Forget();
        }

        public override void OnWorldUnload() => Active.Clear();

        public static void Keep(Projectile bobber, FishingFight fight)
        {
            if (Main.dedServ || Of(fight) != null)
                return;
            Active.Add(new FishingScene(bobber, fight));
        }

        public static FishingScene Of(FishingFight fight)
        {
            foreach (FishingScene scene in Active)
            {
                if (scene.Fight == fight)
                    return scene;
            }
            return null;
        }

        public override void PostUpdateDusts()
        {
            for (int i = Active.Count - 1; i >= 0; i--)
            {
                Active[i].Update();
                if (Active[i].Finished)
                    Active.RemoveAt(i);
            }
        }

        private static void DrawAround(On_Main.orig_DrawProjectiles orig, Main self)
        {
            DrawLayer(over: false);
            orig(self);
            DrawLayer(over: true);
        }

        private static void DrawLayer(bool over)
        {
            if (Active.Count == 0)
                return;

            SpriteBatch sb = Main.spriteBatch;
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None,
                Main.Rasterizer, null, Main.Transform);
            foreach (FishingScene scene in Active)
            {
                if (over)
                    scene.DrawOver(sb);
                else
                    scene.DrawUnder(sb);
            }
            sb.End();
        }
    }
}
