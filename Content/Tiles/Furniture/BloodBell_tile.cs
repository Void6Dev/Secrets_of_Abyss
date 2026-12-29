using System;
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
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Systems;
using SoADev.Content.Items.Placeables;
using SoADev.Content.NPCs.Enemies;

namespace SoADev.Content.Tiles.Furniture
{
    // Кровавый колокол: 2x3 под потолком, с него всё время течёт кровь. ПКМ — удар: качается,
    // звонит и стряхивает кровь, а ночью зовёт кровавую луну (BloodTideSystem.CallNight).
    // Днём и в уже красную ночь только звонит. Кто проходит сквозь него, молча его раскачивает.
    // Лист — шесть кадров потёков сверху вниз, в мире у тайла всегда верхний
    public class BloodBell_tile : ModTile
    {
        private const int Width = 2, Height = 3;
        private const int Cell = 18;                 // 16 + зазор листа
        private const int Frames = 6;
        private const int FrameTicks = 7;
        private const int HangOffset = -2;

        // Маятник: толчки от удара и от прохожих складываются
        private const float SwingSpeed = 0.13f;      // рад фазы за тик
        private const float SwingDamping = 0.03f;
        private const float RingPush = 0.042f;       // рад за тик
        private const float WalkPush = 0.0006f;      // рад за тик на каждый px/тик хода прохожего
        private const float MaxSwing = 0.45f;
        private const int ForgetTicks = 300;         // столько не рисовали — давно успокоился
        private const int DripChance = 22;           // раз в столько тиков в среднем
        private const int DripLife = 90;
        private const int RingDrops = 14;

        private static readonly SoundStyle Toll = new("SoADev/Assets/Sounds/Tide/DrownedBell") { Volume = 0.8f, MaxInstances = 2 };

        // Откуда капает, от точки подвеса: струи на губе и язык
        private static readonly Vector2[] DripPoints = [new(3f, 44f), new(5f, 44f), new(-1f, 42f)];

        // Сам колокол без верёвки, от точки подвеса: задевают его, а не воздух рядом
        private static readonly Rectangle Body = new(-13, 14, 26, 32);

        private class Sway
        {
            public float Angle, Speed;
            public long Tick;
        }

        // Кто качается: левый верхний тайл -> маятник
        private static readonly Dictionary<Point, Sway> _swaying = new();

        public override void Unload() => _swaying.Clear();

        public override void SetStaticDefaults()
        {
            Main.tileFrameImportant[Type] = true;
            Main.tileNoAttach[Type] = true;
            Main.tileLavaDeath[Type] = true;
            TileID.Sets.DisableSmartCursor[Type] = true;

            TileObjectData.newTile.CopyFrom(TileObjectData.Style2x2);
            TileObjectData.newTile.Height = Height;
            TileObjectData.newTile.CoordinateHeights = [16, 16, 16];
            TileObjectData.newTile.Origin = new Point16(0, 0);
            TileObjectData.newTile.AnchorBottom = AnchorData.Empty;
            TileObjectData.newTile.AnchorTop = new AnchorData(
                AnchorType.SolidTile | AnchorType.SolidSide | AnchorType.SolidBottom, Width, 0);
            TileObjectData.newTile.DrawYOffset = HangOffset;
            TileObjectData.newTile.LavaDeath = true;
            TileObjectData.addTile(Type);

            DustType = DustID.Blood;
            HitSound = SoundID.Tink;
            AddMapEntry(new Color(154, 20, 32), CreateMapEntryName());
        }

        public override void NumDust(int i, int j, bool fail, ref int num) => num = fail ? 1 : 3;

        private static Point TopLeft(int i, int j)
        {
            Tile tile = Main.tile[i, j];
            return new Point(i - tile.TileFrameX / Cell, j - tile.TileFrameY / Cell);
        }

        private static Vector2 Pivot(Point at) => new(at.X * 16 + 16, at.Y * 16 + HangOffset);

        public override void KillMultiTile(int i, int j, int frameX, int frameY) => _swaying.Remove(new Point(i, j));

        // ---------- удар ----------

        public override void MouseOver(int i, int j)
        {
            Player player = Main.LocalPlayer;
            player.noThrow = 2;
            player.cursorItemIconEnabled = true;
            player.cursorItemIconID = ModContent.ItemType<BloodBell>();
        }

