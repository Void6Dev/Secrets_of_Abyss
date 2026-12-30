using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.GameInput;
using Terraria.ID;
using SoADev.Common.Systems.Fishing;
using SoADev.Common.Systems.JungleLake;
using SoADev.Content.Biomes;

namespace SoADev.Common.UI
{
    // Прибор схватки над поплавком: латунный иллюминатор с катушкой. Всё, что надо знать, — на нём:
    //  - за стеклом дно этого водоёма и рыба на леске: чем ближе улов, тем выше она поднялась;
    //  - три лампы на ободе — куда дёрнуть удочку. Золотая — рывок будет точным, бледная — уже
    //    запоздалый, красная мигает — время вышло; стекло лампы пустеет вместе со временем;
    //  - самоцветы внизу — силы рыбы (золотые — рывки до сундучка);
    //  - катушка: леска на ней прибывает с прогрессом и раскаляется, по ободу ползёт жар,
    //    ручка крутится, пока мотаешь. Рыба выдохлась — рядом мышь с левой кнопкой.
    // С зельем сонара сбоку висит бирка с самим уловом.
    // Схватка кончилась — диафрагма закрывается и показывает улов: звезда за рыбу, вторая за
    // чистую схватку, третья за мастерскую. Лопнула леска — трескается стекло.
    // Размеры — в пикселях мира от центра иллюминатора, всё на сетке арт-пикселя
    public class FishingDevice
    {
        // Порядок строк в PortholeScenes.png
        private enum Water
        {
            Lake,
            Ocean,
            Jungle,
            Snow,
            Corruption,
            Crimson,
            Hallow,
            Cavern,
            Lava,
            Shore,
        }

        private enum Phase
        {
            Hidden,
            Fight,
            Result,
            Lost,
            Leaving,
        }

        private struct Spark
        {
            public Vector2 At;
            public Vector2 Velocity;
            public Color Color;
            public float Gravity;
            public int Life;
            public int Size;
            public bool Inside;
        }

        private const int Px = PixelMask.ArtPixel;

        // Место прибора относительно поплавка и поля до края экрана
        private const float SideShift = 124f;
        private const float Lift = 150f;
        private const float Follow = 0.12f;
        private const float RoomNear = 122f;
        private const float RoomReel = 208f;
        private const float RoomUp = 124f;
        private const float RoomDown = 140f;
        private const float MaxSqueeze = 70f;

        private const int FrameSize = 192;
        private const int LayerSize = 160;
        private const float GlassRadius = 70f;
        private const float BubbleRadius = 62f;
        private const int SurfaceTop = -60;
        private const int SurfaceWidth = 160;
        private const int SurfaceHeight = 22;
        private const int SurfaceFrames = 8;
        private const int WaterTop = -46;

        private const float FishDeep = 30f;
        private const float FishShallow = -20f;
        private const float FishLead = 17f;
        private const float FishRoom = 58f;
        private const float FishDive = 24f;
        private const float ChestAt = 46f;
        private const float ChestStep = 11f;

        private const int LampSize = 46;
        private const int LampOut = 91;
        private const int LampGlassFrom = 10;
        private const int LampGlassLength = 26;
        private const int LampPopTicks = 8;
        private const int LampFlashTicks = 12;

        private const int GemSize = 18;
        private const float GemRadius = 82f;
        private const float GemArcFrom = 62f;
        private const float GemArcStep = 12f;
        private const float GemArcLength = 100f;
        private const int GemFlashTicks = 10;

        private const int ReelSize = 112;
        private const int CrankSize = 152;
        private const int CrankFrames = 24;
        private const int HeatSteps = 14;
        private const int CoilSteps = 5;
        private const float ReelX = 102f;
        private const float ReelY = 70f;

        private const int IrisFrames = 5;
        private const float IrisSpeed = 1f / 12f;
        private const int EnterTicks = 10;
        private const int LeaveTicks = 8;
        private const int ResultTicks = 110;
        private const int PlateTick = 9;
        private const int StarFirstTick = 28;
        private const int StarStepTicks = 9;
        private const int LostTicks = 34;
        private const int PlateFrames = 4;
        private const int PlateFrameTicks = 3;
        private const float HurryFrom = 0.3f;

        private static readonly Color SharpColor = new(255, 208, 71);
        private static readonly Color LateColor = new(206, 236, 248);
        private static readonly Color HurryColor = new(255, 78, 58);
        private static readonly Color HitColor = new(140, 246, 160);
        private static readonly Color RopeLight = new(236, 238, 232);
        private static readonly Color RopeDark = new(150, 160, 172);

        // Леска на катушке по ступеням жара: холодная, тёплая, рыжая, белая
        private static readonly Color[] CoilColors =
            { new(206, 226, 238), new(248, 214, 160), new(255, 168, 78), new(255, 110, 48), new(255, 232, 176) };

        // Поверхность за стеклом: заливка и сетка бликов для каждого водоёма
        private static readonly (Color Fill, Color Light)[] SurfaceColors =
        {
            (new(92, 192, 234), new(196, 242, 252)), (new(102, 222, 238), new(214, 255, 252)), (new(92, 184, 144), new(190, 240, 204)),
            (new(140, 212, 238), new(236, 252, 255)), (new(132, 112, 196), new(206, 190, 244)), (new(200, 92, 76), new(248, 176, 146)),
            (new(164, 212, 252), new(244, 254, 255)), (new(47, 108, 152), new(112, 190, 220)), (new(255, 180, 58), new(255, 246, 180)),
            (new(92, 142, 164), new(176, 212, 220)),
        };

        private static Asset<Texture2D> _frame, _scenes, _surface, _glass, _iris, _lamps, _gems, _reel, _crank, _heatRing, _stars, _rays, _plate, _tag, _mouse;

