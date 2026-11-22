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
using Terraria.Utilities;
using SoA.Common.Graphics;
using SoA.Common.Graphics.Particles;
using SoA.Content.NPCs.Bosses.KingCrab;

namespace SoA.Content.Projectiles
{
    // «Последний прилив» Короля-краба: гигантская ломающаяся волна с моря через всю арену.
    // Нарисована спрайтом (KingCrabTidalWall.png — вертикальный лист из Frames кадров), увеличенным
    // в Scale раз; купол из неё вырезает шейдер (CrabFinale.fx, SpritePass).
    // Кадры генерирует Docs/tools/wave_animate.py из статичного рисунка Docs/art_sources/KingCrabTidalWave.aseprite:
    // перерисовал волну — перезапусти скрипт, он обновит и .aseprite с анимацией, и этот лист.
    // Бьёт ровно то, что нарисовано: попадание считается по непрозрачным пикселям спрайта,
    // так что после перерисовки урон сам совпадёт с картинкой.
    //
    // Волна ложится на рельеф: каждый столбец арта опускается или поднимается вслед за сглаженным
    // грунтом под ним (профиль считают все машины, из тайлов), просвет до песка заливает та же толща,
    // а что ушло бы под грунт, срезано. У грунта волна тащит дно: муть цвета грунта, песчинки, пузыри,
    // кипящий вал по линии земли и хлам, что катится по дну (всё рисует шейдер поверх арта и частицы —
    // тайлы не трогаются). Раньше низ волны был ровной линией на высоте берега,
    // где король её вызвал, — над ямой вода висела в воздухе.
    //
    // Укрыться можно только в воздушном куполе, что король поднял из песка (King_crab.LastTide.cs).
    // Волна проходит НАД куполом — игрок оказывается внутри волны, в пузыре воздуха.
    // Остальных накрывает и уносит с собой.
    //
    // ai[0] — X купола в мире, ai[1] — Motion(): знак — куда идёт, модуль — сколько тиков встаёт
    // (волны серии встают всё быстрее) плюс ScaleCode на каждую ступень размера сверх BaseScale
    // (серия растёт: каждая следующая волна выше прошлой); ai[2] — сколько тиков волна идёт после подъёма.
    // Центр снаряда — передний край спрайта на основании (низ картинки).
    // Жизнь: подъём из моря на месте (не ранит) → ход → оседание. Всё от возраста —
    // клиенты видят то же, что сервер, без лишних пакетов.
    public class KingCrabTidalWall : ModProjectile
    {
        // Размер ОДНОГО кадра арта в пикселях — ОБЯЗАН совпадать с KingCrabTidalWall.png (сервер текстур
        // не грузит, а длина волны нужна ему для HasPassed). Перерисовал в другом размере — поправь здесь
        private const int ArtWidth = 250;
        private const int ArtHeight = 148;
        private const int Frames = 12;              // = FRAMES в wave_animate.py
        private const int FrameTicks = 5;           // = FRAME_MS 83 там же: цикл в секунду
        public const int BaseScale = 4;             // 1 пиксель арта = 4x4 в мире: волна ~4 роста короля
        public const int MaxScale = 5;
        private const int ScaleCode = 1000;         // в ai[1]: тики подъёма + ScaleCode на ступень размера

        // Ориентиры на арте (пиксели от левого верхнего угла) — откуда летят брызги
        private static readonly Rectangle ArtCrest = new(150, 3, 60, 10);   // верх гребня
        private static readonly Rectangle ArtLipTip = new(226, 72, 16, 14); // кончик завитка, капли
        private static readonly Rectangle ArtFoot = new(205, 132, 45, 12);  // обрушение у подножия
        // Где на гребне стоит король, когда едет на волне: верх гребня за завитком (рисунок: верх
        // столбца 180 — строка 10), стопы на 2 пикселя в пене
        private const float RideArtX = 180f;
        private const float RideArtY = 12f;

        public const int DefaultRiseTicks = 110;    // встаёт из моря: время добежать до купола
        public const int SinkTicks = 50;
        public const float Speed = 9f;
        public const float DomeRadius = 130f;
        public const float DomeProbeUp = 500f;      // грунт под куполом ищем с этой высоты над основанием волны
        private const float DomeSafeInset = 12f;    // в куполе надо стоять, а не касаться кромки
        private const float CarrySpeed = 1.3f;      // накрытого волна уносит быстрее себя

        // Рельеф под волной. Грунт ищем от ProbeUp над основанием до ProbeDown под ним. Волна почти
        // жёсткая: столбец лишь слегка следует за сильно сглаженным грунтом (окно ±ProfileSmooth
        // столбцов) и не дальше ShiftMax — иначе на обрыве её перекашивало на сотни пикселей.
        // Остальное делают толща под рисунком (вода до песка) и срез по грунту (обрыв закрывает воду спереди).
        // Вода в тайле глубже LiquidGround — тоже опора: по морю волна идёт поверху
        private const float ProbeUp = 320f;
        private const float ProbeDown = 480f;
        private const int ProfileSmooth = 48;
        private const float ShiftMax = 96f;
        private const int LiquidGround = 100;
        private const int SkirtBottom = 4;         // = SkirtBottom в CrabFinale.fx: нижние строки рисунка пусты
        // Хвост: задний край сходит к грунту клином (= TailCols, TailSlope, TailFloor в CrabFinale.fx).
        // Клин и рисуется, и бьёт: над ним воды нет
        private const int TailCols = 22;
        private const float TailSlope = 1.6f;
        private const float TailFloor = 4f;

        // Обломки в толще волны: ракушки, звёзды, рыба, коряги кувыркаются по кругу вместе с водой.
        // Мелочь рядом с огромной волной — по ней и читается, насколько волна огромна
        private const int TumblerCount = 12;
        private static readonly Vector2 TumbleCenter = new(132f, 80f); // арт: середина толщи лица волны
        private static readonly Vector2 TumbleRadius = new(44f, 26f);
        private static readonly Color UnderwaterTint = new(120, 185, 215);
        private static readonly int[] TumbleItems =
        {
            ItemID.Seashell, ItemID.Starfish, ItemID.Coral, ItemID.Tuna, ItemID.RedSnapper, ItemID.Bass,
            ItemID.Wood, ItemID.JunoniaShell, ItemID.LightningWhelkShell, ItemID.TulipShell, ItemID.Salmon, ItemID.Trout,
        };