        public override bool RightClick(int i, int j)
        {
            Point at = TopLeft(i, j);
            Vector2 pivot = Pivot(at);
            bool called = BloodTideSystem.CallNight(Main.LocalPlayer);

            Sway sway = SwayOf(at);
            sway.Speed += sway.Speed < 0f ? -RingPush : RingPush;
            // Позвал — гудит ниже, чем просто задетый
            SoundEngine.PlaySound(Toll with { Pitch = called ? -0.35f : 0.1f, Volume = called ? 1f : 0.5f }, pivot);
            int drops = called ? RingDrops * 2 : RingDrops;
            for (int k = 0; k < drops; k++)
            {
                SoAParticles.SpawnBloodDrop(pivot + new Vector2(Main.rand.NextFloat(-12f, 12f), Main.rand.NextFloat(34f, 44f)),
                    new Vector2(Main.rand.NextFloat(-3f, 3f), Main.rand.NextFloat(-2.5f, 0.5f)),
                    DrownedHauler.BloodWater, Main.rand.NextBool(3) ? 4f : 2f, DripLife);
            }
            return true;
        }

        // ---------- рисунок ----------

        // Качается каждый кадр, а кэш тайлов обновляется реже — колокол целиком рисует SpecialDraw
        public override bool PreDraw(int i, int j, SpriteBatch spriteBatch)
        {
            Tile tile = Main.tile[i, j];
            if (tile.TileFrameX == 0 && tile.TileFrameY == 0 && (!tile.IsTileInvisible || Main.ShouldShowInvisibleWalls()))
                Main.instance.TilesRenderer.AddSpecialPoint(i, j, TileDrawing.TileCounterType.CustomNonSolid);
            return false;
        }

        public override void SpecialDraw(int i, int j, SpriteBatch spriteBatch)
        {
            Tile tile = Main.tile[i, j];
            if (!tile.HasTile || tile.TileType != Type)
                return;

            var at = new Point(i, j);
            Vector2 pivot = Pivot(at);
            float angle = Swing(at);
            int frame = (int)(((long)Main.GameUpdateCount / FrameTicks + i * 5 + j * 3) % Frames);
            Texture2D texture = TextureAssets.Tile[Type].Value;
            for (int x = 0; x < Width; x++)
            {
                for (int y = 0; y < Height; y++)
                {
                    var source = new Rectangle(x * Cell, (frame * Height + y) * Cell, 16, 16);
                    Color light = tile.IsTileFullbright ? Color.White : Lighting.GetColor(i + x, j + y);
                    // Все куски вращаются вокруг точки подвеса
                    spriteBatch.Draw(texture, pivot - Main.screenPosition, source, light, angle,
                        new Vector2(16 - x * 16, -y * 16), 1f, SpriteEffects.None, 0f);
                }
            }

            if (!Main.gamePaused && Main.rand.NextBool(DripChance))
            {
                Vector2 drip = pivot + Main.rand.Next(DripPoints).RotatedBy(angle);
                SoAParticles.SpawnBloodDrop(drip, Vector2.Zero, DrownedHauler.BloodWater, 2f, DripLife, 0.2f);
            }
        }

        private static Sway SwayOf(Point at)
        {
            if (!_swaying.TryGetValue(at, out Sway sway))
                _swaying[at] = sway = new Sway { Tick = Main.GameUpdateCount };
            return sway;
        }

        private static float Swing(Point at)
        {
            float push = PassersPush(at);
            if (push == 0f && !_swaying.ContainsKey(at))
                return 0f;

            Sway sway = SwayOf(at);
            long passed = Main.GameUpdateCount - sway.Tick;
            if (passed < 0 || passed > ForgetTicks)
            {
                sway.Angle = sway.Speed = 0f;
                passed = 1;
            }
            sway.Tick = Main.GameUpdateCount;
            for (; passed > 0; passed--)
            {
                sway.Speed += push - sway.Angle * SwingSpeed * SwingSpeed - sway.Speed * SwingDamping;
                sway.Angle = MathHelper.Clamp(sway.Angle + sway.Speed, -MaxSwing, MaxSwing);
            }

            if (push == 0f && Math.Abs(sway.Angle) < 0.004f && Math.Abs(sway.Speed) < 0.0006f)
                _swaying.Remove(at);
            return sway.Angle;
        }

        // Низ колокола уходит туда, куда идёт игрок: вправо — это отрицательный угол
        private static float PassersPush(Point at)
        {
            Rectangle body = Body;
            body.Offset(Pivot(at).ToPoint());
            float push = 0f;
            foreach (Player player in Main.ActivePlayers)
            {
                if (player.dead || player.ghost)
                    continue;
                // Весь путь за тик: в рывке можно проскочить колокол целиком
                Vector2 moved = player.position - player.oldPosition;
                if (moved.X == 0f || moved.LengthSquared() > 100f * 100f)
                    continue;
                Rectangle was = player.Hitbox;
                was.Offset((-moved).ToPoint());
                if (Rectangle.Union(player.Hitbox, was).Intersects(body))
                    push -= moved.X * WalkPush;
            }
            return push;
        }
    }
}