        private readonly HookedFish _fish = new();
        private readonly List<Spark> _sparks = new();
        private readonly int[] _gemFlash = new int[16];
        private readonly int[] _lampPop = new int[3];
        private readonly int[] _lampFlash = new int[3];
        private readonly bool[] _lampGood = new bool[3];

        private FishingFight _fight;
        private Phase _phase;
        private int _phaseTicks;
        private int _ticks;
        private Vector2 _center;
        private int _side = 1;
        private Water _water;
        private float _open;
        private float _progress;
        private float _heat;
        private float _crankAngle;
        private float _crankSpeed;
        private float _shake;
        private int _shownStamina;
        private byte _seenEvents;
        private int _asked = -1;
        private int _predatorGone;
        private float _predatorClosing;
        private int _starCount;
        private int _catch;

        public bool Visible => _phase != Phase.Hidden;

        private int Lamp(Vector2 wanted) => wanted == Vector2.Zero ? -1 : wanted.X > 0f ? 0 : wanted.X < 0f ? 1 : 2;

        #region Ход

        public void Update(FishingFight current)
        {
            _ticks++;
            if (current != null && current != _fight)
                Begin(current);
            else if (current == null && _phase == Phase.Fight)
                End();

            if (_phase == Phase.Hidden)
                return;

            _phaseTicks++;
            switch (_phase)
            {
                case Phase.Fight:
                    Fight();
                    break;
                case Phase.Result:
                    ShowResult();
                    break;
                case Phase.Lost:
                    LoseFish();
                    break;
                case Phase.Leaving when _phaseTicks > LeaveTicks:
                    _phase = Phase.Hidden;
                    _fight = null;
                    _sparks.Clear();
                    return;
            }

            // И после поимки: иначе хищник замер бы, пока закрывается диафрагма
            _predatorGone = Math.Max(0, _predatorGone - 1);
            _crankAngle += _crankSpeed;
            _crankSpeed *= 0.86f;
            _shake *= 0.86f;
            Tick(_lampPop);
            Tick(_lampFlash);
            Tick(_gemFlash);
            MoveSparks();
        }

        private static void Tick(int[] timers)
        {
            for (int i = 0; i < timers.Length; i++)
                timers[i] = Math.Max(0, timers[i] - 1);
        }

        private void SetPhase(Phase phase)
        {
            _phase = phase;
            _phaseTicks = 0;
        }

        private void Begin(FishingFight fight)
        {
            _fight = fight;
            _water = WaterFor(Main.LocalPlayer, fight.PullAnchor);
            _side = fight.PullAnchor.X >= Main.LocalPlayer.Center.X ? 1 : -1;
            _center = Place(fight.PullAnchor);
            _open = 0f;
            _progress = fight.Progress;
            _heat = 0f;
            _shownStamina = fight.Stamina;
            _seenEvents = fight.EventCount;
            _asked = -1;
            _starCount = 0;
            _predatorGone = 0;
            _predatorClosing = 0f;
            _sparks.Clear();
            Array.Clear(_lampFlash);
            Array.Clear(_lampPop);
            Array.Clear(_gemFlash);
            _fish.Place(new Vector2(0f, FishDeep), _side);
            _fish.Kick(new Vector2(_side * 3f, 4f), flash: false);
            SetPhase(Phase.Fight);
        }

        private void End()
        {
            _catch = _fight.CatchType;
            _starCount = _fight.Result switch
            {
                FightResult.Master => 3,
                FightResult.Clean => 2,
                FightResult.Landed => 1,
                _ => 0,
            };
            if (_fight.Result == FightResult.Snapped)
            {
                _shake = 7f;
                Burst(new Vector2(12f, -10f), 16, new Color(226, 246, 255), 3.4f, inside: false);
            }
            if (_starCount > 0)
                Answer(-Vector2.UnitY, good: true, SharpColor, 16, 7f);
            SetPhase(_starCount > 0 ? Phase.Result : Phase.Lost);
        }

        // Прибор висит со стороны открытой воды, чтобы не закрывать удочку и прыжок рыбы; если там
        // кончился экран — перебирается на сторону рыбака
        private Vector2 Place(Vector2 anchor)
        {
            Vector2 half = new Vector2(PlayerInput.RealScreenWidth, PlayerInput.RealScreenHeight) / 2f;
            Vector2 middle = Main.screenPosition + half;
            half /= Main.GameViewMatrix.Zoom;

            Vector2 Spot(int side, out float squeezed)
            {
                Vector2 wanted = anchor + new Vector2(side * SideShift, -Lift);
                float left = middle.X - half.X + (side > 0 ? RoomNear : RoomReel);
                float right = middle.X + half.X - (side > 0 ? RoomReel : RoomNear);
                float x = right > left ? MathHelper.Clamp(wanted.X, left, right) : middle.X;
                float top = middle.Y - half.Y + RoomUp;
                float bottom = middle.Y + half.Y - RoomDown;
                squeezed = MathF.Abs(x - wanted.X);
                return new Vector2(x, bottom > top ? MathHelper.Clamp(wanted.Y, top, bottom) : middle.Y);
            }

            Vector2 spot = Spot(_side, out float squeeze);
            if (squeeze <= MaxSqueeze)
                return spot;
            Vector2 other = Spot(-_side, out float otherSqueeze);
            if (otherSqueeze >= squeeze - MaxSqueeze * 0.5f)
                return spot;
            _side = -_side;
            return other;
        }