        // Хлам на дне: волна катит его по грунту — он отстаёт от неё, подпрыгивая, и тонет в мути
        private const int DrifterCount = 9;
        private const float DriftFrontArt = 236f;   // арт: где хлам подхватывает (под завитком)
        private const float DriftSpanArt = 200f;    // и сколько столбцов он катится до хвоста
        private static readonly int[] DriftItems =
        {
            ItemID.OldShoe, ItemID.StoneBlock, ItemID.FishingSeaweed, ItemID.Wood, ItemID.TinCan,
            ItemID.Coral, ItemID.Seashell, ItemID.StoneBlock, ItemID.Starfish,
        };

        private static readonly Color MistColor = new(214, 232, 242);
        // Муть — цвет грунта, приглушённый серо-лиловым: синий Tidesand иначе сливается с водой
        private static readonly Vector3 SiltGrey = new(0.55f, 0.52f, 0.62f);

        public override string Texture => "SoA/Content/Projectiles/KingCrab/KingCrabTidalWall";

        // Маска «здесь вода» по пикселям спрайта, только на клиентах (на сервере игроков не бьют:
        // попадание по игроку считает его машина). Одиночные капли и брызги не ранят
        private static bool[] _mask;
        private const int MaskMinNeighbours = 4;

        // Карта толщи для шейдера: сколько арт-пикселей от пикселя воды до ближайшего воздуха
        // (труба под завитком — тоже воздух). По ней вода темнеет вглубь и светится на просвет у кромок.
        // Считается раз, из первого кадра, вместе с маской
        private static Color[] _depthPixels;
        private static Texture2D _depthTexture;
        private const float DepthCode = 4f;         // = 255 / 63.75 в CrabFinale.fx: шаг в четверть арт-пикселя

        private float DomeX => Projectile.ai[0];
        private int Dir => Projectile.ai[1] >= 0f ? 1 : -1;
        private int Scale => ScaleOf(Projectile);
        private int RiseTicks => RiseTicksOf(Projectile);
        private int TravelTicks => (int)Projectile.ai[2];
        private int Age => (int)Projectile.localAI[0];
        private float FootX => Projectile.Center.X;
        private float BaseY => Projectile.Center.Y;
        private float TailLength => ArtWidth * Scale;
        private float CrestHeight => ArtHeight * Scale;
        private bool Travelling => Age >= RiseTicks && Age < RiseTicks + TravelTicks;

        private float _domeGroundY = float.NaN;

        private struct Tumbler
        {
            public int Item;
            public float Phase, Speed, Spin, Scale, Radius;
            public float Shown;     // плавное появление: обломок вошёл в толщу или вышел из неё
        }

        private Tumbler[] _tumblers;
        private Tumbler[] _drifters;

        // Суша под передней частью волны: 0 — идёт по морю, 1 — по берегу. Над морем мути и песка нет
        private float _land;
        private int _siltColumn = -1;               // передний столбец, под которым грунт, а не вода
        private Vector3 _silt = SiltGrey;

        private readonly float[] _groundOff = new float[ArtWidth]; // грунт под столбцом: px ниже основания
        private readonly float[] _shift = new float[ArtWidth];     // на сколько столбец опущен (сглажено)
        private static Texture2D _profileTexture;                  // те же числа для шейдера, только клиент
        private static readonly Color[] _profilePixels = new Color[ArtWidth * 2];

        // Дно для пены и мути: грунт, сглаженный так, что ямы и расщелины уже окна не повторяет.
        // Пенный вал по сырому грунту повторял каждую ступень тайлов — белые прямоугольники в ямах.
        // Над ямой вал идёт по краям ямы, а саму яму заливает мутная вода
        private const int BedWindow = 10;                          // ±столбцов арта
        private static readonly float[] _bedHigh = new float[ArtWidth];

        // ---------- Кодирование ai[1] и геометрия по снаряду — для босса ----------

        // ai[1] для NewProjectile: направление, тики подъёма и размер одним числом
        public static float Motion(int dir, int riseTicks, int scale)
            => (dir >= 0 ? 1 : -1) * (riseTicks + ScaleCode * Math.Clamp(scale - BaseScale, 0, MaxScale - BaseScale));

        private static int Code(Projectile p) => (int)MathF.Round(Math.Abs(p.ai[1]));

        public static int ScaleOf(Projectile p) => BaseScale + Math.Clamp(Code(p) / ScaleCode, 0, MaxScale - BaseScale);

        public static int RiseTicksOf(Projectile p)
        {
            int rise = Code(p) % ScaleCode;
            return rise >= 1 ? rise : DefaultRiseTicks;
        }

        public static float CrestHeightOf(Projectile p) => ArtHeight * ScaleOf(p);

        // От переднего края волны назад до места короля на гребне
        public static float RideBack(int scale) => (ArtWidth - RideArtX) * scale;

        // Высота подъёма 0..1 у волны с этим возрастом
        private static float RiseAt(int age, int riseTicks, int travelTicks)
        {
            if (age < riseTicks)
            {
                float t = age / (float)riseTicks;
                return 1f - (1f - t) * (1f - t) * (1f - t);
            }
            int sinkAge = age - riseTicks - travelTicks;
            return sinkAge <= 0 ? 1f : MathHelper.Clamp(1f - sinkAge / (float)SinkTicks, 0f, 1f);
        }

