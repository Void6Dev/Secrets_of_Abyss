using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.ID;
using SoADev.Common.Systems;
using SoADev.Content.Tiles.Lighthouse;

namespace SoADev.Content.NPCs.Town
{
    // Лампа маяка — её работа. В 18:30 она поднимается по лестнице и зажигает лампу, в 5:30
    // поднимается и гасит. Убили её днём — вечером маяк не загорится, пока она не вернётся на рассвете.
    // Игрок может щёлкнуть лампу и сам: она поправит её только на следующей смене (утро / вечер).
    // Какую смену она уже отработала, помнит мир (LighthouseKeeperSystem.LampDuty), иначе после каждой
    // загрузки она бы заново бежала гасить лампу, которую игрок оставил гореть.
    //
    // Ванильный ИИ жителя ходит только по одному этажу, лестницу на верх маяка он не найдёт. Поэтому
    // путь ищется здесь (поиск в ширину по клеткам, где можно стоять: шаг вбок, ступенька вверх-вниз,
    // спрыгнуть с края или сквозь платформу), и по нему она идёт сама, без физики: noGravity и
    // noTileCollide на время похода, кадры ходьбы выставляет FindFrame. Наверху стоит, тянет руку
    // (кадры 16-17) — лампа загорается. Обратно тем же путём, дальше снова ваниль.
    // Пути нет (маяк перестроили) — зажигает с места: от руки к лампе летит огонёк.
    //
    // Решает и ведёт всё сервер. Клиенту приходят позиция со скоростью и стадия (SendExtraAI),
    // по ним он рисует кадры и сам играет искры и звук.
    public partial class LighthouseKeeper
    {
        private enum Errand : byte { None, Up, Tend, Down }

        private const double LightAt = 54000.0 - 3600.0;  // 18:30
        private const double DouseAt = 3600.0;            // 5:30
        private const int DutyCheckEvery = 60;
        private const float WalkSpeed = 1.3f;
        private const float DropSpeed = 4f;
        private const int TendTicks = 56;                 // рука вперёд; лампа щёлкает на середине
        private const int LampSearchTiles = 45;
        private const int PathHalfWidth = 50, PathUp = 50, PathDown = 35;
        private const int MaxDrop = 12;
        private const float ReachTiles = 5f;              // ближе этого к лампе — дотянется

        private Errand _errand;
        private bool _fromAfar;
        private bool _tendLit;
        private int _tendTimer;
        private int _dutyTimer;
        private float _walkCounter;
        private readonly List<Vector2> _path = new();
        private int _pathIndex;
        private Vector2 _lastStep;

        // Лампа своего маяка: ближайшая к дому
        private LighthouseLampEntity FindLamp()
        {
            if (NPC.homeTileX <= 0)
                return null;
            var home = new Vector2(NPC.homeTileX, NPC.homeTileY);
            LighthouseLampEntity best = null;
            float bestDist = LampSearchTiles * LampSearchTiles;
            foreach (TileEntity entity in TileEntity.ByID.Values)
            {
                if (entity is not LighthouseLampEntity lamp)
                    continue;
                float d = Vector2.DistanceSquared(home, lamp.Position.ToVector2());
                if (d < bestDist)
                {
                    bestDist = d;
                    best = lamp;
                }
            }
            return best;
        }

        // Как лампа должна гореть сейчас: вечером и ночью — да, после 5:30 утра — нет, до 5:30 — как есть
        private static bool? LampWanted()
        {
            if (!Main.dayTime || Main.time >= LightAt)
                return true;
            if (Main.time >= DouseAt)
                return false;
            return null;
        }

        private bool TalkedTo(out Player talker)
        {
            foreach (Player p in Main.ActivePlayers)
            {
                if (p.talkNPC == NPC.whoAmI)
                {
                    talker = p;
                    return true;
                }
            }
            talker = null;
            return false;
        }

