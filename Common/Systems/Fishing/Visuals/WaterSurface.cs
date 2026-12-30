using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using SoADev.Common.Graphics.Atmosphere;
using SoADev.Common.Systems.JungleLake;
using SoADev.Common.Systems.Tide;
using SoADev.Common.UI;

namespace SoADev.Common.Systems.Fishing
{
    // Живая поверхность вокруг поплавка. Вода в Террарии плоская, поэтому гребни дорисовываем
    // поверх неё: ряд узлов через NodeStep пикселей связан пружинами, толчок в одном месте
    // расходится волной в обе стороны и отражается от берега. Пена рождается от толчков и тает.
    // У болотного озера своё зеркало (SwampWaterSurface): там толчки уходят в него.
    // Всё рисуется столбиками по арт-пикселю в цветах этой воды (WaterPalette)
    public class WaterSurface
    {
        private const int NodeStep = 4;
        private const int NodeCount = 88;
        private const int RecenterNodes = 12;
        private const int RefreshTicks = 10;

        private const float Tension = 0.3f;
        private const float Pull = 0.01f;
        private const float Damping = 0.965f;
        private const float MaxHeight = 30f;
        private const float CrestLimit = 15f;
        private const float SwampShare = 0.3f;
        private const float FoamFade = 0.955f;
        private const float RestHeight = 0.05f;

        // Крайние узлы гасят волну, чтобы она не отражалась от невидимой стены
        private const int EdgeNodes = 10;
        private const int ArtPixel = PixelMask.ArtPixel;

        private float[] _height = new float[NodeCount];
        private float[] _speed = new float[NodeCount];
        private float[] _foam = new float[NodeCount];
        private readonly float[] _base = new float[NodeCount];
        private int _left;
        private bool _placed;
        private int _sinceRefresh;
        private bool _swamp;

        public bool Calm { get; private set; } = true;

        public void Follow(Vector2 anchor)
        {
            float level = TideSwell.Settle(anchor.X, anchor.Y);
            _swamp = SwampWaterSurface.Active && JungleLakeWorldData.IsNear((int)(anchor.X / 16f), (int)(anchor.Y / 16f));
            int left = (int)MathF.Floor(anchor.X / NodeStep) - NodeCount / 2;
            int shift = left - _left;
            if (!_placed || Math.Abs(shift) >= NodeCount)
            {
                Array.Clear(_height);
                Array.Clear(_speed);
                Array.Clear(_foam);
                _left = left;
                _placed = true;
                FindSurface(level);
            }
            else if (Math.Abs(shift) > RecenterNodes)
            {
                _height = Shifted(_height, shift);
                _speed = Shifted(_speed, shift);
                _foam = Shifted(_foam, shift);
                _left = left;
                FindSurface(level);
            }
            else if (++_sinceRefresh >= RefreshTicks)
                FindSurface(level);
        }

        // Толчок: power — скорость узлов под точкой, плюс — вверх; width — полуширина в пикселях
        public void Push(float worldX, float power, float width, float foam = 0f)
        {
            if (_swamp)
            {
                SwampWaterSurface.Poke(worldX, power * SwampShare, Math.Max(1, (int)(width / SwampWaterSurface.ColumnPx / 2f)));
                return;
            }

            float center = worldX / NodeStep - _left;
            float reach = Math.Max(1f, width / NodeStep);
            int from = Math.Max(0, (int)(center - reach * 2f));
            int to = Math.Min(NodeCount - 1, (int)(center + reach * 2f) + 1);
            for (int i = from; i <= to; i++)
            {
                float d = (i - center) / reach;
                float share = MathF.Exp(-d * d);
                _speed[i] += power * share;
                _foam[i] = MathF.Min(1.2f, _foam[i] + foam * share);
            }
            Calm = false;
        }

        public void Update()
        {
            if (Calm)
                return;

            for (int i = 0; i < NodeCount; i++)
            {
                if (float.IsNaN(_base[i]))
                    continue;
                float left = Neighbour(i, i - 1);
                float right = Neighbour(i, i + 1);
                _speed[i] += Tension * (left + right - 2f * _height[i]) - Pull * _height[i];
            }

            bool calm = true;
            for (int i = 0; i < NodeCount; i++)
            {
                int edge = Math.Min(i, NodeCount - 1 - i);
                _speed[i] *= edge < EdgeNodes ? MathHelper.Lerp(0.6f, Damping, edge / (float)EdgeNodes) : Damping;
                _height[i] = float.IsNaN(_base[i]) ? 0f : MathHelper.Clamp(_height[i] + _speed[i], -MaxHeight, MaxHeight);
                _foam[i] *= FoamFade;
                calm &= MathF.Abs(_height[i]) < RestHeight && MathF.Abs(_speed[i]) < RestHeight && _foam[i] < RestHeight;
            }
            if (calm)
            {
                Array.Clear(_height);
                Array.Clear(_speed);
                Array.Clear(_foam);
            }
            Calm = calm;
        }