        // Точка на гребне, где стоит король: сейчас (ahead = false) или после ближайшего хода волны
        // (ahead = true — AI короля идёт раньше снарядов, к концу тика волна сдвинется).
        // Пока гребень не вышел из моря, король стоит на основании — волна поднимает его,
        // а не выдёргивает из-под земли
        public static Vector2 RidePoint(Projectile wave, bool ahead = false)
        {
            int scale = ScaleOf(wave);
            int dir = wave.ai[1] >= 0f ? 1 : -1;
            int age = (int)wave.localAI[0] + (ahead ? 1 : 0);
            int rise = RiseTicksOf(wave);
            int travel = (int)wave.ai[2];
            float x = wave.Center.X - dir * RideBack(scale);
            if (ahead && age >= rise && age < rise + travel)
                x += dir * Speed;
            float shown = ArtHeight * RiseAt(age, rise, travel) * scale;
            float baseY = wave.Center.Y + (wave.ModProjectile is KingCrabTidalWall wall ? wall._shift[(int)RideArtX] : 0f);
            float y = Math.Min(baseY, baseY - shown + RideArtY * scale);
            return new Vector2(x, y);
        }

        // Купол под водой прямо сейчас: игрок в нём — внутри волны (клиент: маска только там)
        public static bool DomeSubmerged(Projectile wave)
            => wave.ModProjectile is KingCrabTidalWall wall && wall.DomeUnderWater();

        // Грунт под куполом: король ставит купол только на твёрдый песок
        public static float GroundBelow(float worldX, float fromY, float depth = 1000f)
        {
            int x = (int)(worldX / 16f);
            if (x < 0 || x >= Main.maxTilesX)
                return float.NaN;
            for (int y = Math.Max(0, (int)(fromY / 16f)); y < Math.Min(Main.maxTilesY, (int)((fromY + depth) / 16f)); y++)
            {
                Tile t = Main.tile[x, y];
                if (t.HasUnactuatedTile && (Main.tileSolid[t.TileType] || Main.tileSolidTop[t.TileType]))
                    return y * 16f;
                if (t.LiquidAmount > 0)
                    return float.NaN; // под водой купола не бывает
            }
            return float.NaN;
        }

        public override void SetStaticDefaults()
        {
            // Волну видно с другого конца арены — не отсекать, пока подножие за экраном
            ProjectileID.Sets.DrawScreenCheckFluff[Type] = (ArtWidth + ArtHeight) * MaxScale;
        }

        public override void SetDefaults()
        {
            Projectile.width = 16;
            Projectile.height = 16;
            Projectile.hostile = true;
            Projectile.friendly = false;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.penetrate = -1;
            Projectile.timeLeft = 2;
            Projectile.hide = true; // рисуется за NPC (DrawBehind)
        }

        // Волна — за NPC: проходя сквозь короля, она прятала его целиком на пару секунд, и король
        // будто пропадал. Игрока ваниль и так рисует поверх снарядов; купол и зоны рисует король —
        // теперь они тоже поверх воды. Тайлы волну по-прежнему не закрывают: этот слой после них
        public override void DrawBehind(int index, List<int> behindNPCsAndTiles, List<int> behindNPCs,
            List<int> behindProjectiles, List<int> overPlayers, List<int> overWiresUI)
            => behindNPCs.Add(index);

        // Высота 0..1: растёт на подъёме, падает на оседании
        private float Rise() => RiseAt(Age, RiseTicks, TravelTicks);

        // Волна целиком, вместе со спиной, прошла точку worldX — за ней снова сухо
        public static bool HasPassed(Projectile wave, float worldX, float margin = 60f)
        {
            int dir = wave.ai[1] >= 0f ? 1 : -1;
            return (wave.Center.X - worldX) * dir > ArtWidth * ScaleOf(wave) + margin;
        }

        // Мир → оси волны: x вперёд от подножия, y вверх от основания своего столбца (с учётом рельефа)
        private int ColumnAt(float localX) => Math.Clamp((int)MathF.Floor((localX + TailLength) / Scale), 0, ArtWidth - 1);
        private Vector2 ToLocal(Vector2 world)
        {
            float x = (world.X - FootX) * Dir;
            return new Vector2(x, BaseY + _shift[ColumnAt(x)] - world.Y);
        }
        private Vector2 ToWorld(float x, float y) => new(FootX + x * Dir, BaseY + _shift[ColumnAt(x)] - y);

        // Грунт под точкой: первый сплошной блок, платформа или глубокая вода. Внутри скалы — верх зонда
        private float ProbeGround(float worldX, out bool solid)
        {
            solid = false;
            int tx = (int)(worldX / 16f);
            if (tx < 1 || tx >= Main.maxTilesX - 1)
                return 0f;
            int top = Math.Max(1, (int)((BaseY - ProbeUp) / 16f));
            int bottom = Math.Min(Main.maxTilesY - 2, (int)((BaseY + ProbeDown) / 16f));
            for (int ty = top; ty <= bottom; ty++)
            {
                Tile t = Main.tile[tx, ty];
                if (t.HasUnactuatedTile && (Main.tileSolid[t.TileType] || Main.tileSolidTop[t.TileType]))
                {
                    solid = true;
                    return ty == top ? -ProbeUp : ty * 16f - BaseY;
                }
                if (t.LiquidAmount > LiquidGround)
                    return ty * 16f + (255 - t.LiquidAmount) / 255f * 16f - BaseY;
            }
            return ProbeDown;
        }

        // Профиль рельефа под каждым столбцом арта. Каждый тик на всех машинах: по нему и бьёт,
        // и рисуется, и король стоит на гребне
        private void UpdateProfile()
        {
            int land = 0, front = ArtWidth * 2 / 5;   // суша — по передним 60% столбцов
            _siltColumn = -1;
            for (int i = 0; i < ArtWidth; i++)
            {
                _groundOff[i] = ProbeGround(FootX + (i + 0.5f - ArtWidth) * Scale * Dir, out bool solid);
                if (solid && i >= front)
                {
                    land++;
                    _siltColumn = i;
                }
            }
            _land = MathHelper.Lerp(_land, land / (float)(ArtWidth - front), 0.06f);
            float sum = 0f;
            int count = 0;
            for (int i = -ProfileSmooth; i <= ProfileSmooth; i++)
            {
                if (i >= 0 && i < ArtWidth)
                {
                    sum += _groundOff[i];
                    count++;
                }
            }
            for (int i = 0; i < ArtWidth; i++)
            {
                // Мягкий предел: у ShiftMax сдвиг плавно упирается, а не обрывается изломом
                float smooth = sum / Math.Max(1, count);
                _shift[i] = MathF.Round(ShiftMax * MathF.Tanh(smooth / ShiftMax) / 2f) * 2f;
                int leaving = i - ProfileSmooth, entering = i + ProfileSmooth + 1;
                if (leaving >= 0)
                {
                    sum -= _groundOff[leaving];
                    count--;
                }
                if (entering < ArtWidth)
                {
                    sum += _groundOff[entering];
                    count++;
                }
            }
        }

