using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Systems.CloakArena;

namespace SoADev.Content.NPCs.Bosses
{
    // След его шагов. По ночи он ступает, как по воде: от ступни расходятся круги. А в траве, над которой он прошёл, ещё
    // какое-то время горят звёзды на тонких стеблях, даже если его самого уже нет. Только рисунок, у каждого клиента свой.
    public class WandererSteps : ModSystem
    {
        private const int MaxRings = 12, RingTicks = 34;
        private const int MaxBlooms = 72, BloomGrow = 26, BloomFade = 46, BloomLeast = 210, BloomMost = 420;
        private const int BloomHigh = 9, BloomDeep = 20;      // траву ищем от стольких клеток над ступнёй и вниз: он бывает и ниже земли

        private struct Ring
        {
            public Vector2 At;
            public int Age;
            public float Hue, Reach;
        }

        private struct Bloom
        {
            public Vector2 Root;
            public int Age, Life;
            public float Hue, Lean;
            public byte High, Size;                     // арт-пиксели
            public bool Warm;
        }

        private static readonly Ring[] _rings = new Ring[MaxRings];
        private static readonly Bloom[] _blooms = new Bloom[MaxBlooms];
        private static int _ringAt, _bloomAt;

        public override void Load()
        {
            if (!Main.dedServ)
                On_Main.DrawNPCs += DrawUnderNpcs;
        }

        public override void ClearWorld()
        {
            Array.Clear(_rings);
            Array.Clear(_blooms);
        }

        // Ступил: круги под ступнёй и две-три звезды в траве под ней
        internal static void Step(Vector2 foot)
        {
            Ripple(foot, 34f);
            Sow(foot, 26f, Main.rand.Next(1, 4));
        }

        internal static void Ripple(Vector2 at, float reach)
        {
            if (Main.dedServ)
                return;
            _ringAt = (_ringAt + 1) % MaxRings;
            _rings[_ringAt] = new Ring { At = at, Age = 1, Hue = Main.rand.NextFloat(), Reach = reach };
        }

        internal static void Sow(Vector2 above, float spread, int count)
        {
            if (Main.dedServ)
                return;
            for (int i = 0; i < count; i++)
            {
                float x = above.X + Main.rand.NextFloat(-spread, spread);
                int column = (int)(x / 16f), row = WandererNight.SurfaceAt(column, (int)(above.Y / 16f) - BloomHigh, BloomDeep);
                if (row < 0 || Main.tile[column, row].LiquidAmount > 0 || Main.tile[column, row - 1].LiquidAmount > 0 || Main.tile[column, row].Slope != 0 || Main.tile[column, row].IsHalfBlock)
                    continue;
                _bloomAt = (_bloomAt + 1) % MaxBlooms;
                _blooms[_bloomAt] = new Bloom
                {
                    Root = VoidWanderer.Snap(new Vector2(x, row * 16f)), Age = -Main.rand.Next(0, 14), Life = Main.rand.Next(BloomLeast, BloomMost),
                    Hue = Main.rand.NextFloat(), Lean = Main.rand.NextFloat(-0.5f, 0.5f), High = (byte)Main.rand.Next(4, 11), Size = (byte)(Main.rand.NextBool(4) ? 3 : 2), Warm = Main.rand.NextBool(6),
                };
            }
        }

        public override void PostUpdateEverything()
        {
            if (Main.dedServ)
                return;
            for (int i = 0; i < MaxRings; i++)
            {
                if (_rings[i].Age > 0 && ++_rings[i].Age > RingTicks)
                    _rings[i].Age = 0;
            }
            for (int i = 0; i < MaxBlooms; i++)
            {
                ref Bloom bloom = ref _blooms[i];
                if (bloom.Life <= 0)
                    continue;
                if (++bloom.Age > bloom.Life + BloomFade || !Rooted(bloom))
                    bloom.Life = 0;
                else
                    Lighting.AddLight(bloom.Root - new Vector2(0f, 10f), (bloom.Warm ? new Vector3(0.30f, 0.22f, 0.12f) : VoidWanderer.IrisColor(bloom.Hue).ToVector3() * 0.30f) * Alive(bloom));
            }
        }

        // Землю под стеблем выбили — нет и цветка
        private static bool Rooted(in Bloom bloom)
        {
            Point under = (bloom.Root + new Vector2(0f, 8f)).ToTileCoordinates();
            return WorldGen.InWorld(under.X, under.Y) && Main.tile[under.X, under.Y].HasUnactuatedTile;
        }

        // 0 — ещё росток или уже погас, 1 — горит
        private static float Alive(in Bloom bloom)
            => MathHelper.Clamp(bloom.Age / (float)BloomGrow, 0f, 1f) * (1f - MathHelper.Clamp((bloom.Age - bloom.Life) / (float)BloomFade, 0f, 1f));