        // Насколько вода поднята над своим уровнем в этой точке
        public float HeightAt(float worldX)
        {
            if (_swamp)
                return SwampWaterSurface.WaveAt(worldX);

            float at = worldX / NodeStep - _left;
            int i = (int)MathF.Floor(at);
            return i < 0 || i >= NodeCount - 1 ? 0f : Shape(MathHelper.Lerp(_height[i], _height[i + 1], at - i));
        }

        // Высокий гребень мягко упирается в потолок, а не торчит клином
        private static float Shape(float height) => CrestLimit * MathF.Tanh(height / CrestLimit);

        public void Draw(SpriteBatch sb, in WaterPalette palette)
        {
            if (Calm)
                return;

            Vector2 screen = Main.screenPosition;
            int columns = (NodeCount - 1) * NodeStep / ArtPixel;
            Color light = Color.White;
            for (int c = 0; c < columns; c++)
            {
                float at = c * ArtPixel / (float)NodeStep;
                int i = (int)at;
                if (float.IsNaN(_base[i]) || float.IsNaN(_base[i + 1]))
                    continue;

                int worldX = _left * NodeStep + c * ArtPixel;
                if (c % 8 == 0)
                    light = palette.Molten ? Color.White : Lighting.GetColor(worldX / 16, (int)(_base[i] / 16f));

                float height = Shape(MathHelper.Lerp(_height[i], _height[i + 1], at - i));
                float foam = MathHelper.Lerp(_foam[i], _foam[i + 1], at - i);
                bool foamy = foam > 0.18f + 0.5f * Grain(worldX / ArtPixel);
                int x = PixelMask.Even(worldX - screen.X);
                int surface = PixelMask.Even(TideSwell.Lift(worldX, _base[i]) - screen.Y);
                int rise = PixelMask.Even(height);

                if (rise >= ArtPixel)
                {
                    int top = surface - rise;
                    Fill(sb, x, top, rise + ArtPixel, palette.Deep, light);
                    if (rise > ArtPixel)
                        Fill(sb, x, top + ArtPixel, rise > ArtPixel * 4 ? ArtPixel * 2 : ArtPixel, palette.Mid, light);
                    Fill(sb, x, top, ArtPixel, foamy ? palette.Foam : palette.Light, light);
                    if (foamy && foam > 0.7f && rise > ArtPixel * 2)
                        Fill(sb, x, top + ArtPixel, ArtPixel, palette.Light, light);
                }
                else if (rise <= -ArtPixel)
                {
                    // Впадина: верхний блик гаснет, кромка воды — ниже
                    int dip = Math.Min(-rise, 12);
                    Fill(sb, x, surface, dip, palette.Deep, light);
                    Fill(sb, x, surface + dip, ArtPixel, foamy ? palette.Foam : palette.Light, light);
                }
                else if (foamy)
                    Fill(sb, x, surface, ArtPixel, palette.Foam, light);
            }
        }

        private static void Fill(SpriteBatch sb, int x, int y, int height, Color color, Color light)
            => SoAHudDraw.Fill(sb, new Rectangle(x, y, ArtPixel, height), color.MultiplyRGB(light));

        // У берега узел без воды не тянет соседа: волна отражается
        private float Neighbour(int self, int other)
            => other < 0 || other >= NodeCount || float.IsNaN(_base[other]) ? _height[self] : _height[other];

        private static float[] Shifted(float[] source, int shift)
        {
            var result = new float[NodeCount];
            int from = Math.Max(0, shift);
            int to = Math.Max(0, -shift);
            Array.Copy(source, from, result, to, NodeCount - Math.Abs(shift));
            return result;
        }

        // Уровень воды в столбце тайлов рядом с поплавком; NaN — там берег или воды нет
        private void FindSurface(float nearY)
        {
            _sinceRefresh = 0;
            int lastColumn = int.MinValue;
            float level = float.NaN;
            for (int i = 0; i < NodeCount; i++)
            {
                int column = (int)MathF.Floor((_left + i) * NodeStep / 16f);
                if (column != lastColumn)
                {
                    lastColumn = column;
                    level = LevelAt(column, (int)(nearY / 16f));
                }
                _base[i] = level;
            }
        }

        private static float LevelAt(int x, int y)
        {
            for (int row = y - 1; row <= y + 1; row++)
            {
                if (!WorldGen.InWorld(x, row, 2))
                    continue;
                Tile tile = Main.tile[x, row];
                if (tile.LiquidAmount == 0 || WorldGen.SolidTile(tile))
                    continue;
                Tile above = Main.tile[x, row - 1];
                return above.LiquidAmount > 0 || WorldGen.SolidTile(above) ? float.NaN : (row + 1) * 16f - tile.LiquidAmount / 16f;
            }
            return float.NaN;
        }

        // Постоянная россыпь 0..1 по столбцу: пена рвётся клочьями, а не полосой
        private static float Grain(int column)
        {
            float v = MathF.Sin((column >> 1) * 12.9898f) * 43758.547f;
            return v - MathF.Floor(v);
        }
    }
}