        private static Water WaterFor(Player player, Vector2 at)
        {
            Point tile = at.ToTileCoordinates();
            if (WorldGen.InWorld(tile.X, tile.Y, 2) && Main.tile[tile.X, tile.Y].LiquidType == LiquidID.Lava)
                return Water.Lava;
            if (player.InModBiome<NobodysShoreBiome>())
                return Water.Shore;
            if (player.ZoneCorrupt)
                return Water.Corruption;
            if (player.ZoneCrimson)
                return Water.Crimson;
            if (player.ZoneHallow)
                return Water.Hallow;
            if (player.ZoneJungle || JungleLakeWorldData.IsNear(tile.X, tile.Y))
                return Water.Jungle;
            if (player.ZoneSnow)
                return Water.Snow;
            if (player.ZoneBeach)
                return Water.Ocean;
            return tile.Y > Main.worldSurface ? Water.Cavern : Water.Lake;
        }

        private void Fight()
        {
            _center += (Place(_fight.PullAnchor) - _center) * Follow;
            _open = MathF.Min(1f, _open + IrisSpeed);
            _progress += (_fight.Progress - _progress) * 0.12f;
            _heat += (_fight.Heat - _heat) * 0.25f;

            ReadEvent();
            AskLamp();
            LoseGems();
            TurnCrank();
            SwimBehindGlass();
            HeatUp();
        }

        private void AskLamp()
        {
            int asked = Lamp(_fight.WantedJerk);
            if (asked >= 0 && asked != _asked)
                _lampPop[asked] = LampPopTicks;
            _asked = asked;
        }

        private void ReadEvent()
        {
            if (_seenEvents == _fight.EventCount)
                return;

            _seenEvents = _fight.EventCount;
            Vector2 way = _asked switch { 0 => Vector2.UnitX, 1 => -Vector2.UnitX, _ => -Vector2.UnitY };
            switch (_fight.LastEvent)
            {
                case FightEvent.Sharp:
                case FightEvent.LeapCaught:
                case FightEvent.Saved:
                case FightEvent.SnagLifted:
                    Answer(way, good: true, SharpColor, 16, 7f);
                    break;
                case FightEvent.Late:
                case FightEvent.SnagHit:
                    Answer(way, good: true, LateColor, 8, 4f);
                    break;
                case FightEvent.Missed:
                case FightEvent.LeapMissed:
                    Answer(way, good: false, HurryColor, 6, -7f);
                    _crankSpeed = -0.9f * _side;
                    break;
                case FightEvent.Wrong:
                    _shake = 4f;
                    _crankSpeed = -0.4f * _side;
                    break;
                case FightEvent.Swallowed:
                    _shake = 7f;
                    _fish.Place(new Vector2(_side * 20f, 10f), -_side);
                    Bubbles(18, new Vector2(0f, 10f), 34f);
                    break;
            }
            if (_fight.LastEvent == FightEvent.Saved)
                _predatorGone = 30;
        }

        private void Answer(Vector2 way, bool good, Color color, int sparks, float kick)
        {
            int lamp = Lamp(way);
            _lampFlash[lamp] = LampFlashTicks;
            _lampGood[lamp] = good;
            Burst(way * LampOut, sparks, color, 3.2f, inside: false, way);
            _fish.Kick(way * kick, flash: good);
            Bubbles(good ? 7 : 3, _fish.Position, 14f);
            _shake = MathF.Max(_shake, good ? 2f : 4f);
            if (good)
                _crankSpeed = 0.55f * _side;
        }

        private void LoseGems()
        {
            int stamina = _fight.Move == FishMove.Snag ? FishingFight.SnagJerksNeeded - _fight.SnagJerks : Math.Max(0, _fight.Stamina);
            for (int i = stamina; i < _shownStamina && i < _gemFlash.Length; i++)
                _gemFlash[i] = GemFlashTicks;
            _shownStamina = stamina;
        }

        // Ручка крутится, пока мотаешь; рвущаяся рыба сматывает леску назад
        private void TurnCrank()
        {
            if (_fight.Reeling)
                _crankSpeed = MathHelper.Lerp(_crankSpeed, (_fight.Move == FishMove.Tired ? 0.3f : 0.16f) * _side, 0.3f);
            else if (_fight.Move == FishMove.Pull && !_fight.Sharp)
                _crankSpeed = MathHelper.Lerp(_crankSpeed, -0.1f * _side, 0.2f);
        }

        private void SwimBehindGlass()
        {
            int side = _fight.Move == FishMove.Turn ? _fight.FeintSide : _fight.Move == FishMove.Pull ? _fight.PullSide : 0;
            bool tired = _fight.Move == FishMove.Tired;
            bool dive = _fight.Move == FishMove.Pull && _fight.PullSide == 0;
            float y = MathHelper.Lerp(FishDeep, FishShallow, _progress) + (dive ? FishDive : 0f) + (tired ? 3f * MathF.Sin(_ticks * 0.06f) : 0f);
            if (_fight.Move == FishMove.Snag)
                y = ChestAt - ChestStep * _fight.SnagJerks - 20f;
            // Длинная рыба ходит короче, чтобы морда не уезжала за обод
            float lead = MathF.Min(FishLead, FishRoom - FishingArt.FishFrame(_fight.Tier, false, false).Width / 2f);
            var target = new Vector2(side * lead + (tired ? 0f : 4f * MathF.Sin(_ticks * 0.045f)), MathF.Min(y, 44f));
            _fish.Swim(target, side != 0 ? side : _side, _fight.Dashing ? 0.04f : 0.022f, 0.85f, dive ? 0.4f : 0f,
                _fight.Dashing ? 0.5f : tired ? 0.05f : 0.17f);
            // Рыбу дотянули раньше хищника: он уплывает с того же места, а не пропадает
            if (_fight.PredatorNear)
                _predatorClosing = _fight.PredatorApproach;
            else if (_predatorClosing > 0f)
            {
                if (_predatorGone == 0 && _fight.LastEvent != FightEvent.Swallowed)
                    _predatorGone = Math.Max(0, (int)((118f * _predatorClosing * _predatorClosing - 10f) / 4f));
                _predatorClosing = 0f;
            }

            if (_ticks % (_fight.Dashing ? 6 : 22) == 0)
                Bubbles(1, _fish.Position, 10f);
            if (_fight.Move == FishMove.Leap && _fight.MoveTicks == FishingFight.LeapDipTicks)
            {
                Bubbles(16, new Vector2(0f, WaterTop + 14f), 20f);
                _shake = 3f;
            }
        }

