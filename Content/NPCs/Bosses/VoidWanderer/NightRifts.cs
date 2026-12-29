using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Systems.PocketRoom;

namespace SoADev.Content.NPCs.Bosses
{
    // Прорехи за бегущим скитальцем: он рвёт ночь, как ткань, и внутри виден космос. Постояв, прореха
    // зашивается от начала к концу, на шве остаются стежки и гаснут. Только рисунок: ранит сам бегущий.
    // Прореха — столбцы по одному на арт-пиксель пути: середина и когда порвано. Из них каждый кадр
    // собирается строка маски для RiftPass (Assets/Effects/PocketSpace.fx), у каждой прорехи своя.
    public class NightRifts : ModSystem
    {
        private const int Columns = 512, MaxRifts = 8;
        private const int OpenTicks = 4, HotTicks = 13;         // раскрылась; остыла
        private const float Half = 17f, Taper = 24f;            // полуширина и сход на нет у начала, арт-пиксели
        private const int HoldTicks = 8;                        // добежал — и столько она ещё стоит
        private const float ZipSpeed = 11f;                     // столбцов за тик
        private const float ZipReach = 46f;                     // перед швом края уже сходятся
        private const int StitchStep = 9, StitchTicks = 26;
        private const int Margin = 30;                          // лоскуты и зарево вокруг, арт-пиксели

        internal sealed class Rift
        {
            public bool Alive, Steep, Cold, Done;
            public int Step;                                    // куда по оси бежит: -1 или 1
            public int X0;                                      // первый столбец по оси пути, арт-пиксели мира
            public int Count;
            public float Size;
            public int Clock, DoneAt;
            public readonly short[] Center = new short[Columns];   // поперёк пути, от Y0
            public int Y0;
            public readonly short[] Born = new short[Columns];
            public int Low, High;

            public float Zip => Done ? (Clock - DoneAt - HoldTicks) * ZipSpeed : -1f;

            // Мир → столбцы. Бежит неровно: между тиками столбцы заполняются по прямой
            public void Extend(Vector2 at)
            {
                int x = (int)MathF.Floor((Steep ? at.Y : at.X) / 2f), y = (int)MathF.Floor((Steep ? at.X : at.Y) / 2f);
                int to = Math.Min((x - X0) * Step, Columns - 1);
                int from = Count;
                int last = from > 0 ? Center[from - 1] + Y0 : y;
                for (int i = from; i <= to; i++)
                {
                    int c = (int)MathF.Round(MathHelper.Lerp(last, y, (i - from + 1f) / (to - from + 1f)));
                    Center[i] = (short)(c - Y0);
                    Born[i] = (short)Clock;
                    Low = Math.Min(Low, c);
                    High = Math.Max(High, c);
                    Count = i + 1;
                }
            }

            public void Finish()
            {
                if (Done)
                    return;
                Done = true;
                DoneAt = Clock;
            }

            public void Update()
            {
                Clock++;
                Shine();
                if (!Done)
                    return;
                float zip = Zip;
                if (zip > Count + StitchTicks * ZipSpeed)
                    Alive = false;
                if (zip < 0f || zip > Count + ZipSpeed)
                    return;
                // Шов бежит: стежок за стежком, каждый тоном выше
                Vector2 at = PointAt((int)MathF.Min(zip, Count - 1));
                for (int i = 0; i < 2; i++)
                    VoidWanderer.Spark(at + Main.rand.NextVector2Circular(6f, 10f), Main.rand.NextVector2Circular(1.6f, 2.6f), 0.9f);
                if (Clock % 5 == 0)
                    SoundEngine.PlaySound(SoundID.Item25 with { Volume = 0.14f, Pitch = -0.2f + 0.9f * zip / Math.Max(Count, 1), MaxInstances = 4 }, at);
            }

            // Из прорехи льётся свет: по точке на полтора блока пути, у только что порванного ярче
            private void Shine()
            {
                for (int i = 6; i < Count; i += 12)
                {
                    float power = WidthAt(i) / Half * (0.5f + 0.7f * MathHelper.Clamp(1f - (Clock - Born[i]) / (float)HotTicks, 0f, 1f));
                    if (power > 0.05f)
                        Lighting.AddLight(PointAt(i), (Cold ? VoidWanderer.RayTip : VoidWanderer.IrisColor(i * 0.006f)).ToVector3() * power);
                }
            }

            public Vector2 PointAt(int i)
            {
                int x = X0 + i * Step, y = Y0 + Center[i];
                return new Vector2(Steep ? y : x, Steep ? x : y) * 2f;
            }

            // Полуширина столбца, арт-пиксели: рвётся с перехлёстом, у начала и конца сходит на нет
            public float WidthAt(int i)
            {
                float age = Clock - Born[i];
                float open = MathF.Min(1f, age / OpenTicks);
                open = open * open * (3f - 2f * open) * (1f + 0.35f * MathF.Max(0f, 1f - MathF.Abs(age - OpenTicks) / 5f));
                float ends = MathF.Min(1f, (i + 1) / Taper);
                if (Done)
                    ends = MathF.Min(ends, MathF.Min(1f, (Count - i) / Taper));
                float zip = Zip;
                float shut = zip < -ZipReach ? 1f : MathHelper.Clamp((i - zip) / ZipReach, 0f, 1f);
                return Half * Size * open * MathF.Sqrt(ends) * shut * (2f - shut);
            }
        }

        private static readonly Rift[] _rifts = new Rift[MaxRifts];
        private static readonly Color[] _cells = new Color[Columns * MaxRifts];
        private static Texture2D _mask;

