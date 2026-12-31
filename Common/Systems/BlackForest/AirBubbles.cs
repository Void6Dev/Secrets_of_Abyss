using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;
using SoADev.Content.Tiles.Nature;

namespace SoADev.Common.Systems.BlackForest
{
    // Воздух Чёрного леса. Пузырница (BubbleShell_tile) раз за разом выдувает большой пузырь: он растёт у неё
    // в горле, отрывается и всплывает, пока не упрётся в свод или не лопнет сам. Заплыл в пузырь — он лопается,
    // а дыхание полное. Пузырниц на весь лес восемь (TideOceanPass.PlaceBubbleShells), это его привалы.
    //
    // Пузыри у каждого клиента свои: дыхание всё равно считает владелец персонажа
    public class AirBubbles : ModSystem
    {
        private const int BlowTicks = 80;               // столько пузырь растёт в горле
        private const int RestTicks = 60;               // и столько ракушка молчит после него
        private const float RipeShare = 0.55f;          // такой уже можно вдохнуть прямо из горла
        private const float Radius = 22f;
        private const float RiseSpeed = 0.95f, RiseEase = 0.03f;
        private const float SwayPx = 9f, SwayRate = 0.035f;
        private const int LifeTicks = 330;
        private const int WobbleTicks = 14;             // кадр дрожащей плёнки
        private const int PopTicks = 15;
        private const float TopCheckPx = 6f;
        private const int SpringFadeTicks = 30;         // ракушка так давно не попадалась на глаза — забыта
        private const float MouthY = 6f;                // от верха тайла до горла
        private const int PopDroplets = 16;
        private static readonly Vector3 BubbleLight = new(0.05f, 0.12f, 0.15f);
        private static readonly Color DropletColor = new(190, 235, 255);
        private const float DrawAlpha = 0.85f;

        // Кадры листа: рост, целый (плёнка дрожит), лопнул
        private const int FrameSize = 52, GrowFrames = 3, WholeFrames = 3, PopFrames = 3;

        private sealed class Spring
        {
            public int Timer;
            public uint SeenAt;
        }

        private struct Bubble
        {
            public Vector2 Position;
            public float Speed, Phase;
            public int Age, Pop;        // Pop — тиков с тех пор, как лопнул; 0 — цел
        }

        private static readonly Dictionary<Point, Spring> _springs = new();
        private static readonly List<Point> _forgotten = new();
        private static readonly List<Bubble> _bubbles = new();
        private static Asset<Texture2D> _texture;

        public override void Load()
        {
            if (Main.dedServ)
                return;
            _texture = Mod.Assets.Request<Texture2D>("Assets/Textures/Ambience/AirBubble");
            On_Main.DrawInfernoRings += DrawOverWater;
        }

        public override void Unload()
        {
            _texture = null;
            Clear();
        }

        public override void ClearWorld() => Clear();

        private static void Clear()
        {
            _springs.Clear();
            _bubbles.Clear();
        }

        // Пузырница рядом с игроком. Зовёт сам тайл каждый тик, пока он в округе
        internal static void Touch(Point origin)
        {
            if (!_springs.TryGetValue(origin, out Spring spring))
                _springs[origin] = spring = new Spring { Timer = Main.rand.Next(BlowTicks) };
            spring.SeenAt = Main.GameUpdateCount;
        }

        // 0 — ракушка отдыхает, 1 — пузырь вот-вот оторвётся
        internal static float BlowProgress(Point origin)
            => _springs.TryGetValue(origin, out Spring spring) ? Math.Min(spring.Timer / (float)BlowTicks, 1f) : 0f;

        private static Vector2 MouthOf(Point origin) => new((origin.X + BubbleShell_tile.Size * 0.5f) * 16f, origin.Y * 16f + MouthY);

        // Растущий пузырь сидит в горле низом
        private static Vector2 GrowingAt(Point origin, float progress) => MouthOf(origin) - new Vector2(0f, Radius * progress * 0.8f);

        #region Тик

        public override void PostUpdatePlayers()
        {
            if (Main.dedServ)
                return;
            _forgotten.Clear();
            foreach ((Point origin, Spring spring) in _springs)
            {
                if (Main.GameUpdateCount - spring.SeenAt > SpringFadeTicks)
                    _forgotten.Add(origin);
                else
                    Blow(origin, spring);
            }
            _forgotten.ForEach(origin => _springs.Remove(origin));

            for (int i = _bubbles.Count - 1; i >= 0; i--)
            {
                Bubble bubble = _bubbles[i];
                if (Rise(ref bubble))
                    _bubbles[i] = bubble;
                else
                    _bubbles.RemoveAt(i);
            }
        }

        private static void Blow(Point origin, Spring spring)
        {
            spring.Timer++;
            if (spring.Timer <= 0)
                return;
            float progress = Math.Min(spring.Timer / (float)BlowTicks, 1f);
            Vector2 at = GrowingAt(origin, progress);
            bool breathed = progress >= RipeShare && Breathed(at, Radius * progress);
            if (!breathed && progress < 1f)
                return;

            spring.Timer = -RestTicks;
            _bubbles.Add(new Bubble { Position = at, Phase = Main.rand.NextFloat(MathHelper.TwoPi), Pop = breathed ? 1 : 0 });
            if (breathed)
                Burst(at);
            else
                SoundEngine.PlaySound(SoundID.Item85 with { Pitch = -0.35f, Volume = 0.35f }, at);
        }