        // Раскалённая катушка искрит и дрожит
        private void HeatUp()
        {
            if (_heat > 0.85f)
                _shake = MathF.Max(_shake, 2.4f);
            if (_heat < FishingFight.SparkHeat || !Main.rand.NextBool(_heat > 0.8f ? 2 : 5))
                return;
            float angle = Main.rand.NextFloat(MathHelper.TwoPi);
            Vector2 way = angle.ToRotationVector2();
            Add(ReelCenter + way * 30f, way * Main.rand.NextFloat(0.6f, 1.8f) - new Vector2(0f, 0.8f),
                Main.rand.NextBool(3) ? new Color(255, 236, 170) : new Color(255, 146, 50), -0.03f, 22, Px, inside: false);
        }

        private void ShowResult()
        {
            _open = MathF.Max(0f, _open - IrisSpeed * 1.4f);
            for (int i = 0; i < _starCount; i++)
            {
                if (_phaseTicks != StarFirstTick + i * StarStepTicks)
                    continue;
                Burst(StarAt(i), 12, SharpColor, 2.8f, inside: false);
                _shake = 3f;
                SoundEngine.PlaySound(SoundID.Item35 with { Volume = 0.45f, Pitch = 0.1f + 0.3f * i });
            }
            if (_phaseTicks > ResultTicks)
                SetPhase(Phase.Leaving);
        }

        // Рыба уходит в темноту, и диафрагма закрывается
        private void LoseFish()
        {
            _fish.Swim(new Vector2(-_side * 160f * (_fish.Position.X > 0f ? -1f : 1f), 40f), _fish.Position.X > 0f ? _side : -_side, 0.02f, 0.92f, 0.1f, 0.5f);
            _heat *= 0.9f;
            if (_phaseTicks > LostTicks - 12)
                _open = MathF.Max(0f, _open - IrisSpeed * 1.4f);
            if (_phaseTicks > LostTicks)
                SetPhase(Phase.Leaving);
        }

        #endregion

        #region Искры и пузыри

        private Vector2 ReelCenter => new(_side * ReelX, ReelY);

        private void Add(Vector2 at, Vector2 velocity, Color color, float gravity, int life, int size, bool inside)
        {
            if (_sparks.Count < 160)
                _sparks.Add(new Spark { At = at, Velocity = velocity, Color = color, Gravity = gravity, Life = life, Size = size, Inside = inside });
        }

        private void Burst(Vector2 at, int count, Color color, float speed, bool inside, Vector2 lean = default)
        {
            for (int i = 0; i < count; i++)
            {
                Vector2 velocity = Main.rand.NextVector2CircularEdge(speed, speed) * Main.rand.NextFloat(0.4f, 1f) + lean * 1.4f;
                Add(at, velocity, i % 3 == 0 ? Color.White : color, 0.09f, Main.rand.Next(14, 28), i % 4 == 0 ? Px * 2 : Px, inside);
            }
        }

        private void Bubbles(int count, Vector2 at, float spread)
        {
            Color color = SurfaceColors[(int)_water].Light;
            for (int i = 0; i < count; i++)
                Add(at + Main.rand.NextVector2Circular(spread, spread * 0.6f), new Vector2(Main.rand.NextFloat(-0.3f, 0.3f), -0.4f),
                    color, -0.025f, Main.rand.Next(40, 70), Main.rand.NextBool(3) ? Px * 3 : Px, inside: true);
        }

        private void MoveSparks()
        {
            for (int i = _sparks.Count - 1; i >= 0; i--)
            {
                Spark spark = _sparks[i];
                spark.Velocity.Y += spark.Gravity;
                spark.Velocity *= spark.Inside ? 0.96f : 0.97f;
                spark.At += spark.Velocity;
                if (spark.Inside)
                    spark.At.X += 0.3f * MathF.Sin((_ticks + i * 9) * 0.2f);
                bool gone = --spark.Life <= 0 || (spark.Inside && (spark.At.Y < WaterTop || spark.At.LengthSquared() > BubbleRadius * BubbleRadius));
                if (gone)
                    _sparks.RemoveAt(i);
                else
                    _sparks[i] = spark;
            }
        }

        private void DrawSparks(SpriteBatch sb, Vector2 at, bool inside)
        {
            foreach (Spark spark in _sparks)
            {
                if (spark.Inside != inside)
                    continue;
                int x = PixelMask.Even(at.X + spark.At.X);
                int y = PixelMask.Even(at.Y + spark.At.Y);
                if (spark.Size > Px * 2)
                {
                    // Крупный пузырь: ободок с бликом
                    SoAHudDraw.Fill(sb, new Rectangle(x, y - Px, Px, Px), spark.Color);
                    SoAHudDraw.Fill(sb, new Rectangle(x - Px, y, Px, Px), Color.White);
                    SoAHudDraw.Fill(sb, new Rectangle(x + Px, y, Px, Px), spark.Color);
                    SoAHudDraw.Fill(sb, new Rectangle(x, y + Px, Px, Px), spark.Color * 0.7f);
                    continue;
                }
                int size = spark.Life < 7 ? Px : spark.Size;
                SoAHudDraw.Fill(sb, new Rectangle(x, y, size, size), spark.Color);
            }
        }

