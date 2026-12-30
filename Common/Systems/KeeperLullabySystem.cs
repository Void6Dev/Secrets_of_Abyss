using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.Graphics.Shaders;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Content.NPCs.Town;

namespace SoADev.Common.Systems
{
    // Колыбельная (Docs/Story.md, «Магия: колыбельная»). В кровавую луну Смотрительница поёт
    // то начало песни, которое помнит, и твари не подходят к маяку: вокруг него стоит круг,
    // внутри которого никто не появляется, а кто зашёл — растворяется (KeeperLullabyNPC).
    //
    // Видно так:
    //   - граница круга — барьер (шейдер LullabyBarrier): издалека только бледная кромка,
    //     у подошедших — игрока, тварей у края и внутри — проявляются соты, где тварь прошла
    //     сквозь кромку — по ним бежит волна; в начале песни барьер вспыхивает весь;
    //     в сплошных блоках не рисуется (маска тайлов);
    //   - от неё каждые несколько секунд расходится волна до края круга, как звук;
    //   - над ней поднимаются ноты (ванильные ноты волшебной арфы), по одной на каждую ноту мелодии;
    //   - где тварь упирается в границу, вспыхивают искры (KeeperLullabyNPC).
    // Слышно: тихая мелодия на ванильной арфе (Item26), с её места, по кругу.
    //
    // Круг стоит, пока жива она и идёт кровавая луна. Центр — её дом на маяке, а не она сама:
    // защищается маяк. Состояние считают и сервер, и клиенты, по одним и тем же синхронным данным
    public class KeeperLullabySystem : ModSystem
    {
        public const float Radius = 38f * 16f;
        private const int GrowTicks = 120;

        private const int WaveEvery = 200;
        private const int WaveTicks = 170;
        private const float WaveStep = 10f;
        private const int NoteLife = 130;

        public const float BarrierBandPx = 64f;          // = Band в LullabyBarrier.fx
        private const float BarrierBase = 0.22f;         // кромка, когда рядом никого
        private const float PlayerRevealPx = 300f;       // радиус пятна сот вокруг игрока
        private const float PlayerRangePx = 22f * 16f;   // с какого расстояния до кромки оно появляется
        private const int FlashTicks = 150;
        private const int RippleTicks = 55;
        private const int MaxSpots = 8, MaxRipples = 6;  // = размеры массивов в шейдере
        private const int MaskRefreshTicks = 30;

        public static readonly Color FieldColor = new(185, 150, 255);   // сиреневый, как выделения в её речи
        private static readonly Color LightColor = new(235, 215, 255);
        private static readonly Color NoteColor = new(235, 215, 255);

        public static bool Active { get; private set; }
        public static Vector2 Center { get; private set; }
        private static int _singer = -1;
        private static float _grow;   // 0..1 — круг растёт при начале и тает в конце

        public static float CurrentRadius => Radius * EaseOut(_grow);

        // Насколько песня сейчас звучит, 0..1: для сияния под ней (LighthouseKeeper.Fx.cs)
        public static float Strength => EaseOut(_grow);

        private static float EaseOut(float t) => 1f - (1f - t) * (1f - t) * (1f - t);

        // ---------- мелодия: полутон от основы и длительность в тиках, null — пауза ----------
        private const float BasePitch = -0.3f;
        private static readonly (int? semi, int ticks)[] Melody =
        {
            (0, 24), (3, 24), (7, 48), (5, 24), (3, 24), (2, 48),
            (0, 24), (2, 24), (3, 48), (-2, 24), (0, 72), (null, 60),
            (3, 24), (5, 24), (7, 48), (8, 24), (7, 24), (5, 48),
            (3, 24), (2, 24), (0, 48), (-5, 24), (0, 72), (null, 120),
        };

        // Строки мелодии без пауз между ними: их она играет на флейте в ответ игроку (FlutePlayer)
        private static readonly Range[] Lines = { 0..6, 6..11, 12..18, 18..23 };
        internal static int LineCount => Lines.Length;
        internal static (int? semi, int ticks)[] Line(int n) => Melody[Lines[n]];

        private static int _note;
        private static int _noteTimer;

        private struct Note
        {
            public Vector2 Pos;
            public float Phase;
            public int Age;
            public int Type;
        }

        private static readonly List<Note> _notes = new();
        private static readonly List<int> _waves = new();   // возраст каждой волны
        private static int _waveTimer;
        private static int _time;
        private static readonly int[] NoteTypes = { ProjectileID.QuarterNote, ProjectileID.EighthNote, ProjectileID.TiedEighthNote };

