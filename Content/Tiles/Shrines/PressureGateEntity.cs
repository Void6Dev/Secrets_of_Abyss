using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Players;
using SoADev.Common.Utils;

namespace SoADev.Content.Tiles.Shrines
{
    // Затвор с манометром: каменное колесо 4x4 тайла в проёме. Струя жемчужины глубины (PearlJet) с зарядом не меньше метки
    // откатывает его в стену на десять секунд, потом колесо возвращается; стоишь в проёме — упирается и ждёт.
    // Слабый заряд только толкнёт стрелку, и он потрачен.
    //
    // Стрелка показывает самый большой заряд из тех, кто рядом, у всех одинаково. Метка на циферблате всегда в одном
    // месте, а деления у неё растянуты: почти хватает и хватает отличаются на глаз.
    //
    // Метка записана в кадре тайла (TileFrameX), поэтому переживает жезл построек и сохранение без своих данных. Открытый
    // затвор — те же тайлы, но пропускающие (IsActuated). Открывает и закрывает сервер, качение клиент считает сам
    public class PressureGateEntity : ModTileEntity
    {
        public const int SizeInTiles = 4;
        public const float LowestMark = 1f, HighestMark = 5f, MarkStep = 0.05f;

        private const int FrameStep = 18, StyleWidth = SizeInTiles * FrameStep;
        private const float ChargeSlack = 0.0001f;
        private const float ClimbSeconds = 8f;          // дорога от дна колодца до затвора с запасом: заряд тем временем тает

        // ---------- Качение ----------
        private const int RollTicks = 46;
        private const int HoldTicks = 10 * 60;
        private const int WarnTicks = 110;              // за столько до закрытия колесо начинает подрагивать у края
        private const float SolidBelow = 0.3f;          // закрыт почти целиком — уже не пройти
        private const float PinchBelow = 0.7f;          // с такой доли пути колесо задело бы того, кто в проёме
        private const int ClearancePx = 4;

        // ---------- Стрелка ----------
        private const float NoticePx = 26 * 16f;
        public const float MarkFraction = 0.72f;        // где метка на дуге циферблата, 0..1
        private const float OverRange = 0.5f;           // во столько метки шкала за ней кончается
        private const float NeedleSpring = 0.07f, NeedleDrag = 0.8f;
        private const int KickTicks = 26;               // столько стрелка держит заряд, который в неё ударил
        private const int LagTicks = 12;                // и столько — выпущенный: пока струя летит, она не падает
        private const float IdleGlow = 0.4f;

        private static readonly Color Grit = new(95, 104, 144), Bubble = new(190, 230, 255);

        private int _hold;
        private float _kick;
        private int _kickLeft;
        private float _needleSpeed;
        private bool _wasReached;

        public bool Open { get; private set; }

        // 0 — закрыт, 1 — колесо целиком в стене
        public float Openness { get; private set; }

        // Дальше — только вид, на сервере не живёт
        public float Needle { get; private set; }       // 0..1 по дуге
        public float Glow { get; private set; } = IdleGlow;
        public int Jolt { get; private set; }           // тиков дрожи от удара

        public bool Reached => Needle >= MarkFraction;
        public bool Warning => Open && _hold < WarnTicks;

        public float Mark => MarkAt(Position.X, Position.Y);

        private Rectangle Area => new(Position.X * 16, Position.Y * 16, SizeInTiles * 16, SizeInTiles * 16);
        private Vector2 Center => Area.Center.ToVector2();
        private bool Passable => Main.tile[Position.X, Position.Y].IsActuated;

        private static float MarkAt(int x, int y) => LowestMark + Main.tile[x, y].TileFrameX / StyleWidth * MarkStep;

        #region Место в мире

        public override bool IsTileValidForEntity(int x, int y)
        {
            Tile tile = Main.tile[x, y];
            return tile.HasTile && tile.TileType == ModContent.TileType<PressureGate_tile>()
                && tile.TileFrameX % StyleWidth == 0 && tile.TileFrameY == 0;
        }

