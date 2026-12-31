using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SoADev.Common.Utils;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.UI;

namespace SoADev.Dev.RoomDoors
{
    // Проход через дверь: створка открывается, тьма сходится кругом на герое, в полной темноте меняется мир,
    // круг расходится уже в комнате. Загрузки здесь нет — темнота нужна свету: движок считает его четыре кадра
    public class DoorPassage : ModSystem
    {
        private const int CloseTicks = 8, SettleTicks = 5, OpenTicks = 10, ShutTicks = 12;
        private const int RingBlocks = 3;           // полупрозрачная кромка круга, в «пикселях» арта

        private enum Stage { None, Closing, Dark, Settling, Opening, Shutting }

        private static Stage _stage;
        private static int _age;
        private static Point16 _door;
        private static Func<Point16?> _go;

        // Герой занят проходом: ни управления, ни второй двери
        public static bool Running => _stage is Stage.Closing or Stage.Dark or Stage.Settling;

        public static void Begin(Point16 door, Func<Point16?> go)
        {
            _door = door;
            _go = go;
            Set(Stage.Closing);
            SoundEngine.PlaySound(SoundID.DoorOpen, RoomDoor_tile.WorldArea(door).Center());
        }

        public static void Cancel()
        {
            _go = null;
            Set(Stage.None);
        }

        private static void Set(Stage stage)
        {
            _stage = stage;
            _age = 0;
        }

        public override void PreUpdateEntities()
        {
            _age++;
            switch (_stage)
            {
                case Stage.Closing when _age >= CloseTicks:
                    Set(Stage.Dark);
                    break;
                case Stage.Dark when _go() is { } arrival:
                    _go = null;
                    _door = arrival;
                    Set(Stage.Settling);
                    break;
                case Stage.Settling when _age >= SettleTicks:
                    Set(Stage.Opening);
                    break;
                case Stage.Opening when _age >= OpenTicks:
                    Set(Stage.Shutting);
                    SoundEngine.PlaySound(SoundID.DoorClosed, RoomDoor_tile.WorldArea(_door).Center());
                    break;
                case Stage.Shutting when _age >= ShutTicks:
                    Set(Stage.None);
                    break;
            }
        }

        // Кадр створки: 0 — закрыта, последний — распахнута
        public static int LeafFrame(Point16 door)
        {
            const int last = RoomDoor_tile.LeafFrames - 1;
            if (door != _door)
                return 0;
            return _stage switch
            {
                Stage.Closing => Math.Min(last, _age * RoomDoor_tile.LeafFrames / (CloseTicks - 2)),
                Stage.Dark or Stage.Settling or Stage.Opening => last,
                Stage.Shutting => last - Math.Min(last, _age * RoomDoor_tile.LeafFrames / ShutTicks),
                _ => 0,
            };
        }

        // 1 — экран открыт, 0 — темно
        private static float Openness => _stage switch
        {
            Stage.Closing => 1f - SoAEasing.SmoothStep(_age / (float)CloseTicks),
            Stage.Dark or Stage.Settling => 0f,
            Stage.Opening => SoAEasing.SmoothStep(_age / (float)OpenTicks),
            _ => 1f,
        };

        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            if (Openness < 1f)
                layers.Insert(0, new LegacyGameInterfaceLayer("SoADev: Door Passage", DrawIris, InterfaceScaleType.None));
        }

        private static bool DrawIris()
        {
            Vector2 center = Vector2.Transform(Main.LocalPlayer.Center - Main.screenPosition, Main.GameViewMatrix.ZoomMatrix);
            float full = new Vector2(Main.screenWidth, Main.screenHeight).Length() / 2f;
            int block = Math.Max(2, (int)MathF.Round(2f * Main.GameViewMatrix.Zoom.X));
            float radius = full * Openness;
            if (radius < block)
            {
                Fill(0, 0, Main.screenWidth, Main.screenHeight, Color.Black);
                return true;
            }
            DrawAround(center, radius, block, Color.Black * 0.5f);
            DrawAround(center, radius + RingBlocks * block, block, Color.Black);
            return true;
        }

        // Всё, кроме круга: строками высотой в пиксель арта, чтобы край был ступенчатым, как спрайты
        private static void DrawAround(Vector2 center, float radius, int block, Color color)
        {
            int middle = (int)center.X, width = Main.screenWidth, height = Main.screenHeight;
            for (int y = 0; y < height; y += block)
            {
                float away = y + block / 2f - center.Y;
                if (MathF.Abs(away) >= radius)
                {
                    Fill(0, y, width, block, color);
                    continue;
                }
                int half = (int)(MathF.Sqrt(radius * radius - away * away) / block) * block;
                Fill(0, y, middle - half, block, color);
                Fill(middle + half, y, width - middle - half, block, color);
            }
        }

        private static void Fill(int x, int y, int width, int height, Color color)
        {
            if (width > 0 && height > 0)
                Main.spriteBatch.Draw(TextureAssets.MagicPixel.Value, new Rectangle(x, y, width, height), new Rectangle(0, 0, 1, 1), color);
        }
    }

    public class DoorPassagePlayer : ModPlayer
    {
        public override void SetControls()
        {
            if (!DoorPassage.Running)
                return;
            Player.controlLeft = Player.controlRight = Player.controlUp = Player.controlDown = false;
            Player.controlJump = Player.controlHook = Player.controlMount = Player.controlThrow = false;
            Player.controlUseItem = Player.controlUseTile = Player.controlQuickHeal = Player.controlQuickMana = false;
        }
    }
}
