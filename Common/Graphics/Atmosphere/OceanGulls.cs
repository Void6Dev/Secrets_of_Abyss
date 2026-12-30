using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Чайки над морем задника (OceanBackdrop) в трёх планах: точки у гор, средние у корабля, ближние над рифами.
    // Вся поза — в листах OceanGull*.png: кадры сверху вниз, птица смотрит вправо, сначала мах, потом парение,
    // потом разворот (к его концу она смотрит влево). Последний кадр маха почти равен парению. Код выбирает кадр
    // и двигает птицу: на махах она набирает высоту, на парении теряет.
    // Летают днём в ясную погоду. Дождь, ночь, затмение, босс или чудовище в порту — улетают за край кадра.
    // Только картинка: на клиенте, по сети ничего. Гаснут вместе с задником («Фон» в настройках видео)
    public class OceanGulls : ModSystem
    {
        internal enum Plane { Far, Mid, Near }

        private enum Pose : byte { Gone, Flap, Glide, Turn }

        private readonly struct PlaneInfo
        {
            public readonly string Texture;
            public readonly int Count;
            public readonly float Closeness;                // параллакс вбок, как у гряд задника
            public readonly float MinHeight, MaxHeight;     // px над линией горизонта
            public readonly float Speed;                    // px за тик
            public readonly float TurnChance;               // после парения
            public readonly int[] FlapTicks;                // сколько держится каждый кадр маха
            public readonly int GlideFrames, TurnFrames;

            public PlaneInfo(string texture, int count, float closeness, float minHeight, float maxHeight, float speed,
                float turnChance, int[] flapTicks, int glideFrames, int turnFrames)
            {
                Texture = texture;
                Count = count;
                Closeness = closeness;
                MinHeight = minHeight;
                MaxHeight = maxHeight;
                Speed = speed;
                TurnChance = turnChance;
                FlapTicks = flapTicks;
                GlideFrames = glideFrames;
                TurnFrames = turnFrames;
            }

            public int FrameCount => FlapTicks.Length + GlideFrames + TurnFrames;
        }

        private struct Gull
        {
            public Pose Pose;
            public int Step, Ticks;     // кадр внутри позы и сколько он уже держится
            public int Left;            // сколько ещё махов или тиков парения
            public int Facing;          // 1 — вправо, -1 — влево
            public float X;             // px плана: на экране X - камера * Closeness
            public float Height, Rise;  // px над горизонтом и px за тик
            public float Speed;
        }

        // Вниз крыло бьёт быстро, внизу и наверху задерживается
        private static readonly int[] FlapTicks = { 4, 5, 4, 3, 3, 5, 4, 4 };
        private static readonly int[] FarFlapTicks = { 8, 6, 8, 6 };

        private static readonly PlaneInfo[] Planes =
        {
            new("OceanGullFar", 7, 0.07f, 56f, 190f, 0.4f, 0f, FarFlapTicks, 1, 0),
            new("OceanGullMid", 5, 0.16f, 90f, 290f, 0.85f, 0.45f, FlapTicks, 2, 5),
            new("OceanGullNear", 2, 0.26f, 130f, 360f, 1.45f, 0.25f, FlapTicks, 2, 5),
        };

        private const float ArtPx = 2f;
        private const float EdgePx = 70f;               // за краем кадра: отсюда прилетают, здесь исчезают
        private const int GlideFrameTicks = 26, TurnFrameTicks = 7;
        private const float ClimbPerSpeed = 0.32f, SinkPerSpeed = 0.15f;
        private const float RiseEase = 0.06f;           // набор высоты сменяется спуском плавно
        private const int MinGlideTicks = 40, MaxGlideTicks = 210;
        private const int MinFlaps = 2, MaxFlaps = 6;
        private const float LeaveSpeed = 2.2f;          // улетают быстрее, чем гуляют
        private const int MaxFlock = 3;
        private const int MinArriveTicks = 60, MaxArriveTicks = 420;
        private const float MaxDread = 0.1f;            // чудовище рядом (DeepBeast.Dread)

        // На развороте птица сбавляет ход, замирает и уходит обратно
        private static readonly float[] TurnSpeed = { 0.75f, 0.4f, 0f, -0.4f, -0.75f };

        private static Asset<Texture2D>[] _sheets;
        private static readonly Gull[][] _gulls = Array.ConvertAll(Planes, plane => new Gull[plane.Count]);
        private static readonly int[] _arriveIn = new int[Planes.Length];
        private static bool _shown;

        public override void Load()
        {
            if (!Main.dedServ)
                _sheets = Array.ConvertAll(Planes, plane => ModContent.Request<Texture2D>("SoADev/Common/Backgrounds/Ocean/" + plane.Texture));
        }

        public override void Unload() => _sheets = null;

        public override void OnWorldLoad() => Clear();

        public override void PostUpdateEverything()
        {
            if (Main.dedServ)
                return;
            if (!OceanBackdrop.Visible)
            {
                if (_shown)
                    Clear();
                return;
            }

            bool calm = IsCalm();
            for (int plane = 0; plane < Planes.Length; plane++)
            {
                if (!_shown && calm)
                    Scatter(plane);
                Update(plane, calm);
            }
            _shown = true;
        }

        private static bool IsCalm()
            => Main.dayTime && !Main.IsItRaining && !Main.eclipse && !Main.CurrentFrameFlags.AnyActiveBossNPC && DeepBeast.Dread < MaxDread;

        private static void Clear()
        {
            _shown = false;
            foreach (Gull[] gulls in _gulls)
                Array.Clear(gulls);
            Array.Clear(_arriveIn);
        }

        private static float Scroll(in PlaneInfo plane) => (Main.screenPosition.X + Main.screenWidth / 2f) * plane.Closeness;

        // Задник только проявляется: чайки уже в небе, а не слетаются на глазах
        private static void Scatter(int index)
        {
            PlaneInfo plane = Planes[index];
            Gull[] gulls = _gulls[index];
            for (int i = 0; i < gulls.Length; i++)
                gulls[i] = Hatch(plane, Main.rand.NextFloat(Main.screenWidth) + Scroll(plane),
                    Main.rand.NextFloat(plane.MinHeight, plane.MaxHeight), Main.rand.NextBool() ? 1 : -1);
        }

        private static Gull Hatch(in PlaneInfo plane, float x, float height, int facing)
        {
            var gull = new Gull { X = x, Height = height, Facing = facing, Speed = plane.Speed * Main.rand.NextFloat(0.85f, 1.15f) };
            StartFlap(ref gull, plane);
            gull.Step = Main.rand.Next(plane.FlapTicks.Length);
            return gull;
        }

        private static void Update(int index, bool calm)
        {
            PlaneInfo plane = Planes[index];
            Gull[] gulls = _gulls[index];
            float scroll = Scroll(plane);
            bool room = false;
            for (int i = 0; i < gulls.Length; i++)
            {
                ref Gull gull = ref gulls[i];
                if (gull.Pose != Pose.Gone)
                {
                    Fly(ref gull, plane, calm);
                    float x = gull.X - scroll;
                    if (x < -EdgePx || x > Main.screenWidth + EdgePx)
                        gull.Pose = Pose.Gone;
                }
                room |= gull.Pose == Pose.Gone;
            }

            if (!calm || !room || --_arriveIn[index] > 0)
                return;
            _arriveIn[index] = Main.rand.Next(MinArriveTicks, MaxArriveTicks);
            Arrive(plane, gulls, scroll);
        }

        // Прилетают с одного края по одной или стайкой. Глубже EdgePx за край ставить нельзя: там чайки исчезают
        private static void Arrive(in PlaneInfo plane, Gull[] gulls, float scroll)
        {
            int facing = Main.rand.NextBool() ? 1 : -1;
            float height = Main.rand.NextFloat(plane.MinHeight, plane.MaxHeight);
            float edge = scroll + (facing == 1 ? 0f : Main.screenWidth);
            int flock = Main.rand.Next(1, MaxFlock + 1);
            for (int i = 0; i < gulls.Length && flock > 0; i++)
            {
                if (gulls[i].Pose != Pose.Gone)
                    continue;
                flock--;
                gulls[i] = Hatch(plane, edge - facing * Main.rand.NextFloat(EdgePx * 0.5f, EdgePx * 0.95f),
                    MathHelper.Clamp(height + Main.rand.NextFloat(-40f, 40f), plane.MinHeight, plane.MaxHeight), facing);
            }
        }

        private static void Fly(ref Gull gull, in PlaneInfo plane, bool calm)
        {
            float speed = gull.Speed * (calm ? 1f : LeaveSpeed);
            float forward = gull.Pose == Pose.Turn ? TurnSpeed[gull.Step] : 1f;
            gull.X += gull.Facing * speed * forward;
            float rise = gull.Pose == Pose.Flap ? speed * ClimbPerSpeed : -speed * SinkPerSpeed;
            gull.Rise = MathHelper.Lerp(gull.Rise, rise, RiseEase);
            gull.Height += gull.Rise;

            gull.Ticks++;
            switch (gull.Pose)
            {
                case Pose.Flap:
                    if (gull.Ticks < plane.FlapTicks[gull.Step])
                        return;
                    gull.Ticks = 0;
                    if (++gull.Step < plane.FlapTicks.Length)
                        return;
                    gull.Step = 0;
                    if (--gull.Left <= 0 && calm)
                        StartGlide(ref gull, plane);
                    break;

                case Pose.Glide:
                    if (gull.Ticks >= GlideFrameTicks)
                    {
                        gull.Ticks = 0;
                        gull.Step = (gull.Step + 1) % plane.GlideFrames;
                    }
                    if (--gull.Left > 0 && calm)
                        return;
                    if (calm && Main.rand.NextFloat() < plane.TurnChance)
                        Start(ref gull, Pose.Turn, 0);
                    else
                        StartFlap(ref gull, plane);
                    break;

                case Pose.Turn:
                    if (gull.Ticks < TurnFrameTicks)
                        return;
                    gull.Ticks = 0;
                    if (++gull.Step < plane.TurnFrames)
                        return;
                    gull.Facing = -gull.Facing;
                    StartGlide(ref gull, plane);
                    break;
            }
        }

        private static void Start(ref Gull gull, Pose pose, int left)
        {
            gull.Pose = pose;
            gull.Step = gull.Ticks = 0;
            gull.Left = left;
        }

        // Внизу машет дольше, наверху дольше парит — так и держится между MinHeight и MaxHeight
        private static float HighUp(in Gull gull, in PlaneInfo plane)
            => MathHelper.Clamp((gull.Height - plane.MinHeight) / (plane.MaxHeight - plane.MinHeight), 0f, 1f);

        private static void StartFlap(ref Gull gull, in PlaneInfo plane)
            => Start(ref gull, Pose.Flap, (int)MathF.Round(MathHelper.Lerp(MaxFlaps, MinFlaps, HighUp(gull, plane))) + Main.rand.Next(2));

        private static void StartGlide(ref Gull gull, in PlaneInfo plane)
            => Start(ref gull, Pose.Glide, (int)(MathHelper.Lerp(MinGlideTicks, MaxGlideTicks, HighUp(gull, plane)) * Main.rand.NextFloat(0.7f, 1.2f)));

        // horizon — линия горизонта моря на экране: высота считается от неё, вместе с задником чайки едут и вверх-вниз
        internal static void Draw(SpriteBatch sb, Plane which, float horizon, Vector2 camera, Color color)
        {
            Asset<Texture2D> sheet = _sheets?[(int)which];
            if (sheet is not { IsLoaded: true })
                return;

            PlaneInfo plane = Planes[(int)which];
            Texture2D texture = sheet.Value;
            int height = texture.Height / plane.FrameCount;
            float scroll = camera.X * plane.Closeness;
            foreach (Gull gull in _gulls[(int)which])
            {
                if (gull.Pose == Pose.Gone)
                    continue;
                int frame = gull.Step + gull.Pose switch
                {
                    Pose.Glide => plane.FlapTicks.Length,
                    Pose.Turn => plane.FlapTicks.Length + plane.GlideFrames,
                    _ => 0,
                };
                var corner = new Vector2(Snap(gull.X - scroll) - texture.Width / 2 * ArtPx, Snap(horizon - gull.Height) - height / 2 * ArtPx);
                sb.Draw(texture, corner, new Rectangle(0, frame * height, texture.Width, height), color, 0f, Vector2.Zero, ArtPx,
                    gull.Facing == 1 ? SpriteEffects.None : SpriteEffects.FlipHorizontally, 0f);
            }
        }

        private static float Snap(float value) => MathF.Floor(value / ArtPx) * ArtPx;
    }
}