        // Метка, до которой донесут заряд, взятый на глубине с таким давлением
        public static float MarkFor(float pressure) => pressure - PearlPressurePlayer.LeakPerTick * 60f * ClimbSeconds;

        // cell — какой это тайл затвора, от левого верхнего
        public static bool TryGetAt(int i, int j, out PressureGateEntity gate, out Point cell)
        {
            gate = null;
            cell = Point.Zero;
            if (!WorldGen.InWorld(i, j))
                return false;
            Tile tile = Main.tile[i, j];
            if (!tile.HasTile || tile.TileType != ModContent.TileType<PressureGate_tile>())
                return false;
            cell = new Point(tile.TileFrameX % StyleWidth / FrameStep, tile.TileFrameY / FrameStep);
            gate = TileEntity.ByPosition.TryGetValue(new Point16(i - cell.X, j - cell.Y), out TileEntity entity) ? entity as PressureGateEntity : null;
            return gate != null;
        }

        // Ставит затвор левым верхним углом в эту клетку. Только сервер, одиночная игра и генерация
        public static void Raise(int x, int y, float mark)
        {
            int style = (int)MathF.Round((Math.Clamp(mark, LowestMark, HighestMark) - LowestMark) / MarkStep);
            ushort type = (ushort)ModContent.TileType<PressureGate_tile>();
            for (int dx = 0; dx < SizeInTiles; dx++)
            {
                for (int dy = 0; dy < SizeInTiles; dy++)
                {
                    GenTiles.SetFrame(x + dx, y + dy, type, style * SizeInTiles + dx, dy);
                    Tile tile = Main.tile[x + dx, y + dy];
                    tile.LiquidAmount = 0;
                    tile.IsActuated = false;
                }
            }
            var template = ModContent.GetInstance<PressureGateEntity>();
            template.Kill(x, y);        // здесь мог стоять прежний затвор
            int id = template.Place(x, y);
            if (Main.netMode != NetmodeID.Server)
                return;
            NetMessage.SendTileSquare(-1, x, y, SizeInTiles, SizeInTiles);
            NetMessage.SendData(MessageID.TileEntitySharing, -1, -1, null, id, x, y);
        }

        #endregion

        // Струя упёрлась в затвор? Открытый она пролетает. Открывает сервер, клиенту ответ нужен, чтобы струя кончилась
        public static bool Strike(Vector2 at, float charge)
        {
            Point center = at.ToTileCoordinates();
            for (int x = center.X - 1; x <= center.X + 1; x++)
            {
                for (int y = center.Y - 1; y <= center.Y + 1; y++)
                {
                    if (!TryGetAt(x, y, out PressureGateEntity gate, out _) || gate.Open)
                        continue;
                    gate.Take(charge);
                    return true;
                }
            }
            return false;
        }

        private void Take(float charge)
        {
            _kick = charge;
            _kickLeft = KickTicks;
            Jolt = KickTicks / 2;
            bool enough = charge >= Mark - ChargeSlack;
            if (enough && Main.netMode != NetmodeID.MultiplayerClient)
                SetOpen(true);
            if (Main.dedServ)
                return;
            SoundEngine.PlaySound(SoundID.Tink with { Pitch = -0.9f, Volume = 1.2f }, Center);
            if (!enough)
                SoundEngine.PlaySound(SoundID.Item37 with { Pitch = -0.7f, Volume = 0.45f }, Center);
        }

        private void SetOpen(bool open)
        {
            Open = open;
            _hold = open ? RollTicks + HoldTicks : 0;
            if (Main.netMode == NetmodeID.Server)
                NetMessage.SendData(MessageID.TileEntitySharing, -1, -1, null, ID, Position.X, Position.Y);
        }

