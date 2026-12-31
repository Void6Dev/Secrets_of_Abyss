using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.GameContent;
using Terraria.GameContent.Drawing;
using Terraria.GameContent.Shaders;
using Terraria.Graphics;
using Terraria.Graphics.Effects;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Systems;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Лава самого озера в тон морю задника, но заметно светлее его: одинаковые сливаются. Ванильная ярко-красная: её рисунок умножается на собственный
    // рыжий свет лавы, поэтому подменить одну текстуру мало. Свой рисунок (Lake.png, LavaLake.fx) ложится без подкраски
    // светом поверх уже нарисованной лавы, только туда, где она есть: его режет непрозрачность цели, в которую
    // игра собирает жидкости, — край у блоков, скосы и волны остаются ванильными. Проступает вместе с задником.
    // В снимке камерой и при ретро-освещении лава рисуется прямо в кадр, резать нечем: там кроем ровно по клеткам,
    // а за блоками у берега — до самих блоков, вместо ванильной лавы, которую игра рисует вместе с ними.
    // Узор стоит в мире и везде один, а кромку и жар под ней даёт глубина — путь до ближайшего зеркала по самой лаве.
    // Она считается по клеткам и между ними течёт плавно (карта в s0 шейдера), поэтому под нависшим потолком,
    // в пещерах и на разных уровнях лава не распадается на столбцы.
    // Ванильные волны от всего, что плывёт, сдвигают картинку по вертикали: гладкой лаве это идёт, а рисунок рвёт
    // в потёки. Пока видна наша лава, волны гасятся
    public partial class LavaLairBackdrop
    {
        private const int TileRows = 16 / Pixel;                // строк рисунка в блоке
        private const int LakeEdge = 6, LakeBody = 24;          // в блоках: докуда греет зеркало и высота узора
        private const int LakeWidth = 1024;                     // ширина узора, арт-пиксели
        private const int LakeFrames = 12, FramesInSheet = 3;
        private const float LakeRate = 5f;                      // как рябь моря
        private const float DeepLava = LakeEdge + 0.9f;         // глубина, если зеркала рядом нет; в карту влезает до 7
        private const float FallingLava = 1f;                   // у льющейся зеркала нет, но она горяча
        private const int LavaDrop = 3;                         // настолько блоков ваниль тянет лаву вниз, в пустоту
        private const float SpillCooling = 0.7f;                // за блок: тянется она уже прозрачной
        private const int LightStep = 4;                        // свет меряем не в каждой клетке: лава светит ровно
        private const int FullLight = 80;
        private const float UnlitTile = 0.02f;

        // Цвет — туда, где жидкость уже есть; её непрозрачность не меняется
        private static readonly BlendState OnLiquid = new()
        {
            ColorSourceBlend = Blend.DestinationAlpha,
            ColorDestinationBlend = Blend.InverseSourceAlpha,
            AlphaSourceBlend = Blend.Zero,
            AlphaDestinationBlend = Blend.One,
        };

        // Нетронутая гладь в буфере волн WaterShaderData
        private static readonly Color StillSurface = new(0.5f, 0.5f, 0f, 1f);

        // Spill — своей лавы в клетке нет, но ваниль дотягивает её сюда сверху
        private enum LavaKind : byte { None, Lava, Spill }

        private struct LavaCell
        {
            public LavaKind Kind;
            public byte Light;
            public float Depth;     // от зеркала до середины клетки, в блоках

            public readonly bool Filled => Kind != LavaKind.None;
        }

        private static LavaCell[] _lava = [];                   // по строкам
        private static Color[] _lavaTexels = [];
        private static Texture2D _lavaMap;
        private static Asset<Effect> _lakeEffect;
        private static WaterShaderData _waves;
        private static bool _intoTarget;

        private void LoadLake()
        {
            _lakeEffect = Mod.Assets.Request<Effect>("Assets/Effects/LavaLake");
            On_Main.DrawWaters += LakeIntoTarget;
            On_Main.DrawLiquid += LakeIntoFrame;
            On_TileDrawing.DrawPartialLiquid += FadeBehindTile;
            _waves = Filters.Scene["WaterDistortion"]?.GetShader() as WaterShaderData;
            if (_waves != null)
                _waves.OnWaveDraw += CalmWaves;
        }

        private static void UnloadLake()
        {
            if (_waves != null)
                _waves.OnWaveDraw -= CalmWaves;
            _waves = null;
            _lakeEffect = null;
            Texture2D map = _lavaMap;
            _lavaMap = null;
            if (map != null)
                Main.QueueMainThreadAction(map.Dispose);
        }

        // Зовут после того, как существа, снаряды и всплески внесли свои волны, до того, как те разойдутся
        private static void CalmWaves(TileBatch batch)
        {
            float shown = LakeShown;
            if (shown > 0f)
                batch.Draw(TextureAssets.MagicPixel.Value, new Vector4(0f, 0f, Main.screenWidth, Main.screenHeight), new VertexColors(StillSurface * shown));
        }

        // Снимок камерой обнуляет поля цели и рисует сразу в свой кадр
        private static bool StraightToFrame => Main.drawToScreen || Main.offScreenRange == 0;

        private static void LakeIntoTarget(On_Main.orig_DrawWaters orig, Main self, bool isBackground)
        {
            _intoTarget = !StraightToFrame;
            try
            {
                orig(self, isBackground);
            }
            finally
            {
                _intoTarget = false;
            }
            if (StraightToFrame || !_drawn)
                return;
            SpriteBatch sb = Main.spriteBatch;
            sb.End();
            sb.Begin(SpriteSortMode.Immediate, OnLiquid, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone);
            PaintLake(sb, _presence, masked: true, isBackground);
            sb.End();
            sb.Begin();
        }

        private static void LakeIntoFrame(On_Main.orig_DrawLiquid orig, Main self, bool bg, int waterStyle, float alpha, bool drawSinglePassLiquids)
        {
            orig(self, bg, waterStyle, alpha, drawSinglePassLiquids);
            // Пока стили воды сменяются, зовут по разу на стиль — нам нужен последний
            if (!StraightToFrame || !drawSinglePassLiquids)
                return;
            float shown = LakeShown;
            if (shown <= 0f)
                return;
            SpriteBatch sb = Main.spriteBatch;
            Matrix matrix = Main.drawToScreen ? Main.Transform : Matrix.Identity;
            RasterizerState rasterizer = Main.drawToScreen ? Main.Rasterizer : RasterizerState.CullCounterClockwise;
            sb.End();
            sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, rasterizer, null, matrix);
            PaintLake(sb, shown, masked: false, bg);
            sb.End();
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.drawToScreen ? Main.DefaultSamplerState : SamplerState.LinearClamp,
                DepthStencilState.None, rasterizer, null, matrix);
        }

        // Насколько проступила наша лава. На снимке задник либо есть, либо нет
        internal static float LakeShown
        {
            get
            {
                if (Main.drawToScreen || !StraightToFrame)
                    return _drawn ? _presence : 0f;
                return _presence >= 0.5f && !_broken && Main.BackgroundEnabled && Loaded() ? 1f : 0f;
            }
        }

        // Ванильная лава за скосами и в закруглённых углах блоков (старый путь, без LiquidEdgeRenderer)
        private static void FadeBehindTile(On_TileDrawing.orig_DrawPartialLiquid orig, TileDrawing self, bool behindBlocks,
            Tile tileCache, ref Vector2 position, ref Rectangle liquidSize, int liquidType, ref VertexColors colors)
        {
            if (liquidType == LiquidID.Lava && !_intoTarget)
            {
                float left = 1f - LakeShown;
                if (left <= 0f)
                    return;
                colors.TopLeftColor *= left;
                colors.TopRightColor *= left;
                colors.BottomLeftColor *= left;
                colors.BottomRightColor *= left;
            }
            orig(self, behindBlocks, tileCache, ref position, ref liquidSize, liquidType, ref colors);
        }

        // Один квад на все клетки в кадре. С боков и сверху берём запас: зеркало греет и из-за края кадра
        private static void PaintLake(SpriteBatch sb, float shown, bool masked, bool behind)
        {
            int range = Main.drawToScreen ? 0 : Main.offScreenRange;
            int left = Math.Clamp((int)MathF.Floor((Main.screenPosition.X - range) / 16f) - LakeEdge, 2, Main.maxTilesX - 3);
            int right = Math.Clamp((int)MathF.Ceiling((Main.screenPosition.X + Main.screenWidth + range) / 16f) + LakeEdge, 2, Main.maxTilesX - 3);
            int top = Math.Clamp((int)MathF.Floor((Main.screenPosition.Y - range) / 16f) - LakeEdge, 2, Main.maxTilesY - 3);
            int bottom = Math.Clamp((int)MathF.Ceiling((Main.screenPosition.Y + Main.screenHeight + range) / 16f) + 1, 2, Main.maxTilesY - 3);
            int width = right - left + 1, height = bottom - top + 1;
            if (_lava.Length < width * height)
            {
                _lava = new LavaCell[width * height];
                _lavaTexels = new Color[width * height];
            }

            for (int i = 0; i < width; i++)
                ReadColumn(i, left + i, top, width, height);
            SpreadHeat(width, height);
            if (!FillTexels(left, top, width, height, masked, behind))
                return;
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            if (_lavaMap == null || _lavaMap.IsDisposed || _lavaMap.Width != width || _lavaMap.Height != height)
            {
                _lavaMap?.Dispose();
                _lavaMap = new Texture2D(device, width, height, false, SurfaceFormat.Color);
            }
            _lavaMap.SetData(_lavaTexels, 0, width * height);

            int mirror = LavaLairPass.Basin(LavaLairSystem.Lair).Top;
            int frame = (int)Wrap(MathF.Floor(_time * LakeRate), LakeFrames);
            Effect effect = _lakeEffect.Value;
            EffectParameterCollection p = effect.Parameters;
            p["uCells"].SetValue(new Vector2(width, height));
            p["uOrigin"].SetValue(new Vector2(left * TileRows % LakeWidth, Wrap(top - mirror - LakeEdge, LakeBody) * TileRows));
            p["uFrame"].SetValue((frame % FramesInSheet) switch { 0 => Vector3.UnitX, 1 => Vector3.UnitY, _ => Vector3.UnitZ });
            p["uSheet"].SetValue((float)(frame / FramesInSheet));
            p["uCut"].SetValue(masked ? 0f : 1f);
            device.Textures[1] = _sheets[Lake].Value;
            device.SamplerStates[1] = SamplerState.PointClamp;
            effect.CurrentTechnique.Passes[0].Apply();
            Vector2 at = new Vector2(left, top) * 16f + new Vector2(range) - Main.screenPosition;
            sb.Draw(_lavaMap, at, null, Color.White * shown, 0f, Vector2.Zero, 16f, SpriteEffects.None, 0f);
        }

        private static void ReadColumn(int i, int x, int top, int width, int height)
        {
            LavaCell above = default;
            bool under = IsLava(Main.tile[x, top - 1]);     // сверху тоже лава, но её зеркала не видно
            int spill = 0;
            for (int j = 0; j < height; j++)
            {
                int y = top + j;
                Tile tile = Main.tile[x, y];
                if (!IsLava(tile))
                {
                    spill = tile.LiquidAmount > 0 || IsWall(tile) ? 0 : spill - 1;
                    above = spill > 0 ? above with { Kind = LavaKind.Spill, Depth = above.Depth + 1f, Light = (byte)(above.Light * SpillCooling) } : default;
                }
                else
                {
                    byte light = above.Kind == LavaKind.Lava && y % LightStep != 0 ? above.Light : LavaLight(x, y);
                    // Под струёй (Spill) зеркала тоже нет: иначе у рваного потока светится верх каждого куска
                    float depth = under ? DeepLava : above.Filled ? above.Depth + 1f : SurfaceDepth(x, y, tile);
                    above = new LavaCell { Kind = LavaKind.Lava, Light = light, Depth = Math.Min(depth, DeepLava) };
                    spill = LavaDrop + 1;
                }
                under = false;
                _lava[j * width + i] = above;
            }
        }

        // Верхняя клетка лавы. Уровень в неполной — как у LiquidRenderer; залитая под самый потолок зеркала не имеет
        private static float SurfaceDepth(int x, int y, Tile tile)
        {
            Tile below = Main.tile[x, y + 1];
            if (below.LiquidAmount == 0 && !IsWall(below))
                return FallingLava;
            float air = Math.Min(0.75f, 1f - tile.LiquidAmount / 255f);
            int gap = (int)(air * 16f) / Pixel;
            return gap == 0 && IsWall(Main.tile[x, y - 1]) ? DeepLava : 0.5f - gap / (float)TileRows;
        }

        // Глубина — кратчайший путь до зеркала, и вбок тоже: два прохода навстречу друг другу
        private static void SpreadHeat(int width, int height)
        {
            for (int j = 0; j < height; j++)
                SpreadRow(j * width, width, j > 0 ? -width : 0);
            for (int j = height - 1; j >= 0; j--)
                SpreadRow(j * width, width, j < height - 1 ? width : 0);
        }

        private static void SpreadRow(int row, int width, int before)
        {
            for (int i = 0; i < width; i++)
            {
                ref LavaCell cell = ref _lava[row + i];
                if (!cell.Filled)
                    continue;
                if (before != 0)
                    Warm(ref cell, _lava[row + i + before]);
                if (i > 0)
                    Warm(ref cell, _lava[row + i - 1]);
            }
            for (int i = width - 2; i >= 0; i--)
            {
                ref LavaCell cell = ref _lava[row + i];
                if (cell.Filled)
                    Warm(ref cell, _lava[row + i + 1]);
            }
        }

        private static void Warm(ref LavaCell cell, LavaCell near)
        {
            if (near.Filled && near.Depth + 1f < cell.Depth)
                cell.Depth = near.Depth + 1f;
        }

        // Есть ли что рисовать. Крайние клетки карты всегда за кадром — их не красим
        private static bool FillTexels(int left, int top, int width, int height, bool masked, bool behind)
        {
            bool any = false;
            Array.Clear(_lavaTexels, 0, width * height);
            for (int j = 1; j < height - 1; j++)
            {
                for (int i = 1; i < width - 1; i++)
                {
                    int at = j * width + i;
                    LavaCell cell = _lava[at];
                    byte painted = 0;
                    if (cell.Filled)
                        painted = (byte)(masked || cell.Kind == LavaKind.Lava ? 255 : 0);
                    else if (_lava[at - 1].Filled || _lava[at + 1].Filled || AnyFilled(at - width) || AnyFilled(at + width))
                        painted = Borrow(ref cell, at, width, left + i, top + j, masked, behind);
                    else
                        continue;
                    any |= painted > 0;
                    _lavaTexels[at] = new Color((byte)Math.Clamp((cell.Depth + 1f) / 8f * 255f + 0.5f, 0f, 255f), cell.Light, painted, (byte)255);
                }
            }
            return any;
        }

        private static bool AnyFilled(int at) => _lava[at - 1].Filled || _lava[at].Filled || _lava[at + 1].Filled;

        // Клетка без лавы рядом с ней продолжает соседнюю: и ради плавного перехода, и потому, что у скосов, половинок,
        // углов и краёв блоков своей жидкости нет, но ваниль рисует её и там. Возвращает, сколько клетки красить сверху:
        // по маске — всю; без неё — только пока блок ещё не в кадре, а сверху и снизу — если он не сквозной с другой стороны.
        // Блок в полной темноте игра не рисует, и прикрыть лаву за ним нечем
        private static byte Borrow(ref LavaCell cell, int at, int width, int x, int y, bool masked, bool behind)
        {
            Tile tile = Main.tile[x, y];
            bool wall = IsWall(tile), reaches = false;
            LavaCell above = _lava[at - width], below = _lava[at + width], side = _lava[at - 1].Filled ? _lava[at - 1] : _lava[at + 1];
            if (side.Filled)
            {
                reaches = side.Kind == LavaKind.Lava;
                cell = side;
            }
            else if (above.Filled)
            {
                reaches = above.Kind == LavaKind.Lava && !tile.BottomSlope && IsWall(Main.tile[x, y + 1]);
                cell = above with { Depth = above.Depth + 1f };
            }
            else if (below.Filled)
            {
                reaches = below.Kind == LavaKind.Lava && !tile.TopSlope && !tile.IsHalfBlock && IsWall(Main.tile[x, y - 1]);
                cell = below;
            }
            else
            {
                int row = _lava[at - width - 1].Filled || _lava[at - width + 1].Filled ? at - width : at + width;
                cell = _lava[row - 1].Filled ? _lava[row - 1] : _lava[row + 1];
            }
            // Над зеркалом глубина уходит за ноль, кромка ложится ровно по нему. Под потолком так же, если лава до него не достаёт
            if (below.Filled && (!wall || below.Depth < 0.5f))
                cell = below with { Depth = below.Depth - 1f };

            if (tile.LiquidAmount > 0)
                return 0;
            if (masked || behind && wall && reaches && Lighting.Brightness(x, y) > UnlitTile)
                return 255;
            // Лаву на полублоке игра рисует и поверх блоков — кроем его пустую половину
            return (byte)(tile.IsHalfBlock && above.Kind == LavaKind.Lava ? 128 : 0);
        }

        // Лава светит сама; темнее она только под затмевающими зрение дебаффами
        private static byte LavaLight(int x, int y)
        {
            Color light = Lighting.GetColor(x, y);
            return (byte)Math.Clamp(Math.Max(light.R, Math.Max(light.G, light.B)) * 255 / FullLight, 32, 255);
        }

        private static bool IsLava(Tile tile) => tile.LiquidAmount > 0 && tile.LiquidType == LiquidID.Lava;

        private static bool IsWall(Tile tile) => tile.HasUnactuatedTile && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType];
    }
}
