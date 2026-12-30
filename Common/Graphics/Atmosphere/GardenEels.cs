using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Systems;
using SoADev.Content.Biomes;
using SoADev.Content.Tiles.Nature;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Садовые угри: полянки тонких рыбок, торчащих из приливного песка на дне порта (зона I).
    // Качаются волной вдоль полянки; кто плывёт рядом — втягиваются в песок, ближние раньше,
    // и потом выглядывают по одному. Где растёт полянка, решает хэш столбца, поэтому места
    // постоянные и в старых мирах они тоже есть. Чистая косметика на клиенте, по сети ничего.
    // Выключается «Живым миром» в конфиге вместе со стаями
    public class GardenEels : ModSystem
    {
        private struct Eel
        {
            public float Out;           // насколько вылез, 0..1
            public int Wait;            // тиков до того, как снова выглянет
            public uint Seen;           // последний осмотр, на котором место ещё годилось
        }

        private const int FrameW = 18, FrameH = 44, SwayFrames = 4;
        private const int PatchTiles = 26;              // шаг сетки полянок
        private const int PatchRarity = 2;              // полянка в каждой второй ячейке
        private const int PatchHalfMin = 5, PatchHalfMax = 10;
        private const float MinDepth = 0.08f, MaxDepth = 1f;
        private const int ClearWaterTiles = 4;
        private const int RescanTicks = 30, SwayTicks = 13;
        private const int EdgeTiles = 16;               // запас за краем кадра: столько не проплыть между осмотрами
        private const float FearRadius = 120f, FearSpeed = 0.5f;
        private const float HideRate = 0.14f, EmergeRate = 0.012f;
        private const int MaxEels = 160;

        // Чуть светятся сами: на дне порта света почти нет, а поверх угрей ещё рисуется вода
        private static readonly Vector3 OwnLight = new(0.5f, 0.6f, 0.66f);

        private static readonly Dictionary<Point16, Eel> _eels = new();
        private static readonly List<Point16> _keys = new();
        private static Asset<Texture2D> _sheet;
        private static int _rescan;

        public override void Load()
        {
            if (Main.dedServ)
                return;
            _sheet = ModContent.Request<Texture2D>("SoADev/Assets/Textures/Ambience/GardenEel");
            On_Main.DrawDust += DrawAfterDust;
        }

        public override void Unload()
        {
            _sheet = null;
            _eels.Clear();
        }

        public override void OnWorldUnload() => _eels.Clear();

        internal static int Count => _eels.Count;

        private static uint Hash(int a, int b)
        {
            uint h = (uint)a * 374761393u + (uint)b * 668265263u;
            h = (h ^ (h >> 13)) * 1274126177u;
            return h ^ (h >> 16);
        }

        // Сидит ли угорь в этом столбце: ячейка с полянкой, расстояние до её середины, и не каждый подряд
        internal static bool ColumnHasEel(int x)
        {
            int cell = x / PatchTiles;
            uint patch = Hash(cell, 71);
            if (patch % PatchRarity != 0)
                return false;
            int half = PatchHalfMin + (int)(patch / 7 % (PatchHalfMax - PatchHalfMin + 1));
            return Math.Abs(x % PatchTiles - PatchTiles / 2) <= half && Hash(x, 13) % 10 < 7;
        }

        // Ровный приливный песок, ничем не заросший, и над ним чистая вода
        internal static bool GoodFloor(int x, int y)
        {
            Tile floor = Main.tile[x, y];
            if (!floor.HasUnactuatedTile || floor.TileType != ModContent.TileType<Tidesand_tile>() || floor.IsHalfBlock || floor.Slope != SlopeType.Solid)
                return false;
            for (int d = 1; d <= ClearWaterTiles; d++)
            {
                Tile above = Main.tile[x, y - d];
                if (above.HasTile || above.LiquidAmount < 200 || above.LiquidType != LiquidID.Water)
                    return false;
            }
            float depth = NobodysShoreWorldData.DepthLevelAt(x, y);
            return depth is >= MinDepth and <= MaxDepth;
        }

        public override void PostUpdateDusts()
        {
            if (Main.dedServ)
                return;
            // Погибший ещё смотрит на дно порта: угри остаются до возрождения
            bool away = !TideAtmosphere.IsActive && !Main.LocalPlayer.dead;
            if (!TideFishSchools.Enabled || away || !NobodysShoreWorldData.HasBounds)
            {
                _eels.Clear();
                return;
            }

            if (--_rescan <= 0)
            {
                _rescan = RescanTicks;
                Rescan();
            }
            if (_eels.Count == 0)
                return;

            IReadOnlyList<WaterDisturber> disturbers = WaterDisturbers.Get();
            _keys.Clear();
            _keys.AddRange(_eels.Keys);
            foreach (Point16 key in _keys)
            {
                Eel eel = _eels[key];
                if (Afraid(new Vector2(key.X * 16 + 8, key.Y * 16 - 16), disturbers))
                    eel.Wait = 90 + (int)(Hash(key.X, (int)(Main.GameUpdateCount / 60)) % 150);

                if (eel.Wait > 0)
                {
                    eel.Wait--;
                    eel.Out = Math.Max(0f, eel.Out - HideRate);
                }
                else
                    eel.Out = Math.Min(1f, eel.Out + EmergeRate);
                _eels[key] = eel;
            }
        }

        private static bool Afraid(Vector2 at, IReadOnlyList<WaterDisturber> disturbers)
        {
            foreach (WaterDisturber d in disturbers)
            {
                if (d.Velocity.LengthSquared() > FearSpeed * FearSpeed && Vector2.DistanceSquared(d.Center, at) < FearRadius * FearRadius)
                    return true;
            }
            return false;
        }

        private static void Rescan()
        {
            Rectangle view = TideFishSchools.VisibleWorldRect();
            int left = Math.Max(view.Left / 16 - EdgeTiles, 12), right = Math.Min(view.Right / 16 + EdgeTiles, Main.maxTilesX - 12);
            int top = Math.Max(view.Top / 16 - EdgeTiles, 12), bottom = Math.Min(view.Bottom / 16 + EdgeTiles, Main.maxTilesY - 12);
            uint now = Main.GameUpdateCount;

            for (int x = left; x <= right; x++)
            {
                if (!ColumnHasEel(x))
                    continue;
                for (int y = top; y <= bottom; y++)
                {
                    if (!GoodFloor(x, y))
                        continue;
                    var key = new Point16(x, y);
                    if (_eels.TryGetValue(key, out Eel eel))
                        eel.Seen = now;
                    else if (_eels.Count < MaxEels)
                        eel = new Eel { Out = 1f, Seen = now };
                    else
                        continue;
                    _eels[key] = eel;
                }
            }

            _keys.Clear();
            foreach (KeyValuePair<Point16, Eel> pair in _eels)
            {
                if (pair.Value.Seen != now)
                    _keys.Add(pair.Key);
            }
            foreach (Point16 key in _keys)
                _eels.Remove(key);
        }

        private static void DrawAfterDust(On_Main.orig_DrawDust orig, Main self)
        {
            orig(self);
            if (_eels.Count == 0 || _sheet is not { IsLoaded: true })
                return;

            SpriteBatch sb = Main.spriteBatch;
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, Main.Rasterizer, null, Main.GameViewMatrix.TransformationMatrix);
            foreach ((Point16 key, Eel eel) in _eels)
            {
                uint hash = Hash(key.X, key.Y);
                // Рост у каждого свой; низ кадра уходит в песок, поэтому срезаем снизу, шагом в 2 px
                int tall = FrameH - 2 * (int)(hash % 8);
                int shown = (int)(tall * eel.Out / 2f) * 2;
                if (shown < 4)
                    continue;

                int sway = (int)(Main.GameUpdateCount / SwayTicks + key.X) % SwayFrames;
                int kind = hash / 11 % 4 == 0 ? 1 : 0;
                var source = new Rectangle(sway * FrameW, kind * FrameH, FrameW, shown);
                Vector2 at = new(key.X * 16 - 1, key.Y * 16 - shown + 2);
                Vector3 light = Vector3.Max(Lighting.GetColor(key.X, key.Y - 1).ToVector3(), Vector3.Max(TideFishSchools.WaterLight(at), OwnLight));
                sb.Draw(_sheet.Value, at - Main.screenPosition, source, new Color(light), 0f, Vector2.Zero, 1f,
                    (hash & 64) != 0 ? SpriteEffects.FlipHorizontally : SpriteEffects.None, 0f);
            }
            sb.End();
        }
    }
}
