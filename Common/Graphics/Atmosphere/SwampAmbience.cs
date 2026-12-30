using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Systems.JungleLake;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Живность в воздухе болота у деревни:
    //   • Firefly — в сумерках и ночью бродят у земли и над водой, мерцают; самые яркие
    //               по-настоящему подсвечивают мир;
    //   • Spore   — днём бледные пылинки медленно парят в воздухе, освещены миром;
    //   • Leaf    — листья слетают с полога, кружась, и ложатся на воду или землю;
    //   • Twig    — изредка падает сухая ветка, быстрее листа;
    //   • Floater — лист или ветка на воде: качается на волне, еле дрейфует по ветру, игрок
    //               их расталкивает; через полминуты набухает и тонет;
    //   • Strider — днём по зеркалу скользят водомерки: толчок — скольжение — замерла, от
    //               каждого толчка по воде разбегается микрорябь;
    //   • Bubble  — пузыри болотного газа вспухают на зеркале озера и лопаются с рябью.
    // Всё, что на воде, рисуется над кромкой: ниже неё воду целиком красит дымка (SwampHaze.fx).
    // Всё только под открытым небом (SwampSurface). Сила — SwampAtmosphere.Presence и ползунок
    // «Атмосфера болота». Свой пул: фоновых частиц много и живут они долго. Только клиент
    public class SwampAmbience : ModSystem
    {
        private enum Kind : byte
        {
            Firefly,
            Spore,
            Leaf,
            Bubble,
            Ripple,
            Twig,
            Floater,
            Strider
        }

        private struct Mote
        {
            public Kind Kind;
            public Vector2 Position;
            public Vector2 Velocity;
            public float Phase;
            public float Size;
            public int Life;
            public int MaxLife;
            public float Glow;      // светлячок: текущая яркость (для света и отрисовки)
        }

        private const int MaxMotes = 420;
        private const float SpawnMarginPx = 80f;
        private const float DespawnMarginPx = 240f;
        private const float ArtPx = 2f;

        private const int FireflyCount = 70;            // на экран при полной ночи
        private const float FireflyMinHeightTiles = 0.6f;
        private const float FireflyMaxHeightTiles = 14f;
        private const float FireflySpeed = 0.55f;
        private const int MaxFireflyLights = 14;
        private const float FireflyLight = 0.42f;
        private static readonly Vector3 FireflyColor = new(0.78f, 1f, 0.36f);

        private const int SporeCount = 55;              // днём
        private static readonly Vector3 SporeColor = new(0.92f, 0.96f, 0.82f);

        private const float LeafChance = 0.05f;         // за тик
        private static readonly Color[] LeafColors =
        {
            new(86, 112, 44), new(112, 128, 52), new(132, 118, 48), new(70, 96, 40),
        };

        private const float TwigChance = 0.006f;        // за тик
        private static readonly Color TwigColor = new(74, 56, 36);
        private const int FloatTicks = 2400;            // лист на воде плавает ~40 с и тонет
        private const float FloaterDrift = 0.04f;       // px за тик на единицу ванильного ветра
        private const float FloaterPushPx = 36f;        // игрок ближе — расталкивает
        private const float FloaterPush = 0.5f;

        private const int StriderCount = 7;             // на экран днём
        private const int StriderKickMin = 40, StriderKickMax = 130;   // тиков между толчками
        private const float StriderKick = 2.6f;         // px за тик в начале скольжения
        private const float StriderGlide = 0.93f;
        private static readonly Color StriderColor = new(38, 30, 20);

        private const float BubbleChance = 0.06f;       // за тик на зеркале в кадре
        private const int BubbleGrowTicks = 26;
        private const int RippleTicks = 26;
        private const float PopImpulse = -0.35f;        // толчок по живому зеркалу на мерку размера пузыря
        private static readonly Color BubbleColor = new(170, 200, 150);

        private static readonly Mote[] _motes = new Mote[MaxMotes];
        private static int _count;
        private static readonly int[] _lightOrder = new int[MaxMotes];

        public override void Load()
        {
            if (!Main.dedServ)
                On_Main.DrawDust += DrawAfterDust;
        }

        public override void OnWorldUnload()
        {
            _count = 0;
        }

        public override void PostUpdateDusts()
        {
            if (Main.dedServ || Main.gamePaused)
                return;

            float strength = SwampAtmosphere.Presence * SwampAtmosphere.Strength;
            if (strength <= 0.001f || !JungleLakeWorldData.Exists)
            {
                FadeAll();
                Simulate();
                return;
            }

            Rectangle view = ViewRect(SpawnMarginPx);
            float night = 1f - SwampAtmosphere.Daylight;
            SpawnUpTo(Kind.Firefly, (int)(FireflyCount * night * strength * AreaScale()), view);
            SpawnUpTo(Kind.Spore, (int)(SporeCount * SwampAtmosphere.Daylight * strength * AreaScale()), view);
            float day = MathHelper.Clamp((SwampAtmosphere.Daylight - 0.5f) / 0.5f, 0f, 1f) * (1f - SwampAtmosphere.Rain);
            SpawnStriders((int)(StriderCount * day * strength * AreaScale()), view);
            if (Main.rand.NextFloat() < LeafChance * strength)
                SpawnLeaf(view, Kind.Leaf);
            if (Main.rand.NextFloat() < TwigChance * strength)
                SpawnLeaf(view, Kind.Twig);
            if (Main.rand.NextFloat() < BubbleChance * strength)
                SpawnBubble(view);

            Simulate();
            LightFireflies();
        }

        // Экран больше Full HD — частиц пропорционально больше
        private static float AreaScale()
            => Main.screenWidth * Main.screenHeight / (1920f * 1080f) / (Main.GameViewMatrix.Zoom.X * Main.GameViewMatrix.Zoom.Y);

        private static Rectangle ViewRect(float margin)
        {
            Vector2 size = new Vector2(Main.screenWidth, Main.screenHeight) / Main.GameViewMatrix.Zoom;
            Vector2 topLeft = Main.screenPosition + (new Vector2(Main.screenWidth, Main.screenHeight) - size) / 2f;
            return new Rectangle((int)(topLeft.X - margin), (int)(topLeft.Y - margin),
                (int)(size.X + margin * 2f), (int)(size.Y + margin * 2f));
        }

        #region Спавн

        private static int CountOf(Kind kind)
        {
            int n = 0;
            for (int i = 0; i < _count; i++)
            {
                if (_motes[i].Kind == kind && _motes[i].Life > 0)
                    n++;
            }
            return n;
        }

        // Не больше пары за тик: появляются постепенно, а не все разом при входе в болото
        private static void SpawnUpTo(Kind kind, int target, Rectangle view)
        {
            int have = CountOf(kind);
            for (int attempt = 0; attempt < 6 && have < target; attempt++)
            {
                Vector2 at = new(Main.rand.Next(view.Left, view.Right), Main.rand.Next(view.Top, view.Bottom));
                if (!AirAt(at, out float heightTiles))
                    continue;
                if (kind == Kind.Firefly && (heightTiles < FireflyMinHeightTiles || heightTiles > FireflyMaxHeightTiles))
                    continue;
                if (kind == Kind.Spore && heightTiles > 30f)
                    continue;

                Add(new Mote
                {
                    Kind = kind,
                    Position = at,
                    Velocity = Main.rand.NextVector2Circular(0.4f, 0.25f),
                    Phase = Main.rand.NextFloat(MathHelper.TwoPi),
                    Size = kind == Kind.Firefly ? Main.rand.NextFloat(0.8f, 1.2f) : Main.rand.NextFloat(0.6f, 1f),
                    MaxLife = Main.rand.Next(600, 1300),
                    Life = 0,
                });
                have++;
            }
        }

        // Лист или ветка слетает с полога. Size листа — его цвет, ветки — длина в арт-пикселях
        private static void SpawnLeaf(Rectangle view, Kind kind)
        {
            Vector2 at = new(Main.rand.Next(view.Left, view.Right), view.Top + SpawnMarginPx * 0.5f);
            if (!AirAt(at, out _))
                return;
            bool twig = kind == Kind.Twig;
            Add(new Mote
            {
                Kind = kind,
                Position = at,
                Velocity = new Vector2(Main.rand.NextFloat(-0.4f, 0.4f), twig ? Main.rand.NextFloat(1.1f, 1.5f) : Main.rand.NextFloat(0.5f, 0.9f)),
                Phase = Main.rand.NextFloat(MathHelper.TwoPi),
                Size = twig ? Main.rand.Next(3, 6) : Main.rand.Next(LeafColors.Length),
                MaxLife = 1400,
            });
        }

        // Водомерки — только на открытом зеркале озера в кадре
        private static void SpawnStriders(int target, Rectangle view)
        {
            if (CountOf(Kind.Strider) >= target)
                return;
            float x = Main.rand.Next(view.Left, view.Right);
            if (!WaterSurfaceAt(x, out float surface))
                return;
            Add(new Mote
            {
                Kind = Kind.Strider,
                Position = new Vector2(x, surface),
                Phase = Main.rand.Next(StriderKickMin, StriderKickMax),
                MaxLife = Main.rand.Next(1800, 3600),
            });
        }

        // Зеркало озера в этой точке, с живой волной: px мира. Нет открытой воды — false
        internal static bool WaterSurfaceAt(float worldX, out float surface)
        {
            surface = 0f;
            int x = (int)(worldX / 16f);
            if (x < JungleLakeWorldData.LeftX || x > JungleLakeWorldData.RightX)
                return false;
            int y = SwampSurface.At(x);
            Tile tile = Framing.GetTileSafely(x, y);
            if (tile.LiquidAmount == 0 || tile.LiquidType != LiquidID.Water || (tile.HasTile && (Main.tileSolid[tile.TileType] || TileID.Sets.IsBeam[tile.TileType])))
                return false;
            surface = y * 16f + (255 - tile.LiquidAmount) / 255f * 16f - SwampWaterSurface.WaveAt(worldX);
            return true;
        }

        // Пузырь — только на открытом зеркале озера в кадре
        private static void SpawnBubble(Rectangle view)
        {
            int left = Math.Max(view.Left / 16, JungleLakeWorldData.LeftX);
            int right = Math.Min(view.Right / 16, JungleLakeWorldData.RightX);
            if (right <= left)
                return;

            int x = Main.rand.Next(left, right + 1);
            int y = SwampSurface.At(x);
            Tile tile = Framing.GetTileSafely(x, y);
            if (tile.LiquidAmount == 0 || tile.LiquidType != LiquidID.Water || (tile.HasTile && Main.tileSolid[tile.TileType]))
                return;

            float surfaceY = y * 16f + (255 - tile.LiquidAmount) / 255f * 16f;
            Add(new Mote
            {
                Kind = Kind.Bubble,
                Position = new Vector2(x * 16f + Main.rand.NextFloat(16f), surfaceY),
                Size = Main.rand.NextFloat(3f, 6f),
                MaxLife = BubbleGrowTicks + Main.rand.Next(20, 90),
            });
        }

        private static void Add(in Mote mote)
        {
            if (_count >= MaxMotes)
                return;
            _motes[_count++] = mote;
        }

        // Воздух под открытым небом: не в блоке, не в воде, выше земли; heightTiles — над землёй
        private static bool AirAt(Vector2 world, out float heightTiles)
        {
            heightTiles = 0f;
            Point tile = world.ToTileCoordinates();
            if (!WorldGen.InWorld(tile.X, tile.Y, 2))
                return false;
            Tile t = Main.tile[tile.X, tile.Y];
            if (t.HasTile && Main.tileSolid[t.TileType] && !Main.tileSolidTop[t.TileType] || t.LiquidAmount > 0)
                return false;
            heightTiles = SwampSurface.At(tile.X) - world.Y / 16f;
            return heightTiles > 0f;
        }

        #endregion

        #region Движение

        private static void FadeAll()
        {
            for (int i = 0; i < _count; i++)
            {
                // Столько жизни, за сколько частица гаснет сама (DrawFloater, LifeFade): меньше — яркость прыгает
                _motes[i].MaxLife = Math.Min(_motes[i].MaxLife, _motes[i].Life + (_motes[i].Kind == Kind.Floater ? 300 : 40));
            }
        }

        private static void Simulate()
        {
            Rectangle keep = ViewRect(DespawnMarginPx);
            float time = Main.GlobalTimeWrappedHourly;
            for (int i = 0; i < _count; i++)
            {
                ref Mote m = ref _motes[i];
                m.Life++;
                if (m.Life >= m.MaxLife || !keep.Contains(m.Position.ToPoint()))
                {
                    _motes[i] = _motes[--_count];
                    i--;
                    continue;
                }

                switch (m.Kind)
                {
                    case Kind.Firefly:
                        MoveFirefly(ref m, time);
                        break;
                    case Kind.Spore:
                        m.Velocity += Main.rand.NextVector2Circular(0.015f, 0.015f);
                        m.Velocity.Y += 0.0015f;
                        m.Velocity *= 0.985f;
                        m.Position += m.Velocity;
                        break;
                    case Kind.Leaf:
                    case Kind.Twig:
                        MoveLeaf(ref m, time);
                        break;
                    case Kind.Floater:
                        MoveFloater(ref m);
                        break;
                    case Kind.Strider:
                        MoveStrider(ref m);
                        break;
                    case Kind.Bubble:
                        if (m.Life == m.MaxLife - 1)
                            Pop(ref m);
                        break;
                }
            }
        }

        // Блуждание с плавным разворотом; держится в своей полосе высот над землёй и водой
        private static void MoveFirefly(ref Mote m, float time)
        {
            m.Velocity += Main.rand.NextVector2Circular(0.035f, 0.035f);
            m.Velocity.Y += (float)Math.Sin(time * 1.3f + m.Phase) * 0.004f;

            Vector2 ahead = m.Position + m.Velocity * 12f;
            if (!AirAt(ahead, out float height) || height < FireflyMinHeightTiles)
                m.Velocity.Y -= 0.06f;
            else if (height > FireflyMaxHeightTiles)
                m.Velocity.Y += 0.03f;

            if (m.Velocity.Length() > FireflySpeed)
                m.Velocity *= FireflySpeed / m.Velocity.Length();
            m.Position += m.Velocity;

            // Вспышки: медленный вдох и выдох с паузами темноты — как у настоящих
            float pulse = (float)Math.Sin(time * 2.1f * m.Size + m.Phase);
            m.Glow = MathF.Pow(Math.Max(0f, pulse), 2.4f) * LifeFade(m);
        }

        private static void MoveLeaf(ref Mote m, float time)
        {
            Point tile = m.Position.ToTileCoordinates();
            Tile t = Framing.GetTileSafely(tile.X, tile.Y);
            // Упал в озеро — плавает
            if (t.LiquidAmount > 64 && m.MaxLife - m.Life > 40 && WaterSurfaceAt(m.Position.X, out float surface))
            {
                m.Size += m.Kind == Kind.Twig ? 100f : 0f;            // ветка на воде помнит, что она ветка
                m.Kind = Kind.Floater;
                m.Position.Y = surface;
                m.Velocity = Vector2.Zero;
                m.Life = 0;
                m.MaxLife = FloatTicks + Main.rand.Next(600);
                SwampWaterSurface.Poke(m.Position.X, -0.4f, 1);
                return;
            }
            bool landed = t.HasTile && Main.tileSolid[t.TileType] || t.LiquidAmount > 64;
            if (landed)
            {
                // Лёг — лежит и тает
                if (m.MaxLife - m.Life > 80)
                    m.MaxLife = m.Life + 80;
                return;
            }

            float sway = (float)Math.Sin(time * 2.4f + m.Phase) * (m.Kind == Kind.Twig ? 0.3f : 1f);
            m.Position += new Vector2(m.Velocity.X + sway * 0.9f, m.Velocity.Y * (0.7f + 0.3f * Math.Abs(sway)));
        }

        // На воде: качается с волной, дрейфует по ветру, отплывает от игрока
        private static void MoveFloater(ref Mote m)
        {
            m.Velocity.X = m.Velocity.X * 0.96f + Main.windSpeedCurrent * FloaterDrift * 0.04f + Main.rand.NextFloat(-0.004f, 0.004f);
            foreach (Player player in Main.ActivePlayers)
            {
                float dx = m.Position.X - player.Center.X;
                if (Math.Abs(dx) < FloaterPushPx && Math.Abs(player.Bottom.Y - m.Position.Y) < 40f && player.velocity.LengthSquared() > 0.04f)
                    m.Velocity.X += Math.Sign(dx) * FloaterPush * 0.05f;
            }
            float x = m.Position.X + m.Velocity.X;
            if (!WaterSurfaceAt(x, out float surface))
            {
                m.Velocity.X = 0f;                      // уткнулся в берег или сваю
                return;
            }
            m.Position = new Vector2(x, surface);
        }

        // Толчок — скольжение — замерла. Каждый толчок пускает по зеркалу микрорябь
        private static void MoveStrider(ref Mote m)
        {
            m.Velocity.X *= StriderGlide;
            if (--m.Phase <= 0f)
            {
                m.Phase = Main.rand.Next(StriderKickMin, StriderKickMax);
                float dir = Main.rand.NextBool(3) ? -Math.Sign(m.Velocity.X + 0.01f) : Main.rand.NextBool() ? 1f : -1f;
                m.Velocity.X = dir * StriderKick * Main.rand.NextFloat(0.7f, 1.2f);
                Add(new Mote { Kind = Kind.Ripple, Position = m.Position, Size = 1.5f, MaxLife = RippleTicks });
            }
            float x = m.Position.X + m.Velocity.X;
            if (!WaterSurfaceAt(x, out float surface))
            {
                m.Velocity.X = -m.Velocity.X;
                return;
            }
            m.Position = new Vector2(x, surface);
        }

        // Живое зеркало (SwampWaterSurface) — круг расходится по нему самому; иначе рисуем рябь
        private static void Pop(ref Mote m)
        {
            if (SwampWaterSurface.Active)
            {
                SwampWaterSurface.Poke(m.Position.X, PopImpulse * m.Size);
            }
            else
            {
                Add(new Mote
                {
                    Kind = Kind.Ripple,
                    Position = m.Position,
                    Size = m.Size,
                    MaxLife = RippleTicks,
                });
            }
            if (Main.rand.NextBool(3) && Vector2.Distance(m.Position, Main.LocalPlayer.Center) < 40f * 16f)
                SoundEngine.PlaySound(SoundID.Drip with { Volume = 0.22f, Pitch = -0.5f, PitchVariance = 0.3f }, m.Position);
        }

        private static float LifeFade(in Mote m)
            => Math.Min(m.Life / 90f, 1f) * Math.Min((m.MaxLife - m.Life) / 40f, 1f);

        // Самые яркие светлячки светят на мир: кусты и вода вокруг них видны в темноте
        private static void LightFireflies()
        {
            int n = 0;
            for (int i = 0; i < _count; i++)
            {
                if (_motes[i].Kind == Kind.Firefly && _motes[i].Glow > 0.25f)
                    _lightOrder[n++] = i;
            }
            if (n == 0)
                return;

            Array.Sort(_lightOrder, 0, n, Comparer.Instance);
            float strength = SwampAtmosphere.Presence * SwampAtmosphere.Strength;
            for (int k = 0; k < Math.Min(n, MaxFireflyLights); k++)
            {
                ref Mote m = ref _motes[_lightOrder[k]];
                Lighting.AddLight(m.Position, FireflyColor * (FireflyLight * m.Glow * strength));
            }
        }

        private sealed class Comparer : System.Collections.Generic.IComparer<int>
        {
            public static readonly Comparer Instance = new();
            public int Compare(int a, int b) => _motes[b].Glow.CompareTo(_motes[a].Glow);
        }

        #endregion

        #region Отрисовка

        private static void DrawAfterDust(On_Main.orig_DrawDust orig, Main self)
        {
            orig(self);
            if (_count == 0)
                return;

            SpriteBatch sb = Main.spriteBatch;
            Texture2D glow = SoAVfx.SoftGlow;
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            float strength = MathHelper.Clamp(SwampAtmosphere.Strength, 0f, 1f);

            // Освещённое миром: листья, споры, пузыри
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, Main.Rasterizer, null, Main.GameViewMatrix.TransformationMatrix);
            for (int i = 0; i < _count; i++)
            {
                ref Mote m = ref _motes[i];
                switch (m.Kind)
                {
                    case Kind.Leaf:
                        DrawLeaf(sb, pixel, ref m);
                        break;
                    case Kind.Twig:
                        DrawTwig(sb, pixel, m.Position, m.Size, (float)Math.Sin(Main.GlobalTimeWrappedHourly * 2f + m.Phase), LifeFade(m));
                        break;
                    case Kind.Floater:
                        DrawFloater(sb, pixel, ref m);
                        break;
                    case Kind.Strider:
                        DrawStrider(sb, pixel, ref m);
                        break;
                    case Kind.Spore:
                        DrawSpore(sb, pixel, ref m, strength);
                        break;
                    case Kind.Bubble:
                        DrawBubble(sb, ref m);
                        break;
                    case Kind.Ripple:
                        DrawRipple(sb, pixel, ref m);
                        break;
                }
            }
            sb.End();

            // Светлячки светятся сами
            sb.Begin(SpriteSortMode.Deferred, SoAVfx.GlowBlend, SamplerState.PointClamp,
                DepthStencilState.None, Main.Rasterizer, null, Main.GameViewMatrix.TransformationMatrix);
            for (int i = 0; i < _count; i++)
            {
                ref Mote m = ref _motes[i];
                if (m.Kind == Kind.Firefly && m.Glow > 0.01f)
                    DrawFirefly(sb, glow, pixel, ref m, strength);
            }
            sb.End();
        }

        private static Vector2 Snap(Vector2 world) => new(MathF.Floor(world.X / ArtPx) * ArtPx, MathF.Floor(world.Y / ArtPx) * ArtPx);

        private static Color LitBy(Vector2 world, Color color)
        {
            Vector3 light = Lighting.GetColor(world.ToTileCoordinates()).ToVector3();
            return color.MultiplyRGB(new Color(light));
        }

        // Ореол мягкий, ядро — один арт-пиксель: светлячок читается пиксель-артом, а не пятном
        private static void DrawFirefly(SpriteBatch sb, Texture2D glow, Texture2D pixel, ref Mote m, float strength)
        {
            float g = m.Glow * strength;
            Vector2 at = Snap(m.Position) - Main.screenPosition;
            Color halo = new Color(FireflyColor) * (0.5f * g);
            sb.Draw(glow, at + new Vector2(1f), null, halo, 0f, glow.Size() / 2f, 26f * m.Size / glow.Width, SpriteEffects.None, 0f);
            Color core = new Color(Vector3.Lerp(FireflyColor, Vector3.One, 0.55f)) * g;
            sb.Draw(pixel, new Rectangle((int)at.X, (int)at.Y, 2, 2), core);
        }

        private static void DrawSpore(SpriteBatch sb, Texture2D pixel, ref Mote m, float strength)
        {
            float twinkle = 0.6f + 0.4f * (float)Math.Sin(Main.GlobalTimeWrappedHourly * 3f + m.Phase);
            Color color = LitBy(m.Position, new Color(SporeColor)) * (0.55f * twinkle * LifeFade(m) * strength);
            Vector2 at = Snap(m.Position) - Main.screenPosition;
            sb.Draw(pixel, new Rectangle((int)at.X, (int)at.Y, 2, 2), color);
        }

        // Лист — две клетки, поворачивается при кружении
        private static void DrawLeaf(SpriteBatch sb, Texture2D pixel, ref Mote m)
        {
            float spin = (float)Math.Sin(Main.GlobalTimeWrappedHourly * 2.4f + m.Phase);
            Color color = LitBy(m.Position, LeafColors[(int)m.Size % LeafColors.Length]) * LifeFade(m);
            Vector2 at = Snap(m.Position) - Main.screenPosition;
            bool flat = Math.Abs(spin) > 0.35f;
            sb.Draw(pixel, new Rectangle((int)at.X, (int)at.Y, flat ? 4 : 2, flat ? 2 : 4), color);
            sb.Draw(pixel, new Rectangle((int)at.X + (flat ? (spin > 0 ? 4 : -2) : 0), (int)at.Y + (flat ? -2 : 4), 2, 2),
                color * 0.8f);
        }

        private static void DrawBubble(SpriteBatch sb, ref Mote m)
        {
            Texture2D bubble = SoAVfx.Bubble;
            float grow = Math.Min(m.Life / (float)BubbleGrowTicks, 1f);
            float size = m.Size * 2f * (0.3f + 0.7f * grow);
            Color color = LitBy(m.Position, BubbleColor) * 0.85f;
            Vector2 at = Snap(m.Position - new Vector2(0f, SwampWaterSurface.WaveAt(m.Position.X))) - Main.screenPosition;
            sb.Draw(bubble, at, null, color, 0f, new Vector2(bubble.Width / 2f, bubble.Height * 0.75f),
                size / bubble.Width, SpriteEffects.None, 0f);
        }

        // Ветка: тёмная черта с сучком, при падении чуть поворачивается
        private static void DrawTwig(SpriteBatch sb, Texture2D pixel, Vector2 position, float length, float tilt, float fade)
        {
            Color color = LitBy(position, TwigColor) * fade;
            Vector2 at = Snap(position) - Main.screenPosition;
            int n = (int)length;
            for (int i = 0; i < n; i++)
            {
                int dy = (int)MathF.Round((i - n / 2f) * tilt * 0.35f) * 2;
                sb.Draw(pixel, new Rectangle((int)at.X + (i - n / 2) * 2, (int)at.Y + dy, 2, 2), color);
            }
            sb.Draw(pixel, new Rectangle((int)at.X + 2, (int)at.Y - 2, 2, 2), color * 0.8f);
        }

        // Лист на воде лежит плашмя над кромкой, к концу набухает, темнеет и тонет
        private static void DrawFloater(SpriteBatch sb, Texture2D pixel, ref Mote m)
        {
            float sink = Math.Min((m.MaxLife - m.Life) / 300f, 1f);
            Vector2 surface = m.Position - new Vector2(0f, 2f);
            if (m.Size >= 100f)
            {
                DrawTwig(sb, pixel, surface, m.Size - 100f, 0f, sink);
                return;
            }
            Color color = LitBy(m.Position, LeafColors[(int)m.Size % LeafColors.Length]) * sink;
            Vector2 at = Snap(surface) - Main.screenPosition;
            sb.Draw(pixel, new Rectangle((int)at.X - 2, (int)at.Y, 6, 2), color);
            sb.Draw(pixel, new Rectangle((int)at.X + 4, (int)at.Y, 2, 2), color * 0.7f);
        }

        // Водомерка: тельце и четыре ноги-ямки на зеркале, ловящие небо
        private static void DrawStrider(SpriteBatch sb, Texture2D pixel, ref Mote m)
        {
            float fade = LifeFade(m);
            Color body = LitBy(m.Position, StriderColor) * fade;
            Color dimple = LitBy(m.Position, BubbleColor) * (0.55f * fade);
            Vector2 at = Snap(m.Position - new Vector2(0f, 2f)) - Main.screenPosition;
            sb.Draw(pixel, new Rectangle((int)at.X - 2, (int)at.Y - 2, 4, 2), body);
            sb.Draw(pixel, new Rectangle((int)at.X - 6, (int)at.Y, 2, 2), dimple);
            sb.Draw(pixel, new Rectangle((int)at.X + 4, (int)at.Y, 2, 2), dimple);
            sb.Draw(pixel, new Rectangle((int)at.X - 4, (int)at.Y, 2, 2), body * 0.8f);
            sb.Draw(pixel, new Rectangle((int)at.X + 2, (int)at.Y, 2, 2), body * 0.8f);
        }

        // Рябь: две черточки разбегаются по зеркалу над кромкой и гаснут
        private static void DrawRipple(SpriteBatch sb, Texture2D pixel, ref Mote m)
        {
            float k = m.Life / (float)m.MaxLife;
            float spread = m.Size + k * 14f * Math.Min(m.Size / 3f, 1f);
            Color color = LitBy(m.Position, BubbleColor) * (0.7f * (1f - k));
            Vector2 at = Snap(m.Position - new Vector2(0f, 2f)) - Main.screenPosition;
            int left = (int)(at.X - spread), right = (int)(at.X + spread);
            sb.Draw(pixel, new Rectangle(left - left % 2, (int)at.Y, 4, 2), color);
            sb.Draw(pixel, new Rectangle(right - right % 2, (int)at.Y, 4, 2), color);
        }

        #endregion
    }
}
