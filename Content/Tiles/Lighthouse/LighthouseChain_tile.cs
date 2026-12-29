using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.Enums;
using Terraria.GameContent;
using Terraria.GameContent.Drawing;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ObjectData;
using SoADev.Common.Players;
using SoADev.Common.Systems;
using SoADev.Content.Items.Placeables;

namespace SoADev.Content.Tiles.Lighthouse
{
    // Маячная цепь поворачивает луч лампы, с которой соединена проводом (любого цвета).
    // Наводишь вблизи — курсор цепи; зажал ПКМ — луч тянется за мышью, пока держишь.
    // Вешается сверху на блок, на другое звено или прямо под лампу, как гирлянда.
    // Рисуется не тайлами, а целиком от верхнего звена по физике
    // (LighthouseChainPhysics): держишь — цепь тянется за курсором и раскачивается.
    // Лист нарисован вручную (старый генератор Docs/tools/lighthouse_chain_sprite.py устарел):
    // звено и концевое звено с ручкой
    public class LighthouseChain_tile : ModTile
    {
        private const int MaxLinks = 64;

        // Поиск лампы по проводу: сколько клеток провода одного цвета обходим
        // и сколько тиков помним ответ
        private const int WireSearchLimit = 4000;
        private const int WireCacheTicks = 20;
        private const int WireColors = 4;
        private static readonly Point[] WireSteps = { new(1, 0), new(-1, 0), new(0, 1), new(0, -1) };
        private static readonly Dictionary<Point, (uint tick, int lampId)> WiredLampCache = new();

        // Кадры листа 14x32 (рисован вручную): звено 16 высотой стыкуется со следующим,
        // концевое звено с красной ручкой короче (14). Начало координат у обоих одно —
        // (7, 8): верх кадра совпадает с началом отрезка верёвки
        private static readonly Rectangle LinkFrame = new(0, 0, 14, 16);
        private static readonly Rectangle EndFrame = new(0, 18, 14, 14);
        private static readonly Vector2 FrameOrigin = new(7f, 8f);

        public override void SetStaticDefaults()
        {
            Main.tileFrameImportant[Type] = true;
            Main.tileNoAttach[Type] = true;
            Main.tileLavaDeath[Type] = true;
            TileID.Sets.DisableSmartCursor[Type] = true;

            TileObjectData.newTile.CopyFrom(TileObjectData.Style1x1);
            TileObjectData.newTile.AnchorBottom = AnchorData.Empty;
            TileObjectData.newTile.AnchorTop = new AnchorData(
                AnchorType.SolidTile | AnchorType.SolidBottom | AnchorType.AlternateTile, 1, 0);
            TileObjectData.newTile.AnchorAlternateTiles = new[] { (int)Type, ModContent.TileType<LighthouseLamp_tile>() };
            TileObjectData.newTile.LavaDeath = true;
            TileObjectData.newTile.WaterPlacement = LiquidPlacement.Allowed;
            TileObjectData.addTile(Type);

            DustType = DustID.Iron;
            HitSound = SoundID.Tink;
            AddMapEntry(new Color(130, 130, 140), CreateMapEntryName());
        }

        public override void MouseOver(int i, int j)
        {
            if (!TryFindLamp(i, j, out _))
                return;

            LighthouseChainPlayer.ShowGrabCursor(Main.LocalPlayer);
        }

        public override bool RightClick(int i, int j)
        {
            if (!TryFindLamp(i, j, out LighthouseLampEntity lamp))
                return false;

            Main.LocalPlayer.GetModPlayer<LighthouseChainPlayer>().Grab(lamp, new Point(i, j), TopLinkY(i, j));
            SoundEngine.PlaySound(SoundID.Unlock with { Volume = 0.5f, Pitch = -0.4f }, new Vector2(i, j) * 16f);
            return true;
        }