        #endregion

        #region Рисование

        public void Draw(SpriteBatch sb)
        {
            if (_phase == Phase.Hidden || _fight == null)
                return;

            // Вход: опускается на место, уход: поднимается и гаснет
            float shown = 1f;
            float slide = 0f;
            if (_phase == Phase.Fight && _phaseTicks < EnterTicks)
            {
                shown = _phaseTicks / (float)EnterTicks;
                slide = -26f * (1f - shown) * (1f - shown);
            }
            else if (_phase == Phase.Leaving)
            {
                shown = 1f - _phaseTicks / (float)LeaveTicks;
                slide = -30f * (1f - shown) * (1f - shown);
            }
            if (shown <= 0f)
                return;

            var at = new Vector2(
                PixelMask.Even(_center.X - Main.screenPosition.X + _shake * MathF.Sin(_ticks * 2.3f)),
                PixelMask.Even(_center.Y - Main.screenPosition.Y + slide + _shake * 0.5f * MathF.Cos(_ticks * 3.1f)));
            Color tint = Color.White * shown;

            if (_phase is Phase.Result or Phase.Leaving)
                DrawRays(sb, at, tint);
            if (_phase == Phase.Fight && Main.LocalPlayer.sonarPotion)
                DrawTag(sb, at, tint);

            DrawGlass(sb, at, tint, shown);
            Sprite(sb, FishingArt.Get(ref _frame, "PortholeFrame"), at - new Vector2(FrameSize / 2f), null, tint);
            DrawGems(sb, at, tint);
            DrawReel(sb, at + ReelCenter, tint, shown);
            for (int i = 0; i < 3; i++)
                DrawLamp(sb, at, i, tint, shown);
            DrawSparks(sb, at, inside: false);
        }

        private static void Sprite(SpriteBatch sb, Texture2D texture, Vector2 at, Rectangle? source, Color color, bool mirror = false)
            => sb.Draw(texture, at, source, color, 0f, Vector2.Zero, 1f, mirror ? SpriteEffects.FlipHorizontally : SpriteEffects.None, 0f);

        private void DrawGlass(SpriteBatch sb, Vector2 at, Color tint, float shown)
        {
            Vector2 corner = at - new Vector2(LayerSize / 2f);
            if (_open > 0f)
            {
                // Ночью и в пещере за стеклом темнее, но видно всегда
                Color light = _water == Water.Lava ? Color.White
                    : Color.Lerp(Lighting.GetColor(_fight.PullAnchor.ToTileCoordinates()), Color.White, 0.5f);
                light = light.MultiplyRGBA(tint);
                Texture2D scenes = FishingArt.Get(ref _scenes, "PortholeScenes");
                int row = (int)_water * LayerSize;
                float lean = MathHelper.Clamp(_fish.Position.X, -FishLead * 1.5f, FishLead * 1.5f);
                Sprite(sb, scenes, corner + new Vector2(PixelMask.Even(-lean * 0.07f), 0f), new Rectangle(0, row, LayerSize, LayerSize), light);

                int wave = _ticks / 7 % SurfaceFrames * SurfaceHeight;
                Texture2D surface = FishingArt.Get(ref _surface, "PortholeSurface");
                (Color fill, Color crest) = SurfaceColors[(int)_water];
                var surfaceAt = new Vector2(corner.X, at.Y + SurfaceTop);
                Sprite(sb, surface, surfaceAt, new Rectangle(0, wave, SurfaceWidth, SurfaceHeight), fill.MultiplyRGBA(light));
                Sprite(sb, surface, surfaceAt, new Rectangle(SurfaceWidth, wave, SurfaceWidth, SurfaceHeight), crest.MultiplyRGBA(light));

                Sprite(sb, scenes, corner + new Vector2(PixelMask.Even(-lean * 0.14f), 0f), new Rectangle(LayerSize, row, LayerSize, LayerSize), light);
                DrawInside(sb, at, light);
                DrawPlants(sb, scenes, corner, row, light);
                DrawSparks(sb, at, inside: true);
                Sprite(sb, FishingArt.Get(ref _glass, "PortholeGlass"), corner, new Rectangle(0, 0, LayerSize, LayerSize), tint);
                if (_phase is Phase.Lost && _fight.Result == FightResult.Snapped)
                    Sprite(sb, FishingArt.Get(ref _glass, "PortholeGlass"), corner, new Rectangle(LayerSize, 0, LayerSize, LayerSize), tint);
            }

            int iris = (int)(_open * (IrisFrames + 1));
            if (iris < IrisFrames)
                Sprite(sb, FishingArt.Get(ref _iris, "PortholeIris"), corner, new Rectangle(iris * LayerSize, 0, LayerSize, LayerSize), tint);
            if (_starCount > 0 && _phase is Phase.Result or Phase.Leaving && _open <= 0f)
                DrawCaught(sb, at, tint);
        }

        // Передние растения качает течением, рывок рыбы гнёт их сильнее
        private void DrawPlants(SpriteBatch sb, Texture2D scenes, Vector2 corner, int row, Color light)
        {
            const int Strip = Px * 2;
            for (int y = 0; y < LayerSize; y += Strip)
            {
                float height = 1f - y / (float)LayerSize;
                float sway = height * (5f * MathF.Sin(_ticks * 0.035f + y * 0.03f) + _fish.Velocity.X * 1.6f);
                Sprite(sb, scenes, corner + new Vector2(PixelMask.Even(sway), y), new Rectangle(LayerSize * 2, row + y, LayerSize, Strip), light);
            }
        }