        // Пиксель арта (полностью поднятой волны) → мир
        private Vector2 ArtToWorld(Vector2 art) => ToWorld((art.X - ArtWidth) * Scale, (ArtHeight - art.Y) * Scale);

        private Vector2? DomeCenter()
        {
            if (float.IsNaN(_domeGroundY))
                _domeGroundY = GroundBelow(DomeX, BaseY - DomeProbeUp);
            return float.IsNaN(_domeGroundY) ? null : new Vector2(DomeX, _domeGroundY);
        }

        private bool DomeUnderWater()
            => Travelling && DomeCenter() is Vector2 dome && IsWater(ToLocal(dome - new Vector2(0f, DomeRadius + 24f)));

        private static bool[] Mask()
        {
            if (_mask != null || Main.dedServ)
                return _mask;
            Texture2D tex = ModContent.Request<Texture2D>("SoA/Content/Projectiles/KingCrab/KingCrabTidalWall",
                ReLogic.Content.AssetRequestMode.ImmediateLoad).Value;
            if (tex.Width != ArtWidth || tex.Height != ArtHeight * Frames)
                ModContent.GetInstance<SoA>().Logger.Warn($"KingCrabTidalWall.png is {tex.Width}x{tex.Height}, expected {ArtWidth}x{ArtHeight * Frames}: update ArtWidth/ArtHeight/Frames");
            int w = tex.Width, h = tex.Height;
            Color[] data = new Color[w * h];
            tex.GetData(data);
            var mask = new bool[ArtWidth * ArtHeight];
            // Маска — по первому кадру: силуэт от кадра к кадру гуляет на 1-2 пикселя
            for (int y = 0; y < Math.Min(h, ArtHeight); y++)
            {
                for (int x = 0; x < Math.Min(w, ArtWidth); x++)
                {
                    if (data[y * w + x].A == 0)
                        continue;
                    int n = 0;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx, ny = y + dy;
                            if ((dx != 0 || dy != 0) && nx >= 0 && ny >= 0 && nx < w && ny < h && data[ny * w + nx].A > 0)
                                n++;
                        }
                    mask[y * ArtWidth + x] = n >= MaskMinNeighbours;
                }
            }
            _depthPixels = DepthMap(data, w);
            return _mask = mask;
        }

        // Расстояние до воздуха двумя проходами (chamfer 1 / 1.41). За верхним, передним и задним краем
        // кадра — воздух, под нижним — вода: основание уходит в грунт, там самая глубь
        private static Color[] DepthMap(Color[] sheet, int sheetWidth)
        {
            const float diagonal = 1.41421f;
            var dist = new float[ArtWidth * ArtHeight];
            float At(int x, int y) => y >= ArtHeight ? 1e6f : x < 0 || x >= ArtWidth || y < 0 ? 0f : dist[y * ArtWidth + x];
            // Нижние SkirtBottom строк рисунка пусты или полупрозрачны, но шейдер заливает их толщей —
            // для карты это вода. Иначе низ рисунка светлел к основанию, а под ним начиналась
            // полная глубина: тёмное и светлое разделяла ровная линия
            for (int i = 0; i < dist.Length; i++)
                dist[i] = i / ArtWidth >= ArtHeight - SkirtBottom || sheet[i / ArtWidth * sheetWidth + i % ArtWidth].A > 0 ? 1e6f : 0f;
            for (int y = 0; y < ArtHeight; y++)
                for (int x = 0; x < ArtWidth; x++)
                {
                    float d = dist[y * ArtWidth + x];
                    d = Math.Min(d, Math.Min(At(x - 1, y), At(x, y - 1)) + 1f);
                    d = Math.Min(d, Math.Min(At(x - 1, y - 1), At(x + 1, y - 1)) + diagonal);
                    dist[y * ArtWidth + x] = d;
                }
            for (int y = ArtHeight - 1; y >= 0; y--)
                for (int x = ArtWidth - 1; x >= 0; x--)
                {
                    float d = dist[y * ArtWidth + x];
                    d = Math.Min(d, Math.Min(At(x + 1, y), At(x, y + 1)) + 1f);
                    d = Math.Min(d, Math.Min(At(x + 1, y + 1), At(x - 1, y + 1)) + diagonal);
                    dist[y * ArtWidth + x] = d;
                }
            var pixels = new Color[dist.Length];
            for (int i = 0; i < dist.Length; i++)
            {
                int code = (int)Math.Clamp(dist[i] * DepthCode, 0f, 255f);
                pixels[i] = new Color(code, code, code, 255);
            }
            return pixels;
        }

        private static Texture2D DepthTexture()
        {
            if ((_depthTexture == null || _depthTexture.IsDisposed) && Mask() != null && _depthPixels != null)
            {
                _depthTexture = new Texture2D(Main.graphics.GraphicsDevice, ArtWidth, ArtHeight);
                _depthTexture.SetData(_depthPixels);
            }
            return _depthTexture;
        }

        public override void Unload()
        {
            _mask = null;
            _depthPixels = null;
            Texture2D profile = _profileTexture;
            Texture2D depth = _depthTexture;
            _profileTexture = null;
            _depthTexture = null;
            if (profile != null)
                Main.QueueMainThreadAction(profile.Dispose);
            if (depth != null)
                Main.QueueMainThreadAction(depth.Dispose);
        }