        // Раз в секунду, на сервере: не пора ли наверх
        private void CheckLampDuty()
        {
            if (++_dutyTimer < DutyCheckEvery)
                return;
            _dutyTimer = 0;

            bool? wanted = LampWanted();
            if (wanted == null || LighthouseKeeperSystem.LampDuty == (wanted.Value ? 1 : 0))
                return;
            if (NPC.velocity.Y != 0f || TalkedTo(out _))
                return;

            LighthouseLampEntity lamp = FindLamp();
            if (lamp == null)
                return;

            if (lamp.Lit == wanted.Value)
            {
                LighthouseKeeperSystem.LampDuty = wanted.Value ? 1 : 0;
                return;
            }

            _tendLit = wanted.Value;
            _fromAfar = !FindPath(lamp);
            _pathIndex = 0;
            _tendTimer = 0;
            _errand = _fromAfar ? Errand.Tend : Errand.Up;
            // ванильный ИИ (сидит, болтает, идёт) — сбросить, чтобы после похода он начал с чистого места
            NPC.ai[0] = NPC.ai[1] = NPC.ai[2] = NPC.ai[3] = 0f;
            NPC.netUpdate = true;
        }

        // true — поход идёт, ванильный ИИ в этот тик не нужен
        private bool RunErrand()
        {
            if (_errand == Errand.None)
                return false;

            bool server = Main.netMode != NetmodeID.MultiplayerClient;
            NPC.noGravity = true;
            NPC.noTileCollide = true;

            if (TalkedTo(out Player talker))
            {
                // С ней заговорили — стоит и слушает, потом идёт дальше
                // Стоят обе стороны: клиент иначе летит дальше с последней скоростью из пакета
                if (server && NPC.velocity != Vector2.Zero)
                    NPC.netUpdate = true;
                NPC.velocity = Vector2.Zero;
                _lastStep = Vector2.Zero;   // пойдёт дальше — Walk пришлёт скорость заново
                NPC.direction = talker.Center.X > NPC.Center.X ? 1 : -1;
                return true;
            }

            switch (_errand)
            {
                case Errand.Up:
                case Errand.Down:
                    if (server)
                        Walk();
                    break;

                case Errand.Tend:
                    Tend(server);
                    break;
            }
            return true;
        }

        private void Walk()
        {
            if (_pathIndex >= _path.Count)
            {
                NPC.velocity = Vector2.Zero;
                if (_errand == Errand.Up)
                {
                    _errand = Errand.Tend;
                    _tendTimer = 0;
                }
                else
                    EndErrand();
                NPC.netUpdate = true;
                return;
            }

            Vector2 to = _path[_pathIndex] - NPC.Bottom;
            float speed = to.Y > 20f ? DropSpeed : WalkSpeed;
            float length = to.Length();
            Vector2 step = length <= speed ? to : to / length * speed;
            if (length <= speed)
                _pathIndex++;

            NPC.velocity = step;
            if (Math.Abs(step.X) > 0.05f)
                NPC.direction = Math.Sign(step.X);

            // Пакет — только когда меняется направление, а не на каждой клетке
            Vector2 dir = step.SafeNormalize(Vector2.Zero);
            if (Vector2.Dot(dir, _lastStep) < 0.98f)
                NPC.netUpdate = true;
            _lastStep = dir;
        }