        private void DrawInside(SpriteBatch sb, Vector2 at, Color light)
        {
            bool molten = _water == Water.Lava;
            var glass = new FishingArt.Round(at, GlassRadius);
            Color seen = Color.Lerp(light, Color.White * (light.A / 255f), 0.5f);
            int length = FishingArt.FishFrame(_fight.Tier, false, false).Width;
            bool gone = _phase == Phase.Lost;

            bool towed = _fight.SnagJerks >= FishingFight.SnagJerksNeeded;
            if (!gone && (_fight.Move == FishMove.Snag || towed))
            {
                Texture2D chest = FishingArt.Chest;
                Vector2 chestAt = towed ? _fish.Position + new Vector2(-_side * 8f, 26f) : new Vector2(0f, ChestAt - ChestStep * _fight.SnagJerks);
                chestAt.Y = MathF.Min(chestAt.Y, 50f) + 2f * MathF.Sin(_ticks * 0.3f);
                DrawRope(sb, at, chestAt - new Vector2(0f, chest.Height / 2f), slack: 0f, light);
                Sprite(sb, chest, new Vector2(PixelMask.Even(at.X + chestAt.X - chest.Width / 2f), PixelMask.Even(at.Y + chestAt.Y - chest.Height / 2f)), null, seen);
            }

            if ((_fight.Airborne || _phase == Phase.Result) && !gone)
                DrawRope(sb, at, new Vector2(0f, WaterTop - 12f), 0f, light);
            else
            {
                if (!gone)
                    DrawRope(sb, at, _fish.Mouth(length), _fight.Dashing ? 0f : 9f, light);
                _fish.Draw(sb, at, _fight.Tier, _fight.Move == FishMove.Tired && !gone, molten, seen, glass);
            }

            if (!gone && (_fight.PredatorNear || _predatorGone > 0))
            {
                bool biting = _fight.PredatorBiting;
                float closing = _fight.PredatorApproach;
                float x = _predatorGone > 0 ? 200f - _predatorGone * 4f
                    : biting ? 88f - 20f * (1f - _fight.TimeLeft) + 2f * MathF.Sin(_ticks * 0.9f)
                    : MathHelper.Lerp(210f, 92f, closing * closing);
                int jaw = biting ? _fight.TimeLeft < 0.55f ? 2 : 1 : 0;
                Color color = biting && _ticks / 3 % 2 == 0 ? new Color(255, 190, 170) : seen;
                FishingArt.DrawFish(sb, FishingArt.Predator, FishingArt.PredatorFrame(jaw), at + new Vector2(_side * x, _fish.Position.Y + 4f),
                    _predatorGone > 0 ? _side : -_side, 0f, _ticks * (biting ? 0.42f : 0.2f), 6f, color, bellyUp: false, glass);
            }
        }

        // Леска витая: светлый и тёмный пиксель по очереди. Натянутая — прямая, ослабшая провисает
        private void DrawRope(SpriteBatch sb, Vector2 at, Vector2 to, float slack, Color light)
        {
            var from = new Vector2(0f, -66f);
            int steps = (int)((to.Y - from.Y) / Px);
            Color hot = CoilColor;
            for (int i = 0; i <= steps; i++)
            {
                float t = i / (float)Math.Max(1, steps);
                float x = MathHelper.Lerp(from.X, to.X, t) - _side * slack * 4f * t * (1f - t) + (slack == 0f ? 1.2f * MathF.Sin(_ticks * 1.9f + i) * (t * (1f - t)) * 4f : 0f);
                Color color = _heat > FishingFight.GlowHeat ? (i % 3 == 0 ? Color.White : hot) : (i % 3 == 0 ? RopeDark : RopeLight).MultiplyRGBA(light);
                SoAHudDraw.Fill(sb, new Rectangle(PixelMask.Even(at.X + x), PixelMask.Even(at.Y + from.Y + i * Px), Px, Px), color);
            }
        }

        // Самоцветы по дуге обода, начиная от катушки
        private void DrawGems(SpriteBatch sb, Vector2 at, Color tint)
        {
            bool snag = _fight.Move == FishMove.Snag;
            int total = Math.Min(_gemFlash.Length, snag ? FishingFight.SnagJerksNeeded : _fight.StaminaMax);
            int left = snag ? total - _fight.SnagJerks : Math.Max(0, _fight.Stamina);
            float step = total > 1 ? MathF.Min(GemArcStep, GemArcLength / (total - 1)) : 0f;
            Texture2D gems = FishingArt.Get(ref _gems, "PortholeGems");
            for (int i = 0; i < total; i++)
            {
                float angle = MathHelper.ToRadians(GemArcFrom + (GemArcLength - step * (total - 1)) * 0.5f + step * i);
                var spot = new Vector2(_side * MathF.Cos(angle), MathF.Sin(angle)) * GemRadius;
                var corner = new Vector2(PixelMask.Even(at.X + spot.X - GemSize / 2f), PixelMask.Even(at.Y + spot.Y - GemSize / 2f));
                int frame = i < left && _phase == Phase.Fight ? snag ? 2 : 0 : 1;
                Sprite(sb, gems, corner, new Rectangle(frame * GemSize, 0, GemSize, GemSize), tint);
                if (_gemFlash[i] > 0)
                    Sprite(sb, gems, corner, new Rectangle(3 * GemSize, 0, GemSize, GemSize), tint);
            }
        }

