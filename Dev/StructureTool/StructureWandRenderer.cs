using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Systems;
using SoADev.Common.UI;
using SoADev.Common.Utils;

namespace SoADev.Content.Items.DevTools
{
    // Живое превью выделения в мире: заливка по клеткам маски, контур только по
    // внешним границам и прямоугольник текущего мазка. Геометрия контура кэшируется
    // и пересобирается только при изменении маски (StructureSelection.Version).
    // В режиме размещения поверх рисуется призрак постройки и красные клетки,
    // где она заменит чужие тайлы. Зоны зрения видны всё время, пока жезл в руке:
    // ярко в режиме кисти, бледно в остальных.
    public class StructureWandRenderer : ModSystem
    {
        private const int TileSize = 16;
        private const int BorderThickness = 2;
        private const int CullMargin = 400;

        private const float GhostOpacity = 0.6f;
        private const float ConflictOpacity = 0.35f;

        private static readonly Color MaskColor = new(80, 220, 120);
        private static readonly Color BoundsColor = new(200, 220, 255);

        private static StructureRender _ghost;

        private readonly List<Rectangle> _fillRuns = new();   // в тайлах, высота 1
        private readonly List<Rectangle> _edges = new();       // в пикселях мира
        private int _geometryVersion = -1;

        public override void Load()
        {
            if (!Main.dedServ)
                _ghost = new StructureRender();
        }

        public override void Unload() => _ghost = null;

        // Маску чистит StructureToolUi — здесь только свой кэш геометрии
        public override void OnWorldUnload()
        {
            _geometryVersion = -1;
            _ghost?.Release();
        }

        public override void PostUpdateEverything()
        {
            if (Main.dedServ)
                return;

            // Убрали жезл из руки посреди протяжки — мазок не должен «залипнуть»
            if (Main.LocalPlayer?.HeldItem?.ModItem is not StructureWand && StructureSelection.Dragging)
                StructureSelection.CancelDrag();

            // Призрак держит текстуру только пока идёт размещение
            if (_ghost != null && !StructurePlacement.Active && _ghost.Data != null)
                _ghost.Release();
        }

        public override void PostDrawTiles()
        {
            if (Main.LocalPlayer?.HeldItem?.ModItem is not StructureWand)
                return;
            bool zoneMode = StructureSelection.Mode == SelectionMode.Zone && !StructurePlacement.Active;
            if (StructureSelection.Count == 0 && !StructureSelection.Dragging && !StructurePlacement.Active
                && SightZoneSystem.Count == 0 && !zoneMode)
                return;

            if (_geometryVersion != StructureSelection.Version)
                RebuildGeometry();

            Texture2D pixel = TextureAssets.MagicPixel.Value;
            SpriteBatch sb = Main.spriteBatch;
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                null, null, null, Main.GameViewMatrix.TransformationMatrix);

            if (SightZoneSystem.Count > 0)
                DrawSightZones(sb, pixel, zoneMode);

            Color maskColor = StructureSelection.OverLimit ? StructureToolbar.LimitColor : MaskColor;

            foreach (Rectangle run in _fillRuns)
            {
                var area = new Rectangle(run.X * TileSize, run.Y * TileSize, run.Width * TileSize, TileSize);
                if (!OnScreen(area))
                    continue;
                sb.Draw(pixel, Offset(area), maskColor * 0.14f);
            }

            foreach (Rectangle edge in _edges)
            {
                if (!OnScreen(edge))
                    continue;
                sb.Draw(pixel, Offset(edge), maskColor);
            }

            DrawBoundsOutline(sb, pixel);
            DrawDragPreview(sb, pixel);
            DrawPlacementGhost(sb, pixel);

            sb.End();
        }