        // Оси волны → пиксель арта. x вперёд от переднего края (≤ 0), y вверх от основания столбца.
        // Ниже основания до грунта — пена юбки (вода по нижней строке столбца), ниже грунта — сухо
        private bool IsWater(Vector2 local)
        {
            bool[] mask = Mask();
            if (mask == null)
                return false;
            int ax = (int)MathF.Floor((local.X + TailLength) / Scale);
            if (ax < 0 || ax >= ArtWidth || local.Y < _shift[ax] - _groundOff[ax])
                return false;
            if (ax < TailCols && local.Y > (TailFloor + ax * TailSlope) * Scale)
                return false;
            // Юбка и пустые нижние строки рисунка (см. SkirtBottom в шейдере) — вода по сплошной строке
            int ay = local.Y < SkirtBottom * Scale ? ArtHeight - SkirtBottom - 2 : (int)MathF.Floor(ArtHeight - local.Y / Scale);
            return ay >= 0 && ay < ArtHeight && mask[ay * ArtWidth + ax];
        }

        // Случайная точка ориентира в мире
        private Vector2 ArtPoint(Rectangle art) => ArtToWorld(new Vector2(
            art.X + Main.rand.NextFloat(art.Width), art.Y + Main.rand.NextFloat(art.Height)));

        private bool InDome(Rectangle hitbox)
        {
            if (DomeCenter() is not Vector2 dome)
                return false;
            float r = DomeRadius - DomeSafeInset;
            Vector2 top = new(hitbox.Center.X, hitbox.Top);
            Vector2 bottom = new(hitbox.Center.X, hitbox.Bottom);
            return Vector2.Distance(top, dome) < r && Vector2.Distance(bottom, dome) < r + 16f;
        }

        public override void AI()
        {
            Projectile.localAI[0]++;
            Projectile.timeLeft = 2;
            if (Age >= RiseTicks + TravelTicks + SinkTicks)
            {
                Projectile.Kill();
                return;
            }

            Vector2 wanted = Travelling ? new Vector2(Dir * Speed, 0f) : Vector2.Zero;
            if (Projectile.velocity != wanted && Main.netMode != NetmodeID.MultiplayerClient)
                Projectile.netUpdate = true;
            Projectile.velocity = wanted;
            UpdateProfile();

            float h = CrestHeight * Rise();
            for (int i = 0; i < 6; i++)
                Lighting.AddLight(ToWorld(-i * TailLength / 6f, h * 0.5f), 0.08f, 0.25f, 0.4f);

            if (Main.dedServ)
                return;

            if (Age == 1)
                OnRiseStart();
            if (Age == RiseTicks)
                OnRisen();
            if (Travelling && Age % 24 == 0)
            {
                SoundEngine.PlaySound(CrabSounds.KingWaveRush with { Pitch = -0.3f }, ToWorld(0f, h * 0.3f));
                SoundEngine.PlaySound(SoundID.Item21 with { Pitch = -1f, Volume = 0.5f }, ToWorld(0f, h * 0.3f));
            }

            SpawnRiseSpray();
            SpawnSpray(h);
            SpawnBackwash();
            UpdateApproachShake(h);
        }

        // Море вспучивается: у подножия будущей волны вскипает пена, гул идёт по воде
        private void OnRiseStart()
        {
            SoundEngine.PlaySound(CrabSounds.KingWaveRush with { Volume = 0.8f }, Projectile.Center);
            for (int i = 0; i < 24; i++)
            {
                Vector2 at = ToWorld(-Main.rand.NextFloat(TailLength), 4f);
                SoAParticles.SpawnPuff(at, new Vector2(Main.rand.NextFloatDirection() * 2f, -Main.rand.NextFloat(1f, 3f)),
                    MistColor, 6, 0.5f, 60);
            }
        }

        // Встала во весь рост: обвал звука и брызг с гребня, в гребень бьёт молния
        private void OnRisen()
        {
            Vector2 crest = ArtToWorld(new Vector2(ArtCrest.Center.X, ArtCrest.Center.Y));
            NPCs.Bosses.KingCrab.KingCrabStorm.StrikeAt(crest);
            SoundEngine.PlaySound(CrabSounds.KingWaveRush, Projectile.Center);
            SoundEngine.PlaySound(CrabSounds.KingSplash with { Pitch = -0.25f, Volume = 1f }, crest);
            SoundEngine.PlaySound(SoundID.Item14 with { Pitch = -1f, Volume = 0.6f }, Projectile.Center);
            for (int i = 0; i < 40; i++)
            {
                SoAParticles.SpawnStreak(ArtPoint(ArtCrest), new Vector2(-Dir * Main.rand.NextFloat(2f, 9f), -Main.rand.NextFloat(4f, 12f)),
                    new Color(220, 245, 255) * 0.75f, Main.rand.NextFloat(2f, 4f), gravity: 0.32f, life: Main.rand.Next(30, 50));
            }
        }

        // Чем ближе волна к игроку, тем сильнее дрожит кадр — её чувствуешь раньше, чем видишь
        private void UpdateApproachShake(float h)
        {
            if (!Travelling || Age % 6 != 0)
                return;
            float dist = Math.Abs(Main.LocalPlayer.Center.X - FootX);
            float near = 1f - MathHelper.Clamp(dist / 1800f, 0f, 1f);
            if (near <= 0f)
                return;
            float big = Scale / (float)BaseScale; // крупная волна и трясёт сильнее
            ScreenShake.Punch(Main.LocalPlayer.Center, Main.rand.NextVector2Unit(), (1.5f + 5f * near * near) * big, 9f, 10,
                -1f, "SoA_KingCrabTidalWall");
        }

        // Пока волна встаёт, с неё течёт: вода сыплется с поднимающегося гребня
        private void SpawnRiseSpray()
        {
            if (Age >= RiseTicks || Age < 6)
                return;
            float shown = CrestHeight * Rise();
            for (int k = 0; k < 2; k++)
            {
                Vector2 at = ToWorld(-Main.rand.NextFloat(TailLength * 0.35f, TailLength * 0.85f), shown - Main.rand.NextFloat(20f));
                Dust d = Dust.NewDustPerfect(at, DustID.Water, new Vector2(Main.rand.NextFloatDirection() * 1.5f, Main.rand.NextFloat(0.5f, 2f)));
                d.scale = Main.rand.NextFloat(1.3f, 2f);
            }
            if (Age % 3 == 0)
            {
                Vector2 foot = ToWorld(-Main.rand.NextFloat(TailLength), 6f);
                SoAParticles.SpawnPuff(foot, new Vector2(Main.rand.NextFloatDirection() * 1.5f, -Main.rand.NextFloat(0.5f, 2f)),
                    MistColor, 4, 0.45f, 50);
            }
        }