        private void Tend(bool server)
        {
            NPC.velocity = Vector2.Zero;
            LighthouseLampEntity lamp = FindLamp();
            if (lamp != null)
                NPC.direction = lamp.Center.X > NPC.Center.X ? 1 : -1;

            _tendTimer++;
            int half = TendTicks / 2;
            bool raised = TendHandRaised;
            if (lamp != null && _tendLit && _tendTimer < half && !Main.dedServ)
            {
                // огонёк в руке (LighthouseKeeper.Fx.cs); издалека он ещё и летит к лампе
                HandFlame(raised);
                if (_fromAfar)
                {
                    Vector2 at = Vector2.Lerp(HandWorld(raised), lamp.Center, _tendTimer / (float)half);
                    Dust d = Dust.NewDustPerfect(at, DustID.Torch, Vector2.Zero, 0, default, 1.3f);
                    d.noGravity = true;
                }
            }

            if (_tendTimer == half && lamp != null)
            {
                if (server)
                {
                    lamp.Lit = _tendLit;
                    LighthouseKeeperSystem.LampDuty = _tendLit ? 1 : 0;   // не раньше: выход из мира посреди похода терял бы смену
                    if (Main.netMode == NetmodeID.Server)
                        NetMessage.SendData(MessageID.TileEntitySharing, -1, -1, null, lamp.ID, lamp.Position.X, lamp.Position.Y);
                }
                if (!Main.dedServ)
                {
                    if (_tendLit && !_fromAfar)
                        SparkToLamp(raised, lamp.Center);
                    LampEffects(lamp, _tendLit);
                }
            }

            if (_tendTimer >= TendTicks && server)
            {
                if (_fromAfar || _path.Count == 0)
                    EndErrand();
                else
                {
                    _path.Reverse();
                    _path.RemoveAt(0);     // она уже стоит на этой клетке
                    _path.Add(_startFeet); // и вернуться туда, откуда вышла
                    _pathIndex = 0;
                    _errand = Errand.Down;
                }
                NPC.netUpdate = true;
            }
        }

        // Искры и вспышку при зажигании даёт сама лампа (LighthouseBeamRenderer), кто бы её ни зажёг
        private static void LampEffects(LighthouseLampEntity lamp, bool lit)
        {
            if (lit)
                SoundEngine.PlaySound(SoundID.Item20 with { Volume = 0.45f, Pitch = -0.3f }, lamp.Center);
            else
            {
                SoundEngine.PlaySound(SoundID.MenuTick, lamp.Center);
                for (int i = 0; i < 8; i++)
                    Dust.NewDustPerfect(lamp.Center + Main.rand.NextVector2Circular(6f, 6f), DustID.Smoke,
                        new Vector2(Main.rand.NextFloat(-0.4f, 0.4f), -1.2f), 120, default, 1.1f);
            }
        }

        private void EndErrand()
        {
            _errand = Errand.None;
            _path.Clear();
            _pathIndex = 0;
            NPC.noGravity = false;
            NPC.noTileCollide = false;
            NPC.velocity = Vector2.Zero;
            NPC.netUpdate = true;
        }

        // У лампы рука сначала вперёд (кадр 16), потом выше, к фитилю (17), и обратно
        private bool TendHandRaised => _tendTimer >= 8 && _tendTimer <= TendTicks - 8;

        // Кадры похода поверх ванильных: шаг 2-15, прыжок 1, у лампы рука вперёд 16-17
        private void ErrandFrame(int frameHeight)
        {
            if (_errand == Errand.None)
                return;

            int frame;
            if (_errand == Errand.Tend && !TalkedTo(out _))
                frame = TendHandRaised ? 17 : 16;
            else if (NPC.velocity.Y > 2.5f && Math.Abs(NPC.velocity.X) < 0.5f)
                frame = 1;
            else if (NPC.velocity.LengthSquared() > 0.01f)
            {
                _walkCounter += NPC.velocity.Length();
                frame = 2 + (int)(_walkCounter / 5f) % 14;
            }
            else
                frame = 0;

            NPC.frame.Y = frame * frameHeight;
            NPC.spriteDirection = NPC.direction;
        }

        // ---------- путь ----------

        private Vector2 _startFeet;

        private static bool Solid(int x, int y)
        {
            Tile t = Main.tile[x, y];
            return t.HasUnactuatedTile && Main.tileSolid[t.TileType] && !Main.tileSolidTop[t.TileType];
        }

        private static bool HasFloor(int x, int y)
        {
            Tile t = Main.tile[x, y];
            return t.HasUnactuatedTile && (Main.tileSolid[t.TileType] || Main.tileSolidTop[t.TileType]);
        }

        private static bool Platform(int x, int y)
        {
            Tile t = Main.tile[x, y];
            return t.HasUnactuatedTile && TileID.Sets.Platforms[t.TileType];
        }