        // ---------- барьер: где он проявлен ----------
        private static float _flash;   // 1 в начале песни, гаснет за FlashTicks
        private static bool _wasActive;
        private static readonly Vector4[] _spots = new Vector4[MaxSpots];      // xy, радиус, сила
        private static int _spotCount;
        private static readonly Vector4[] _ripples = new Vector4[MaxRipples];  // xy, возраст в тиках, сила
        private static readonly Vector4[] _ripplesOut = new Vector4[MaxRipples];

        // Пока жив улов кровавой рыбалки, снаряды внутри круга не гаснут (KeeperLullabyProjectile)
        public static bool SparesProjectiles { get; private set; }

        // Пятно сот вокруг того, кто у кромки, — на этот кадр. Слабые вытесняются сильными
        public static void AddSpot(Vector2 at, float radius, float strength)
        {
            if (strength <= 0f)
                return;
            var spot = new Vector4(at.X, at.Y, radius, Math.Min(1f, strength));
            if (_spotCount < MaxSpots)
            {
                _spots[_spotCount++] = spot;
                return;
            }
            int weakest = 0;
            for (int i = 1; i < MaxSpots; i++)
                if (_spots[i].W < _spots[weakest].W)
                    weakest = i;
            if (_spots[weakest].W < spot.W)
                _spots[weakest] = spot;
        }

        // Волна по сотам от места, где тварь прошла сквозь кромку
        public static void AddRipple(Vector2 at, float strength)
        {
            int slot = 0;
            for (int i = 0; i < MaxRipples; i++)
            {
                if (_ripples[i].W <= 0f) { slot = i; break; }
                if (_ripples[i].Z > _ripples[slot].Z)
                    slot = i;   // заняты все — заменяем самую старую
            }
            _ripples[slot] = new Vector4(at.X, at.Y, 0f, strength);
        }

        // ---------- маска сплошных тайлов: по текселю на тайл ----------
        private static Texture2D _mask;
        private static Color[] _maskData;
        private static Point _maskOrigin;
        private static int _maskAge = int.MaxValue;
        private static int MaskTiles => (int)(Radius * 2f / 16f) + 8;

        public override void Unload()
        {
            Texture2D mask = _mask;
            _mask = null;
            if (mask != null)
                Main.QueueMainThreadAction(mask.Dispose);
        }

        public override void ClearWorld()
        {
            Active = false;
            _singer = -1;
            _grow = 0f;
            _flash = 0f;
            _wasActive = false;
            _spotCount = 0;
            Array.Clear(_ripples);
            _maskAge = int.MaxValue;
            _notes.Clear();
            _waves.Clear();
        }

        // Пятна собираются за тик из KeeperLullabyNPC.PostAI
        public override void PreUpdateNPCs() => _spotCount = 0;

        public override void PostUpdateNPCs()
        {
            _singer = NPC.FindFirstNPC(ModContent.NPCType<LighthouseKeeper>());
            NPC keeper = _singer >= 0 ? Main.npc[_singer] : null;
            Active = keeper != null && Main.bloodMoon && !Main.dayTime && keeper.homeTileX > 0;
            if (keeper != null && keeper.homeTileX > 0)
                Center = new Vector2(keeper.homeTileX * 16f + 8f, keeper.homeTileY * 16f);

            _grow = MathHelper.Clamp(_grow + (Active ? 1f : -1f) / GrowTicks, 0f, 1f);
            _time++;

            if (Active && !_wasActive)
                _flash = 1f;
            _wasActive = Active;
            _flash = Math.Max(0f, _flash - 1f / FlashTicks);

            SparesProjectiles = false;
            if (_grow > 0f)
                foreach (NPC npc in Main.ActiveNPCs)
                    if (KeeperLullabyNPC.IsFishedCatch(npc.type))
                    {
                        SparesProjectiles = true;
                        break;
                    }

            for (int i = 0; i < MaxRipples; i++)
                if (_ripples[i].W > 0f && ++_ripples[i].Z >= RippleTicks)
                    _ripples[i] = Vector4.Zero;

            if (Main.dedServ || _grow <= 0f || keeper == null)
            {
                _notes.Clear();
                _waves.Clear();
                return;
            }

            Lighting.AddLight(keeper.Top, new Vector3(0.22f, 0.2f, 0.42f) * _grow);

            // волны от неё
            if (Active && ++_waveTimer >= WaveEvery)
            {
                _waveTimer = 0;
                _waves.Add(0);
            }
            for (int i = _waves.Count - 1; i >= 0; i--)
                if (++_waves[i] >= WaveTicks)
                    _waves.RemoveAt(i);

            // мелодия, нота за нотой
            if (Active && _grow >= 1f && --_noteTimer <= 0)
            {
                (int? semi, int ticks) = Melody[_note];
                _note = (_note + 1) % Melody.Length;
                _noteTimer = ticks;
                if (semi.HasValue)
                {
                    SoundEngine.PlaySound(SoundID.Item26 with { Volume = 0.22f, Pitch = BasePitch + semi.Value / 12f, PitchVariance = 0f }, keeper.Center);
                    _notes.Add(new Note
                    {
                        Pos = keeper.Top + new Vector2(Main.rand.NextFloat(-10f, 10f), -4f),
                        Phase = Main.rand.NextFloat(MathHelper.TwoPi),
                        Type = NoteTypes[Main.rand.Next(NoteTypes.Length)]
                    });
                }
            }
            for (int i = _notes.Count - 1; i >= 0; i--)
            {
                Note n = _notes[i];
                n.Age++;
                n.Pos += new Vector2(MathF.Sin(n.Age * 0.05f + n.Phase) * 0.35f, -0.55f);
                if (n.Age >= NoteLife)
                    _notes.RemoveAt(i);
                else
                    _notes[i] = n;
            }

            // искры по краю круга, изредка
            if (Main.rand.NextBool(6))
            {
                float a = Main.rand.NextFloat(MathHelper.TwoPi);
                Vector2 at = Center + a.ToRotationVector2() * CurrentRadius;
                if (OnScreen(at, 32f) && !InSolid(at))
                {
                    Dust d = Dust.NewDustPerfect(at, DustID.GemAmethyst, (a + MathHelper.PiOver2).ToRotationVector2() * 0.4f, 120, default, 0.8f);
                    d.noGravity = true;
                    d.fadeIn = 0.6f;
                }
            }
        }