        private void SpawnSpray(float h)
        {
            if (Rise() < 0.95f)
                return;

            // Срыв с гребня — назад по ветру
            for (int k = 0; k < 3; k++)
            {
                Dust d = Dust.NewDustPerfect(ArtPoint(ArtCrest), DustID.Water,
                    new Vector2(-Dir * Main.rand.NextFloat(2f, 6f), -Main.rand.NextFloat(2f, 6f)));
                d.scale = Main.rand.NextFloat(1.3f, 2.1f);
                d.noGravity = Main.rand.NextBool();
            }
            // С кончика завитка срываются капли и падают
            if (Main.rand.NextBool(2))
            {
                Dust drip = Dust.NewDustPerfect(ArtPoint(ArtLipTip), DustID.Water,
                    new Vector2(Dir * Main.rand.NextFloat(0.5f, 2f), Main.rand.NextFloat(1f, 3f)));
                drip.scale = Main.rand.NextFloat(1.4f, 2f);
            }

            // Завиток обрушивается у подножия — брызги веером вперёд и вверх, белая пена
            for (int k = 0; k < 3; k++)
            {
                SoAParticles.SpawnStreak(ArtPoint(ArtFoot),
                    new Vector2(Dir * Main.rand.NextFloat(3f, 10f), -Main.rand.NextFloat(4f, 13f)),
                    new Color(220, 245, 255) * 0.7f, Main.rand.NextFloat(2f, 3.5f), gravity: 0.3f, life: 32);
            }
            if (Travelling)
            {
                // Стена брызг перед обрушающимся завитком — клубами в пиксель, а не мыльным пятном
                if (Age % 2 == 0)
                    SoAParticles.SpawnPuff(ArtPoint(ArtFoot), new Vector2(Dir * Main.rand.NextFloat(4f, 9f), -Main.rand.NextFloat(0.5f, 2.5f)),
                        MistColor, Scale > BaseScale ? 6 : 4, 0.55f, 40);
                SpawnBedload();
                // Пенный вал катится впереди подножия по грунту
                if (Age % 2 == 0)
                    SoAParticles.SpawnStreak(ToWorld(Main.rand.NextFloat(0f, 40f), 4f), new Vector2(Dir * Main.rand.NextFloat(9f, 13f), 0f),
                        new Color(225, 245, 255) * 0.6f, 3f, gravity: 0f, life: 18, lengthPerSpeed: 4f);
            }

            // Купол внутри волны: по кромке пузыри
            if (DomeCenter() is Vector2 dome && IsWater(ToLocal(dome - new Vector2(0f, DomeRadius))))
            {
                for (int k = 0; k < 2; k++)
                {
                    Vector2 at = dome + Main.rand.NextVector2Unit(MathHelper.Pi, MathHelper.Pi) * DomeRadius;
                    Dust b = Dust.NewDustPerfect(at, DustID.BreatheBubble, new Vector2(Dir * 1.5f, -1f));
                    b.noGravity = true;
                    b.scale = 1.3f;
                }
            }
        }

        // Подножие сдирает дно: песок и комья грунта летят вперёд и вверх из-под переднего края.
        // Только над сушей — в море сдирать нечего
        private void SpawnBedload()
        {
            if (_land < 0.3f || _siltColumn < 0)
                return;
            Color ground = new(King_crab.GetGroundTint(GroundPoint(ArtWidth - 6)));
            for (int k = 0; k < 2; k++)
            {
                SoAParticles.SpawnGrain(ToWorld(Main.rand.NextFloat(-40f, 16f), Main.rand.NextFloat(4f, 44f)),
                    new Vector2(Dir * Main.rand.NextFloat(7f, 14f), -Main.rand.NextFloat(2f, 8f)), ground, Main.rand.Next(28, 46));
            }
            if (Age % 5 == 0)
                SoAParticles.SpawnClod(ToWorld(Main.rand.NextFloat(-30f, 10f), Main.rand.NextFloat(6f, 30f)),
                    new Vector2(Dir * Main.rand.NextFloat(9f, 14f), -Main.rand.NextFloat(4f, 9f)), ground, Main.rand.NextFloat(4f, 8f), 60);
        }

        // Точка на поверхности грунта под столбцом арта
        private Vector2 GroundPoint(int column)
        {
            column = Math.Clamp(column, 0, ArtWidth - 1);
            return new Vector2(FootX + (column + 0.5f - ArtWidth) * Scale * Dir, BaseY + _groundOff[column]);
        }

        // За спиной волны вода стекает обратно в море: пенные струи по мокрому песку
        private void SpawnBackwash()
        {
            if (!Travelling || Age % 3 != 0)
                return;
            Vector2 at = ToWorld(-TailLength - Main.rand.NextFloat(20f, 260f), 3f);
            SoAParticles.SpawnStreak(at, new Vector2(-Dir * Main.rand.NextFloat(2f, 5f), 0f),
                new Color(210, 240, 255) * 0.4f, 2f, gravity: 0f, life: 40, lengthPerSpeed: 5f);
            if (Main.rand.NextBool(3))
            {
                Dust d = Dust.NewDustPerfect(at, DustID.Water, new Vector2(-Dir * Main.rand.NextFloat(1f, 3f), -Main.rand.NextFloat(0.5f, 1.5f)));
                d.scale = Main.rand.NextFloat(1f, 1.4f);
            }
        }

        public override bool CanHitPlayer(Player target) => Travelling;

        public override bool? Colliding(Rectangle projHitbox, Rectangle targetHitbox)
        {
            if (InDome(targetHitbox))
                return false;
            Vector2 c = targetHitbox.Center.ToVector2();
            return IsWater(ToLocal(c))
                || IsWater(ToLocal(c - new Vector2(0f, targetHitbox.Height * 0.4f)))
                || IsWater(ToLocal(c + new Vector2(0f, targetHitbox.Height * 0.4f)));
        }