        public void Tick()
        {
            bool authority = Main.netMode != NetmodeID.MultiplayerClient;
            if (Open)
            {
                _hold = Math.Max(_hold - 1, 0);
                if (_hold == 0 && authority)
                    SetOpen(false);
            }

            float before = Openness;
            Openness = MathHelper.Clamp(Openness + (Open ? 1f : -1f) / RollTicks, 0f, 1f);
            // Колесо упёрлось в того, кто стоит в проёме
            bool jammed = !Open && before >= SolidBelow && Openness < PinchBelow && PlayerSpace.Occupied(Area, ClearancePx);
            if (jammed)
                Openness = before;

            if (authority)
                SetPassable(Openness >= SolidBelow);
            if (!Main.dedServ)
                Animate(before, jammed);
        }

        // Каждый тик, по всем клеткам: актуатор с проводом мог переключить верхний ряд сам
        private void SetPassable(bool passable)
        {
            if (AllCells(passable))
                return;
            bool flooded = Submerged(out int liquidType) && passable;
            for (int x = Position.X; x < Position.X + SizeInTiles; x++)
            {
                for (int y = Position.Y; y < Position.Y + SizeInTiles; y++)
                {
                    Tile tile = Main.tile[x, y];
                    tile.IsActuated = passable;
                    tile.LiquidAmount = flooded ? byte.MaxValue : (byte)0;
                    tile.LiquidType = liquidType;
                }
            }
            // Будит и воду по соседству: сама она не заметила бы, что проём открылся
            WorldGen.RangeFrame(Position.X - 1, Position.Y - 1, Position.X + SizeInTiles, Position.Y + SizeInTiles);
            if (Main.netMode == NetmodeID.Server)
                NetMessage.SendTileSquare(-1, Position.X, Position.Y, SizeInTiles, SizeInTiles);
        }

        private bool AllCells(bool passable)
        {
            for (int x = Position.X; x < Position.X + SizeInTiles; x++)
                for (int y = Position.Y; y < Position.Y + SizeInTiles; y++)
                    if (Main.tile[x, y].IsActuated != passable)
                        return false;
            return true;
        }

        // Затвор под водой: проём сразу полон, иначе в нём секунду висел бы сухой куб. Закрываясь, он столько же и вытеснит.
        // Если с одной стороны сухо, вода втекает сама
        private bool Submerged(out int liquidType)
        {
            liquidType = LiquidID.Water;
            int full = 0, open = 0;
            for (int x = Position.X - 1; x <= Position.X + SizeInTiles; x++)
            {
                for (int y = Position.Y - 1; y <= Position.Y + SizeInTiles; y++)
                {
                    Tile tile = Main.tile[x, y];
                    if (WorldGen.SolidTile(x, y) || TryGetAt(x, y, out _, out _))
                        continue;
                    open++;
                    if (tile.LiquidAmount < byte.MaxValue)
                        continue;
                    full++;
                    liquidType = tile.LiquidType;
                }
            }
            return open > 0 && full == open;
        }

        #region Вид и звук

        private void Animate(float before, bool jammed)
        {
            MoveNeedle();
            if (Jolt > 0)
                Jolt--;
            Glow = MathHelper.Lerp(Glow, Reached ? 1f : IdleGlow, 0.15f);

            bool rolling = Openness != before;
            if (rolling || jammed && Main.GameUpdateCount % 20 == 0)
                SpawnGrit();
            if (jammed && Main.GameUpdateCount % 20 == 0)
                SoundEngine.PlaySound(SoundID.Tink with { Pitch = -0.9f, Volume = 0.5f }, Center);
            // Колесо подрагивает у края: сейчас покатится
            if (Warning && _hold % 14 == 0)
                SoundEngine.PlaySound(SoundID.Tink with { Pitch = -0.6f, Volume = 0.3f }, Center);
            if (rolling && (int)(before * RollTicks) % 12 == 0)
                SoundEngine.PlaySound(SoundID.WormDig with { Pitch = -0.7f, Volume = 0.7f, MaxInstances = 4 }, Center);
            if (rolling && Openness is 0f or 1f)
                Slam();
        }