        private static bool OnScreen(Vector2 world, float margin) =>
            world.X > Main.screenPosition.X - margin && world.X < Main.screenPosition.X + Main.screenWidth + margin
            && world.Y > Main.screenPosition.Y - margin && world.Y < Main.screenPosition.Y + Main.screenHeight + margin;

        private static bool InSolid(Vector2 world)
        {
            int x = (int)(world.X / 16f), y = (int)(world.Y / 16f);
            return !WorldGen.InWorld(x, y) || IsSolid(Main.tile[x, y]);
        }

        private static Vector2 Snap(Vector2 v) => new(MathF.Round(v.X / 2f) * 2f, MathF.Round(v.Y / 2f) * 2f);

        // ---------- отрисовка ----------

        private static void RefreshMask()
        {
            int n = MaskTiles;
            var origin = new Point((int)(Center.X / 16f) - n / 2, (int)(Center.Y / 16f) - n / 2);
            if (_mask != null && origin == _maskOrigin && _maskAge < MaskRefreshTicks)
            {
                _maskAge++;
                return;
            }
            _maskAge = 0;
            _maskOrigin = origin;
            if (_mask == null || _mask.Width != n)
            {
                _mask?.Dispose();
                _mask = new Texture2D(Main.graphics.GraphicsDevice, n, n);
                _maskData = new Color[n * n];
            }
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    int tx = origin.X + x, ty = origin.Y + y;
                    bool solid = !WorldGen.InWorld(tx, ty) || IsSolid(Main.tile[tx, ty]);
                    _maskData[y * n + x] = solid ? Color.White : Color.Transparent;
                }
            _mask.SetData(_maskData);
        }

        private static bool IsSolid(Tile t) =>
            t.HasUnactuatedTile && Main.tileSolid[t.TileType] && !Main.tileSolidTop[t.TileType];

        private static float Smooth(float t)
        {
            t = MathHelper.Clamp(t, 0f, 1f);
            return t * t * (3f - 2f * t);
        }