        private static bool Rise(ref Bubble bubble)
        {
            if (bubble.Pop > 0)
                return ++bubble.Pop <= PopTicks;

            bubble.Age++;
            bubble.Speed = MathHelper.Lerp(bubble.Speed, RiseSpeed, RiseEase);
            float sway = MathF.Sin(bubble.Phase + bubble.Age * SwayRate) - MathF.Sin(bubble.Phase + (bubble.Age - 1) * SwayRate);
            bubble.Position += new Vector2(sway * SwayPx, -bubble.Speed);
            Lighting.AddLight(bubble.Position, BubbleLight);

            bool breathed = Breathed(bubble.Position, Radius);
            if (!breathed && bubble.Age < LifeTicks && FreeAbove(bubble.Position))
                return true;
            bubble.Pop = 1;
            Burst(bubble.Position);
            return true;
        }

        private static bool FreeAbove(Vector2 center)
        {
            Point top = (center - new Vector2(0f, Radius + TopCheckPx)).ToTileCoordinates();
            return WorldGen.InWorld(top.X, top.Y, 2) && !WorldGen.SolidTile(top.X, top.Y) && Main.tile[top.X, top.Y].LiquidAmount > 0;
        }

        // Кто-то из героев заплыл в пузырь. Вдох достаётся своему: чужое дыхание ведёт его клиент
        private static bool Breathed(Vector2 center, float radius)
        {
            foreach (Player player in Main.ActivePlayers)
            {
                if (player.dead || Vector2.DistanceSquared(center, player.Hitbox.ClosestPointInRect(center)) > radius * radius)
                    continue;
                if (player.whoAmI == Main.myPlayer)
                {
                    player.breath = player.breathMax;
                    player.breathCD = 0;
                }
                return true;
            }
            return false;
        }

        private static void Burst(Vector2 at)
        {
            SoundEngine.PlaySound(SoundID.Item54 with { Pitch = -0.45f, Volume = 0.9f }, at);
            for (int i = 0; i < PopDroplets; i++)
            {
                Vector2 way = (MathHelper.TwoPi * i / PopDroplets + Main.rand.NextFloat(-0.2f, 0.2f)).ToRotationVector2();
                SoAParticles.SpawnBubble(at + way * Radius * 0.8f, way * Main.rand.NextFloat(0.6f, 2.2f), Main.rand.NextFloat(3f, 7f), DropletColor, 60);
            }
        }

        #endregion

        #region Рисунок

        // Поверх воды: под ней тонкая плёнка не видна
        private static void DrawOverWater(On_Main.orig_DrawInfernoRings orig, Main self)
        {
            orig(self);
            if (Main.gameMenu || _texture?.IsLoaded != true)
                return;
            foreach ((Point origin, Spring spring) in _springs)
            {
                if (spring.Timer <= 0)
                    continue;
                float progress = BlowProgress(origin);
                int frame = progress < 1f ? (int)(progress * GrowFrames) : GrowFrames;
                DrawFrame(GrowingAt(origin, progress), frame);
            }
            foreach (Bubble bubble in _bubbles)
            {
                int frame = bubble.Pop > 0 ? GrowFrames + WholeFrames + Math.Min((bubble.Pop - 1) * PopFrames / PopTicks, PopFrames - 1)
                    : GrowFrames + bubble.Age / WobbleTicks % WholeFrames;
                DrawFrame(bubble.Position, frame);
            }
            foreach (NPC npc in Main.ActiveNPCs)
                DrawDecoy(npc.ModNPC as IBubbleDecoy);
            foreach (Projectile projectile in Main.ActiveProjectiles)
                DrawDecoy(projectile.ModProjectile as IBubbleDecoy);
        }

        private static void DrawDecoy(IBubbleDecoy decoy)
        {
            if (decoy == null || !decoy.TryGetBubble(out Vector2 at, out float growth, out int pop))
                return;
            int frame = pop > 0 ? GrowFrames + WholeFrames + Math.Min((pop - 1) * PopFrames / PopTicks, PopFrames - 1)
                : growth < 1f ? (int)(growth * GrowFrames) : GrowFrames + (int)(Main.GameUpdateCount / WobbleTicks % WholeFrames);
            DrawFrame(at, frame);
        }

        // На пиксельной сетке мира 2x2
        private static void DrawFrame(Vector2 center, int frame)
        {
            Vector2 corner = center - new Vector2(FrameSize / 2f);
            corner = new Vector2(MathF.Round(corner.X / 2f), MathF.Round(corner.Y / 2f)) * 2f - Main.screenPosition;
            if (corner.X < -FrameSize || corner.Y < -FrameSize || corner.X > Main.screenWidth || corner.Y > Main.screenHeight)
                return;
            Main.spriteBatch.Draw(_texture.Value, corner, new Rectangle(frame * FrameSize, 0, FrameSize, FrameSize), Color.White * DrawAlpha);
        }

        #endregion
    }
}
