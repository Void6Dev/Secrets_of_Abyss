using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.GameContent;
using Terraria.GameContent.Liquid;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Biomes;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Подводный задник I зоны Ничьего берега — Затопленный порт. Виден сквозь воду, под ней и за ней. От дальнего
    // к ближнему: толща воды со светом у горизонта, город-призрак (Deep), улицы, скалы и арка Врат (Far), галеон,
    // пирс и храм среди скал (Mid), у самого дна тёмные скалы, рёбра корпусов, якоря и кораллы (Near).
    // Глубину держат три вещи: чем дальше, тем светлее и голубее; между слоями лежит дымка (Mist), подножия в ней
    // тают; сзади светит ореол (SunGlow), и силуэты рисуются на нём. Столбы света идут между слоями, по песку
    // бежит сетка бликов. Тона плоские, ступенями, без шума. Живность и пузыри — SunkenPortBackdrop.Life.cs.
    // Гамма одна, холодная: синее, бирюзовое, васильковое. Тёплых, розовых и чёрных пятен нет — галеон той же
    // краски, что пирс, выделяют его только размер и слабое пятно света. Глаз ведут 3–5 светящихся
    // акцентов на экран (друзы, трубчатые кораллы, светильные водоросли), трава и кораллы растут группами.
    // От берега к краю мира вид меняется по концепту зоны: обломки → корабли → доки → каменный
    // порт (доля моря в Prop.From..To).
    // Слои собираются в цель вполразмера (1 пиксель цели = арт-пиксель) до кадра, а в кадр картина
    // попадает по клеткам с водой: их даёт OceanBackdrop.DrawMurk (Add, AddRim), он же зовёт Draw.
    // Ванильная вода поверх кадра забирала больше половины света, и порт был серым. Пока он виден, передняя
    // вода прозрачнее (FrontOpacity); непрозрачность воды спрашивать здесь, а не у LiquidRenderer.
    // Клетки воды без капли света ваниль закрашивает чёрным поверх задника — там картина
    // дорисовывается после стен (DrawDark), иначе в глубине она обрывалась бы по сетке тайлов.
    // Чудовище рядом (DeepBeast.Dread) — порт тонет в прежней тёмной толще: охоту он не освещает.
    // «Фон: выкл.» убирает его, как и остальные задники.
    // Картинки — Common/Backgrounds/SunkenPort/Sea, 1 px = арт-пиксель, цвета как в полдень, светящееся — отдельно
    // (*_Glow), свет и дымка — белые с умноженной альфой. Генератор — Docs/art_refs/sunken_port/sea. Прежние картинки
    // папкой выше держит фон главного меню (MenuPanorama); общие у них только кромка воды и ореолы
    public partial class SunkenPortBackdrop : ModSystem
    {
        private enum Kind
        {
            Build,    // постройки и скалы: одна за другой с просветами
            Flora,    // водоросли: группами, между группами пусто
            Accent    // светящееся: поодиночке, неравномерно
        }

        private readonly struct Prop
        {
            public readonly string Texture;
            public readonly float From, To;   // где стоит: 0 — край мира, 1 — берег
            public readonly float Weight;
            public readonly int Sink;         // на столько арт-пикселей утоплен в дно
            public readonly Kind Kind;
            public readonly bool Once;        // в слое один и есть в каждом мире
            public readonly bool Lit;         // главный предмет: позади него пятно света
            public readonly float Sway;       // размах верхушки водорослей, арт-пиксели
            public readonly int Species;      // вид водоросли: у каждого куст повыше и пониже

            public Prop(string texture, float from, float to, float weight, int sink, bool once = false, bool lit = false,
                float sway = 0f, Kind kind = Kind.Build, int species = 0)
            {
                Texture = texture;
                From = from;
                To = to;
                Weight = weight;
                Sink = sink;
                Once = once;
                Lit = lit;
                Sway = sway;
                Species = species;
                Kind = kind;
            }
        }

        private static Prop Flora(string texture, int species, float weight, float sway)
            => new(texture, 0f, 1.01f, weight, 7, sway: sway, kind: Kind.Flora, species: species);
        private static Prop Accent(string texture, float weight, int sink, float sway = 0f)
            => new(texture, 0f, 1.01f, weight, sink, sway: sway, kind: Kind.Accent);

        private readonly struct Layer
        {
            public readonly string Ground;
            public readonly float Closeness;    // доля хода камеры вбок, на которую сдвигается слой
            public readonly float ClosenessY;   // то же по высоте
            public readonly float BottomPx;     // дно слоя от центра кадра, когда камера у дна зоны
            public readonly Vector2 Gap;        // просветы между постройками, арт-пиксели (от, до)
            public readonly Vector2 FloraGap;   // между группами водорослей
            public readonly Vector2 AccentGap;  // между светящимися
            public readonly Prop[] Props;

            public Layer(string ground, float closeness, float closenessY, float bottomPx, Vector2 gap, Vector2 floraGap, Vector2 accentGap, Prop[] props)
            {
                Ground = ground;
                Closeness = closeness;
                ClosenessY = closenessY;
                BottomPx = bottomPx;
                Gap = gap;
                FloraGap = floraGap;
                AccentGap = accentGap;
                Props = props;
            }
        }

        private struct Placed
        {
            public int Prop;
            public float X;         // левый край от точки слоя у края мира, арт-пиксели
            public bool Flip;
            public float Phase;
        }

        private const int Far = 0, Mid = 1, Near = 2, Deep = 3;
        private static readonly int[] DrawOrder = { Deep, Far, Mid, Near };

        // Номер слоя входит в жребий, поэтому город-призрак дописан в конец: порядок рисования — DrawOrder
        private static readonly Layer[] Layers =
        {
            new("FarGround", 0.12f, 0.08f, 190f, new(10f, 70f), default, default, new Prop[]
            {
                new("FarArch", 0.00f, 1.01f, 6f, 10, once: true),
                new("FarCity", 0.00f, 1.01f, 6f, 10, once: true),
                new("FarStacks", 0.00f, 1.01f, 5f, 14),
                new("FarCliff", 0.00f, 1.01f, 5f, 14),
                new("FarTower", 0.00f, 0.80f, 2f, 8),
                new("FarWreck", 0.40f, 1.01f, 3f, 14),
            }),
            new("MidGround", 0.28f, 0.16f, 250f, new(50f, 170f), new(90f, 330f), new(260f, 620f), new Prop[]
            {
                new("MidArch", 0.00f, 0.40f, 3f, 10),
                new("MidColumns", 0.00f, 0.50f, 3f, 12),
                new("MidPier", 0.10f, 0.80f, 3f, 14, once: true),
                new("MidGalleon", 0.35f, 1.01f, 4f, 26, once: true, lit: true),
                new("MidWreck", 0.40f, 1.01f, 3f, 16),
                new("MidRockA", 0.00f, 1.01f, 3f, 14),
                new("MidRockB", 0.00f, 1.01f, 3f, 14),
                Flora("MidKelpA", 0, 2f, 4f),
                Flora("MidKelpB", 0, 3f, 3f),
                Flora("MidGrassA", 1, 3f, 3f),
                Flora("MidGrassB", 1, 3f, 2f),
                Flora("MidFanA", 2, 2f, 1f),
                Flora("MidFanB", 2, 3f, 1f),
                Flora("MidCoralA", 3, 2f, 0f),
                Flora("MidSponge", 3, 3f, 0f),
                Flora("MidCoralB", 3, 3f, 0f),
                Flora("MidCoralC", 3, 3f, 0f),
                Accent("MidCrystal", 4f, 8),
                Accent("MidLantern", 3f, 7, 4f),
                Accent("MidTubes", 3f, 7),
            }),
            new("NearGround", 0.50f, 0.26f, 330f, new(90f, 260f), new(110f, 420f), new(420f, 980f), new Prop[]
            {
                new("NearRockA", 0.00f, 1.01f, 4f, 34),
                new("NearRockB", 0.00f, 1.01f, 4f, 20),
                new("NearPosts", 0.10f, 0.65f, 2f, 14),
                new("NearRibs", 0.35f, 1.01f, 2.5f, 14),
                new("NearAnchor", 0.20f, 1.01f, 2f, 26),
                Flora("NearKelpA", 0, 2f, 5f),
                Flora("NearKelpB", 0, 3f, 4f),
                Flora("NearGrassA", 1, 3f, 4f),
                Flora("NearGrassB", 1, 3f, 3f),
                Flora("NearFanA", 2, 2f, 1f),
                Flora("NearFanB", 2, 3f, 1f),
                Flora("NearCoralA", 3, 2f, 0f),
                Flora("NearSponge", 3, 3f, 0f),
                Flora("NearCoralB", 3, 3f, 0f),
                Flora("NearCoralC", 3, 3f, 0f),
                Accent("NearCrystal", 4f, 10),
                Accent("NearLantern", 3f, 8, 5f),
                Accent("NearTubes", 3f, 9),
            }),
            // Своего дна у города нет: подножия прячет полоса дальнего дна, по высоте он едет вместе с ней
            new(null, 0.07f, 0f, 0f, new(20f, 120f), default, default, new Prop[]
            {
                new("DeepCity", 0.00f, 1.01f, 4f, 40),
                new("DeepBridge", 0.00f, 1.01f, 3f, 40),
                new("DeepSpires", 0.00f, 1.01f, 4f, 40),
            }),
        };

        private const string Folder = "SoADev/Common/Backgrounds/SunkenPort/";
        private const string SeaFolder = Folder + "Sea/";
        private static readonly HashSet<string> SharedWithMenu = new() { "HazeEdge", "Halo", "HaloWide" };
        private const int Pixel = 2;                    // мировых px в арт-пикселе
        private const int Padding = 8;                  // запас цели за краем кадра, арт-пиксели
        private const int SwayRows = 3;                 // водоросли гнутся полосами такой высоты
        private const float SwaySpeed = 0.7f;
        private const float SeaShare = 0.74f;           // такую долю ширины зоны занимает море, дальше берег
        private const int EdgeSlackTiles = 60;          // за край мира и чуть ниже зоны картина ещё есть
        // Ближе DiveDepthPx к поверхности и над водой слои едут вместе с миром — иначе дно порта
        // поднялось бы к самому зеркалу. Переход растянут на DiveBlendPx: при нырке не дёргает
        private const float DiveDepthPx = 260f, DiveBlendPx = 240f;
        private const int NoRepeat = 2;                 // столько соседей подряд не повторяются
        private const float LeaveDepth = 0.12f;         // во II зоне порт гаснет за такую долю её глубины

        // Вода за портом: у поверхности светлая, в толще самая синяя, к горизонту снова светлеет — там город.
        // Ровные тона, граница каждого волнистая (HazeEdge)
        private static readonly Color[] WaterTones =
        {
            new(70, 172, 236), new(54, 152, 228), new(42, 134, 218), new(33, 117, 207), new(27, 103, 196), new(25, 97, 190),
            new(28, 108, 198), new(34, 122, 206), new(43, 139, 214), new(54, 157, 220), new(67, 176, 226), new(82, 194, 231),
        };
        // Каждый следующий тон начинается на такой доле глубины зоны или за столько арт-пикселей до горизонта
        private static readonly float[] ToneDepth = { 0.05f, 0.11f, 0.18f, 0.27f, 0.38f, 9f, 9f, 9f, 9f, 9f, 9f };
        private static readonly int[] ToneAboveHorizon = { 372, 346, 320, 294, 268, 226, 186, 150, 116, 82, 50 };
        private const int ToneShift = 131;              // волны соседних границ не идут след в след
        private const int HorizonLine = 34;             // горизонт — на столько ниже верха полосы дальнего дна

        // Ночью порт не гаснет до черноты: сквозь воду доходит луна
        private static readonly Color MoonLight = new(44, 58, 104);

        // Дымка перед каждым слоем и у его подножия: цвет воды за ним, вдали гуще
        private static readonly Color FarMist = new(92, 200, 234), MidMist = new(48, 150, 212), NearMist = new(22, 88, 158);
        private const float FarMistAlpha = 0.62f, MidMistAlpha = 0.50f, NearMistAlpha = 0.42f;

        // Ореол солнца за городом: стоит в слое города через каждые SunStep арт-пикселей
        private const float SunStep = 900f, SunLift = 96f;
        private static readonly Color SunColor = new(64, 118, 122, 0);     // сложением: альфа 0

        // Столбы света между слоями: медленно плывут и дышат, у каждого свой ритм. Наклон — как у лучей TideUnderwater.fx
        private const int RayKinds = 3, RaysBehind = 5, RaysBetween = 4;
        private const float RayDrift = 2.2f, RayBreath = 0.31f, RayLift = 372f;
        private static readonly Color RayColor = new(70, 108, 114, 0);

        // Блики на песке: кадры листа сменяются плавно
        private const int CausticFrames = 8;
        private const float CausticSpeed = 3.2f;
        private static readonly Color CausticColor = new(58, 104, 94, 0);

        private const float ClearWater = 0.26f;         // непрозрачность передней воды, пока порт виден целиком (ванильная 0.6)

        // Свет акцентов: свой, от часа и глубины не зависит; медленно дышит, каждый в своём ритме
        private const float GlowLight = 0.92f, GlowBreath = 0.08f, GlowSpeed = 0.9f;
        private static readonly Color AccentHalo = new(10, 112, 138, 0);   // сложением: альфа 0
        private static readonly Color LitHalo = new(20, 50, 60, 0);

        private static Asset<Texture2D>[] _grounds, _groundGlows;
        private static Asset<Texture2D>[][] _props, _propGlows;   // светящееся есть не у каждой картинки
        private static Asset<Texture2D> _edge, _halo, _haloWide, _sun, _ray, _mist;
        private static Asset<Texture2D>[] _caustics;    // по слоям, есть не у каждого
        private static int[][] _groundTop;              // верх дна по столбцам полосы
        private static List<Placed>[] _placed;
        private static (int, int, int) _placedFor;

        private static RenderTarget2D _target;
        private static Vector2 _origin;                 // мировые px левого верхнего угла цели
        private static bool _drawn, _broken;

        private static readonly List<(Rectangle Area, Color Color)> _cells = new();
        private static readonly List<(Rectangle Area, Color Color)> _shine = new();
        private static Rectangle _zone;                 // клетки, где порт виден, в тайлах

        // Готова ли картина в этом кадре; без неё OceanBackdrop рисует одну ровную толщу
        internal static bool Ready => _drawn;

        // Клетки, в которых порт виден и без света мира. Чудовище рисуется под чёрными клетками —
        // пока оно рядом, вода без света чернеет как обычно
        internal static Rectangle DarkArea => _drawn && !DeepBeast.WantsWindows ? _zone : Rectangle.Empty;
        internal static float Strength { get; private set; }

        // Непрозрачность воды, нарисованной поверх кадра
        internal static float FrontOpacity
            => MathHelper.Lerp(LiquidRenderer.DEFAULT_OPACITY[LiquidID.Water], ClearWater, _drawn ? Strength * OceanBackdrop.Presence : 0f);

        public override void Load()
        {
            if (Main.dedServ)
                return;

            _grounds = new Asset<Texture2D>[Layers.Length];
            _props = new Asset<Texture2D>[Layers.Length][];
            _groundGlows = new Asset<Texture2D>[Layers.Length];
            _propGlows = new Asset<Texture2D>[Layers.Length][];
            _caustics = new Asset<Texture2D>[Layers.Length];
            for (int i = 0; i < Layers.Length; i++)
            {
                _props[i] = Array.ConvertAll(Layers[i].Props, p => ModContent.Request<Texture2D>(PathOf(p.Texture)));
                if (Layers[i].Ground is { } ground)
                {
                    _grounds[i] = ModContent.Request<Texture2D>(PathOf(ground));
                    _groundGlows[i] = RequestIfDrawn(ground + "_Glow");
                    _caustics[i] = RequestIfDrawn(ground + "_Light");
                }
                _propGlows[i] = Array.ConvertAll(Layers[i].Props, p => RequestIfDrawn(p.Texture + "_Glow"));
            }
            _edge = ModContent.Request<Texture2D>(PathOf("HazeEdge"));
            _halo = ModContent.Request<Texture2D>(PathOf("Halo"));
            _haloWide = ModContent.Request<Texture2D>(PathOf("HaloWide"));
            _sun = ModContent.Request<Texture2D>(PathOf("SunGlow"));
            _ray = ModContent.Request<Texture2D>(PathOf("Ray"));
            _mist = ModContent.Request<Texture2D>(PathOf("Mist"));
            LoadLife();
            On_Main.CheckMonoliths += RenderBeforeFrame;
            On_Main.DrawWaters += ClearFrontWater;
        }

        private static string PathOf(string name) => (SharedWithMenu.Contains(name) ? Folder : SeaFolder) + name;

        // Светящаяся часть и лист бликов есть не у каждой картинки
        private static Asset<Texture2D> RequestIfDrawn(string name)
            => ModContent.RequestIfExists(SeaFolder + name, out Asset<Texture2D> found) ? found : null;

        // Подмена вокруг DrawWaters, а не на самой воде: DrawNormalLiquids вшит в вызывающий код (см. SwampWater)
        private static void ClearFrontWater(On_Main.orig_DrawWaters orig, Main self, bool isBackground)
        {
            float vanilla = LiquidRenderer.DEFAULT_OPACITY[LiquidID.Water], clear = FrontOpacity;
            if (isBackground || clear >= vanilla)
            {
                orig(self, isBackground);
                return;
            }
            LiquidRenderer.DEFAULT_OPACITY[LiquidID.Water] = clear;
            try
            {
                orig(self, isBackground);
            }
            finally
            {
                LiquidRenderer.DEFAULT_OPACITY[LiquidID.Water] = vanilla;
            }
        }

        public override void Unload()
        {
            RenderTarget2D target = _target;
            _target = null;
            _grounds = null;
            _props = null;
            _groundGlows = null;
            _propGlows = null;
            _edge = _halo = _haloWide = _sun = _ray = _mist = null;
            _caustics = null;
            UnloadLife();
            _groundTop = null;
            _placed = null;
            if (target != null)
                Main.QueueMainThreadAction(target.Dispose);
        }

        public override void OnWorldUnload()
        {
            _placed = null;
            _drawn = false;
        }

        #region Картина

        private static float MeasureStrength()
        {
            // Не от TideAtmosphere.IsActive: она гаснет со смертью игрока и у берега, и порт пропадал бы
            // за кадр. Край картины — клетки зоны, а вход и выход ведёт OceanBackdrop своим presence
            if (!Main.BackgroundEnabled || !NobodysShoreWorldData.HasBounds)
                return 0f;
            float left = 1f - Math.Clamp((TideAtmosphere.DepthLevel - 1f) / LeaveDepth, 0f, 1f);
            return left * (1f - DeepBeast.Dread);
        }

        private static void RenderBeforeFrame(On_Main.orig_CheckMonoliths orig)
        {
            orig();
            _drawn = false;
            _cells.Clear();
            _shine.Clear();
            if (_broken || Main.gameMenu)
                return;
            Strength = MeasureStrength();
            if (Strength <= 0.004f || !Loaded())
                return;

            int edge = NobodysShoreWorldData.EdgeX, dir = NobodysShoreWorldData.InlandDir;
            int a = edge - dir * EdgeSlackTiles, b = edge + dir * NobodysShoreWorldData.ZoneWidth[0];
            int top = NobodysShoreWorldData.WaterTopY - 2;
            _zone = new Rectangle(Math.Min(a, b), top, Math.Abs(b - a) + 1, NobodysShoreWorldData.ZoneBottomY[0] - top + 1);
            var view = new Rectangle((int)(Main.screenPosition.X / 16f), (int)(Main.screenPosition.Y / 16f), Main.screenWidth / 16 + 2, Main.screenHeight / 16 + 2);
            if (!_zone.Intersects(view))
                return;

            GraphicsDevice device = Main.graphics.GraphicsDevice;
            RenderTargetBinding[] previous = device.GetRenderTargets();
            try
            {
                int width = Main.screenWidth / Pixel + Padding * 2 + 2;
                int height = Main.screenHeight / Pixel + Padding * 2 + 2;
                if (_target == null || _target.IsDisposed || _target.Width != width || _target.Height != height)
                {
                    _target?.Dispose();
                    _target = new RenderTarget2D(device, width, height, false, SurfaceFormat.Color, DepthFormat.None, 0,
                        RenderTargetUsage.PreserveContents);
                }

                // Цель стоит на сетке арт-пикселей мира — рисунок не дрожит при движении камеры
                Vector2 corner = Main.screenPosition - new Vector2(Padding * Pixel);
                _origin = new Vector2(MathF.Floor(corner.X / Pixel) * Pixel, MathF.Floor(corner.Y / Pixel) * Pixel);
                device.SetRenderTarget(_target);
                device.Clear(Color.Transparent);

                SpriteBatch sb = Main.spriteBatch;
                sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone);
                try
                {
                    DrawPort(sb, width, height);
                }
                finally
                {
                    sb.End();
                }
                _drawn = true;
            }
            catch (Exception exception)
            {
                // Сломалось — остаётся прежняя ровная толща, в лог один раз
                _broken = true;
                ModContent.GetInstance<SunkenPortBackdrop>().Mod.Logger.Warn("Sunken port backdrop failed: " + exception);
            }
            finally
            {
                if (previous.Length > 0)
                    device.SetRenderTargets(previous);
                else
                    device.SetRenderTarget(null);
            }
        }

        private static bool Loaded()
        {
            if (_grounds == null || !_edge.IsLoaded || !_halo.IsLoaded || !_haloWide.IsLoaded || !_sun.IsLoaded || !_ray.IsLoaded
                || !_mist.IsLoaded || !LifeLoaded())
                return false;
            for (int i = 0; i < Layers.Length; i++)
            {
                if (_grounds[i] is { IsLoaded: false } || _groundGlows[i] is { IsLoaded: false } || _caustics[i] is { IsLoaded: false } || Array.Exists(_props[i], p => !p.IsLoaded)
                    || Array.Exists(_propGlows[i], p => p is { IsLoaded: false }))
                    return false;
            }
            _groundTop ??= Array.ConvertAll(_grounds, g => g == null ? null : MeasureTop(g.Value));
            var bounds = (NobodysShoreWorldData.EdgeX, NobodysShoreWorldData.WaterTopY, NobodysShoreWorldData.ZoneWidth[0]);
            if (_placed == null || _placedFor != bounds)
            {
                _placedFor = bounds;
                _placed = new List<Placed>[Layers.Length];
                for (int i = 0; i < Layers.Length; i++)
                    _placed[i] = PlaceLayer(i);
            }
            return true;
        }

        private static int[] MeasureTop(Texture2D texture)
        {
            var data = new Color[texture.Width * texture.Height];
            texture.GetData(data);
            var top = new int[texture.Width];
            for (int x = 0; x < texture.Width; x++)
            {
                // Трава и кочки тонкие: дно — там, где сплошь до низа картинки
                int y = texture.Height;
                while (y > 0 && data[(y - 1) * texture.Width + x].A > 0)
                    y--;
                top[x] = y;
            }
            return top;
        }

        // Длина слоя, которую камера видит от края мира до берега, арт-пиксели
        private static float LayerLength(int index)
            => NobodysShoreWorldData.ZoneWidth[0] * SeaShare * 16f * Layers[index].Closeness / Pixel;

        // Дробь 0..1 от номера и границ биома — у всех игроков мира порт один и тот же, по сети ничего не шлём
        private static float Roll(int layer, int slot, int salt)
        {
            int seed = NobodysShoreWorldData.EdgeX * 31 + NobodysShoreWorldData.ZoneWidth[0] * 7 + layer * 1009;
            return (float)(Math.Abs(Math.Sin((slot * 127.1 + salt * 311.7 + seed * 0.0137) % 6283.0) * 43758.5453) % 1.0);
        }

        private const int FloraSpecies = 4;          // водоросли, трава, веера, кораллы
        private const int SameInGroup = 2, TallBush = 100;   // высокая — одна на группу, иначе встают частоколом
        private const float Slack = 1400f;   // слой продолжается за край мира и за берег, арт-пиксели

        private static List<Placed> PlaceLayer(int index)
        {
            var placed = new List<Placed>();
            PlaceBuilds(index, placed);
            PlaceFlora(index, placed);
            PlaceAccents(index, placed);
            return placed;
        }

        // Постройки от открытого моря к берегу
        private static void PlaceBuilds(int index, List<Placed> placed)
        {
            Layer layer = Layers[index];
            var once = new HashSet<int>();
            var recent = new Queue<int>();
            float length = LayerLength(index);

            float x = -Slack;
            for (int slot = 0; x < length + Slack; slot++)
            {
                float share = Math.Clamp(x / length, 0f, 1f);
                // Единственное в слое — только в той части, куда доплывает камера
                bool Fits(int p) => layer.Props[p].Kind == Kind.Build && !recent.Contains(p) && share >= layer.Props[p].From
                    && share <= layer.Props[p].To && !(layer.Props[p].Once && (x < 0f || once.Contains(p)));

                // Ориентиры слоя (арка, город, пирс, галеон) идут раньше прочего: они есть в каждом мире
                bool landmark = false;
                for (int p = 0; p < layer.Props.Length; p++)
                    landmark |= layer.Props[p].Once && Fits(p);
                int pick = Pick(layer, Roll(index, slot, 1), p => Fits(p) && layer.Props[p].Once == landmark);
                if (pick >= 0)
                {
                    placed.Add(new Placed { Prop = pick, X = x, Flip = !landmark && Roll(index, slot, 2) < 0.5f, Phase = Roll(index, slot, 3) * MathF.Tau });
                    if (landmark)
                        once.Add(pick);
                    recent.Enqueue(pick);
                    x += _props[index][pick].Value.Width;
                }
                // Не из чего выбрать или сосед уже далеко — снова можно повторить
                if (recent.Count > (pick >= 0 ? NoRepeat : 0))
                    recent.Dequeue();
                x += MathHelper.Lerp(layer.Gap.X, layer.Gap.Y, Roll(index, slot, 4));
            }
        }

        // Водоросли: группа из 3–7 кустов двух видов, один из них главный; высокие позади
        private static void PlaceFlora(int index, List<Placed> placed)
        {
            Layer layer = Layers[index];
            if (layer.FloraGap == default)
                return;
            float length = LayerLength(index), x = -Slack;
            int before = -1;
            for (int group = 0; x < length + Slack; group++)
            {
                bool Grows(int p, int species) => layer.Props[p].Kind == Kind.Flora && layer.Props[p].Species == species;
                // Соседние группы разные: один и тот же куст подряд сразу бросается в глаза
                int main = (int)(Roll(index, group, 11) * FloraSpecies);
                if (main == before)
                    main = (main + 1) % FloraSpecies;
                before = main;
                int second = (main + 1 + (int)(Roll(index, group, 19) * (FloraSpecies - 1))) % FloraSpecies;
                int count = 3 + (int)(Roll(index, group, 12) * 5f);
                var bushes = new List<Placed>();
                for (int i = 0; i < count; i++)
                {
                    int slot = group * 8 + i;
                    int species = Roll(index, slot, 13) < 0.65f ? main : second;
                    int prop = Pick(layer, Roll(index, slot, 14), p => Grows(p, species)
                        && bushes.FindAll(b => b.Prop == p).Count < (_props[index][p].Value.Height > TallBush ? 1 : SameInGroup));
                    if (prop < 0)
                        continue;
                    bushes.Add(new Placed { Prop = prop, X = x, Flip = Roll(index, slot, 15) < 0.5f, Phase = Roll(index, slot, 16) * MathF.Tau });
                    x += _props[index][prop].Value.Width * MathHelper.Lerp(0.45f, 0.90f, Roll(index, slot, 17));
                }
                bushes.RemoveAll(b => Hides(index, placed, b));
                bushes.Sort((a, b) => _props[index][b.Prop].Value.Height.CompareTo(_props[index][a.Prop].Value.Height));
                placed.AddRange(bushes);
                // Возведённый в степень жребий: чаще группы близко, изредка — большая пустота
                x += MathHelper.Lerp(layer.FloraGap.X, layer.FloraGap.Y, MathF.Pow(Roll(index, group, 18), 1.6f));
            }
        }

        // Главный предмет слоя ничто в том же слое не заслоняет
        private static bool Hides(int index, List<Placed> placed, Placed bush)
        {
            float right = bush.X + _props[index][bush.Prop].Value.Width;
            return placed.Exists(p => Layers[index].Props[p.Prop].Lit && bush.X < p.X + _props[index][p.Prop].Value.Width && right > p.X);
        }

        private static void PlaceAccents(int index, List<Placed> placed)
        {
            Layer layer = Layers[index];
            if (layer.AccentGap == default)
                return;
            float length = LayerLength(index), x = -Slack;
            int last = -1;
            for (int slot = 0; x < length + Slack; slot++)
            {
                x += MathHelper.Lerp(layer.AccentGap.X, layer.AccentGap.Y, Roll(index, slot, 21));
                int neighbour = last;
                last = Pick(layer, Roll(index, slot, 22), p => layer.Props[p].Kind == Kind.Accent && p != neighbour);
                var accent = new Placed { Prop = last, X = x, Flip = Roll(index, slot, 23) < 0.5f, Phase = Roll(index, slot, 24) * MathF.Tau };
                if (!Hides(index, placed, accent))
                    placed.Add(accent);
            }
        }

        // Жребий по весам среди подходящих; -1 — подходящих нет
        private static int Pick(Layer layer, float roll, Func<int, bool> fits)
        {
            float total = 0f;
            for (int p = 0; p < layer.Props.Length; p++)
                total += fits(p) ? layer.Props[p].Weight : 0f;
            float left = roll * total;
            for (int p = 0; p < layer.Props.Length; p++)
            {
                if (!fits(p))
                    continue;
                left -= layer.Props[p].Weight;
                if (left < 0f)
                    return p;
            }
            return -1;
        }

        // Дневной свет в порту: ночью не темнее луны
        private static Color PortLight()
        {
            Color sky = Main.ColorOfTheSkies;
            return new Color(Math.Max(sky.R, MoonLight.R), Math.Max(sky.G, MoonLight.G), Math.Max(sky.B, MoonLight.B));
        }

        // Где стоят слои в этом кадре, арт-пиксели цели
        private readonly struct Stage
        {
            public readonly int Width, Height;
            public readonly Color Sky;
            private readonly Vector2 _camera;
            private readonly float _eyeY, _bottomY, _edgeX;

            public Stage(int width, int height)
            {
                Width = width;
                Height = height;
                Sky = PortLight();
                _camera = Main.screenPosition + new Vector2(Main.screenWidth, Main.screenHeight) / 2f;
                _bottomY = NobodysShoreWorldData.ZoneBottomY[0] * 16f;
                _edgeX = NobodysShoreWorldData.EdgeX * 16f;
                float diveY = NobodysShoreWorldData.WaterTopY * 16f + DiveDepthPx, dive = _camera.Y - diveY;
                _eyeY = diveY + (dive + MathF.Sqrt(dive * dive + DiveBlendPx * DiveBlendPx)) / 2f;
            }

            // Точка слоя, что стоит у края мира
            public int ZeroX(float closeness) => (int)MathF.Floor((_camera.X + (_edgeX - _camera.X) * closeness - _origin.X) / Pixel);

            // Верх картинки дна слоя
            public int GroundTop(int layer)
                => (int)MathF.Floor((_eyeY + Layers[layer].BottomPx + (_bottomY - _eyeY) * Layers[layer].ClosenessY - _origin.Y) / Pixel) - _grounds[layer].Value.Height;
        }

        private static void DrawPort(SpriteBatch sb, int width, int height)
        {
            var stage = new Stage(width, height);
            int horizon = stage.GroundTop(Far) + HorizonLine;
            DrawWater(sb, stage.ZeroX(Layers[Far].Closeness), horizon, stage);
            DrawSun(sb, horizon, stage);

            foreach (int i in DrawOrder)
            {
                int zeroX = stage.ZeroX(Layers[i].Closeness);
                int groundTop = stage.GroundTop(i == Deep ? Far : i);
                foreach (Placed placed in _placed[i])
                    DrawPlaced(sb, i, placed, zeroX, groundTop, stage);
                if (i != Deep)
                    DrawSeabed(sb, i, zeroX, groundTop, stage);
                DrawBetween(sb, i, zeroX, groundTop, horizon, stage);
            }
        }

        private static void DrawPlaced(SpriteBatch sb, int layer, Placed placed, int zeroX, int groundTop, in Stage stage)
        {
            Prop prop = Layers[layer].Props[placed.Prop];
            Texture2D texture = _props[layer][placed.Prop].Value;
            int left = zeroX + (int)(NobodysShoreWorldData.InlandDir > 0 ? placed.X : -placed.X - texture.Width);
            if (left > stage.Width || left + texture.Width < 0)
                return;
            // Дно под постройкой неровное: стоит на самом низком месте, так она нигде не висит
            int low = 0;
            for (int x = 0; layer != Deep && x < texture.Width; x += 4)
                low = Math.Max(low, GroundTop(layer, left + x - zeroX, _grounds[layer].Value.Width));
            int bottom = groundTop + low + prop.Sink, top = bottom - texture.Height;
            if (bottom < 0 || top > stage.Height)
                return;

            float light = GlowLight + GlowBreath * MathF.Sin(Main.GlobalTimeWrappedHourly * GlowSpeed + placed.Phase);
            if (prop.Lit)
                DrawHalo(sb, _haloWide.Value, left + texture.Width / 2, top + texture.Height / 2, LitHalo, light);
            DrawProp(sb, texture, left, top, placed, prop.Sway, stage.Sky, stage.Height);
            if (_propGlows[layer][placed.Prop] is not { } glow)
                return;
            DrawProp(sb, glow.Value, left, top, placed, prop.Sway, Color.White * light, stage.Height);
            if (prop.Kind == Kind.Accent)
                DrawHalo(sb, _halo.Value, left + texture.Width / 2, top + texture.Height * 2 / 5, AccentHalo, light);
        }

        private static void DrawSeabed(SpriteBatch sb, int layer, int zeroX, int groundTop, in Stage stage)
        {
            if (groundTop >= stage.Height)
                return;
            DrawGround(sb, _grounds[layer].Value, zeroX, groundTop, stage.Width, stage.Height, stage.Sky, true);
            if (_caustics[layer] is { } caustics)
                DrawCaustics(sb, caustics.Value, zeroX, groundTop, stage);
            if (_groundGlows[layer] is { } glow)
                DrawGround(sb, glow.Value, zeroX, groundTop, stage.Width, stage.Height, Color.White * GlowLight, false);
        }

        // Воздух между слоями: дымка у подножия, столбы света и те, кто здесь плавает
        private static void DrawBetween(SpriteBatch sb, int layer, int zeroX, int groundTop, int horizon, in Stage stage)
        {
            switch (layer)
            {
                case Deep:
                    DrawFog(sb, zeroX, horizon + 6, FarMist, FarMistAlpha, stage);
                    DrawRays(sb, RaysBehind, Layers[Deep].Closeness, horizon, 0.95f, stage);
                    break;
                case Far:
                    DrawShoals(sb, horizon, stage);
                    DrawFog(sb, zeroX, stage.GroundTop(Mid) + 26, MidMist, MidMistAlpha, stage);
                    DrawRays(sb, RaysBetween, Layers[Far].Closeness, horizon + 24, 0.62f, stage);
                    break;
                case Mid:
                    DrawBubbles(sb, zeroX, groundTop, stage);
                    DrawJellies(sb, horizon, stage);
                    DrawFog(sb, zeroX, stage.GroundTop(Near) + 34, NearMist, NearMistAlpha, stage);
                    break;
            }
        }

        // Полоса дымки: внизу плотная, кверху сходит на нет; foot — её нижний край
        private static void DrawFog(SpriteBatch sb, int zeroX, int foot, Color color, float alpha, in Stage stage)
        {
            Texture2D mist = _mist.Value;
            int top = foot - mist.Height;
            if (top >= stage.Height)
                return;
            Color tint = color.MultiplyRGB(stage.Sky) * alpha;
            for (int x = (int)PositiveMod(zeroX, mist.Width) - mist.Width; x < stage.Width; x += mist.Width)
                sb.Draw(mist, new Vector2(x, top), tint);
            if (foot < stage.Height)
                sb.Draw(TextureAssets.MagicPixel.Value, new Rectangle(0, foot, stage.Width, stage.Height - foot), new Rectangle(0, 0, 1, 1), tint);
        }

        private static void DrawSun(SpriteBatch sb, int horizon, in Stage stage)
        {
            Texture2D sun = _sun.Value;
            Color color = SunColor.MultiplyRGB(stage.Sky);
            color.A = 0;
            float first = PositiveMod(stage.ZeroX(Layers[Deep].Closeness) + SunStep * 0.37f, SunStep) - SunStep;
            for (float x = first; x < stage.Width + sun.Width / 2; x += SunStep)
                sb.Draw(sun, new Vector2((int)x - sun.Width / 2, (int)(horizon - SunLift) - sun.Height / 2), color);
        }

        private static void DrawRays(SpriteBatch sb, int count, float closeness, int horizon, float strength, in Stage stage)
        {
            Texture2D ray = _ray.Value;
            int kindWidth = ray.Width / RayKinds;
            float time = Main.GlobalTimeWrappedHourly, span = stage.Width + kindWidth * 2f;
            for (int i = 0; i < count; i++)
            {
                float seed = Hash(i * 7 + (int)(closeness * 1000f));
                float breath = 0.5f + 0.5f * MathF.Sin(time * RayBreath * (0.7f + seed) + seed * MathF.Tau * 3f);
                float x = PositiveMod(stage.ZeroX(closeness) + (i + 0.6f * seed) * span / count + time * RayDrift * (seed - 0.4f), span) - kindWidth;
                Color color = RayColor.MultiplyRGB(stage.Sky) * (strength * (0.25f + 0.75f * breath));
                color.A = 0;
                sb.Draw(ray, new Vector2((int)x, (int)(horizon - RayLift)), new Rectangle((i + (int)(seed * 9f)) % RayKinds * kindWidth, 0, kindWidth, ray.Height), color);
            }
        }

        // Лист бликов повторяет очертание своего дна и лежит с ним верх в верх
        private static void DrawCaustics(SpriteBatch sb, Texture2D sheet, int zeroX, int groundTop, in Stage stage)
        {
            int rows = sheet.Height / CausticFrames;
            float clock = Main.GlobalTimeWrappedHourly * CausticSpeed, blend = clock - MathF.Floor(clock);
            Color color = CausticColor.MultiplyRGB(stage.Sky);
            color.A = 0;
            for (int step = 0; step < 2; step++)
            {
                var frame = new Rectangle(0, (int)PositiveMod(MathF.Floor(clock) + step, CausticFrames) * rows, sheet.Width, rows);
                for (int x = (int)PositiveMod(zeroX, sheet.Width) - sheet.Width; x < stage.Width; x += sheet.Width)
                    sb.Draw(sheet, new Vector2(x, groundTop), frame, color * (step == 0 ? 1f - blend : blend));
            }
        }

        // Края картинок дна сходятся, поэтому плитки кладутся подряд, без отражения
        private static int GroundTop(int index, int x, int width) => _groundTop[index][(int)PositiveMod(x, width)];

        // Водоросли гнутся течением — рисуются полосами со сдвигом, остальное одним куском
        private static void DrawProp(SpriteBatch sb, Texture2D texture, int x, int y, Placed placed, float sway, Color color, int height)
        {
            SpriteEffects flip = placed.Flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
            if (sway <= 0f)
            {
                sb.Draw(texture, new Vector2(x, y), null, color, 0f, Vector2.Zero, 1f, flip, 0f);
                return;
            }
            float time = Main.GlobalTimeWrappedHourly * SwaySpeed;
            for (int row = 0; row < texture.Height; row += SwayRows)
            {
                int rows = Math.Min(SwayRows, texture.Height - row);
                if (y + row + rows < 0 || y + row > height)
                    continue;
                float up = 1f - row / (float)texture.Height;
                int shift = (int)MathF.Round(sway * up * MathF.Sin(time + placed.Phase - up * 2.2f));
                sb.Draw(texture, new Vector2(x + shift, y + row), new Rectangle(0, row, texture.Width, rows), color, 0f, Vector2.Zero, 1f, flip, 0f);
            }
        }

        private static void DrawHalo(SpriteBatch sb, Texture2D halo, int x, int y, Color color, float light)
            => sb.Draw(halo, new Vector2(x - halo.Width / 2, y - halo.Height / 2), color * light);

        private static void DrawGround(SpriteBatch sb, Texture2D ground, int zeroX, int top, int width, int height, Color color, bool solid)
        {
            for (int x = (int)PositiveMod(zeroX, ground.Width) - ground.Width; x < width; x += ground.Width)
            {
                sb.Draw(ground, new Vector2(x, top), color);
                // Ниже картинки дно продолжает её последняя строка
                int below = top + ground.Height;
                if (solid && below < height)
                    sb.Draw(ground, new Rectangle(x, below, ground.Width, height - below), new Rectangle(0, ground.Height - 1, ground.Width, 1), color);
            }
        }

        // Ровные тона сверху вниз; каждую границу прикрывает волнистая кромка верхнего тона
        private static void DrawWater(SpriteBatch sb, int zeroX, int horizon, in Stage stage)
        {
            Texture2D white = TextureAssets.MagicPixel.Value, edge = _edge.Value;
            var one = new Rectangle(0, 0, 1, 1);
            float surface = NobodysShoreWorldData.WaterTopY * 16f, depth = NobodysShoreWorldData.ZoneBottomY[0] * 16f - surface;
            int from = int.MinValue;
            for (int i = 0; i < WaterTones.Length; i++)
            {
                int to = stage.Height;
                if (i < ToneDepth.Length)
                    to = Math.Max((int)Math.Min((surface + depth * ToneDepth[i] - _origin.Y) / Pixel, horizon - ToneAboveHorizon[i]), from == int.MinValue ? from : from + edge.Height);
                int top = Math.Max(from, 0);
                if (to > top)
                    sb.Draw(white, new Rectangle(0, top, stage.Width, Math.Min(to, stage.Height) - top), one, WaterTones[i].MultiplyRGB(stage.Sky));
                if (i > 0 && from > -edge.Height && from < stage.Height)
                {
                    Color above = WaterTones[i - 1].MultiplyRGB(stage.Sky);
                    for (int x = (int)PositiveMod(zeroX + i * ToneShift, edge.Width) - edge.Width; x < stage.Width; x += edge.Width)
                        sb.Draw(edge, new Vector2(x, from), above);
                }
                from = to;
            }
        }

        #endregion

        #region В кадр

        // Полоса клеток с водой (px мира): порт ляжет на неё поверх ровной толщи
        internal static void Add(int tileX, int tileY, int columns, int waterPx, float presence)
        {
            int left = Math.Max(tileX, _zone.Left), right = Math.Min(tileX + columns, _zone.Right);
            if (right <= left || tileY < _zone.Top || tileY >= _zone.Bottom)
                return;
            waterPx = waterPx / Pixel * Pixel;
            if (waterPx > 0)
                _cells.Add((new Rectangle(left * 16, tileY * 16 + 16 - waterPx, (right - left) * 16, waterPx), Color.White * (Strength * presence)));
        }

        // Гребень волны (TideSwellView): кусок выше клеток с водой, px мира
        internal static void AddCrest(Rectangle area, float presence)
        {
            if (area.X >= _zone.Left * 16 && area.Right <= _zone.Right * 16)
                _cells.Add((area, Color.White * (Strength * presence)));
        }

        // Блок у воды: сквозь прозрачную кромку его спрайта видно то же, что в соседней воде, —
        // порт под водой, нарисованной сверху с непрозрачностью waterAlpha и светом waterLight
        internal static void AddRim(int tileX, int tileY, Vector3 waterLight, float waterAlpha, float presence)
        {
            if (!_zone.Contains(tileX, tileY))
                return;
            var area = new Rectangle(tileX * 16, tileY * 16, 16, 16);
            float amount = Strength * presence;
            _cells.Add((area, new Color(new Vector3((1f - waterAlpha) * amount)) { A = (byte)(255 * amount) }));
            _shine.Add((area, new Color(waterLight * amount) { A = 0 }));
        }

        internal static void Draw(SpriteBatch sb)
        {
            foreach ((Rectangle area, Color color) in _cells)
                DrawArea(sb, area, color);
            Texture2D white = TextureAssets.MagicPixel.Value;
            foreach ((Rectangle area, Color color) in _shine)
                sb.Draw(white, OnScreen(area), new Rectangle(0, 0, 1, 1), color);
        }

        // После стен и чёрных клеток: вода без света, за которой нет стены
        internal static void DrawDark(SpriteBatch sb)
        {
            if (DarkArea.IsEmpty)
                return;
            foreach ((Rectangle area, Color color) in _cells)
            {
                if (area.Height < 16)
                    continue;
                int y = area.Y / 16, start = -1, end = area.Right / 16;
                for (int x = area.X / 16; x <= end; x++)
                {
                    bool dark = x < end && Main.tile[x, y].WallType == WallID.None && Main.tile[x, y].LiquidAmount == 255
                        && Lighting.Brightness(x, y) < DarkLight;
                    if (dark && start < 0)
                        start = x;
                    else if (!dark && start >= 0)
                    {
                        DrawArea(sb, new Rectangle(start * 16, y * 16, (x - start) * 16, 16), color);
                        start = -1;
                    }
                }
            }
        }

        // Тот же порог, что у черноты открытой воды (OpenWaterBlack), — она рисуется в этом же кадре
        private const float DarkLight = OpenWaterBlack.DarkLight;

        private static void DrawArea(SpriteBatch sb, Rectangle area, Color color)
        {
            var source = new Rectangle((int)(area.X - _origin.X) / Pixel, (int)(area.Y - _origin.Y) / Pixel, area.Width / Pixel, area.Height / Pixel);
            sb.Draw(_target, OnScreen(area), source, color);
        }

        private static Rectangle OnScreen(Rectangle area)
            => new((int)(area.X - Main.screenPosition.X), (int)(area.Y - Main.screenPosition.Y), area.Width, area.Height);

        #endregion

        private static float PositiveMod(float value, float modulus) => (value % modulus + modulus) % modulus;
    }
}