        public override void ModifyHitPlayer(Player target, ref Player.HurtModifiers modifiers)
        {
            modifiers.HitDirectionOverride = Dir; // волна уносит с собой, а не отбрасывает навстречу
        }

        // Накрыло — уносит вперёд волны. Зовётся на машине задетого игрока
        public override void OnHitPlayer(Player target, Player.HurtInfo info)
        {
            target.velocity = new Vector2(Dir * Speed * CarrySpeed, -5f);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            float rise = Rise();
            Texture2D tex = TextureAssets.Projectile[Type].Value;
            int frameHeight = tex.Height / Frames;
            int frame = Age / FrameTicks % Frames;
            // Встаёт из моря: видна только верхняя часть кадра, низом на основании
            int rows = (int)Math.Ceiling(frameHeight * rise);
            if (rows <= 0)
                return false;
            float width = tex.Width * Scale;
            float shown = rows * Scale;
            float left = Dir > 0 ? FootX - width : FootX;

            // Запас квада под рельеф: вверх — насколько столбцы подняты, вниз — до самого низкого грунта
            float up = 0f, down = 0f;
            for (int i = 0; i < ArtWidth; i++)
            {
                up = Math.Max(up, -_shift[i]);
                down = Math.Max(down, Math.Max(_groundOff[i], _shift[i]));
            }
            // По сетке мира в 2 px: иначе пиксели арта дрожат на ходу
            Vector2 topLeft = new(MathF.Floor(left / 2f) * 2f, MathF.Floor((BaseY - shown - up) / 2f) * 2f);
            float quadTop = BaseY - topLeft.Y;
            Vector2 size = new(width, quadTop + down + 2f);

            Color world = Lighting.GetColor((int)((left + width / 2f) / 16f), (int)((BaseY - CrestHeight * 0.4f) / 16f));
            Vector3 light = Vector3.Min(Vector3.Max(world.ToVector3() * 1.15f, new Vector3(0.35f)), Vector3.One);

            // Купол — в осях без рельефа: от основания, как его видит шейдер
            Vector4 hole = Vector4.Zero;
            if (DomeCenter() is Vector2 dome)
                hole = new Vector4((dome.X - FootX) * Dir, BaseY - dome.Y, DomeRadius, 1f);

            Texture2D profile = ProfileTexture();
            Texture2D depth = DepthTexture();
            SpriteBatch sb = Main.spriteBatch;
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            Texture2D quad = SoAVfx.Quad;

            // Вода рисуется дважды: сама волна, потом обломки, потом вуаль — пена целиком и толща
            // вполсилы. Обломки оказываются В воде: под пеной и за слоем воды, а не наклейкой сверху
            void DrawWater(float veil)
            {
                SoAVfx.BeginPixelImmediate(sb);
                MiscShaderData shader = GameShaders.Misc["SoA:CrabWaveSprite"];
                shader.UseOpacity(1f);
                shader.Shader.Parameters["uSprite"]?.SetValue(new Vector4(size.X, size.Y, Scale, frame));
                shader.Shader.Parameters["uSheet"]?.SetValue(new Vector4(tex.Width, tex.Height, frameHeight, rows));
                shader.Shader.Parameters["uQuadTop"]?.SetValue(quadTop);
                shader.Shader.Parameters["uHole"]?.SetValue(hole);
                shader.Shader.Parameters["uLight"]?.SetValue(light);
                shader.Shader.Parameters["uVeil"]?.SetValue(veil);
                shader.Shader.Parameters["uAge"]?.SetValue(Age / 60f);
                shader.Shader.Parameters["uSilt"]?.SetValue(new Vector4(_silt, _land));
                shader.Apply();
                device.Textures[1] = tex;
                device.SamplerStates[1] = SamplerState.PointClamp;
                device.Textures[2] = profile;
                device.SamplerStates[2] = SamplerState.PointClamp;
                device.Textures[3] = depth;
                device.SamplerStates[3] = SamplerState.LinearClamp;
                device.Textures[4] = SoAVfx.Noise;
                device.SamplerStates[4] = SamplerState.LinearWrap;
                // Передний край — справа у квада (uv.x = 1); волна влево — зеркалим
                Main.EntitySpriteDraw(quad, topLeft - Main.screenPosition, null, Color.White, 0f, Vector2.Zero, size / quad.Size(),
                    Dir > 0 ? SpriteEffects.None : SpriteEffects.FlipHorizontally, 0);
                SoAVfx.EndPixelBatch(sb);
                device.Textures[1] = null; // чужим батчам эти слоты не нужны
                device.Textures[2] = null;
                device.Textures[3] = null;
                device.Textures[4] = null;
            }

            // Цвет мути — от грунта под передней частью волны, без скачков на смене грунта
            if (_siltColumn >= 0)
            {
                Vector3 ground = King_crab.GetGroundTint(GroundPoint(_siltColumn));
                _silt = Vector3.Lerp(_silt, Vector3.Lerp(ground, SiltGrey, 0.3f) * 0.85f, 0.08f);
            }

            DrawWater(0f);
            if (rise >= 0.98f)
            {
                DrawTumblers(light);
                DrawDrifters(light);
                DrawWater(1f);
            }
            return false;
        }