        // Лампа, к которой цепь подключена проводом: от любого звена идём по проводу
        // каждого цвета, пока не упрёмся в тайл лампы. Без провода цепь просто висит.
        // MouseOver зовёт это каждый кадр, поэтому ответ держится несколько тиков
        public static bool TryFindLamp(int i, int j, out LighthouseLampEntity lamp)
        {
            lamp = null;
            var key = new Point(i, TopLinkY(i, j));

            if (!WiredLampCache.TryGetValue(key, out (uint tick, int lampId) cached)
                || Main.GameUpdateCount - cached.tick > WireCacheTicks)
            {
                cached = (Main.GameUpdateCount, FindWiredLampId(key.X, key.Y));
                WiredLampCache[key] = cached;
            }

            if (cached.lampId < 0 || !TileEntity.ByID.TryGetValue(cached.lampId, out TileEntity entity))
                return false;

            lamp = entity as LighthouseLampEntity;
            return lamp != null;
        }

        private static int FindWiredLampId(int x, int topY)
        {
            int links = LinkCount(x, topY);
            var visited = new HashSet<Point>();
            var queue = new Queue<Point>();

            for (int color = 0; color < WireColors; color++)
            {
                visited.Clear();
                queue.Clear();

                for (int y = topY; y < topY + links; y++)
                {
                    var start = new Point(x, y);
                    if (HasWire(Main.tile[x, y], color) && visited.Add(start))
                        queue.Enqueue(start);
                }

                while (queue.Count > 0 && visited.Count <= WireSearchLimit)
                {
                    Point p = queue.Dequeue();
                    if (LighthouseLampEntity.TryGetAt(p.X, p.Y, out LighthouseLampEntity lamp))
                        return lamp.ID;

                    foreach (Point step in WireSteps)
                    {
                        var next = new Point(p.X + step.X, p.Y + step.Y);
                        if (WorldGen.InWorld(next.X, next.Y, 1) && HasWire(Main.tile[next.X, next.Y], color)
                            && visited.Add(next))
                            queue.Enqueue(next);
                    }
                }
            }
            return -1;
        }

        private static bool HasWire(Tile tile, int color) => color switch
        {
            0 => tile.RedWire,
            1 => tile.BlueWire,
            2 => tile.GreenWire,
            _ => tile.YellowWire,
        };

        private static bool IsLink(int i, int j)
        {
            Tile tile = Main.tile[i, j];
            return tile.HasTile && tile.TileType == ModContent.TileType<LighthouseChain_tile>();
        }

        public static int TopLinkY(int i, int j)
        {
            int topY = j;
            while (topY > 1 && IsLink(i, topY - 1))
                topY--;
            return topY;
        }

        private static int LinkCount(int i, int topY)
        {
            int count = 0;
            while (count < MaxLinks && topY + count < Main.maxTilesY - 1 && IsLink(i, topY + count))
                count++;
            return count;
        }

        #region Отрисовка

        // Тайлы цепи сами не рисуются: кэш тайлов обновляется раз в несколько кадров,
        // а качающейся цепи нужен каждый кадр. Точку регистрирует только верхнее звено —
        // оно рисует всю цепь
        public override bool PreDraw(int i, int j, SpriteBatch spriteBatch)
        {
            if (!IsLink(i, j - 1))
                Main.instance.TilesRenderer.AddSpecialPoint(i, j, TileDrawing.TileCounterType.CustomNonSolid);
            return false;
        }

        public override void SpecialDraw(int i, int j, SpriteBatch spriteBatch)
        {
            if (!IsLink(i, j) || IsLink(i, j - 1))
                return;

            int links = LinkCount(i, j);
            LighthouseChainPhysics.Rope rope = LighthouseChainPhysics.Get(i, j, links);

            Texture2D texture = TextureAssets.Tile[Type].Value;

            for (int k = 0; k < links; k++)
            {
                Vector2 from = rope.Points[k];
                Vector2 to = rope.Points[k + 1];
                Vector2 middle = (from + to) / 2f;
                float rotation = (to - from).ToRotation() - MathHelper.PiOver2;

                Point lightAt = middle.ToTileCoordinates();
                Color light = Lighting.GetColor(lightAt.X, lightAt.Y);
                Rectangle frame = k == links - 1 ? EndFrame : LinkFrame;
                spriteBatch.Draw(texture, middle - Main.screenPosition, frame, light, rotation, FrameOrigin, 1f,
                    SpriteEffects.None, 0f);
            }
        }

        #endregion
    }
}