        // lamp: 0 — вправо, 1 — влево, 2 — вверх
        private void DrawLamp(SpriteBatch sb, Vector2 at, int lamp, Color tint, float shown)
        {
            bool lit = _phase == Phase.Fight && _asked == lamp;
            bool up = lamp == 2;
            bool mirror = lamp == 1;
            Vector2 way = lamp switch { 0 => Vector2.UnitX, 1 => -Vector2.UnitX, _ => -Vector2.UnitY };

            // Загоревшись, лампа выскакивает наружу и подаётся за рукой
            float pop = lit ? 4f + 8f * MathF.Sin(MathF.PI * _lampPop[lamp] / LampPopTicks) : 0f;
            if (lit)
                pop += 6f * MathF.Max(0f, Vector2.Dot(_fight.HandPull, way));
            Vector2 middle = at + way * (LampOut + PixelMask.Even(pop));
            Vector2 corner = middle - new Vector2(LampSize / 2f);
            corner = new Vector2(PixelMask.Even(corner.X), PixelMask.Even(corner.Y));
            Texture2D lamps = FishingArt.Get(ref _lamps, "PortholeLamps");
            int row = up ? LampSize : 0;
            Sprite(sb, lamps, corner, new Rectangle(0, row, LampSize, LampSize), tint, mirror);

            if (_lampFlash[lamp] > 0)
            {
                Color flash = _lampGood[lamp] ? _lampFlash[lamp] > LampFlashTicks / 2 ? Color.White : HitColor : HurryColor;
                Sprite(sb, lamps, corner, new Rectangle(LampSize, row, LampSize, LampSize), flash * shown, mirror);
                return;
            }
            if (!lit)
                return;

            Color color = LampColor();
            Sprite(sb, lamps, corner, new Rectangle(LampSize, row, LampSize, LampSize), color.MultiplyRGB(new Color(92, 84, 104)) * shown, mirror);
            DrawLampFill(sb, lamps, corner, row, up, mirror, color * shown);
            DrawChevrons(sb, middle, way, up, color * shown);
        }

        // Время вышло на две трети — лампа мигает красным; хищник раскрыл пасть — мигает сразу
        private Color LampColor()
        {
            bool blink = _ticks / 4 % 2 == 0;
            if (_fight.PredatorBiting)
                return blink ? Color.White : HurryColor;
            if (_fight.TimeLeft < HurryFrom)
                return blink ? HurryColor : LateColor;
            return _fight.Sharp || _fight.Move is FishMove.Leap or FishMove.Snag ? SharpColor : LateColor;
        }

        // Свет в стекле убывает от основания к острию
        private void DrawLampFill(SpriteBatch sb, Texture2D lamps, Vector2 corner, int row, bool up, bool mirror, Color color)
        {
            int gone = PixelMask.Even(LampGlassLength * (1f - _fight.TimeLeft)) + LampGlassFrom;
            if (up)
            {
                Sprite(sb, lamps, corner, new Rectangle(LampSize, row, LampSize, LampSize - gone), color);
                return;
            }
            var source = new Rectangle(LampSize + gone, row, LampSize - gone, LampSize);
            Sprite(sb, lamps, corner + new Vector2(mirror ? 0f : gone, 0f), source, color, mirror);
        }

        // От горящей лампы бегут шевроны в сторону рывка
        private void DrawChevrons(SpriteBatch sb, Vector2 middle, Vector2 way, bool up, Color color)
        {
            const int Count = 2;
            const float Run = 34f;
            Texture2D hud = FishingArt.Hud;
            Rectangle back = up ? new Rectangle(168, 28, 26, 18) : new Rectangle(168, 0, 18, 26);
            Rectangle fill = up ? new Rectangle(196, 28, 26, 18) : new Rectangle(188, 0, 18, 26);
            for (int i = 0; i < Count; i++)
            {
                float t = (_ticks / 26f + i / (float)Count) % 1f;
                float seen = MathF.Min(1f, 3.2f * (t < 0.5f ? t : 1f - t));
                Vector2 spot = middle + way * (24f + Run * t) - new Vector2(back.Width, back.Height) / 2f;
                spot = new Vector2(PixelMask.Even(spot.X), PixelMask.Even(spot.Y));
                Sprite(sb, hud, spot, back, Color.White * (seen * color.A / 255f), way.X < 0f);
                Sprite(sb, hud, spot, fill, color * seen, way.X < 0f);
            }
        }

        private Color CoilColor => CoilColors[Math.Clamp((int)((_heat - 0.15f) / 0.85f * CoilColors.Length), 0, CoilColors.Length - 1)];

        private void DrawReel(SpriteBatch sb, Vector2 center, Color tint, float shown)
        {
            center = new Vector2(PixelMask.Even(center.X), PixelMask.Even(center.Y));
            Vector2 corner = center - new Vector2(ReelSize / 2f);
            Rectangle Cell(int column, int row = 0) => new(column * ReelSize, row * ReelSize, ReelSize, ReelSize);

            Texture2D ring = FishingArt.Get(ref _heatRing, "ReelHeat");
            Sprite(sb, ring, corner, Cell(0), tint);
            int heat = Math.Clamp((int)MathF.Ceiling(_heat * HeatSteps - 0.2f), 0, HeatSteps) + 1;
            bool alarm = _fight.OverheatFraction > 0f && _ticks / 3 % 2 == 0;
            Sprite(sb, ring, corner, Cell(heat % 8, heat / 8), alarm ? new Color(255, 150, 150) * shown : tint);

            Texture2D reel = FishingArt.Get(ref _reel, "ReelBody");
            Color body = _heat > 0.8f ? Color.Lerp(Color.White, new Color(255, 176, 148), (_heat - 0.8f) * 5f) * shown : tint;
            Sprite(sb, reel, corner, Cell(0), body);
            int coil = Math.Clamp((int)(_progress * CoilSteps), 0, CoilSteps - 1);
            Sprite(sb, reel, corner, Cell(1 + coil), CoilColor * shown);
            Sprite(sb, reel, corner, Cell(1 + CoilSteps), tint);

            int turn = (int)MathF.Round(_crankAngle / MathHelper.TwoPi * CrankFrames) % CrankFrames;
            if (turn < 0)
                turn += CrankFrames;
            Sprite(sb, FishingArt.Get(ref _crank, "ReelCrank"), center - new Vector2(CrankSize / 2f),
                new Rectangle(turn % 8 * CrankSize, turn / 8 * CrankSize, CrankSize, CrankSize), tint);

            if (_phase == Phase.Fight && _fight.Move == FishMove.Tired && !_fight.PredatorBiting)
                DrawMouse(sb, center, tint);
        }

