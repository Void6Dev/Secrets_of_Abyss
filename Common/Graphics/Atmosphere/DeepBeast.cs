using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Players;
using SoADev.Common.Systems;
using SoADev.Common.Systems.BlackForest;
using SoADev.Content.Biomes;
using SoADev.Content.NPCs.Enemies;
using SoADev.Content.Items.Weapons;
using SoADev.Content.Tiles.Shrines;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Чудовище Ничьего берега: охота. Не украшение фона, а сцена, из которой можно не выйти.
    //   • Предвестие. Музыка и прибой гаснут, рыбы уходят, темнеет. Издали — рёв. Его ещё нет;
    //   • Проход вдали. Огромная тень пересекает кадр и скрывается за краем. Пауза: где оно — не видно;
    //   • Поиск. Возвращается ближе, дважды, порой и в третий раз, неизвестно с какой стороны. Рыщет от места к месту: то выше,
    //     то ниже, разворачивается через глубину, у каждого места замирает и всматривается. Из глаз бьёт
    //     свет — это и есть смертельная зона: она видна целиком и кончается там, где её держат блоки
    //     (DeepBeast.Light.cs). За укрытием не видно. Шум — быстрое движение, удары — оно плывёт проверить;
    //   • Попался в свет или задел тело — замирает, свет краснеет, бросок, укус в тысячу урона. Кто его
    //     пережил, того оно выплёвывает и уходит. Блоки от броска
    //     не спасают;
    //   • Взорвать что-нибудь в раскрытой пасти, пока бросается, — давится, теряет глаз и уходит
    //     (DeepBeast.Choke.cs). Глаз — оружие «Дурной глаз»;
    //   • На корабль оно не заплывает, но если игрок там, рыщет за кораблём и светит сквозь дыры: спасает не сам
    //     корабль, а целая стена за спиной. Увидело сквозь дыру — бросится и туда, если не успеть отойти;
    //   • В Чёрном лесу у него логово: там оно спит, и будит его шум (DeepBeast.Lair.cs). Изредка само выходит
    //     искать игрока по лесу (DeepBeast.Woods.cs), а у раковины-молчуньи ищет его в укрытии (DeepBeast.Siege.cs).
    // Никогда не тает в воде: приходит и уходит за край кадра. Здесь, в порту, встреч две, а пока глаз
    // не добыт — изредка ещё (DeepBeastPlayer), когда им быть — решает AmbientMoments.
    // Плывёт само: голова рулит к цели с ограниченным поворотом, тело идёт по её следу в трёх
    // измерениях. Рисунок — DeepBeast.Render.cs. Всё на клиенте: у каждого игрока оно своё
    public sealed partial class DeepBeast : ModSystem
    {
        private enum Stage
        {
            Omen,       // предвестие: его самого ещё нет
            Away,       // за кадром, между проходами
            Far,        // проход вдали
            Search,     // ищет светом
            Notice,     // увидело
            Lunge,      // бросок
            Chew,       // схватило, а игрок жив: держит в пасти и выплёвывает
            Choke,      // взрыв в пасти: давится, теряет глаз
            Leave,      // уходит за кадр
            Lull,
            Sleep,      // спит в логове
            Wake,       // подняло голову
            Return,     // плывёт обратно ложиться
        }

        // Тело, px в его собственном масштабе (на расстоянии 0 — 1:1)
        private const float BodyLength = 2600f;
        private const float BodyRadius = 78f;

        // Перспектива: масштаб = Focal / (Focal + z). z — расстояние вглубь, px. Игрок — на z = 0
        private const float Focal = 1000f;
        private const float HazePx = 1700f;         // за столько px вглубь видно в e раз хуже
        private const float MaxVisibility = 0.95f;

        private const int OmenTicks = 250, OmenRoarAt = 110;
        private const int AwayMinTicks = 110, AwayMaxTicks = 210;
        private const int GrowlLead = 60;           // рык с той стороны, откуда сейчас появится
        private const float EnterPx = 300f;         // появляется за краем кадра, px на расстоянии 0

        // Проходы: 0 — вдали, 1 и 2 — поиск, всё ближе
        private static readonly float[] PassDepth = { 900f, 430f, 290f, 290f };
        private static readonly float[] PassSpeed = { 14f, 8.6f, 9.6f, 13f };
        private static readonly float[] PassAside = { 40f, 300f, 230f, 230f };    // насколько выше или ниже игрока
        private const float HurryOff = 1.7f;        // голова за краем — хвост за ней уходит быстрее
        private const float FarTurn = 0.022f, NearTurn = 0.036f;            // рад за тик

        // Поиск: сколько мест осмотрит за проход, как долго у каждого всматривается
        private static readonly int[] PassSpots = { 0, 2, 3, 1 };
        private static readonly float[] PassScent = { 0f, 0.10f, 0.28f, 0.28f };  // и насколько с каждым местом ближе к верному следу
        private const int PeerMinTicks = 85, PeerMaxTicks = 135;
        private const float PeerSpeed = 1.1f, PeerTurn = 0.016f;
        private const int SpotTimeout = 300;        // не доплыло за столько — ищет другое место
        private const float SpotReachPx = 110f;
        private const float SpotClearPx = 200f;     // тихого игрока телом не задевает: губит свет, а не случай
        private const float SuspectErrorPx = 560f;  // так далеко от игрока начинает искать
        private const float TurnDepthPx = 430f;     // разворачивается, уходя вглубь на столько
        private const float HeardNoise = 0.5f;
        private const int HeardCooldown = 170;
        private const float HeardStopPx = 440f;
        private const float ProwlHurry = 1.5f;      // за кораблём далеко: иначе на вид еле плывёт
        private const float HeardHurry = 1.55f;     // на шум плывёт быстрее

        private const int NoticeTicks = 26;
        private const int LungeTicks = 210;
        private const float LungeStart = 9f, LungeGain = 1.5f, LungeMax = 38f;
        private const float BitePx = 84f, BiteDepth = 150f;
        private const float LeapPx = 110f;          // на столько достаёт над водой
        private const int BiteDamage = 1000;        // броня и снижение урона действуют, остальное нет (DeepBeast.Bite.cs)
        private const float LeaveSpeed = 12f;
        private const int SpitTurnTicks = 110;      // выплюнув, разворачивается круто и уходит сразу
        private const float SpitTurn = 0.06f;
        private const int CoverTicks = 8;           // столько за обшивкой — и потеряло
        private const int CalmTicks = 150;          // после промаха столько не замечает

        private const float TouchPx = 26f, TouchDepth = 540f;
        private const float NoisySpeed = 3.4f;      // быстрее — слышит

        private const int DreadInTicks = 130, DreadOutTicks = 300;
        private const int FishScareInterval = 30;

        // Сердце: тиков между ударами. Вплотную — чаще трёх в секунду
        private const float HeartCalm = 84f, HeartFar = 66f, HeartClose = 19f;
        private const float HeartNearPx = 170f, HeartFarPx = 1500f;
        private const float HeartRacing = 34f;      // чаще — удар короче: иначе «тук-тук» налезают друг на друга

        // Не SoundType.Ambient: громкость окружения на время охоты уходит в ноль (TideAtmosphere.ClampTideMusic)
        private static readonly SoundStyle DistantRoar = new("SoADev/Assets/Sounds/Tide/SeaBeastDistant")
        {
            Volume = 0.6f, Pitch = -0.7f, PitchVariance = 0.06f, MaxInstances = 3,
        };
        private static readonly SoundStyle Heart = new("SoADev/Assets/Sounds/Tide/Heartbeat")
        {
            MaxInstances = 3,
        };
        private static readonly SoundStyle HeartFast = new("SoADev/Assets/Sounds/Tide/HeartbeatFast")
        {
            MaxInstances = 3,
        };
        private static readonly SoundStyle HuntRoar = new("SoADev/Assets/Sounds/Tide/SeaBeastHunt")
        {
            Volume = 1f, MaxInstances = 1,
        };
        private static readonly SoundStyle Bite = new("SoADev/Assets/Sounds/Tide/SeaBeastBite")
        {
            Volume = 1f, MaxInstances = 1,
        };

        private static bool _active;
        private static Stage _stage;
        private static int _stageAge, _age;
        private static Vector2 _anchor;         // точка мира, на которую сходится перспектива
        private static float _surfaceY;         // зеркало воды, px мира
        private static float _lowestY;          // ниже не опускается
        private static float _dir;             // 1 — плывёт вправо, -1 — влево
        private static int _pass;
        private static float _passY;
        private static float _aside;            // сдвиг прохода от игрока по высоте, px

        private static Vector3 _head, _heading; // основание черепа и куда смотрит
        private static float _speed;
        private static float _wave;             // фаза волны тела: быстрее плывёт — чаще бьёт хвостом
        private static float _jaw;              // 0 — закрыта, 1 — распахнута
        private static int _away;
        private static Vector2 _spot;           // место, которое плывёт осмотреть, px мира
        private static int _spotAge, _spotsLeft;
        private static int _peer;               // ещё столько тиков всматривается
        private static Vector2 _suspect;        // где, по его мнению, игрок
        private static Vector2 _lookAt;         // куда смотрит, пока всматривается
        private static int _lookIn;
        private static int _heardIn;
        private static bool _hurry;
        private static int _calm;
        private static float _noise;
        private static float _alarm;            // 0 — свет ищет, 1 — нашёл
        private static float _black;            // темнота после укуса
        private static int _blackHold;
        private static bool _swallowed;         // убит укусом: темно до самого возрождения
        private static bool _gone;
        private static float _heart;            // доля пути до следующего удара
        private static float _emerge;           // 0 — всё оно в толще, 1 — ближнее уже поверх мира
        private static int _walled;             // тиков подряд упирается в корабль
        private static int _covered;            // тиков подряд игрок за обшивкой корабля
        private static bool _reaching;          // бросок сквозь пробоину: корабль голову не держит
        private static bool _prowl;             // игрок на корабле: рыщет за кораблём
        private static int _unseen;             // тиков подряд его нет в кадре
        private static bool _counted;
        private static NPC _host;               // моб, которым охоту вызвали (TideBeast), или null

        public static bool Active => _active;

        // 0..1: вода чувствует его. Глушит прибой, гул и музыку, тускнит свет
        public static float Dread { get; private set; }

        // 0..1: насколько близка смерть. Сердце, края кадра
        public static float Danger { get; private set; }

        // Вспыхивает на ударе сердца и гаснет: в такт ему сжимается кадр
        public static float HeartPulse { get; private set; }

        // 0..1: нашло. Свет красный — и кадр тоже
        public static float Alarm => _active ? _alarm : 0f;

        public override void OnWorldLoad()
        {
            Reset();
            ResetWoods();
        }

        public override void OnWorldUnload() => Reset();

        private static void Reset()
        {
            _active = false;
            _lair = _woods = _siege = _spotted = false;
            _chase = 0;
            _host = null;
            _counted = _gone = _reaching = _prowl = _spat = _blind = false;
            _age = 0;
            _wave = 0f;
            _jaw = 0.12f;
            _shut = 0f;
            _emerge = 0f;
            _calm = _unseen = _walled = _covered = 0;
            _noise = 0f;
            _heart = 1f;
            Dread = 0f;
            Danger = 0f;
            HeartPulse = 0f;
            _black = 0f;
            _blackHold = 0;
            _swallowed = false;
            StopFling();
            ResetMind();
            ResetLight();
        }

        #region Появление

        // Может ли оно прийти само: игрок в толще порта, не на корабле, и никто другой его не бьёт
        internal static bool CanHunt(Player player)
        {
            if (TideAtmosphere.Submersion < 0.5f || TideAtmosphere.DepthLevel > 0.95f || Main.CurrentFrameFlags.AnyActiveBossNPC)
                return false;
            Point tile = player.Center.ToTileCoordinates();
            return !SightZoneSystem.Contains(tile.X, tile.Y) && !SunkenShipSystem.Area.Contains(tile);
        }

        // Охота, вызванная мобом (TideBeast): идёт ли она ещё и где голова. null — его самого сейчас нет
        internal static bool HostedBy(NPC npc) => _active && _host == npc;

        internal static Vector2? HeadAt => _active && !Hidden ? Apparent(_head) : null;

        // Моба убрали — зверь уходит: из кадра своим ходом, а если его не видно, охоты просто больше нет
        private static void CheckHost()
        {
            if (_host == null || _host.active && _host.ModNPC is TideBeast)
                return;
            _host = null;
            if (Hidden)
                _active = false;
            else if (_stage != Stage.Leave)
                Enter(Stage.Leave);
        }

        // Начать охоту. false — здесь ему негде плыть. counted — идёт в счёт встреч, host — моб, которым вызвали
        public static bool TryStart(Player player, bool counted = false, NPC host = null)
        {
            if (_active || player.dead || TideAtmosphere.Presence < 0.7f || !NobodysShoreWorldData.HasBounds)
                return false;
            if (!FindSurface(player.Center.X, out float surface))
                return false;

            float lowest = Math.Min(NobodysShoreWorldData.ZoneBottomY[0] * 16f, (float)(Main.worldSurface * 16f)) - 60f;
            if (surface + 400f > lowest || player.Center.Y > lowest + 200f)
                return false;
            if (WaterShare(MathHelper.Clamp(player.Center.Y, surface + 100f, lowest)) < 0.4f)
                return false;

            Reset();
            _surfaceY = surface;
            _lowestY = lowest;
            _anchor = new Vector2(player.Center.X, MathHelper.Clamp(player.Center.Y, surface + 160f, lowest));
            _dir = Main.rand.NextBool() ? 1f : -1f;
            _pass = 0;
            _counted = counted;
            _host = host;
            BuildRefuge();
            Enter(Stage.Omen);
            _active = true;

            TideFishSchools.Scare(player.Center + new Vector2(-_dir * 900f, 300f), 4000f);
            return true;
        }

        private static bool FindSurface(float x, out float surface)
        {
            for (int i = 0; i < 24; i++)
            {
                float side = (i & 1) == 0 ? 1f : -1f;
                if (TideFishSchools.TideSurfaceAt(x + side * i * 48f, out surface))
                    return true;
            }
            surface = 0f;
            return false;
        }

        // Доля кадра по ширине, где на этой высоте открытая вода
        private static float WaterShare(float worldY)
        {
            int y = (int)(worldY / 16f);
            if (y < 1 || y >= Main.maxTilesY - 1)
                return 0f;
            const int Samples = 24;
            int wet = 0;
            float left = Main.LocalPlayer.Center.X - HalfView;
            for (int i = 0; i < Samples; i++)
            {
                int x = (int)((left + (i + 0.5f) * HalfView * 2f / Samples) / 16f);
                if (x < 1 || x >= Main.maxTilesX - 1)
                    continue;
                Tile tile = Main.tile[x, y];
                if (!SightVision.BlocksSight(x, y) && tile.LiquidAmount > 128 && tile.LiquidType == LiquidID.Water)
                    wet++;
            }
            return wet / (float)Samples;
        }

        private static float HalfView => Main.screenWidth / 2f;

        #endregion

        #region Корабль

        // Куда ему нельзя: силуэт корабля столбец за столбцом. В старых мирах границы корабля не
        // сохранены — там их дают зоны зрения в его помещениях и постройка вокруг алтаря в трюме
        private const int RefugeHullTiles = 3;      // обшивка вокруг зон зрения
        private const float RefugeGapPx = 120f;     // запас над палубой
        private const float SurfaceGapPx = 130f;    // и под поверхностью
        private const float ShipDepth = 620f;       // глубже оно уже позади корабля, а не в нём
        private const int WalledTicks = 24;         // столько бьётся о борт и бросает

        private const int OldShipHalfWidth = 72, OldShipAbove = 80, OldShipBelow = 14;   // от алтаря, тайлов

        private static int _refugeLeft;
        private static short[] _refugeTop = Array.Empty<short>();
        private static short[] _refugeBottom = Array.Empty<short>();

        private static void BuildRefuge()
        {
            int a = NobodysShoreWorldData.EdgeX;
            int b = a + NobodysShoreWorldData.InlandDir * NobodysShoreWorldData.ZoneWidth[0];
            int left = Math.Clamp(Math.Min(a, b) - 60, 1, Main.maxTilesX - 2), right = Math.Clamp(Math.Max(a, b) + 60, 1, Main.maxTilesX - 2);
            int top = Math.Max((int)(_surfaceY / 16f) - 40, 1), bottom = Math.Min((int)(_lowestY / 16f) + 20, Main.maxTilesY - 2);

            int width = right - left + 1;
            _refugeLeft = left;
            _refugeTop = new short[width];
            _refugeBottom = new short[width];
            Array.Fill(_refugeTop, short.MaxValue);
            Array.Fill(_refugeBottom, (short)-1);

            void Cover(int x, int from, int to)
            {
                int i = x - left;
                if (i < 0 || i >= width)
                    return;
                _refugeTop[i] = (short)Math.Min(_refugeTop[i], from);
                _refugeBottom[i] = (short)Math.Max(_refugeBottom[i], to);
            }

            Rectangle ship = SunkenShipSystem.Area;
            for (int x = ship.Left; x < ship.Right; x++)
                if (SunkenShipSystem.ColumnAt(x, out int from, out int to))
                    Cover(x, from, to);

            bool zones = SightZoneSystem.Count > 0;
            int altar = ModContent.TileType<CrabRoyalAltar_tile>();
            // Алтарь можно и унести: корабль — вокруг самого глубокого
            Point keel = Point.Zero;
            for (int x = left; x <= right; x++)
            {
                for (int y = top; y <= bottom; y++)
                {
                    if (zones && SightZoneSystem.Contains(x, y))
                        for (int dx = -RefugeHullTiles; dx <= RefugeHullTiles; dx++)
                            Cover(x + dx, y - RefugeHullTiles, y + RefugeHullTiles);
                    if (y > keel.Y && Main.tile[x, y].HasTile && Main.tile[x, y].TileType == altar)
                        keel = new Point(x, y);
                }
            }

            if (SunkenShipSystem.Placed || keel.Y * 16f < _surfaceY + 300f)
                return;
            // Борта, палубы и паруса — стены, какие ставит только строитель
            for (int x = keel.X - OldShipHalfWidth; x <= keel.X + OldShipHalfWidth; x++)
                for (int y = Math.Max(keel.Y - OldShipAbove, 1); y <= Math.Min(keel.Y + OldShipBelow, Main.maxTilesY - 2); y++)
                    if (WorldGen.InWorld(x, y, 1) && Main.wallHouse[Main.tile[x, y].WallType])
                        Cover(x, y - 1, y + 1);
        }

        private static bool InRefuge(int x, int y)
        {
            int i = x - _refugeLeft;
            return i >= 0 && i < _refugeTop.Length && y >= _refugeTop[i] && y <= _refugeBottom[i];
        }

        private static bool InRefuge(Vector2 world) => InRefuge((int)(world.X / 16f), (int)(world.Y / 16f));

        // Ниже этой высоты голове нельзя на всём отрезке: дно зоны или палуба
        private static float FloorBetween(float fromX, float toX)
        {
            float floor = _lowestY;
            int from = (int)(Math.Min(fromX, toX) / 16f) - _refugeLeft, to = (int)(Math.Max(fromX, toX) / 16f) - _refugeLeft;
            for (int i = Math.Max(from, 0); i <= Math.Min(to, _refugeTop.Length - 1); i++)
                if (_refugeTop[i] != short.MaxValue)
                    floor = Math.Min(floor, _refugeTop[i] * 16f - RefugeGapPx);
            return floor;
        }

        #endregion

        #region След

        // Где прошла голова. Тело идёт по этим точкам, хвост — по самым старым
        private const int TrailSize = 1024;         // степень двойки
        private const float TrailStep = 6f;
        private static Vector3[] _trail = new Vector3[TrailSize];
        private static float[] _trailAt = new float[TrailSize];
        private static int _trailCount;
        private static float _traveled;             // путь головы, px

        private static void StartTrail()
        {
            _traveled = 0f;
            _trailCount = 1;
            _trail[0] = _head;
            _trailAt[0] = 0f;
        }

        private static void PushTrail()
        {
            int last = (_trailCount - 1) & (TrailSize - 1);
            if (_traveled - _trailAt[last] < TrailStep)
                return;
            int next = _trailCount & (TrailSize - 1);
            _trail[next] = _head;
            _trailAt[next] = _traveled;
            _trailCount++;
        }

        // Точка следа на расстоянии distance от начала; за концами — по прямой дальше
        private static Vector3 PathPoint(float distance)
        {
            if (distance >= _traveled)
                return _head + _heading * (distance - _traveled);

            int newest = _trailCount - 1, oldest = Math.Max(_trailCount - TrailSize, 0);
            if (distance >= _trailAt[newest & (TrailSize - 1)])
            {
                float from = _trailAt[newest & (TrailSize - 1)];
                return Vector3.Lerp(_trail[newest & (TrailSize - 1)], _head, (distance - from) / Math.Max(_traveled - from, 0.001f));
            }
            if (distance <= _trailAt[oldest & (TrailSize - 1)] || newest == oldest)
            {
                Vector3 first = _trail[oldest & (TrailSize - 1)];
                Vector3 second = newest > oldest ? _trail[(oldest + 1) & (TrailSize - 1)] : _head + _heading;
                return first - SafeUnit(second - first, _heading) * (_trailAt[oldest & (TrailSize - 1)] - distance);
            }

            int low = oldest, high = newest;
            while (high - low > 1)
            {
                int mid = (low + high) / 2;
                if (_trailAt[mid & (TrailSize - 1)] <= distance)
                    low = mid;
                else
                    high = mid;
            }
            float a = _trailAt[low & (TrailSize - 1)], b = _trailAt[high & (TrailSize - 1)];
            return Vector3.Lerp(_trail[low & (TrailSize - 1)], _trail[high & (TrailSize - 1)], b > a ? (distance - a) / (b - a) : 0f);
        }

        private static float Depth(Vector3 p) => Math.Max(p.Z, -Focal * 0.4f);

        private static float ScaleAt(Vector3 p) => Focal / (Focal + Depth(p));

        // Где это видно, px мира
        private static Vector2 Apparent(Vector3 p) => _anchor + new Vector2(p.X, p.Y) * ScaleAt(p);

        // Обратно: какая точка на глубине z видна в этом месте мира
        private static Vector3 Place(Vector2 world, float z)
        {
            Vector2 flat = (world - _anchor) * ((Focal + z) / Focal);
            return new Vector3(flat.X, flat.Y, z);
        }

        private static float Visibility(Vector3 p) => MaxVisibility * MathF.Exp(-Math.Max(Depth(p), 0f) / HazePx);

        #endregion

        #region Тик

        public override void PostUpdateEverything()
        {
            if (Main.dedServ || Main.gameMenu || Main.gamePaused)
                return;

            // Уходя, отпускает воду не сразу: пока хвост в кадре — тишина
            bool near = _active && !Lulling && !(_stage == Stage.Leave && _unseen > 0);
            float dread = !near ? 0f : _stage is Stage.Sleep or Stage.Return ? SleepDread : 1f;
            Dread = Toward(Dread, dread);
            Hush = Toward(Hush, Lulling || AltarScare.Running ? 1f : dread);
            HeartPulse = HeartPulse > 0.01f ? HeartPulse * 0.90f : 0f;
            UpdateBlack();
            UpdateFling(Main.LocalPlayer);

            if (_active)
                CheckHost();
            UpdateWoods(Main.LocalPlayer);
            if (!_active)
                CheckLair(Main.LocalPlayer);
            if (_active)
                Advance();
            else
                Danger = Math.Max(Danger - 0.01f, 0f);
            if (_woods && !_active)
                EndProwl();
        }

        // Накрывает быстро, отпускает медленно
        private static float Toward(float value, float goal)
            => value < goal ? Math.Min(value + 1f / DreadInTicks, goal) : Math.Max(value - 1f / DreadOutTicks, goal);

        private static void Enter(Stage stage)
        {
            // Из логова уходит, только потеряв глаз
            if (_lair && stage == Stage.Leave && !_blind)
            {
                _bedAt = 0;
                stage = Stage.Return;
            }
            _stage = stage;
            _stageAge = 0;
            _covered = 0;
            _reaching = false;
            if (stage != Stage.Search)
                SetMood(Mood.Seek);
        }

        private static void Advance()
        {
            _age++;
            _stageAge++;

            Player player = Main.LocalPlayer;
            if (!player.active || !TideFishSchools.Enabled)
            {
                _active = false;
                return;
            }

            if (_woods && _age % SpanInterval == 0)
                MeasureWoods(player);

            if (Hidden)
            {
                UpdateHidden(player);
                UpdateHeart(player);
                return;
            }

            if (_lair)
                WatchLair(player);
            else if (_stage != Stage.Leave && (player.dead || Strayed(player)))
                Enter(Stage.Leave);

            WatchSiege(player);
            ListenTo(player);
            UpdateChase(player);
            switch (_stage)
            {
                case Stage.Sleep:
                    UpdateSleep(player);
                    UpdateLight(player);
                    UpdateHeart(player);
                    return;
                case Stage.Wake: UpdateWake(player); break;
                case Stage.Return: UpdateReturn(player); break;
                case Stage.Far: UpdateFar(player); break;
                case Stage.Search: UpdateSearch(player); break;
                case Stage.Notice: UpdateNotice(player); break;
                case Stage.Lunge: UpdateLunge(player); break;
                case Stage.Chew: UpdateChew(player); break;
                case Stage.Choke: UpdateChoke(player); break;
                case Stage.Leave: UpdateLeave(player); break;
            }
            Swim();
            UpdateLight(player);
            // Над водой его не достать и не увидеть: свет кончается у поверхности
            if (_stage is Stage.Search && _calm == 0 && player.Center.Y > _surfaceY && (_exposure >= 1f || Touches(player)))
                Notice(player);
            UpdateHeart(player);

            if (_age % FishScareInterval == 0)
                TideFishSchools.Scare(Apparent(_head), 900f);
        }

        // Ушёл из порта (или из леса, если охота там), нырнул в следующую зону или начал бой — охота не продолжается
        private static bool Strayed(Player player)
            => TideAtmosphere.Presence < 0.3f || Main.CurrentFrameFlags.AnyActiveBossNPC
            || (_woods ? TideAtmosphere.DepthLevel is < WoodsTopDepth or > WoodsBottomDepth : TideAtmosphere.DepthLevel > 1.15f);

        // Громко плывёт или дерётся — слышит. Затаился — забывает
        private static void ListenTo(Player player)
        {
            // Полёт из пасти — не шум игрока
            bool loud = _fling <= 0 && (SwimSpeed(player) > NoisySpeed || player.itemAnimation > 0 && player.HeldItem.ModItem is not Slingshot);
            _noise = loud ? Math.Min(_noise + 0.05f, 1f) : Math.Max(_noise - 0.005f, 0f);
            if (_calm > 0)
                _calm--;
        }

        // Струя жемчужины глубины гремит на весь лес, даже если сам игрок замер
        public static void HearJet() => _noise = 1f;

        // Его не видно: предвестие и паузы между проходами
        private static void UpdateHidden(Player player)
        {
            if (player.dead || Strayed(player))
            {
                _active = false;
                return;
            }
            if (Lulling)
                return;
            if (_age % FishScareInterval == 0)
                TideFishSchools.Scare(player.Center, 2500f);
            if (_stage == Stage.Lull)
            {
                UpdateLull(player);
                return;
            }

            bool omen = _stage == Stage.Omen;
            if (omen && _stageAge == OmenRoarAt)
                SoundEngine.PlaySound(DistantRoar, player.Center + new Vector2(-_dir * 900f, 350f));
            if (!omen && _stageAge == _away - GrowlLead)
                SoundEngine.PlaySound(DistantRoar with { Volume = 0.5f, Pitch = -0.95f }, player.Center + new Vector2(-_dir * 750f, 100f));
            if (_stageAge >= (omen ? OmenTicks : _away))
                Appear(player);
        }

        // Выплывает из-за края кадра. На месте игрока этого не увидеть: сперва в кадр входит свет
        private static void Appear(Player player)
        {
            // Точка схода — там, где игрок сейчас: за время пауз он мог уплыть далеко
            _anchor = new Vector2(player.Center.X, MathHelper.Clamp(player.Center.Y, _surfaceY + 160f, _lowestY));
            // С этой стороны корабль до самой поверхности — зайдёт с другой; с обеих — останется вдали
            if (Blocked(player.Center.X - _dir * HalfView))
                _dir = -_dir;
            _prowl = _pass > 0 && InRefuge(player.Center);
            float z = _pass == 0 || KeepsBack(player.Center.X - _dir * HalfView) ? FarDepth : PassDepth[_pass];
            _passY = PassHeight(player, _pass);
            _head = new Vector3(0f, 0f, z);
            _head = Place(new Vector2(player.Center.X - _dir * (HalfView + EnterPx * ScaleAt(_head)), _passY), z);
            _heading = new Vector3(_dir, 0f, 0f);
            _speed = PassSpeed[_pass];
            _peer = 0;
            _hurry = false;
            _heardIn = 0;
            _spotsLeft = _siege ? SiegeStops : PassSpots[_pass];
            // Примерно знает, где игрок, — и от этого места начинает
            _suspect = player.Center + Main.rand.NextVector2Circular(SuspectErrorPx, SuspectErrorPx * 0.6f);
            _unseen = 0;
            _emerge = 0f;
            ResetLight();
            ResetMood();
            StartTrail();
            Enter(_pass == 0 ? Stage.Far : Stage.Search);
            if (_stage == Stage.Search)
                NextSpot(player);
            // Встреча состоялась, только когда его видно: уплыл на предвестии — не считается
            if (_counted && _pass == 0)
                player.GetModPlayer<DeepBeastPlayer>().Meetings++;
        }

        // Высота прохода: мимо игрока, выше или ниже — туда, где больше открытой воды
        private static float PassHeight(Player player, int pass)
        {
            float best = player.Center.Y, bestShare = -1f;
            for (int s = -1; s <= 1; s += 2)
            {
                float aside = s * PassAside[pass] * Main.rand.NextFloat(0.85f, 1.15f);
                float y = ClampHeight(player.Center.Y + aside, player.Center.X - 500f, player.Center.X + 500f);
                // Прижало к поверхности или ко дну вплотную к игроку — та сторона не годится
                float room = Math.Min(Math.Abs(y - player.Center.Y) / PassAside[pass], 1f);
                float share = WaterShare(y) + room + Main.rand.NextFloat(0.25f);
                if (share <= bestShare)
                    continue;
                bestShare = share;
                best = y;
                _aside = y - player.Center.Y;
            }
            return best;
        }

        private static float ClampHeight(float y, float fromX, float toX)
        {
            if (BelowPort)
            {
                RoomBounds(fromX, toX, LairFloorGap, out float roof, out float floor);
                return MathHelper.Clamp(y, roof, floor);
            }
            float top = _surfaceY + SurfaceGapPx;
            if (_prowl)
                return MathHelper.Clamp(y, top, Math.Max(_lowestY, top));
            return MathHelper.Clamp(y, top, Math.Max(FloorBetween(fromX, toX), top));
        }

        private static void UpdateFar(Player player)
        {
            SwimAcross(player, FarTurn);
            NextIfGone(player);
        }

        // Не проплывает мимо, а ищет: место за местом, каждый раз на новой высоте
        private static void UpdateSearch(Player player)
        {
            if (_heardIn > 0)
                _heardIn--;
            bool busy = Ponder(player);
            // Осмотрело всё — уходит за кадр той стороной, куда смотрит
            if (!busy && _spotsLeft <= 0 && _lair)
                StartRound(player);
            if (!busy && _spotsLeft <= 0)
            {
                if (_siege)
                    TurnFromShelter();
                SwimAcross(player, NearTurn);
                NextIfGone(player);
                return;
            }
            if (Math.Abs(_heading.X) > 0.3f)
                _dir = Math.Sign(_heading.X);
            if (busy)
                return;

            Investigate(player);
            if (_peer > 0)
            {
                Peer(player);
                return;
            }

            Vector2 at = Apparent(_head);
            float left = Vector2.Distance(at, _spot);
            _spotAge++;
            if (left < SpotReachPx)
            {
                if (_siege && TurnsCorner())
                    return;
                _peer = _pass == ReturnPass ? Main.rand.Next(ReturnPeerMinTicks, ReturnPeerMaxTicks) : Main.rand.Next(PeerMinTicks, PeerMaxTicks);
                _lookIn = 0;
                PlanListen();
                return;
            }
            if (_spotAge > SpotTimeout)
            {
                if (_siege)
                    EndPeer(player);    // сюда не протиснуться — дальше по кругу
                else
                    NextSpot(player);
                return;
            }
            SwimToSpot(at, left, _hurry ? HeardHurry : 1f);
        }

        private static void SwimToSpot(Vector2 at, float left, float hurry, float deepest = 0f)
        {
            // Место за спиной — разворот петлёй через глубину: вблизи зрителя такое тело не развернуть
            Vector2 way = (_spot - at) / Math.Max(left, 1f);
            float behind = MathHelper.Clamp(0.25f - way.X * _heading.X - way.Y * _heading.Y, 0f, 1f);
            float depth = KeepsBack(at.X) ? PassDepth[0] : Math.Max(PassDepth[_pass] + TurnDepthPx * behind, deepest);
            var aim = new Vector2(_spot.X, ClampHeight(_spot.Y, at.X, at.X + MathHelper.Clamp(_spot.X - at.X, -900f, 900f)));
            float speed = PassSpeed[_pass] * hurry * (_prowl ? ProwlHurry : 1f);
            Steer(Place(aim, depth), MathHelper.Lerp(PeerSpeed * 2f, speed, MathHelper.Clamp((left - SpotReachPx * 0.5f) / 260f, 0f, 1f)), NearTurn, 0.05f);
            _jaw = MathHelper.Lerp(_jaw, 0.16f + 0.05f * MathF.Sin(_age * 0.03f), 0.05f);
        }

        // Зависло у места: взгляд рывками обходит воду вокруг, голова тянется за ним
        private static void Peer(Player player)
        {
            if (TimeToListen())
            {
                StartListen();
                return;
            }
            if (--_lookIn <= 0)
            {
                _lookIn = Main.rand.Next(24, 42);
                float spread = MathHelper.Lerp(_siege ? SiegeSpread : 430f, 130f, Math.Max(_noise, 0.5f * _exposure));
                _lookAt = _suspect + Main.rand.NextVector2Circular(spread * 1.4f, spread);
            }
            Vector2 at = Apparent(_head);
            Vector2 look = (_lookAt - at).SafeNormalize(new Vector2(_dir, 0f));
            float y = ClampHeight(at.Y + look.Y * 400f, at.X, at.X + look.X * 400f);
            Steer(Place(new Vector2(at.X + look.X * 400f, y), KeepsBack(at.X) ? PassDepth[0] : PassDepth[_pass]), PeerSpeed, PeerTurn, 0.09f);
            _jaw = MathHelper.Lerp(_jaw, 0.30f + 0.08f * MathF.Sin(_age * 0.11f), 0.06f);

            if (!TurnsToShelter() && --_peer <= 0)
                EndPeer(player);
        }

        private static void EndPeer(Player player)
        {
            if (OwesListen())
            {
                if (LampVisible || ++_owedTries > OweTries)
                    StartListen();
                else
                    NextSpot(player);
                return;
            }
            _peer = 0;
            _spotsLeft--;
            _hurry = false;
            if (_spotsLeft > 0)
                NextSpot(player);
        }

        // Услышало — бросает всё и плывёт туда, откуда шум. Внутрь корабля слух не ведёт
        private static void Investigate(Player player)
        {
            if (_noise < HeardNoise || _calm > 0 || Sheltered(player))
                return;
            if (_siege)
            {
                RushToNoise(player);
                return;
            }
            _suspect = player.Center;
            Vector2 at = Apparent(_head);
            Vector2 back = at - player.Center;
            float distance = back.Length();
            if (distance < HeardStopPx)
            {
                // Рядом: замирает и смотрит
                if (_peer <= 0)
                {
                    _peer = PeerMinTicks;
                    _lookIn = 0;
                }
                return;
            }
            if (_heardIn <= 0)
                SoundEngine.PlaySound(DistantRoar with { Volume = 0.7f, Pitch = -0.5f }, Vector2.Lerp(player.Center, at, 0.5f));
            _heardIn = HeardCooldown;
            // Пока шумит — идёт по пятам, а не к месту, где услышало впервые
            _spot = player.Center + back / distance * (HeardStopPx - SpotReachPx);
            if (_lair)
                _spot.X = ClampToLair(_spot.X);
            _spot.Y = ClampHeight(_spot.Y, _spot.X - 200f, _spot.X + 200f);
            _spotAge = 0;
            _peer = 0;
            _hurry = true;
        }

        // Следующее место: рядом с тем, где подозревает игрока, на другой высоте и так, чтобы оттуда
        // было что видно. С каждым местом подозрение вернее
        private static void NextSpot(Player player)
        {
            _spotAge = 0;
            if (_siege)
            {
                NextStop();
                return;
            }
            _prowl = InRefuge(player.Center);
            _suspect = Vector2.Lerp(_suspect, player.Center, _chase > 0 ? ChaseScent : PassScent[_pass]);
            Vector2 at = Apparent(_head);
            float best = float.MinValue;
            float halfHeight = Main.screenHeight / 2f - 120f;
            for (int i = 0; i < 24; i++)
            {
                Vector2 p = _suspect + new Vector2(Main.rand.NextFloat(220f, 680f) * (Main.rand.NextBool() ? 1f : -1f),
                    Main.rand.NextFloat(-440f, 440f));
                p.X = MathHelper.Clamp(p.X, player.Center.X - HalfView + 160f, player.Center.X + HalfView - 160f);
                p.Y = MathHelper.Clamp(p.Y, player.Center.Y - halfHeight, player.Center.Y + halfHeight);
                if (_lair)
                    p.X = ClampToLair(p.X);
                p.Y = ClampHeight(p.Y, p.X - 200f, p.X + 200f);

                float score = Main.rand.NextFloat(0.6f);
                if (_prowl ? RockAt((int)(p.X / 16f), (int)(p.Y / 16f))
                    : Blocked(p.X) || InRefuge(p) || SightVision.BlocksSight((int)(p.X / 16f), (int)(p.Y / 16f)))
                    score -= 3f;
                float clear = DistanceToSegment(player.Center, at, p);
                if (clear < SpotClearPx)
                    score -= 2.5f * (1f - clear / SpotClearPx) + 0.5f;
                float way = Vector2.Distance(at, p);
                if (way < 320f)
                    score -= 1.5f;
                score += Math.Min(Math.Abs(p.Y - at.Y) / 300f, 1f) * 1.3f;      // не по линейке
                if ((p.X - at.X) * _heading.X < 0f)
                    score -= 0.5f;                                             // разворот — иногда
                float view = Vector2.Distance(p, _suspect);
                if (view > 240f && view < PeerLength * 0.8f)
                    score += 0.8f;
                if (!_prowl && SeesThrough(p, _suspect))
                    score += 0.7f;
                if (score <= best)
                    continue;
                best = score;
                _spot = p;
            }
        }

        private static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float t = MathHelper.Clamp(Vector2.Dot(p - a, ab) / Math.Max(ab.LengthSquared(), 1f), 0f, 1f);
            return Vector2.Distance(p, a + ab * t);
        }

        // Ушло за край целиком — пауза и следующий проход. После последнего — насовсем
        private static void NextIfGone(Player player)
        {
            _unseen = OnScreen() ? 0 : _unseen + 1;
            if (_unseen < 2 || _stageAge < 240)
                return;
            if (_pass >= FinalPass)
            {
                if (ComesBack(player))
                    StartLull();
                else
                    _active = false;
                return;
            }
            _pass++;
            if (Main.rand.NextBool())
                _dir = -_dir;
            _away = Main.rand.Next(AwayMinTicks, AwayMaxTicks);
            Enter(Stage.Away);
        }

        private static float Beyond(Player player) => (Apparent(_head).X - player.Center.X) * _dir - HalfView;

        // Над палубой не протиснуться — обходит корабль далеко позади, свет оттуда не достаёт
        private static bool Blocked(float x)
            => !BelowPort && FloorBetween(x - _dir * 300f, x + _dir * 1300f) < _surfaceY + SurfaceGapPx;

        private static bool KeepsBack(float x) => _prowl || Blocked(x);

        private static void SwimAcross(Player player, float turn)
        {
            Vector2 at = Apparent(_head);
            float y = ClampHeight(_passY, at.X, at.X + _dir * 900f);
            Vector2 aim = new(Math.Max((player.Center.X + _dir * (HalfView + 900f)) * _dir, (at.X + _dir * 500f) * _dir) * _dir, y);
            float speed = PassSpeed[_pass];
            if (Beyond(player) > 60f)
                speed *= HurryOff;
            bool blocked = KeepsBack(at.X);
            if (blocked)
                aim.X = at.X + _dir * 420f;     // вглубь — сразу, а не к дальнему краю
            Steer(Place(aim, blocked || _pass == 0 ? FarDepth : PassDepth[_pass]), speed, turn, 0.04f);
            _jaw = MathHelper.Lerp(_jaw, 0.14f + 0.05f * MathF.Sin(_age * 0.03f), 0.05f);
        }

        private static void Notice(Player player)
        {
            Enter(Stage.Notice);
            _spotted = true;
            _siege = false;
            _exposure = 1f;
            SoundEngine.PlaySound(HuntRoar, Vector2.Lerp(player.Center, Apparent(_head), 0.5f));
            ScreenShake.Punch(player.Center, new Vector2(0f, 1f), 9f, 7f, 45, uniqueIdentity: "SoADeepBeast");
        }

        // Замерло и раскрывает пасть: последнее, что успеваешь понять
        private static void UpdateNotice(Player player)
        {
            Steer(LungeTarget(player), 0.8f, 0.07f, 0.2f);
            _jaw = MathHelper.Lerp(_jaw, 1f, 0.14f);
            _emerge = Math.Min(_emerge + 1f / NoticeTicks, 1f);
            if (TookCover(player) || OutOfReach(player))
                LoseHim();
            else if (_stageAge >= NoticeTicks)
                Enter(Stage.Lunge);
        }

        // Корабль спасает, только если за обшивкой держаться, а не мелькнуть мимо балки
        private static bool TookCover(Player player)
        {
            _covered = Sheltered(player) ? _covered + 1 : 0;
            return _covered >= CoverTicks;
        }

        private static void UpdateLunge(Player player)
        {
            _reaching = _behind || InRefuge(player.Center);
            Vector3 mouth = _head + _heading * (HeadLength * 0.55f);
            if (Math.Abs(mouth.Z) < BiteDepth && Vector2.DistanceSquared(Apparent(mouth), player.Center) < BitePx * BitePx)
            {
                Swallow(player);
                return;
            }

            // Корабль его не пускает (Swim), кроме как в пробоину, за которой видно игрока. Прижаться к борту
            // снаружи — не спасение, укрыться за обшивкой — спасение
            if (TookCover(player) || _walled > WalledTicks || OutOfReach(player))
            {
                _speed = Math.Min(_speed, 4f);
                LoseHim();
                _dir = Apparent(_head).X >= player.Center.X ? 1f : -1f;     // и разворачивается прочь
                return;
            }
            // Выскочил высоко из воды, не догнало — сегодня повезло
            if (_stageAge > LungeTicks || player.Center.Y < _surfaceY - LeapPx - 60f && _stageAge > 50)
            {
                LoseHim();
                return;
            }

            float speed = Math.Min(LungeStart + _stageAge * LungeGain, LungeMax);
            Steer(LungeTarget(player), speed, Math.Min(0.06f + _stageAge * 0.005f, 0.24f), 0.4f);
            _jaw = 1f;
            if (_age % 3 == 0)
                ScreenShake.Punch(player.Center, Main.rand.NextVector2Unit(), 3.5f, 9f, 8, uniqueIdentity: "SoADeepBeastRush");
        }

        private static Vector3 LungeTarget(Player player)
        {
            Vector2 at = player.Center;
            at.Y = Math.Max(at.Y, _surfaceY - LeapPx);
            return Place(at, 0f);
        }

        private static void LoseHim()
        {
            _missed = true;
            Enter(_pass >= FinalPass && !_lair || OutOfReach(Main.LocalPlayer) ? Stage.Leave : Stage.Search);
            _dir = _heading.X >= 0f ? 1f : -1f;
            _exposure = 0f;
            _calm = CalmTicks;
            _peer = 0;
            _spotsLeft = 0;     // упустило — этот проход окончен
            SoundEngine.PlaySound(HuntRoar with { Volume = 0.6f, Pitch = -0.45f }, Apparent(_head));
        }

        private static void Swallow(Player player)
        {
            Vector2 at = player.Center;
            _black = 1f;
            _blackHold = 42;
            _jaw = 0f;
            _dir = _heading.X >= 0f ? 1f : -1f;
            SoundEngine.PlaySound(Bite, at);
            ScreenShake.Punch(at, _heading.X >= 0f ? Vector2.UnitX : -Vector2.UnitX, 20f, 8f, 40, uniqueIdentity: "SoADeepBeast");
            for (int i = 0; i < 60; i++)
                Dust.NewDustPerfect(at + Main.rand.NextVector2Circular(22f, 26f), DustID.Blood,
                    Main.rand.NextVector2Circular(7f, 5f) + new Vector2(_dir * 5f, 0f), 60, default, Main.rand.NextFloat(1.2f, 2.2f));

            BiteHurt(player);
            if (!player.dead)
            {
                StartChew(at);
                return;
            }
            _swallowed = true;
            Enter(Stage.Leave);
            // Дальше по курсу корабль: в темноте его обойдут, и когда она спадёт, вода уже пуста
            _gone = InRefuge(at) || ShipAhead(at.X);
        }

        private static bool ShipAhead(float x)
        {
            int from = (int)(Math.Min(x, x + _dir * BodyLength) / 16f) - _refugeLeft, to = (int)(Math.Max(x, x + _dir * BodyLength) / 16f) - _refugeLeft;
            for (int i = Math.Max(from, 0); i <= Math.Min(to, _refugeTop.Length - 1); i++)
                if (_refugeTop[i] != short.MaxValue)
                    return true;
            return false;
        }

        private static void UpdateLeave(Player player)
        {
            if (_gone && _stageAge > 8)
            {
                _active = false;
                return;
            }
            _jaw = MathHelper.Lerp(_jaw, 0.1f, _blackHold > 0 ? 0f : 0.04f);
            Vector2 at = Apparent(_head);
            float y = ClampHeight(_passY + 420f, at.X, at.X + _dir * 900f);
            Steer(Place(new Vector2(at.X + _dir * 1400f, y), KeepsBack(at.X) ? PassDepth[0] : 620f), LeaveSpeed, _spat && _stageAge < SpitTurnTicks ? SpitTurn : 0.02f, 0.03f);

            // Кончилось, когда за краем весь — с хвостом
            _unseen = OnScreen() ? 0 : _unseen + 1;
            if (_unseen > 60)
                _active = false;
        }

        private static bool OnScreen()
        {
            for (int i = 0; i <= 24; i++)
            {
                Vector3 p = PathPoint(_traveled + HeadLength - (BodyLength + HeadLength) * i / 24f);
                Vector2 screen = Apparent(p) - Main.screenPosition;
                float margin = 130f * ScaleAt(p) + 20f;
                if (screen.X > -margin && screen.X < Main.screenWidth + margin && screen.Y > -margin && screen.Y < Main.screenHeight + margin)
                    return true;
            }
            return false;
        }

        // Повернуть к цели не больше чем на turn и прибавить или сбросить ход
        private static void Steer(Vector3 target, float speed, float turn, float ease)
        {
            _speed = MathHelper.Lerp(_speed, speed, ease);
            Vector3 want = SafeUnit(target - _head, _heading);
            float dot = MathHelper.Clamp(Vector3.Dot(_heading, want), -1f, 1f);
            // Назад разворачивается через глубину, а не на месте. В поиске и по пути на лежбище — прочь от зрителя
            if (dot < -0.85f)
            {
                want = SafeUnit(want + new Vector3(0f, 0f, _stage != Stage.Search && _stage != Stage.Return && target.Z < _head.Z ? -1.4f : 1.4f), want);
                dot = MathHelper.Clamp(Vector3.Dot(_heading, want), -1f, 1f);
            }
            float angle = MathF.Acos(dot);
            _heading = angle <= turn ? want : SafeUnit(Vector3.Lerp(_heading, want, turn / angle), want);
            // В логове ближе лежбища не всплывает: у самых глаз оно разворачивалось бы на весь экран
            if (_lair && _stage != Stage.Lunge && _head.Z < LairNearest && _heading.Z < 0f)
                _heading = SafeUnit(new Vector3(_heading.X, _heading.Y, 0.05f), want);
        }

        private static void Swim()
        {
            // Гребёт толчками, в такт волне тела
            float stroke = 1f + 0.10f * MathF.Sin(_wave);
            _wave += WaveSpeed * MathHelper.Clamp(_speed / PassSpeed[1], 0.45f, 2.4f);
            float step = _speed * stroke;
            Vector3 next = _head + _heading * step;
            if (!_reaching && next.Z < ShipDepth && InRefuge(Apparent(next + _heading * (HeadLength * 0.5f))))
            {
                // Борт: ближе не подойти. Отступает в глубину, на экране — с того же места
                _walled++;
                next = Place(Apparent(_head), _head.Z + MathHelper.Clamp(step * 0.6f, 5f, 16f));
                if (_stage != Stage.Lunge)
                    _heading = SafeUnit(_heading + new Vector3(0f, -0.05f, 0.35f), _heading);
            }
            else
                _walled = 0;
            _traveled += Vector3.Distance(_head, next);
            _head = next;

            // Палуба и дно: мягко выталкивает вверх, как бы ни рулило. Вдали оно за кораблём, а не в нём
            PushTrail();
            if (_reaching || !_lair && _head.Z > TouchDepth * 1.4f)
                return;
            Vector2 at = Apparent(_head);
            float roof = _surfaceY + SurfaceGapPx * 0.6f, floor;
            if (BelowPort)
                RoomBounds(at.X - 60f, at.X + 60f, _stage == Stage.Return ? LieFloorGap : LairFloorGap, out roof, out floor);
            else
                floor = Math.Max(FloorBetween(at.X - 120f, at.X + _dir * 260f), _surfaceY + SurfaceGapPx * 0.5f);
            if (at.Y < roof && _stage != Stage.Lunge)
                _head.Y += Math.Min((roof - at.Y) * 0.12f, 9f) / ScaleAt(_head);
            if (at.Y > floor)
                _head.Y -= (_stage == Stage.Lunge ? at.Y - floor : Math.Min((at.Y - floor) * 0.06f, 7f)) / ScaleAt(_head);
        }

        // Задел ближнюю часть тела в открытой воде. Через блоки и за стеной — не считается. В логове и в лесу ему
        // тесно, и тело проходит над каждым укрытием: там губит только свет
        private static bool Touches(Player player)
        {
            if (BelowPort)
                return false;
            Point tile = player.Center.ToTileCoordinates();
            if (!WorldGen.InWorld(tile.X, tile.Y, 2) || Main.tile[tile.X, tile.Y].WallType > WallID.None || InRefuge(tile.X, tile.Y))
                return false;
            const int Samples = 26;
            for (int i = -2; i <= Samples; i++)
            {
                Vector3 p = PathPoint(_traveled - BodyLength * i / Samples);
                if (p.Z > TouchDepth)
                    continue;
                float reach = Girth(Math.Max(i, 0) / (float)Samples) * ScaleAt(p) + TouchPx;
                Vector2 at = Apparent(p);
                if (Vector2.DistanceSquared(at, player.Center) < reach * reach && SeesThrough(at, player.Center))
                    return true;
            }
            return false;
        }

        private static bool SeesThrough(Vector2 from, Vector2 to)
        {
            float length = Vector2.Distance(from, to);
            int steps = Math.Max((int)(length / 8f), 1);
            for (int i = 0; i <= steps; i++)
            {
                Vector2 p = Vector2.Lerp(from, to, i / (float)steps);
                if (SightVision.BlocksSight((int)(p.X / 16f), (int)(p.Y / 16f)))
                    return false;
            }
            return true;
        }

        // 0..1: насколько близко к игроку хоть какая-то его часть. Вдали, в глубине — ещё не рядом
        private static float Nearness(Player player)
        {
            float nearest = float.MaxValue;
            for (int i = 0; i <= 12; i++)
            {
                Vector3 p = PathPoint(_traveled - BodyLength * 0.8f * i / 12f);
                float distance = Vector2.Distance(player.Center, Apparent(p)) + Math.Max(p.Z - PassDepth[2], 0f) * 0.9f;
                nearest = Math.Min(nearest, i == 0 ? distance : distance + 160f);   // голова страшнее хвоста
            }
            return 1f - MathHelper.Clamp((nearest - HeartNearPx) / (HeartFarPx - HeartNearPx), 0f, 1f);
        }

        // Сердце: чем ближе чудовище, тем чаще. Другого звука в эти секунды почти нет
        private static void UpdateHeart(Player player)
        {
            float target = 0f, interval = HeartCalm;
            if (!player.dead)
            {
                bool hidden = Hidden;
                float near = hidden ? 0f : Nearness(player);
                target = _stage switch
                {
                    Stage.Omen => 0.12f * Dread,
                    Stage.Away => 0.22f,
                    Stage.Lull => Lulling ? 0f : LullHeart,
                    Stage.Far => 0.15f + 0.3f * near,
                    Stage.Search => 0.2f + 0.55f * near + 0.45f * _exposure,
                    Stage.Notice or Stage.Lunge => 1f,
                    Stage.Sleep => SleepDanger,
                    Stage.Wake => 0.8f,
                    _ => 0.5f * near,
                };
                if (!hidden)
                    interval = MathHelper.Lerp(HeartFar, HeartClose, MathF.Pow(near, 1.15f));
                if (_stage is Stage.Notice or Stage.Lunge)
                    interval = HeartClose;
                else if (_stage == Stage.Sleep)
                    interval = SleepHeart;
            }
            Danger = MathHelper.Lerp(Danger, MathHelper.Clamp(target, 0f, 1f), 0.06f);
            _alarm = _stage is Stage.Notice or Stage.Lunge ? Math.Min(_alarm + 0.14f, 1f) : MathHelper.Lerp(_alarm, _exposure * 0.8f, 0.2f);

            if (player.dead || Danger < 0.03f)
                return;
            // Счёт идёт долей удара: приблизилось — следующий удар раньше, а не после старой паузы
            _heart += 1f / interval;
            if (_heart < 1f)
                return;
            _heart = 0f;
            HeartPulse = 1f;
            float rush = MathHelper.Clamp((HeartFar - interval) / (HeartFar - HeartClose), 0f, 1f);
            SoundEngine.PlaySound((interval < HeartRacing ? HeartFast : Heart) with
            {
                Volume = MathHelper.Lerp(0.4f, 1f, Math.Max(rush, Danger)), Pitch = 0.18f * rush,
            });
        }

        private static void UpdateBlack()
        {
            // Призрак в хардкоре не возродится никогда: ему темноту отпускаем
            _swallowed &= Main.LocalPlayer.dead && !Main.LocalPlayer.ghost;
            if (_swallowed)
            {
                _black = 1f;
                _blackHold = 0;     // возродился — сразу светлеет
            }
            else if (_blackHold > 0)
                _blackHold--;
            else
                _black = Math.Max(_black - 1f / 70f, 0f);
        }

        // Для взвеси (TideAmbience): где тело толкает воду и куда
        public static int CopyWake(Span<(Vector2 Center, Vector2 Velocity, float Radius, float Strength)> into)
        {
            if (!_active || Hidden)
                return 0;
            int n = 0;
            for (int i = 0; i < into.Length; i++)
            {
                float at = _traveled - BodyLength * 0.6f * i / into.Length;
                Vector3 p = PathPoint(at);
                float vis = Visibility(p);
                if (vis < 0.12f)
                    continue;
                Vector2 here = Apparent(p);
                Vector2 velocity = (Apparent(PathPoint(at + 20f)) - here) / 20f * Math.Min(_speed, 14f);
                into[n++] = (here, velocity, 300f * ScaleAt(p), vis);
            }
            return n;
        }

        #endregion
    }
}