        public override void Unload()
        {
            Array.Clear(_rifts);
            Main.QueueMainThreadAction(() => { _mask?.Dispose(); _mask = null; });
        }

        public override void OnWorldLoad() => Clear();

        internal static void Clear()
        {
            foreach (Rift rift in _rifts)
            {
                if (rift != null)
                    rift.Alive = false;
            }
        }

        // way — куда бежит; cold — рвёт двойник; size — доля обычной ширины
        internal static Rift Open(Vector2 at, Vector2 way, bool cold, float size)
        {
            int free = 0;
            for (int i = 0; i < MaxRifts; i++)
            {
                _rifts[i] ??= new Rift();
                if (!_rifts[i].Alive)
                {
                    free = i;
                    break;
                }
                if (_rifts[i].Clock > _rifts[free].Clock)
                    free = i;
            }
            Rift rift = _rifts[free];
            rift.Alive = true;
            rift.Done = false;
            rift.Cold = cold;
            rift.Size = size;
            rift.Steep = MathF.Abs(way.Y) > MathF.Abs(way.X);
            rift.Step = (rift.Steep ? way.Y : way.X) < 0f ? -1 : 1;
            rift.X0 = (int)MathF.Floor((rift.Steep ? at.Y : at.X) / 2f);
            rift.Y0 = rift.Low = rift.High = (int)MathF.Floor((rift.Steep ? at.X : at.Y) / 2f);
            rift.Clock = rift.Count = 0;
            rift.Extend(at);
            return rift;
        }

        public override void PostUpdateEverything()
        {
            if (Main.dedServ)
                return;
            foreach (Rift rift in _rifts)
            {
                if (rift is { Alive: true })
                    rift.Update();
            }
        }

        // ---------- РИСУНОК ----------

        // Зовёт скиталец первым слоем под собой, в обычном батче NPC
        internal static void Draw(SpriteBatch sb)
        {
            bool any = false;
            for (int r = 0; r < MaxRifts; r++)
            {
                Rift rift = _rifts[r];
                if (rift is not { Alive: true } || rift.Count < 2)
                    continue;
                any = true;
                for (int i = 0; i < Columns; i++)
                {
                    int k = rift.Step > 0 ? i : rift.Count - 1 - i;         // маска идёт слева направо (сверху вниз)
                    if (k < 0 || k >= rift.Count)
                    {
                        _cells[r * Columns + i] = default;
                        continue;
                    }
                    int center = rift.Center[k] + rift.Y0 - (rift.Low - Margin);
                    float heat = MathHelper.Clamp(1f - (rift.Clock - rift.Born[k]) / (float)HotTicks, 0f, 1f);
                    _cells[r * Columns + i] = new Color((byte)(center >> 8), (byte)center, (byte)MathHelper.Clamp(rift.WidthAt(k) * 2f, 0f, 255f), (byte)(heat * 255f));
                }
            }
            if (!any || !PocketSpace.Ready)
                return;

            GraphicsDevice device = Main.graphics.GraphicsDevice;
            if (_mask == null || _mask.IsDisposed)
                _mask = new Texture2D(device, Columns, MaxRifts);
            device.Textures[1] = null;
            _mask.SetData(_cells);

            sb.End();
            EffectPass pass = PocketSpace.Begin(sb, "RiftPass");
            PocketSpace.SetMask(_mask);
            for (int r = 0; r < MaxRifts; r++)
            {
                Rift rift = _rifts[r];
                if (rift is not { Alive: true } || rift.Count < 2 || rift.Zip > rift.Count)
                    continue;
                int x = rift.Step > 0 ? rift.X0 : rift.X0 - rift.Count + 1, y = rift.Low - Margin;
                int wide = rift.High - rift.Low + Margin * 2;
                Rectangle area = rift.Steep ? new Rectangle(y * 2, x * 2, wide * 2, rift.Count * 2) : new Rectangle(x * 2, y * 2, rift.Count * 2, wide * 2);
                PocketSpace.SetArea(area);
                PocketSpace.Parameters["uRift"]?.SetValue(new Vector4((r + 0.5f) / MaxRifts, Columns, rift.Steep ? 1f : 0f, rift.Step * (rift.Cold ? 2f : 1f)));
                pass.Apply();
                PocketSpace.DrawQuad(sb, area);
            }
            SoAVfx.BeginPixelDeferred(sb);      // закрывает и батч шейдера
            foreach (Rift rift in _rifts)
            {
                if (rift is { Alive: true, Done: true })
                    DrawStitches(sb, rift);
            }
            SoAVfx.EndPixelBatch(sb);
        }

        // Зашитое: крестики нитью. Только что положенный — белый и крупнее
        private static void DrawStitches(SpriteBatch sb, Rift rift)
        {
            float zip = rift.Zip;
            if (zip < 0f)
                return;
            for (int i = StitchStep; i < rift.Count - 4; i += StitchStep)
            {
                float age = (zip - i) / ZipSpeed;
                if (age < 0f || age > StitchTicks)
                    continue;
                float fade = 1f - MathF.Max(0f, (age - StitchTicks * 0.4f) / (StitchTicks * 0.6f));
                Vector2 at = VoidWanderer.Snap(rift.PointAt(i));
                int arm = age < 4f ? 4 : 3;
                Color thread = age < 4f ? Color.White : rift.Cold ? VoidWanderer.RayColor : VoidWanderer.Thread;
                for (int k = -arm; k <= arm; k++)
                {
                    VoidWanderer.Pixels(sb, at + new Vector2(k, k) * 2f, 2, 2, thread * fade);
                    VoidWanderer.Pixels(sb, at + new Vector2(k, -k) * 2f, 2, 2, thread * fade);
                }
            }
        }
    }
}
