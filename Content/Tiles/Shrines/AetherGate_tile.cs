using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.GameContent;
using Terraria.GameContent.Drawing;
using Terraria.Graphics.Shaders;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Atmosphere;
using SoADev.Common.Systems;
using SoADev.Content.Items.Consumables.Keys;

namespace SoADev.Content.Tiles.Shrines
{
    // Врата в камеру с мерцанием под Ничьим берегом. Не ломаются, открываются ключом
    // по ПКМ (ShimmerVaultSystem). Тайл обычный, без кадров: спрайт 3x7 рисует SpecialDraw по
    // прямоугольнику врат. Свет идёт из жемчужины (Assets/Effects/AetherGate.fx), рельеф и материалы
    // для него — AetherGate_Map.png. Рядом с игроком, у которого есть ключ, врата разгораются.
    // Пока врата открываются, их рисует AetherGateView теми же DrawHalo и DrawSlice.
    // Арт: Docs/art_sources/AetherGate.aseprite
    public class AetherGate_tile : ModTile
    {
        private const int TilePx = 16;
        private const int HaloWidthPx = 256;    // лучи гаснут к краям этого квада
        private const float WakeNearPx = 140f;  // ближе — врата горят в полную силу
        private const float WakeFarPx = 420f;
        private const float BreathSpeed = 1.7f; // в такт Breath() шейдера

        private static readonly Vector3 LightRgb = new(0.46f, 0.32f, 0.58f);

        private static Asset<Texture2D> _map;

        // Состояние сцены открытия для шейдера, см. AetherGate.fx. У запертых врат всё по нулям
        internal struct Look
        {
            public float Awake, Turn, Charge, Dissolve;
            public Vector2 Cut;
            public int Half;
        }

        public override void SetStaticDefaults()
        {
            Main.tileSolid[Type] = true;
            Main.tileBlockLight[Type] = true;
            Main.tileLighted[Type] = true;

            TileID.Sets.DisableSmartCursor[Type] = true;
            TileID.Sets.HasOutlines[Type] = false;
            TileID.Sets.DrawsWalls[Type] = true;    // по бокам спрайта просветы, в них видно стену

            DustType = DustID.ShimmerSpark;
            HitSound = SoundID.Tink;

            AddMapEntry(new Color(200, 150, 235), CreateMapEntryName());

            if (!Main.dedServ)
                _map = ModContent.Request<Texture2D>(Texture.Replace("_tile", "_Map"));
        }

        public override bool CanKillTile(int i, int j, ref bool blockDamaged)
        {
            blockDamaged = false;
            return false;
        }

        public override bool CanExplode(int i, int j) => false;

        public override bool CanReplace(int i, int j, int tileTypeBeingPlaced) => false;

        public override bool Slope(int i, int j) => false;

        public override void ModifyLight(int i, int j, ref float r, ref float g, ref float b)
        {
            float pulse = 0.88f + 0.12f * MathF.Sin(Main.GlobalTimeWrappedHourly * BreathSpeed);
            Vector3 light = LightRgb * pulse * MathHelper.Lerp(1f, 1.6f, Awake());
            r = light.X;
            g = light.Y;
            b = light.Z;
        }

        // 0 — спят, 1 — ключ у самых врат
        private static float Awake()
        {
            Player player = Main.LocalPlayer;
            if (AetherGateView.IsPlaying)
                return 1f;
            if (!player.active || player.dead || !player.HasItem(ModContent.ItemType<AetherKey>()))
                return 0f;
            float distance = player.Distance(ShimmerVaultSystem.Gate.Center.ToWorldCoordinates());
            return 1f - MathHelper.SmoothStep(0f, 1f, Utils.GetLerpValue(WakeNearPx, WakeFarPx, distance, true));
        }

        // Точка на каждый ряд врат, а не одна на все: когда верх врат за краем экрана, низ не пропадает
        public override bool PreDraw(int i, int j, SpriteBatch spriteBatch)
        {
            if (i == ShimmerVaultSystem.Gate.X)
                Main.instance.TilesRenderer.AddSpecialPoint(i, j, TileDrawing.TileCounterType.CustomSolid);
            return false;
        }

        public override void SpecialDraw(int i, int j, SpriteBatch spriteBatch)
        {
            Rectangle gate = ShimmerVaultSystem.Gate;
            Tile tile = Main.tile[i, j];
            // Со стартом сцены врата рисует AetherGateView, а после неё рисовать нечего: клиент сервера
            // мог просто ещё не получить снятые тайлы
            if (!tile.HasTile || tile.TileType != Type || !gate.Contains(i, j)
                || AetherGateView.IsPlaying || ShimmerVaultSystem.Opened)
                return;

            var look = new Look { Awake = Awake() };
            int row = j - gate.Y;
            SoAVfx.BeginPixelImmediate(spriteBatch);
            DrawHalo(spriteBatch, gate, row, 1, look, 1f);
            DrawSlice(spriteBatch, gate, row, 0, look);
            SoAVfx.EndPixelBatch(spriteBatch);
        }