        // Поверх блоков, под всеми существами; в мешке травы нет
        private static void DrawUnderNpcs(On_Main.orig_DrawNPCs orig, Main self, bool behindTiles)
        {
            if (!behindTiles && !Main.gameMenu && !CloakArenaView.Watching && (Array.Exists(_blooms, b => b.Life > 0) || Array.Exists(_rings, r => r.Age > 0)))
                Draw(Main.spriteBatch);
            orig(self, behindTiles);
        }

        private static void Draw(SpriteBatch sb)
        {
            SoAVfx.BeginPixelDeferred(sb);
            foreach (Bloom bloom in _blooms)
            {
                if (bloom.Life > 0 && bloom.Age > 0)
                    DrawBloom(sb, bloom);
            }
            foreach (Ring ring in _rings)
            {
                if (ring.Age > 0)
                    DrawRing(sb, ring);
            }
            SoAVfx.EndPixelBatch(sb);
        }

        // Круг по воде, видимый сбоку: два вложенных, ближняя дуга ярче дальней
        private static void DrawRing(SpriteBatch sb, in Ring ring)
        {
            for (int k = 0; k < 2; k++)
            {
                float t = (ring.Age - k * 7f) / (RingTicks - 7f);
                if (t is <= 0f or >= 1f)
                    continue;
                float reach = ring.Reach * (0.25f + 0.75f * (1f - (1f - t) * (1f - t))) * (1f - 0.25f * k), high = reach * 0.24f;
                Color color = Color.Lerp(VoidWanderer.RayColor, VoidWanderer.IrisColor(ring.Hue + k * 0.2f), 0.25f + 0.6f * t) * (1f - t * t);
                var pen = new VoidWanderer.Pen(sb, color, 0);
                var back = new VoidWanderer.Pen(sb, color * 0.45f, 0);
                int wide = (int)(reach / 2f);
                for (int x = -wide; x <= wide; x++)
                {
                    float y = high * MathF.Sqrt(MathF.Max(0f, 1f - x * x / (float)Math.Max(1, wide * wide)));
                    int column = (int)MathF.Floor(ring.At.X / 2f) + x;
                    pen.Put(column, (int)MathF.Round((ring.At.Y + y) / 2f));
                    back.Put(column, (int)MathF.Round((ring.At.Y - y) / 2f));
                }
                pen.Lift();
                back.Lift();
            }
        }

        private static void DrawBloom(SpriteBatch sb, in Bloom bloom)
        {
            float time = Main.GlobalTimeWrappedHourly, grown = MathHelper.Clamp(bloom.Age / (float)BloomGrow, 0f, 1f), left = 1f - MathHelper.Clamp((bloom.Age - bloom.Life) / (float)BloomFade, 0f, 1f);
            grown = 1f - (1f - grown) * (1f - grown);
            int high = Math.Max(1, (int)(bloom.High * grown));
            float sway = bloom.Lean + 0.22f * MathF.Sin(time * 1.4f + bloom.Root.X * 0.03f);
            Vector2 tip = bloom.Root;
            for (int k = 1; k <= high; k++)
            {
                float bend = k / (float)bloom.High;
                tip = VoidWanderer.Snap(bloom.Root + new Vector2(sway * bend * bend * bloom.High * 1.3f, -k * 2f));
                VoidWanderer.Pixels(sb, tip, 2, 2, Color.Lerp(new Color(26, 44, 110), new Color(84, 150, 226), bend) * left);
            }
            // лист — с одной стороны, на своей высоте
            if (high > 4)
            {
                int side = bloom.Hue < 0.5f ? -1 : 1;
                Vector2 leaf = VoidWanderer.Snap(bloom.Root + new Vector2(side * 2f, -MathF.Round(bloom.High * 0.4f) * 2f));
                VoidWanderer.Pixels(sb, side < 0 ? leaf - new Vector2(2f, 0f) : leaf, 4, 2, new Color(52, 92, 176) * left);
            }
            if (grown < 0.55f)
                return;
            float open = MathHelper.Clamp((grown - 0.55f) / 0.45f, 0f, 1f), flare = MathF.Max(0f, 1f - MathF.Abs(bloom.Age - BloomGrow) / 12f) * 0.5f;
            float twinkle = 0.5f + 0.5f * MathF.Sin(time * 2.2f + bloom.Hue * 40f);
            VoidWanderer.DrawStar(sb, tip - new Vector2(0f, 2f), Math.Max(1, (int)(bloom.Size * open * MathF.Sqrt(left) + 0.4f)), bloom.Warm, twinkle, flare, left);
        }
    }
}
