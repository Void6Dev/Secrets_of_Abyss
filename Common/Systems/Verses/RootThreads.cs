using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;
using SoADev.Content.Tiles.Nature;
using SoADev.Content.Tiles.Shrines;

namespace SoADev.Common.Systems.Verses
{
    // Связь корней с раковиной чащи. Сама она идёт под землёй: наружу корень показывается лишь петлёй-другой
    // возле себя и возле раковины, всегда в её сторону. Время от времени по нему пробегает толчок: узел, петли,
    // раковина. Срублен корень — его петли уходят в землю, а с раковины спадает плеть (VerseShell_tile).
    // Только рисунок, у каждого клиента свой
    public class RootThreads : ModSystem
    {
        public static readonly Color VeinColor = new(255, 130, 205);
        private static readonly Vector3 SelfLight = new(0.40f, 0.30f, 0.40f);    // в темноте леса корень всё-таки виден

        private const int PulseEvery = 300, PulseShift = 60;    // толчок у каждого корня свой черёд
        private const float PulseStep = 11f;                    // тиков от петли до петли
        private const float PulseWidth = 13f;
        private const float RestGlow = 0.22f;
        private const float ShellPulseAt = 150f;                // когда толчок доходит до раковины

        private static readonly int[] RootOffsets = [6, 12, 20, 29];
        private static readonly int[] ShellOffsets = [5, 10, 17];
        private const int ShellOffsetShift = 2;                 // петли разных корней у раковины не сидят друг на друге
        private const float NearShare = 0.45f;                  // узел у самой раковины: дальше середины его петли не идут
        private const int ClimbUp = 6, ClimbDown = 7;
        private const int RebuildEvery = 150;
        private const float SeenPx = 60f * 16f;
        private const float RetractRate = 0.02f;

        private const int LoopWidth = 40, LoopHeight = 26, LoopVariants = 3, LoopSink = 6;    // Sink — столько px под землёй

        private readonly record struct Loop(Vector2 Foot, int Variant, bool Flip, float PulseAt);

        private sealed class Thread
        {
            public readonly List<Loop> Loops = new();
            public float Shown = 1f;                            // 0 — ушёл в землю
            public uint BuiltAt;
        }

        private static readonly List<Thread> _threads = new();
        private static Asset<Texture2D> _loops, _loopsGlow;

        public override void Load()
        {
            if (Main.dedServ)
                return;
            _loops = Mod.Assets.Request<Texture2D>("Assets/Textures/Ambience/RootLoops");
            _loopsGlow = Mod.Assets.Request<Texture2D>("Assets/Textures/Ambience/RootLoops_Glow");
            On_Main.DoDraw_Tiles_NonSolid += DrawBehindGround;
        }

        public override void Unload()
        {
            _loops = _loopsGlow = null;
            _threads.Clear();
        }

        public override void ClearWorld() => _threads.Clear();

        private static bool Holds(int root, int shell) => !VerseSystem.IsRootCut(root) && !VerseSystem.IsAwake(shell);

        // Толчок в этот тик: 1 — проходит через место, до которого ему идти at тиков
        private static float PulseThrough(int root, float at)
        {
            float t = (Main.GameUpdateCount + root * PulseShift) % PulseEvery - at;
            return MathF.Exp(-t * t / (PulseWidth * PulseWidth));
        }

        // Яркость жилок узла и плети на раковине
        internal static float RootGlow(int root) => RestGlow + (1f - RestGlow) * PulseThrough(root, PulseWidth);

        internal static float ShellGlow(int root) => RestGlow + (1f - RestGlow) * PulseThrough(root, ShellPulseAt);

        // Плеть корня на раковине: 1 — держит, 0 — спала
        internal static float Hold(int root) => root < _threads.Count ? _threads[root].Shown : VerseSystem.IsRootCut(root) ? 0f : 1f;

        // В сторону раковины: 1 — вправо
        internal static int TowardShell(int root)
        {
            int shell = VerseSystem.IndexOf(VerseTrial.Knots);
            return shell >= 0 && VerseSystem.Shells[shell].Center.X < VerseSystem.RootCenter(root).X ? -1 : 1;
        }

        internal static Color Lit(Vector2 at)
            => new(Vector3.Max(Lighting.GetColor(at.ToTileCoordinates()).ToVector3(), SelfLight));