        // Призрак рисуется готовой картинкой постройки; зеркало — простым флипом
        // текстуры, этого для прицеливания достаточно
        private static void DrawPlacementGhost(SpriteBatch sb, Texture2D pixel)
        {
            if (!StructurePlacement.Active || _ghost == null)
                return;

            _ghost.Show(StructurePlacement.Data);
            Rectangle area = StructurePlacement.Area;
            var worldArea = new Rectangle(area.X * TileSize, area.Y * TileSize, area.Width * TileSize, area.Height * TileSize);
            Rectangle screenArea = Offset(worldArea);

            if (_ghost.Texture != null)
            {
                SpriteEffects flip = StructurePlacement.Mirror ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
                sb.Draw(_ghost.Texture, screenArea.Location.ToVector2(), null, Color.White * GhostOpacity, 0f,
                    Vector2.Zero, 1f / _ghost.Scale, flip, 0f);
            }

            Color conflictColor = StructureToolbar.LimitColor * ConflictOpacity;
            foreach (Rectangle run in StructurePlacement.ConflictRuns)
            {
                var runArea = new Rectangle(run.X * TileSize, run.Y * TileSize, run.Width * TileSize, TileSize);
                if (OnScreen(runArea))
                    sb.Draw(pixel, Offset(runArea), conflictColor);
            }

            DrawOutline(sb, pixel, worldArea, StructureToolbar.PlaceColor, BorderThickness);
        }

        // Габариты будущего файла — тонкая рамка, чтобы видеть реальный размер постройки
        private static void DrawBoundsOutline(SpriteBatch sb, Texture2D pixel)
        {
            Rectangle bounds = StructureSelection.Bounds;
            if (bounds.Width <= 0)
                return;

            Color color = (StructureSelection.OverLimit ? StructureToolbar.LimitColor : BoundsColor) * 0.5f;
            var area = new Rectangle(bounds.X * TileSize, bounds.Y * TileSize,
                bounds.Width * TileSize, bounds.Height * TileSize);
            DrawOutline(sb, pixel, area, color, 1);
        }

        private static void DrawDragPreview(SpriteBatch sb, Texture2D pixel)
        {
            if (!StructureSelection.Dragging)
                return;

            Rectangle drag = StructureSelection.DragArea(out bool clamped);
            Color color = clamped ? StructureToolbar.LimitColor : DragColor();
            var area = new Rectangle(drag.X * TileSize, drag.Y * TileSize,
                drag.Width * TileSize, drag.Height * TileSize);

            sb.Draw(pixel, Offset(area), color * 0.12f);
            DrawOutline(sb, pixel, area, color, BorderThickness);
        }

        // Мазок кисти зон, протянутый ПКМ, стирает — и рисуется цветом удаления
        internal static Color DragColor()
            => StructureSelection.Mode == SelectionMode.Zone && StructureSelection.DragErase
                ? StructureToolbar.ModeColor(SelectionMode.Erase)
                : StructureToolbar.ModeColor(StructureSelection.Mode);

        // Зоны считаются прямо по экрану: их клетки в мире, кэшировать нечего,
        // а клеток на экране всего ~10 тысяч. Заливка пробегами, контур — где сосед не в зоне
        private static void DrawSightZones(SpriteBatch sb, Texture2D pixel, bool bright)
        {
            Color fill = StructureToolbar.ZoneColor * (bright ? 0.22f : 0.08f);
            Color edge = StructureToolbar.ZoneColor * (bright ? 0.9f : 0.4f);

            int left = Math.Max(1, (int)(Main.screenPosition.X / TileSize) - 1);
            int top = Math.Max(1, (int)(Main.screenPosition.Y / TileSize) - 1);
            int right = Math.Min(Main.maxTilesX - 1, left + Main.screenWidth / TileSize + 3);
            int bottom = Math.Min(Main.maxTilesY - 1, top + Main.screenHeight / TileSize + 3);

            for (int y = top; y < bottom; y++)
            {
                int runStart = -1;
                for (int x = left; x <= right; x++)
                {
                    bool inZone = x < right && SightZoneSystem.Contains(x, y);
                    if (inZone)
                    {
                        if (runStart < 0)
                            runStart = x;
                        DrawZoneEdges(sb, pixel, x, y, edge);
                    }
                    else if (runStart >= 0)
                    {
                        var run = new Rectangle(runStart * TileSize, y * TileSize, (x - runStart) * TileSize, TileSize);
                        sb.Draw(pixel, Offset(run), fill);
                        runStart = -1;
                    }
                }
            }
        }

