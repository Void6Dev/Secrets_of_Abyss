using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.GameContent.Drawing;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Systems.Verses;
using SoADev.Content.Items.Tools;
using SoADev.Content.Tiles.Nature;

namespace SoADev.Content.Tiles.Shrines
{
    // Алтарь Проплешины. Над ним четыре огня по числу раковин: горит тот, чья раковина проснулась и чья песня доплыла (VerseGuide). Горят все —
    // между ними проступает флейта: пора играть куплет (VerseSong.NextAltarNote), и огни разгораются
    // по мере того, как он звучит. Спел — алтарь светится сам
    public class VerseAltar_tile : ForestPropTile
    {
        public const int Width = 5, Height = 3;

        private const float LampSpacing = 19f;
        private const float LampHeight = 44f;       // над серединой алтаря
        private const float LampArc = 7f;           // крайние ниже
        private const float FluteHeight = 66f;
        private static readonly Color LampDark = new(38, 46, 58);
        private static readonly Vector3 IdleLight = new(0.06f, 0.11f, 0.14f);
        private static readonly Vector3 SungLight = new(0.12f, 0.28f, 0.26f);
        private const float LampHalo = 22f, SungLampHalo = 38f, LampHaloGain = 0.45f;

        protected override (int Width, int Height) Tiles => (Width, Height);
        protected override Vector3 LightColor => IdleLight;
        protected override Color MapColor => new(200, 215, 190);

        protected override Vector3 LightAt(int i, int j) => VerseSystem.Sung ? SungLight : IdleLight;

        // ПКМ: чего не хватает. Не все проснулись — глухой стук, иначе всплывает флейта. Куплет спет — сцена ещё раз
        public override bool RightClick(int i, int j)
        {
            if (!VerseSystem.Placed)
                return false;
            if (VerseSystem.Sung)
            {
                AltarScare.Start();
                return true;
            }
            Vector2 center = VerseSystem.AltarCenter;
            if (VerseSystem.AllAwake)
                WorldIconPing.ShowItem(center - new Vector2(0f, FluteHeight), ModContent.ItemType<ReedFlute>(), glow: VerseSong.SongColor);
            SoundEngine.PlaySound(SoundID.Tink with { Pitch = -0.7f, Volume = 0.7f }, center);
            return true;
        }

        public override bool PreDraw(int i, int j, SpriteBatch spriteBatch)
        {
            if (IsOrigin(Main.tile[i, j]))
                Main.instance.TilesRenderer.AddSpecialPoint(i, j, TileDrawing.TileCounterType.CustomNonSolid);
            return true;
        }

        public override void SpecialDraw(int i, int j, SpriteBatch spriteBatch)
        {
            if (!VerseSystem.Placed)
                return;

            Vector2 center = VerseSystem.AltarCenter - Main.screenPosition;
            float time = Main.GlobalTimeWrappedHourly;
            int count = VerseSystem.Shells.Count;
            float progress = VerseSystem.Sung ? 1f : VerseSong.AltarProgress;

            for (int k = 0; k < count; k++)
            {
                float side = k - (count - 1) * 0.5f;
                Vector2 at = center + new Vector2(side * LampSpacing, -LampHeight + side * side / count * LampArc + MathF.Sin(time * 1.8f + k) * 1.5f);
                bool lit = VerseSystem.IsAwake(k) && !VerseGuide.OnTheWay(k);
                if (lit)
                    VerseShell_tile.Glow(spriteBatch, at, progress * count > k ? SungLampHalo : LampHalo, VerseSong.SongColor * LampHaloGain);
                DrawLamp(spriteBatch, at, lit ? VerseSong.SongColor : LampDark);
            }

            if (VerseSystem.AllAwake && !VerseSystem.Sung)
            {
                Main.instance.LoadItem(ModContent.ItemType<ReedFlute>());
                Texture2D flute = TextureAssets.Item[ModContent.ItemType<ReedFlute>()].Value;
                float alpha = 0.45f + 0.2f * MathF.Sin(time * 2.4f);
                spriteBatch.Draw(flute, center - new Vector2(0f, FluteHeight), null, SoAVfx.Additive(VerseSong.SongColor) * alpha, 0f,
                    flute.Size() / 2f, 1f, SpriteEffects.None, 0f);
            }
        }

        // Огонь — ромб из трёх полос на сетке 2x2
        private static void DrawLamp(SpriteBatch spriteBatch, Vector2 at, Color color)
        {
            int x = (int)MathF.Round(at.X / 2f) * 2, y = (int)MathF.Round(at.Y / 2f) * 2;
            spriteBatch.Draw(SoAVfx.Quad, new Rectangle(x - 1, y - 3, 2, 6), color);
            spriteBatch.Draw(SoAVfx.Quad, new Rectangle(x - 3, y - 1, 6, 2), color);
        }
    }
}