        public override void PostUpdateEverything()
        {
            int shell = VerseSystem.IndexOf(VerseTrial.Knots);
            if (Main.dedServ || shell < 0)
                return;
            while (_threads.Count < VerseSystem.Roots.Count)
                _threads.Add(new Thread { Shown = Holds(_threads.Count, shell) ? 1f : 0f });

            Vector2 eye = Main.LocalPlayer.Center;
            for (int root = 0; root < _threads.Count; root++)
            {
                Thread thread = _threads[root];
                thread.Shown = MathHelper.Clamp(thread.Shown + (Holds(root, shell) ? RetractRate : -RetractRate), 0f, 1f);
                bool near = Near(eye, VerseSystem.RootCenter(root)) || Near(eye, VerseSystem.Shells[shell].Center);
                if (!near || thread.BuiltAt != 0 && Main.GameUpdateCount - thread.BuiltAt < RebuildEvery)
                    continue;
                thread.BuiltAt = Main.GameUpdateCount;
                Build(thread, root, shell);
            }
        }

        private static bool Near(Vector2 eye, Vector2 place)
            => Math.Abs(eye.X - place.X) < Main.screenWidth / 2f + SeenPx && Math.Abs(eye.Y - place.Y) < Main.screenHeight / 2f + SeenPx;

        private static void Build(Thread thread, int root, int shell)
        {
            thread.Loops.Clear();
            int toward = TowardShell(root);
            Point knot = VerseSystem.Roots[root] + new Point(RootKnot_tile.Size / 2, RootKnot_tile.Size);
            Point nest = VerseSystem.Shells[shell].Origin + new Point(VerseShell_tile.Width / 2, VerseShell_tile.Height);
            int farthest = (int)(Math.Abs(nest.X - knot.X) * NearShare);

            int order = 1;
            foreach (Point foot in Surface(knot, toward, RootOffsets, 0, farthest))
                thread.Loops.Add(LoopAt(foot, toward, order, PulseWidth + order++ * PulseStep));
            order = ShellOffsets.Length;
            foreach (Point foot in Surface(nest, -toward, ShellOffsets, root * ShellOffsetShift, farthest))
                thread.Loops.Add(LoopAt(foot, toward, root + order, ShellPulseAt - order-- * PulseStep));
        }

        private static Loop LoopAt(Point foot, int toward, int number, float pulseAt)
            => new(new Vector2(foot.X * 16f + 8f, foot.Y * 16f), number % LoopVariants, toward < 0, pulseAt);

        // Места на поверхности грунта по дороге от from. Обрыв или стена — дальше корень не показывается
        private static IEnumerable<Point> Surface(Point from, int step, int[] offsets, int shift, int farthest)
        {
            int y = from.Y, next = 0;
            for (int walked = 1; next < offsets.Length && walked <= farthest; walked++)
            {
                int x = from.X + step * walked;
                if (!TryGround(x, ref y))
                    yield break;
                if (walked < offsets[next] + shift)
                    continue;
                next++;
                yield return new Point(x, y);
            }
        }

        private static bool TryGround(int x, ref int y)
        {
            for (int at = y - ClimbUp; at <= y + ClimbDown; at++)
            {
                if (!WorldGen.InWorld(x, at, 5) || !WorldGen.SolidTile(x, at) || WorldGen.SolidTile(x, at - 1))
                    continue;
                y = at;
                return true;
            }
            return false;
        }

        // Петли встают из-за блоков: твёрдые тайлы лягут поверх
        private static void DrawBehindGround(On_Main.orig_DoDraw_Tiles_NonSolid orig, Main self)
        {
            orig(self);
            if (Main.gameMenu || _loops?.IsLoaded != true || !_loopsGlow.IsLoaded)
                return;
            for (int root = 0; root < _threads.Count; root++)
            {
                Thread thread = _threads[root];
                if (thread.Shown <= 0f)
                    continue;
                float sink = LoopSink + (1f - MathHelper.SmoothStep(0f, 1f, thread.Shown)) * LoopHeight;
                foreach (Loop loop in thread.Loops)
                {
                    Vector2 at = loop.Foot + new Vector2(-LoopWidth / 2f, sink - LoopHeight) - Main.screenPosition;
                    if (at.X < -LoopWidth || at.Y < -LoopHeight || at.X > Main.screenWidth || at.Y > Main.screenHeight)
                        continue;
                    at = at.Floor();
                    var frame = new Rectangle(loop.Variant * LoopWidth, 0, LoopWidth, LoopHeight);
                    SpriteEffects flip = loop.Flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
                    float glow = RestGlow + (1f - RestGlow) * PulseThrough(root, loop.PulseAt);
                    Main.spriteBatch.Draw(_loops.Value, at, frame, Lit(loop.Foot - new Vector2(0f, 8f)), 0f, Vector2.Zero, 1f, flip, 0f);
                    Main.spriteBatch.Draw(_loopsGlow.Value, at, frame, new Color(glow, glow, glow, 0f), 0f, Vector2.Zero, 1f, flip, 0f);
                }
            }
        }
    }
}