        private static void DrawZoneEdges(SpriteBatch sb, Texture2D pixel, int x, int y, Color color)
        {
            int px = x * TileSize, py = y * TileSize;
            if (!SightZoneSystem.Contains(x - 1, y))
                sb.Draw(pixel, Offset(new Rectangle(px, py, BorderThickness, TileSize)), color);
            if (!SightZoneSystem.Contains(x + 1, y))
                sb.Draw(pixel, Offset(new Rectangle(px + TileSize - BorderThickness, py, BorderThickness, TileSize)), color);
            if (!SightZoneSystem.Contains(x, y - 1))
                sb.Draw(pixel, Offset(new Rectangle(px, py, TileSize, BorderThickness)), color);
            if (!SightZoneSystem.Contains(x, y + 1))
                sb.Draw(pixel, Offset(new Rectangle(px, py + TileSize - BorderThickness, TileSize, BorderThickness)), color);
        }

        private static void DrawOutline(SpriteBatch sb, Texture2D pixel, Rectangle area, Color color, int thickness)
        {
            Rectangle r = Offset(area);
            sb.Draw(pixel, new Rectangle(r.X, r.Y, r.Width, thickness), color);
            sb.Draw(pixel, new Rectangle(r.X, r.Bottom - thickness, r.Width, thickness), color);
            sb.Draw(pixel, new Rectangle(r.X, r.Y, thickness, r.Height), color);
            sb.Draw(pixel, new Rectangle(r.Right - thickness, r.Y, thickness, r.Height), color);
        }

        private static Rectangle Offset(Rectangle worldPixels)
            => new(worldPixels.X - (int)Main.screenPosition.X, worldPixels.Y - (int)Main.screenPosition.Y,
                worldPixels.Width, worldPixels.Height);

        private static bool OnScreen(Rectangle worldPixels)
            => worldPixels.Right > Main.screenPosition.X - CullMargin
            && worldPixels.X < Main.screenPosition.X + Main.screenWidth + CullMargin
            && worldPixels.Bottom > Main.screenPosition.Y - CullMargin
            && worldPixels.Y < Main.screenPosition.Y + Main.screenHeight + CullMargin;

        // --- Сборка геометрии маски ---

        // Клетки собираются в горизонтальные пробеги: одна заливка на пробег вместо
        // отрисовки каждой клетки. Контур ставится только там, где соседа в маске нет.
        private void RebuildGeometry()
        {
            _geometryVersion = StructureSelection.Version;
            _fillRuns.Clear();
            _edges.Clear();

            var rows = new Dictionary<int, List<int>>();
            foreach (Point cell in StructureSelection.Cells)
            {
                if (!rows.TryGetValue(cell.Y, out List<int> columns))
                    rows[cell.Y] = columns = new List<int>();
                columns.Add(cell.X);
            }

            foreach ((int y, List<int> columns) in rows)
            {
                columns.Sort();
                int runStart = columns[0];

                for (int i = 1; i <= columns.Count; i++)
                {
                    bool runEnded = i == columns.Count || columns[i] != columns[i - 1] + 1;
                    if (!runEnded)
                        continue;

                    int runEnd = columns[i - 1];
                    _fillRuns.Add(new Rectangle(runStart, y, runEnd - runStart + 1, 1));

                    // Края пробега по определению не имеют соседа слева/справа
                    _edges.Add(new Rectangle(runStart * TileSize, y * TileSize, BorderThickness, TileSize));
                    _edges.Add(new Rectangle((runEnd + 1) * TileSize - BorderThickness, y * TileSize,
                        BorderThickness, TileSize));

                    AddHorizontalEdges(runStart, runEnd, y, -1);
                    AddHorizontalEdges(runStart, runEnd, y, 1);

                    if (i < columns.Count)
                        runStart = columns[i];
                }
            }
        }

        // Непрерывные отрезки верхней (direction -1) или нижней (+1) границы пробега
        private void AddHorizontalEdges(int fromX, int toX, int y, int direction)
        {
            int neighborY = y + direction;
            int segmentStart = int.MinValue;

            for (int x = fromX; x <= toX + 1; x++)
            {
                bool open = x <= toX && !StructureSelection.Contains(x, neighborY);

                if (open && segmentStart == int.MinValue)
                    segmentStart = x;
                else if (!open && segmentStart != int.MinValue)
                {
                    int pixelY = direction < 0
                        ? y * TileSize
                        : (y + 1) * TileSize - BorderThickness;
                    _edges.Add(new Rectangle(segmentStart * TileSize, pixelY,
                        (x - segmentStart) * TileSize, BorderThickness));
                    segmentStart = int.MinValue;
                }
            }
        }
    }
}