        // Лучи и свечение для рядов врат. Батч — Immediate + AlphaBlend + PointClamp
        internal static void DrawHalo(SpriteBatch spriteBatch, Rectangle gate, int fromRow, int rows, in Look look, float opacity)
        {
            Texture2D texture = TextureAssets.Tile[ModContent.TileType<AetherGate_tile>()].Value;
            MiscShaderData halo = GameShaders.Misc["SoADev:AetherGateHalo"];
            halo.UseOpacity(opacity);
            SetLook(halo.Shader.Parameters, look);
            halo.Shader.Parameters["uQuad"]?.SetValue(new Vector2(HaloWidthPx, texture.Height));
            halo.Apply();

            Vector2 at = new Vector2(gate.X, gate.Y + fromRow) * TilePx - Main.screenPosition.Floor();
            var source = new Rectangle(0, fromRow * TilePx, texture.Width, rows * TilePx);
            spriteBatch.Draw(texture, new Rectangle((int)at.X + (texture.Width - HaloWidthPx) / 2, (int)at.Y, HaloWidthPx, source.Height),
                source, Color.White);
        }

        // Ряд спрайта, сдвинутый на shiftPx вниз; что вышло за проём врат, уже в камне и не рисуется.
        // Свет мира — четыре угла ряда там, где он сейчас стоит. Батч — тот же, что у DrawHalo
        internal static void DrawSlice(SpriteBatch spriteBatch, Rectangle gate, int row, int shiftPx, in Look look)
        {
            Texture2D texture = TextureAssets.Tile[ModContent.TileType<AetherGate_tile>()].Value;
            int top = (gate.Y + row) * TilePx + shiftPx;
            int cutTop = Math.Max(0, gate.Y * TilePx - top);
            int cutBottom = Math.Max(0, top + TilePx - gate.Bottom * TilePx);
            if (cutTop + cutBottom >= TilePx)
                return;

            MiscShaderData lit = GameShaders.Misc["SoADev:AetherGate"];
            lit.UseOpacity(1f);
            EffectParameterCollection parameters = lit.Shader.Parameters;
            SetLook(parameters, look);
            int right = gate.Right - 1;
            parameters["uLightTL"]?.SetValue(EdgeLight(gate.X, top));
            parameters["uLightTR"]?.SetValue(EdgeLight(right, top));
            parameters["uLightBL"]?.SetValue(EdgeLight(gate.X, top + TilePx));
            parameters["uLightBR"]?.SetValue(EdgeLight(right, top + TilePx));
            lit.Apply();
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            device.Textures[1] = _map.Value;
            device.SamplerStates[1] = SamplerState.PointClamp;

            var source = new Rectangle(0, row * TilePx + cutTop, texture.Width, TilePx - cutTop - cutBottom);
            spriteBatch.Draw(texture, new Vector2(gate.X * TilePx, top + cutTop) - Main.screenPosition.Floor(), source, Color.White);

            // Свет на высоте y (px мира) между серединами двух рядов тайлов: без ступеньки на стыке. За краем
            // врат уже камень, он темнее, — там берётся крайний ряд
            Vector3 EdgeLight(int x, int y)
            {
                float middle = y / (float)TilePx - 0.5f;
                int above = (int)MathF.Floor(middle);
                Vector3 upper = Lighting.GetColor(x, Math.Clamp(above, gate.Y, gate.Bottom - 1)).ToVector3();
                Vector3 lower = Lighting.GetColor(x, Math.Clamp(above + 1, gate.Y, gate.Bottom - 1)).ToVector3();
                return Vector3.Lerp(upper, lower, middle - above);
            }
        }

        private static void SetLook(EffectParameterCollection parameters, in Look look)
        {
            parameters["uAwake"]?.SetValue(look.Awake);
            parameters["uTurn"]?.SetValue(look.Turn);
            parameters["uCharge"]?.SetValue(look.Charge);
            parameters["uDissolve"]?.SetValue(look.Dissolve);
            parameters["uCut"]?.SetValue(look.Cut);
            parameters["uHalf"]?.SetValue((float)look.Half);
        }

        public override bool RightClick(int i, int j)
        {
            ShimmerVaultSystem.Interact();
            return true;
        }

        public override void MouseOver(int i, int j)
        {
            if (ShimmerVaultSystem.Opened)
                return;
            Player player = Main.LocalPlayer;
            player.noThrow = 2;
            player.cursorItemIconEnabled = true;
            player.cursorItemIconID = ModContent.ItemType<AetherKey>();
        }
    }
}