        private static void DrawBarrier(SpriteBatch sb, float r)
        {
            // Квад — пересечение рамки круга с экраном, углы на сетке арт-пикселей мира
            float pad = 8f;
            float left = Math.Max(Center.X - r - pad, Main.screenPosition.X - pad);
            float top = Math.Max(Center.Y - r - pad, Main.screenPosition.Y - pad);
            float right = Math.Min(Center.X + r + pad, Main.screenPosition.X + Main.screenWidth + pad);
            float bottom = Math.Min(Center.Y + r + pad, Main.screenPosition.Y + Main.screenHeight + pad);
            if (right <= left || bottom <= top)
                return;
            var origin = new Vector2(MathF.Floor(left / 2f) * 2f, MathF.Floor(top / 2f) * 2f);
            var size = new Vector2(MathF.Ceiling((right - origin.X) / 2f) * 2f, MathF.Ceiling((bottom - origin.Y) / 2f) * 2f);

            // Весь видимый кусок глубже полосы сот — рисовать нечего
            Vector2 nearest = Vector2.Clamp(Center, origin, origin + size);
            float farX = Math.Max(Math.Abs(origin.X - Center.X), Math.Abs(origin.X + size.X - Center.X));
            float farY = Math.Max(Math.Abs(origin.Y - Center.Y), Math.Abs(origin.Y + size.Y - Center.Y));
            if (Vector2.Distance(nearest, Center) > r + 2f || new Vector2(farX, farY).Length() < r - BarrierBandPx)
                return;

            RefreshMask();

            Player me = Main.LocalPlayer;
            float edgeDist = Math.Abs(Vector2.Distance(me.Center, Center) - r);
            float playerStrength = me.active && !me.dead ? Smooth(1f - edgeDist / PlayerRangePx) : 0f;

            var spots = new Vector4[MaxSpots];
            Array.Copy(_spots, spots, _spotCount);
            for (int i = 0; i < MaxRipples; i++)
            {
                Vector4 rp = _ripples[i];
                _ripplesOut[i] = rp.W > 0f ? new Vector4(rp.X, rp.Y, rp.Z / RippleTicks, rp.W) : Vector4.Zero;
            }

            MiscShaderData shader = GameShaders.Misc["SoADev:LullabyBarrier"];
            shader.UseColor(FieldColor).UseOpacity(_grow);
            Effect fx = shader.Shader;
            fx.Parameters["uLight"]?.SetValue(LightColor.ToVector3());
            fx.Parameters["uOrigin"]?.SetValue(origin);
            fx.Parameters["uSize"]?.SetValue(size);
            fx.Parameters["uCenter"]?.SetValue(Center);
            fx.Parameters["uRadius"]?.SetValue(r);
            fx.Parameters["uBase"]?.SetValue(BarrierBase);
            fx.Parameters["uFlash"]?.SetValue(Smooth(_flash * 1.4f));
            fx.Parameters["uPlayer"]?.SetValue(new Vector4(me.Center.X, me.Center.Y, PlayerRevealPx, playerStrength));
            fx.Parameters["uSpots"]?.SetValue(spots);
            fx.Parameters["uRipples"]?.SetValue(_ripplesOut);
            fx.Parameters["uMaskOrigin"]?.SetValue(_maskOrigin.ToVector2() * 16f);
            fx.Parameters["uMaskSize"]?.SetValue(MaskTiles * 16f);

            sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone, null, Main.GameViewMatrix.TransformationMatrix);
            shader.Apply();
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            device.Textures[1] = _mask;
            device.SamplerStates[1] = SamplerState.PointClamp;
            Texture2D quad = SoAVfx.Quad;
            sb.Draw(quad, origin - Main.screenPosition, null, Color.White, 0f, Vector2.Zero, size / quad.Size(), SpriteEffects.None, 0f);
            sb.End();
        }

        public override void PostDrawTiles()
        {
            if (_grow <= 0f)
                return;

            SpriteBatch sb = Main.spriteBatch;
            float r = CurrentRadius;

            DrawBarrier(sb, r);

            Texture2D px = TextureAssets.MagicPixel.Value;
            var dot = new Rectangle(0, 0, 2, 2);
            sb.Begin(SpriteSortMode.Deferred, BlendState.Additive, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone, null, Main.GameViewMatrix.TransformationMatrix);

            // волны от неё до края
            Vector2 singer = _singer >= 0 ? Main.npc[_singer].Center : Center;   // её убили — круг ещё тает
            foreach (int age in _waves)
            {
                float t = age / (float)WaveTicks;
                float wr = MathHelper.Lerp(24f, r, EaseOut(t));
                // волна идёт от неё, а не от центра; растёт до края круга
                int n = Math.Max(12, (int)(MathHelper.TwoPi * wr / WaveStep));
                float alpha = _grow * 0.45f * (1f - t) * Math.Min(1f, age / 12f);
                for (int i = 0; i < n; i++)
                {
                    Vector2 at = singer + (i * MathHelper.TwoPi / n).ToRotationVector2() * wr;
                    if (Vector2.DistanceSquared(at, Center) > r * r || !OnScreen(at, 8f) || InSolid(at))
                        continue;
                    sb.Draw(px, Snap(at - Main.screenPosition), dot, FieldColor * alpha);
                }
            }
            sb.End();

            // ноты
            if (_notes.Count == 0)
                return;
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone, null, Main.GameViewMatrix.TransformationMatrix);
            foreach (Note n in _notes)
            {
                Main.instance.LoadProjectile(n.Type);
                Texture2D tex = TextureAssets.Projectile[n.Type].Value;
                float fade = Math.Min(1f, n.Age / 15f) * Math.Min(1f, (NoteLife - n.Age) / 40f) * _grow;
                sb.Draw(tex, Snap(n.Pos - Main.screenPosition), null, NoteColor * (0.8f * fade), 0f, tex.Size() / 2f, 1f, SpriteEffects.None, 0f);
            }
            sb.End();
        }
    }
}
