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
using SoADev.Common.Systems;
using SoADev.Content.Items.Consumables.Keys;

namespace SoADev.Content.Tiles.Shrines
{
    // Врата в камеру с мерцанием под Ничьим берегом. Не ломаются, открываются ключом
    // по ПКМ (ShimmerVaultSystem). Тайл обычный, без кадров: спрайт 3x7 рисует SpecialDraw по
    // прямоугольнику врат. Свет идёт из жемчужины (Assets/Effects/AetherGate.fx), рельеф и материалы
    // для него — AetherGate_Map.png. Рядом с игроком, у которого есть ключ, врата разгораются.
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
            if (!tile.HasTile || tile.TileType != Type || !gate.Contains(i, j))
                return;

            Texture2D texture = TextureAssets.Tile[Type].Value;
            Rectangle row = new(0, (j - gate.Y) * TilePx, texture.Width, TilePx);
            Vector2 at = new Vector2(i, j) * TilePx - Main.screenPosition.Floor();
            float awake = Awake();

            SoAVfx.BeginPixelImmediate(spriteBatch);
            MiscShaderData halo = GameShaders.Misc["SoADev:AetherGateHalo"];
            halo.UseOpacity(1f);
            halo.Shader.Parameters["uAwake"]?.SetValue(awake);
            halo.Shader.Parameters["uQuad"]?.SetValue(new Vector2(HaloWidthPx, texture.Height));
            halo.Apply();
            int haloX = (int)at.X + (texture.Width - HaloWidthPx) / 2;
            spriteBatch.Draw(texture, new Rectangle(haloX, (int)at.Y, HaloWidthPx, TilePx), row, Color.White);

            MiscShaderData lit = GameShaders.Misc["SoADev:AetherGate"];
            lit.UseOpacity(1f);
            EffectParameterCollection parameters = lit.Shader.Parameters;
            int right = gate.Right - 1;
            parameters["uLightTL"]?.SetValue(EdgeLight(gate.X, j - 1, j));
            parameters["uLightTR"]?.SetValue(EdgeLight(right, j - 1, j));
            parameters["uLightBL"]?.SetValue(EdgeLight(gate.X, j, j + 1));
            parameters["uLightBR"]?.SetValue(EdgeLight(right, j, j + 1));
            lit.Apply();
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            device.Textures[1] = _map.Value;
            device.SamplerStates[1] = SamplerState.PointClamp;
            spriteBatch.Draw(texture, at, row, Color.White);
            SoAVfx.EndPixelBatch(spriteBatch);

            // Свет на стыке двух рядов: среднее, чтобы между рядами не было ступеньки. За краем
            // врат уже камень, он темнее, — там берётся сам ряд
            Vector3 EdgeLight(int x, int above, int below)
            {
                above = Math.Max(above, gate.Y);
                below = Math.Min(below, gate.Bottom - 1);
                return (Lighting.GetColor(x, above).ToVector3() + Lighting.GetColor(x, below).ToVector3()) * 0.5f;
            }
        }

        public override bool RightClick(int i, int j)
        {
            ShimmerVaultSystem.Interact();
            return true;
        }

        public override void MouseOver(int i, int j)
        {
            Player player = Main.LocalPlayer;
            player.noThrow = 2;
            player.cursorItemIconEnabled = true;
            player.cursorItemIconID = ModContent.ItemType<AetherKey>();
        }
    }
}