        // Мышь с левой кнопкой: щёлкает, пока её не зажали
        private void DrawMouse(SpriteBatch sb, Vector2 reel, Color tint)
        {
            Texture2D mouse = FishingArt.Get(ref _mouse, "ReelMouse");
            bool pressed = _fight.Reeling || _ticks / 12 % 2 == 1;
            var source = new Rectangle(pressed ? mouse.Width / 2 : 0, 0, mouse.Width / 2, mouse.Height);
            Sprite(sb, mouse, reel + new Vector2(_side * 84f - source.Width / 2f, -source.Height / 2f), source, tint);
        }

        private void DrawTag(SpriteBatch sb, Vector2 at, Color tint)
        {
            Texture2D tag = FishingArt.Get(ref _tag, "CatchTag");
            var corner = new Vector2(at.X - _side * 82f - tag.Width / 2f, at.Y + 46f + PixelMask.Even(1.4f * MathF.Sin(_ticks * 0.05f)));
            Sprite(sb, tag, corner, null, tint);
            DrawItem(sb, _fight.CatchType, corner + new Vector2(tag.Width / 2f, 50f), 42f, tint);
        }

        // Поверх закрытой диафрагмы раскрывается щит, на него падает улов и встают звёзды
        private void DrawCaught(SpriteBatch sb, Vector2 at, Color tint)
        {
            int age = _phaseTicks - PlateTick;
            int frame = _phase == Phase.Leaving ? PlateFrames - 1 : Math.Min(PlateFrames - 1, age / PlateFrameTicks);
            if (frame < 0)
                return;
            Sprite(sb, FishingArt.Get(ref _plate, "ResultPlate"), at - new Vector2(LayerSize / 2f), new Rectangle(frame * LayerSize, 0, LayerSize, LayerSize), tint);
            if (frame < PlateFrames - 1)
                return;

            float jump = _phase == Phase.Leaving ? 0f : MathF.Max(0f, 1f - (age - PlateFrames * PlateFrameTicks) / 10f);
            DrawItem(sb, _catch, at + new Vector2(0f, -18f - 22f * jump * jump + PixelMask.Even(2f * MathF.Sin(_ticks * 0.08f))), 72f, tint, outlined: true);
            DrawStars(sb, at, tint);
        }

        private static void DrawItem(SpriteBatch sb, int type, Vector2 center, float room, Color color, bool outlined = false)
        {
            if (type <= 0 || type >= TextureAssets.Item.Length)
                return;
            Main.instance.LoadItem(type);
            Texture2D texture = TextureAssets.Item[type].Value;
            Rectangle frame = Main.itemAnimations[type]?.GetFrame(texture) ?? texture.Frame();
            float scale = MathF.Min(1f, room / Math.Max(frame.Width, frame.Height));
            center = new Vector2(PixelMask.Even(center.X), PixelMask.Even(center.Y));
            if (outlined)
            {
                Texture2D rim = Graphics.SilhouetteCache.Get(texture);
                for (int i = 0; i < 4; i++)
                    sb.Draw(rim, center + (i * MathHelper.PiOver2).ToRotationVector2() * Px, frame, new Color(255, 240, 180).MultiplyRGBA(color),
                        0f, frame.Size() / 2f, scale, SpriteEffects.None, 0f);
            }
            sb.Draw(texture, center, frame, color, 0f, frame.Size() / 2f, scale, SpriteEffects.None, 0f);
        }

        private void DrawRays(SpriteBatch sb, Vector2 at, Color tint)
        {
            Texture2D rays = FishingArt.Get(ref _rays, "ResultRays");
            int size = rays.Width / 4;
            if (_starCount < 2 || _phase == Phase.Result && _phaseTicks < StarFirstTick)
                return;
            Sprite(sb, rays, at - new Vector2(size / 2f), new Rectangle(_ticks / 5 % 4 * size, _starCount == 3 ? 0 : size, size, size), tint);
        }

        private static Vector2 StarAt(int index) => new((index - 1) * 38f, index == 1 ? 40f : 30f);

        private void DrawStars(SpriteBatch sb, Vector2 at, Color tint)
        {
            Texture2D stars = FishingArt.Get(ref _stars, "ResultStars");
            int size = stars.Width / 2;
            for (int i = 0; i < 3; i++)
            {
                int age = _phase == Phase.Leaving ? StarStepTicks : _phaseTicks - StarFirstTick - i * StarStepTicks;
                bool earned = i < _starCount && age >= 0;
                Vector2 spot = at + StarAt(i) - new Vector2(size / 2f, size / 2f + (earned && age < 6 ? PixelMask.Even(8f - age * 1.4f) : 0f));
                Sprite(sb, stars, new Vector2(PixelMask.Even(spot.X), PixelMask.Even(spot.Y)), new Rectangle(earned ? size : 0, 0, size, size), tint);
            }
        }

        #endregion
    }
}