        // Профиль рельефа в текстуру для шейдера: тексель на столбец, 16 бит на число
        private Texture2D ProfileTexture()
        {
            if (_profileTexture == null || _profileTexture.IsDisposed || _profileTexture.Height != 2)
            {
                _profileTexture?.Dispose();
                _profileTexture = new Texture2D(Main.graphics.GraphicsDevice, ArtWidth, 2);
            }
            // Дно: самый высокий грунт в окне (столбцы внутри скалы не в счёт), потом среднее по окну,
            // и не ниже своего грунта — на бугре пена лежит на бугре
            for (int i = 0; i < ArtWidth; i++)
            {
                float high = _groundOff[i];
                for (int j = Math.Max(0, i - BedWindow); j <= Math.Min(ArtWidth - 1, i + BedWindow); j++)
                {
                    if (_groundOff[j] > -ProbeUp + 1f)
                        high = Math.Min(high, _groundOff[j]);
                }
                _bedHigh[i] = high;
            }
            for (int i = 0; i < ArtWidth; i++)
            {
                float sum = 0f;
                int count = 0;
                for (int j = Math.Max(0, i - BedWindow); j <= Math.Min(ArtWidth - 1, i + BedWindow); j++)
                {
                    sum += _bedHigh[j];
                    count++;
                }
                float bedOff = Math.Min(sum / count, _groundOff[i]);
                int shift = Math.Clamp((int)MathF.Round(_shift[i]), -30000, 30000) + 32768;
                int ground = Math.Clamp((int)MathF.Round(_groundOff[i]), -30000, 30000) + 32768;
                int bed = Math.Clamp((int)MathF.Round(bedOff), -30000, 30000) + 32768;
                _profilePixels[i] = new Color(shift >> 8, shift & 255, ground >> 8, ground & 255);
                _profilePixels[ArtWidth + i] = new Color(bed >> 8, bed & 255, 0, 255);
            }
            _profileTexture.SetData(_profilePixels);
            return _profileTexture;
        }

        // Обломки кувыркаются в толще: по кругу, как вода в ломающейся волне — вверх по стене и вперёд
        // через гребень. Видны сквозь воду: приглушены и подкрашены, а где толща кончается — гаснут
        private void DrawTumblers(Vector3 light)
        {
            if (_tumblers == null)
            {
                var rand = new UnifiedRandom(Projectile.identity * 7919 + 13);
                _tumblers = new Tumbler[TumblerCount];
                for (int i = 0; i < TumblerCount; i++)
                {
                    _tumblers[i] = new Tumbler
                    {
                        Item = TumbleItems[i % TumbleItems.Length],
                        Phase = i * MathHelper.TwoPi / TumblerCount + rand.NextFloat(0.4f),
                        Speed = rand.NextFloat(0.03f, 0.05f),
                        Spin = rand.NextFloatDirection() * 0.12f,
                        Scale = rand.NextFloat(1f, 1.4f),
                        Radius = rand.NextFloat(0.55f, 1f),
                    };
                }
            }

            Vector2? dome = DomeCenter();
            Color tint = new Color(Vector3.Lerp(Vector3.One, UnderwaterTint.ToVector3(), 0.3f) * light);
            for (int i = 0; i < _tumblers.Length; i++)
            {
                ref Tumbler t = ref _tumblers[i];
                float angle = t.Phase - Age * t.Speed;
                Vector2 art = TumbleCenter + new Vector2(MathF.Cos(angle) * TumbleRadius.X, -MathF.Sin(angle) * TumbleRadius.Y) * t.Radius;
                Vector2 at = ArtToWorld(art);
                bool inside = IsWater(ToLocal(at)) && (dome is not Vector2 d || Vector2.Distance(at, d) > DomeRadius + 10f);
                t.Shown = MathHelper.Clamp(t.Shown + (inside ? 0.12f : -0.12f), 0f, 1f);
                if (t.Shown <= 0f)
                    continue;

                Main.instance.LoadItem(t.Item);
                Texture2D tex = TextureAssets.Item[t.Item].Value;
                Main.EntitySpriteDraw(tex, at - Main.screenPosition, null, tint * t.Shown, Age * t.Spin + t.Phase,
                    tex.Size() / 2f, t.Scale, Dir > 0 ? SpriteEffects.None : SpriteEffects.FlipHorizontally, 0);
            }
        }

        // Хлам на дне: от завитка к хвосту, подпрыгивая на грунте. Рисуется под вуалью воды, так что
        // тонет в мути и пене вала; в куполе и вне воды его нет
        private void DrawDrifters(Vector3 light)
        {
            if (_drifters == null)
            {
                var rand = new UnifiedRandom(Projectile.identity * 6151 + 29);
                _drifters = new Tumbler[DrifterCount];
                for (int i = 0; i < DrifterCount; i++)
                {
                    _drifters[i] = new Tumbler
                    {
                        Item = DriftItems[i % DriftItems.Length],
                        Phase = (i + rand.NextFloat(0.7f)) / DrifterCount,
                        Speed = rand.NextFloat(0.0045f, 0.007f),
                        Spin = -rand.NextFloat(0.08f, 0.2f),
                        Scale = rand.NextFloat(1f, 1.3f),
                        Radius = rand.NextFloat(26f, 70f),      // высота подскока, px
                    };
                }
            }

            Vector2? dome = DomeCenter();
            Color tint = new Color(Vector3.Lerp(Vector3.One, UnderwaterTint.ToVector3(), 0.3f) * light);
            for (int i = 0; i < _drifters.Length; i++)
            {
                ref Tumbler t = ref _drifters[i];
                float u = t.Phase + Age * t.Speed;
                u -= MathF.Floor(u);
                int column = (int)(DriftFrontArt - u * DriftSpanArt);
                float hop = MathF.Abs(MathF.Sin(u * MathHelper.Pi * 5f + t.Phase * 9f)) * t.Radius * Scale / BaseScale;
                Vector2 at = GroundPoint(column) - new Vector2(0f, 14f + hop);
                bool inside = IsWater(ToLocal(at)) && (dome is not Vector2 d || Vector2.Distance(at, d) > DomeRadius + 12f);
                // на концах пути хлам появляется из пены и уходит в неё, а не возникает из воздуха
                float ends = MathHelper.Clamp(Math.Min(u, 1f - u) * 12f, 0f, 1f);
                t.Shown = MathHelper.Clamp(t.Shown + (inside ? 0.12f : -0.12f), 0f, 1f);
                if (t.Shown * ends <= 0f)
                    continue;

                Main.instance.LoadItem(t.Item);
                Texture2D tex = TextureAssets.Item[t.Item].Value;
                Main.EntitySpriteDraw(tex, at - Main.screenPosition, null, tint * (t.Shown * ends), Age * t.Spin * Dir + t.Phase * 20f,
                    tex.Size() / 2f, t.Scale, Dir > 0 ? SpriteEffects.None : SpriteEffects.FlipHorizontally, 0);
            }
        }
    }
}