        // Клетка (x, y) — тайл ступней: под ним пол, над ним три тайла на рост (платформы не мешают)
        private static bool BodyClear(int x, int y) => !Solid(x, y) && !Solid(x, y - 1) && !Solid(x, y - 2);
        private static bool Standable(int x, int y) => HasFloor(x, y + 1) && BodyClear(x, y);

        private static Vector2 Feet(Point c) => new(c.X * 16 + 8, (c.Y + 1) * 16);

        private bool FindPath(LighthouseLampEntity lamp)
        {
            _path.Clear();
            var start = new Point((int)(NPC.Center.X / 16f), (int)((NPC.Bottom.Y - 4f) / 16f));
            if (!Standable(start.X, start.Y))
                return false;
            _startFeet = NPC.Bottom;

            int x0 = Math.Max(2, start.X - PathHalfWidth), x1 = Math.Min(Main.maxTilesX - 3, start.X + PathHalfWidth);
            int y0 = Math.Max(4, start.Y - PathUp), y1 = Math.Min(Main.maxTilesY - 4 - MaxDrop, start.Y + PathDown);
            bool Inside(int x, int y) => x >= x0 && x <= x1 && y >= y0 && y <= y1;

            Vector2 lampTile = lamp.Center / 16f;
            var from = new Dictionary<Point, Point> { [start] = start };
            var queue = new Queue<Point>();
            queue.Enqueue(start);
            Point best = start;
            float bestDist = Vector2.Distance(start.ToVector2() + new Vector2(0.5f, -1f), lampTile);

            void Visit(Point next, Point prev)
            {
                if (!Inside(next.X, next.Y) || from.ContainsKey(next))
                    return;
                from[next] = prev;
                queue.Enqueue(next);
                // до лампы меряем от груди: клетка — ступни, рука на тайл выше
                float d = Vector2.Distance(next.ToVector2() + new Vector2(0.5f, -1f), lampTile);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = next;
                }
            }

            while (queue.Count > 0)
            {
                Point c = queue.Dequeue();
                for (int dx = -1; dx <= 1; dx += 2)
                {
                    int nx = c.X + dx;
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int ny = c.Y + dy;
                        // ступенька вверх — нужна голова над текущей клеткой
                        if (dy == -1 && Solid(c.X, c.Y - 3))
                            continue;
                        if (Standable(nx, ny))
                            Visit(new Point(nx, ny), c);
                    }
                    // край: шагнуть в пустоту и упасть до пола
                    if (!HasFloor(nx, c.Y + 1) && BodyClear(nx, c.Y))
                    {
                        for (int k = 1; k <= MaxDrop; k++)
                        {
                            if (Solid(nx, c.Y + k))
                                break;
                            if (Standable(nx, c.Y + k))
                            {
                                Visit(new Point(nx, c.Y + k), c);
                                break;
                            }
                        }
                    }
                }
                // сквозь платформу вниз
                if (Platform(c.X, c.Y + 1))
                {
                    for (int k = 1; k <= MaxDrop; k++)
                    {
                        if (Solid(c.X, c.Y + k))
                            break;
                        if (Standable(c.X, c.Y + k))
                        {
                            Visit(new Point(c.X, c.Y + k), c);
                            break;
                        }
                    }
                }
            }

            if (bestDist > ReachTiles || best == start)
                return false;

            for (Point p = best; p != start; p = from[p])
                _path.Add(Feet(p));
            _path.Reverse();
            return true;
        }

        // ---------- сеть ----------

        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.Write((byte)((byte)_errand | (_fromAfar ? 0x80 : 0) | (_tendLit ? 0x40 : 0)));
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            byte b = reader.ReadByte();
            var errand = (Errand)(b & 0x0F);
            _fromAfar = (b & 0x80) != 0;
            _tendLit = (b & 0x40) != 0;
            if (errand == Errand.Tend && _errand != Errand.Tend)
                _tendTimer = 0;
            if (errand == Errand.None && _errand != Errand.None)
            {
                NPC.noGravity = false;
                NPC.noTileCollide = false;
            }
            _errand = errand;
        }
    }
}