        private void MoveNeedle()
        {
            float charge = 0f;
            foreach (Player player in Main.ActivePlayers)
                if (!player.dead && player.DistanceSQ(Center) < NoticePx * NoticePx)
                    charge = Math.Max(charge, player.GetModPlayer<PearlPressurePlayer>().Charge);
            if (_kickLeft > 0 && charge < _kick)
            {
                _kickLeft--;
                charge = _kick;
            }
            else
            {
                _kick = charge;
                _kickLeft = LagTicks;
            }

            _needleSpeed = (_needleSpeed + (DialFraction(charge / Mark) - Needle) * NeedleSpring) * NeedleDrag;
            Needle = MathHelper.Clamp(Needle + _needleSpeed, 0f, 1f);
            if (Reached != _wasReached && Openness <= 0f)
                SoundEngine.PlaySound(SoundID.Tink with { Pitch = Reached ? 0.5f : 0.1f, Volume = 0.35f }, Center);
            _wasReached = Reached;
        }

        // Шкала растянута у метки: до неё стрелка идёт всё быстрее, и недобор в пару сотых виден
        private static float DialFraction(float ratio)
        {
            if (ratio <= 0f)
                return 0f;
            return ratio < 1f - ChargeSlack
                ? MarkFraction * (1f - MathF.Sqrt(1f - ratio))
                : MarkFraction + (1f - MarkFraction) * MathF.Sqrt(Math.Clamp((ratio - 1f) / OverRange, 0.004f, 1f));
        }

        private void SpawnGrit()
        {
            Vector2 at = Center + Main.rand.NextVector2CircularEdge(30f, 30f);
            SoAParticles.SpawnCloud(at, Main.rand.NextVector2Circular(0.8f, 0.8f), Grit, 2, 0.4f, Main.rand.Next(20, 40));
            SoAParticles.SpawnBubble(at, Main.rand.NextVector2Circular(1.4f, 1.4f), Main.rand.NextFloat(3f, 6f), Bubble, Main.rand.Next(40, 70));
        }

        private void Slam()
        {
            SoundEngine.PlaySound(SoundID.Item14 with { Pitch = -0.7f, Volume = 0.6f }, Center);
            ScreenShake.Punch(Center, Vector2.UnitX, 3f, 7f, 14, 700f, "SoAPressureGate");
            for (int i = 0; i < 8; i++)
                SpawnGrit();
        }

        #endregion

        #region Сеть

        public override void NetSend(BinaryWriter writer)
        {
            writer.Write(Open);
            writer.Write((short)_hold);
            writer.Write(Openness);
        }

        public override void NetReceive(BinaryReader reader)
        {
            Open = reader.ReadBoolean();
            _hold = reader.ReadInt16();
            Openness = reader.ReadSingle();
            // Игра на каждый пакет заводит новый объект: вид забираем у прежнего, иначе стрелка и колесо дёрнутся
            if (!TileEntity.ByPosition.TryGetValue(Position, out TileEntity entity) || entity is not PressureGateEntity old || old == this)
                return;
            Openness = old.Openness;
            Needle = old.Needle;
            Glow = old.Glow;
            Jolt = old.Jolt;
            _needleSpeed = old._needleSpeed;
            _wasReached = old._wasReached;
            _kick = old._kick;
            _kickLeft = old._kickLeft;
        }

        #endregion
    }

    public class PressureGateSystem : ModSystem
    {
        private static readonly List<PressureGateEntity> _gates = [];

        // Затворы в загруженной части мира: стрелки живут и у клиента, поэтому не ModTileEntity.Update
        public override void PostUpdateEverything()
        {
            _gates.Clear();
            lock (TileEntity.EntityCreationLock)
            {
                foreach (TileEntity entity in TileEntity.ByID.Values)
                    if (entity is PressureGateEntity gate && gate.IsTileValidForEntity(gate.Position.X, gate.Position.Y))
                        _gates.Add(gate);
            }
            foreach (PressureGateEntity gate in _gates)
                gate.Tick();
        }

        public override void ClearWorld() => _gates.Clear();
    }
}
