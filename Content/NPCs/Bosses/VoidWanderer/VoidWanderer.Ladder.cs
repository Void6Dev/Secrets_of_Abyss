using System;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.NPCs.Bosses
{
    // Вознесение, сразу после мешка: с неба разматывается винтовая лестница из света, под игроком раскрывается звёздный
    // круг — и всё вместе поднимается к вратам. Скиталец идёт по ступеням вокруг, игрок — с ним, не за ним:
    //   круг — пол, который едет вверх; упал с него — поток поднимет обратно, урона за это нет;
    //   летают все и сколько угодно, но под куполом (LadderHolds): выше и дальше него атаки не достают;
    //   скиталец всё время рядом, и достать его можно чем угодно. Едут все, кто в бою, где бы ни стояли.
    // Первые LaunchTicks — взлёт: круг рвётся с места и за полторы секунды уходит выше деревьев, дальше идёт ровно.
    // Между остановками — LadderWalk тиков шага, на каждой остановке — атака (.LadderStops.cs). Первый круг
    // показывает все шесть, дальше они же, но злее (Late).
    // Высоту даёт его здоровье: чем меньше осталось, тем ближе врата. Таймера нет — уйти, пока с ним дерутся, он
    // не может. Но и проскочить дорогу нельзя: врата вливают в него свет (здоровье — не меньше AscendLife), а кто
    // бьёт быстрее, чем идёт первый круг, у того удары вязнут (ModifyIncomingHit). Обычное оружие этого не замечает.
    // Здоровья осталось на DanceLife — рывок к вратам; дойти он не успевает: врата захлопываются, и он срывается
    // вместе с кругом и игроком (.Fall.cs), а внизу его ждёт Полярная звезда. Смерть в любой миг боя до этого ведёт сюда же (DiesNow).
    // Рисунок и звук — .LadderVisuals.cs, атаки — .LadderStopsVisuals.cs, небо, врата и круг — AscensionSky.
    public partial class VoidWanderer
    {
        private const int LadderCall = 60, LadderUnroll = 70, LadderStart = 160;      // зовёт врата, лестница падает, поехали
        private const int LadderWalk = 90, LadderKinds = 6;
        private const float AscendLife = 0.2f;          // с меньшим сюда не приходит: врата дольют

        // Всё ниже — относительно середины круга (SceneAt), px
        internal const float DiscHalf = 560f, DiscDeep = 58f;
        private const float StairRadius = 400f, StairTilt = 22f;
        private const float StairFeet = -190f;          // ступень под ним выше круга на столько: он и его лестница — над кругом, а не в нём
        private const float StepRise = 26f, StepTicks = 22.5f;      // LadderWalk — ровно четыре ступени
        private const int StepsPerTurn = 24;
        private const float GateHeight = 660f, GateLow = 330f;
        private const float FeetBelow = 104f;           // от середины хитбокса до подошв

        private const float RiseMin = 0.6f, RiseMax = 4.6f, RiseRush = 15f;
        private const int LaunchFrom = LadderStart - 20, LaunchTicks = 104;
        private const float LaunchHigh = 1050f;         // деревья остаются далеко внизу, px
        private const float SkyRoom = 1900f;            // столько мира должно остаться над кругом наверху
        private const float SideRoom = DiscHalf + 70f, TopRoom = 520f;      // купол над кругом: до его верха и краёв достаёт каждая атака

        // Удары, которые обгоняют дорогу: сколько от них остаётся и какую долю здоровья снимет самый сильный
        private const float PaceLead = 0.12f, PaceGrip = 0.1f, PaceHit = 0.06f, PaceHitLeast = 0.0015f;

        private LadderStop _rehearse;   // команда разработчика: на всех остановках — эта атака
        private bool _hurry;            // она же: сразу срыв
        private float _rise;            // сколько уже поднялись, px
        private float _riseSpeed;
        private float _lift;            // на сколько сцена поднялась в этот тик
        private float _riseTop;         // где были врата
        private int _startLife = 1;
        private int _slip;              // тики рывка к вратам и срыва (.Fall.cs); 0 — ещё дерётся
        private const int BoardTicks = 30;
        private bool _aboard;           // игрок этой машины едет: теперь его держит купол, как бы далеко он ни улетел

        private void SendAscent(BinaryWriter writer)
        {
            writer.Write(_rise);
            writer.Write(_riseSpeed);
            writer.Write(_riseTop);
            writer.Write(_startLife);
            writer.Write((short)_slip);
            writer.Write((byte)_rehearse);
            foreach (float at in _slamAt)
                writer.Write(at);
            SendBeasts(writer);
        }

        private void ReceiveAscent(BinaryReader reader)
        {
            _rise = reader.ReadSingle();
            _riseSpeed = reader.ReadSingle();
            _riseTop = reader.ReadSingle();
            _startLife = reader.ReadInt32();
            _slip = reader.ReadInt16();
            _rehearse = (LadderStop)reader.ReadByte();
            for (int i = 0; i < _slamAt.Length; i++)
                _slamAt[i] = reader.ReadSingle();
            ReceiveBeasts(reader);
        }

        // --- Где что ---

        // Высота — всегда чётная: круг, ступени, он и игрок на круге стоят на одной сетке арт-пикселя. С долями каждый
        // округлялся бы по-своему, и на ходу они дрожали бы друг против друга
        internal Vector2 SceneAt => new(_anchor.X, _anchor.Y - Even(_rise));
        private static float Even(float v) => MathF.Round(v / 2f) * 2f;
        internal bool OnAscent => State == EState.Ladder && _slip == 0;
        internal float SceneSpeed => State == EState.Ladder ? _lift : 0f;
        private float RiseTotal => MathHelper.Clamp(_anchor.Y - SkyRoom, 500f, 5200f);
        private int StairWay => _seed % 2 == 0 ? 1 : -1;

        // Врата идут навстречу рывку; сорвались вниз все, а они остались
        private Vector2 GateAt => SceneAt - new Vector2(0f, MathHelper.Lerp(GateHeight, GateLow, Ease(Ramp(_slip, SlipRush, SlipReach))) + _riseTop - _rise);

        // Сколько здоровья осталось до срыва: 1 — начало вознесения, 0 — пора
        private float LadderLeft => _startLife <= EndLife ? 0f : Ramp(NPC.life, EndLife, _startLife);

        internal bool OnLadder(Player player)
            => State == EState.Ladder && !InCloak && (_aboard && player.whoAmI == Main.myPlayer || NearLadder(player));

        private bool NearLadder(Player player)
            => MathF.Abs(player.Center.X - _anchor.X) < 1500f && MathF.Abs(player.Center.Y - SceneAt.Y) < 1700f;

        // Круг тронулся — забирает всех, кто в бою; потом только тех, кто оказался рядом
        private void Board()
        {
            if (InCloak || !MeAlive || NPC.Distance(Main.LocalPlayer.Center) > LoseRange)
                _aboard = false;
            else if (Timer >= LadderStart - 24)
                _aboard |= Timer < LadderStart + BoardTicks || NearLadder(Main.LocalPlayer);
        }

        // Что он делает сейчас: kind — атака (None — идёт), since — её тики, n — которая по счёту остановка;
        // возвращает, сколько тиков прошагал
        private float Climbed(out LadderStop kind, out float since, out int n, bool cut = false)
        {
            float t = Moment - LadderStart, walked = 0f;
            kind = LadderStop.None;
            since = 0f;
            n = 0;
            if (_slip > 0)
                t = MathF.Min(t, Timer - _slip - LadderStart);      // дальше счёт стоит: атаки оборвались
            if (t <= 0f)
                return 0f;
            for (; ; n++)
            {
                if (t < LadderWalk)
                    return walked + t;
                t -= LadderWalk;
                walked += LadderWalk;
                LadderStop here = StopKind(n);
                int ticks = StopTicks(here, n);
                if (t < ticks)
                {
                    if (_slip == 0 || cut)
                    {
                        kind = here;
                        since = t;
                    }
                    return walked;
                }
                t -= ticks;
            }
        }

        // То же для рисунка: оборванная рывком к вратам или уходом атака ещё CutTicks тиков тает там, где застало
        private const int CutTicks = 18;
        private float Kept => State == EState.Leave ? Melt(0f, CutTicks) : 1f - Ramp(_slip, 1, CutTicks);

        private void Shown(out LadderStop kind, out float since, out int n)
        {
            Climbed(out kind, out since, out n, cut: true);
            if (Kept <= 0f)
                kind = LadderStop.None;
        }

        // На какой он ступени, с долями. На остановке — всегда целая
        private float StairStep => Climbed(out _, out _, out _) / StepTicks;

        private float StairTurn(float step) => StairWay * step * MathHelper.TwoPi / StepsPerTurn + HashOf(_seed, 400) * MathHelper.TwoPi;

        // Точка ступени: ahead — на сколько ступеней впереди него. Вдаль лестница сходится к вратам
        private Vector2 StairPoint(float step, float ahead, out float scale, out float depth)
        {
            float far = MathF.Max(0f, ahead) * StepRise, room = GateHeight + StairFeet;
            scale = 1f / (1f + far / room);
            float turn = StairTurn(step);
            depth = MathF.Sin(turn);
            float up = ahead >= 0f ? room * (1f - scale) : ahead * StepRise * 0.7f;
            return SceneAt + new Vector2(MathF.Cos(turn) * StairRadius * scale, StairFeet - up + depth * StairTilt * scale);
        }

        // Земля под игроком, чья середина в at: он может быть и в воздухе, а круг должен лечь на неё
        private static float GroundUnder(Vector2 at, Vector2 size)
        {
            const int deep = 90;        // блоков
            Vector2 corner = at - size / 2f;
            int first = (int)((corner.Y + size.Y + 2f) / 16f);
            for (int y = first; y < first + deep; y++)
            {
                for (int x = (int)(corner.X / 16f); x <= (int)((corner.X + size.X - 1f) / 16f); x++)
                {
                    if (WorldGen.InWorld(x, y, 5) && Main.tile[x, y] is { HasUnactuatedTile: true } tile && Main.tileSolid[tile.TileType])
                        return y * 16f;
                }
            }
            return corner.Y + size.Y;
        }

        // Кругом стоят, значит и место для него нужно рядом с игроком (из мешка — где накрыло): столб неба, где меньше всего блоков
        private void FindLadder(Player target)
        {
            Vector2 near = InCloak ? _outside : target.Center;
            float floor = GroundUnder(near, target.Size), best = float.MaxValue, x = near.X;
            for (int step = 0; step <= 16; step++)
            {
                float at = near.X + (step % 2 == 0 ? 1 : -1) * (step + 1) / 2 * 32f;
                float cost = MathF.Abs(at - near.X) / 160f;
                for (float y = floor - 32f; y > SkyRoom; y -= 32f)
                    for (float dx = -240f; dx <= 240f; dx += 80f)
                        cost += WorldGen.SolidTile((int)((at + dx) / 16f), (int)(y / 16f)) ? 1f : 0f;
                if (cost < best)
                {
                    best = cost;
                    x = at;
                }
            }
            _anchor = new Vector2(MathF.Round(x / 2f) * 2f, MathF.Round(floor / 2f) * 2f);
            _carry = Vector2.Zero;
            _rise = _riseSpeed = _riseTop = 0f;
            if (_hurry)
                _startLife = NPC.life = (int)EndLife;
            else
                _startLife = Math.Max(NPC.life, (int)(NPC.lifeMax * AscendLife));
            _hurry = false;
            _slip = 0;
            Array.Clear(_slamAt);
            Array.Clear(_aim);
            _blows.Clear();
            _landedStop = -1;
        }

        private int LadderAct
        {
            get
            {
                if (_slip > 0)
                    return SlipAct;
                if (Breaching && Timer < BreachPull)
                    return HeaveFirst + 1;
                if (Timer < 22f)
                    return Breaching ? PlantFirst : -1;
                if (Timer < LadderStart - 14)
                    return Timer < LadderCall ? PlantFirst : PlantFirst + 1;
                float walked = Climbed(out LadderStop kind, out float since, out int n);
                return kind == LadderStop.None
                    ? (int)(walked / StepTicks * 4f) % WalkFrames       // нога встаёт на каждую ступень
                    : StopAct(kind, since, n);
            }
        }

        private void Ladder(Player target)
        {
            if (Breaching)
                Breach(target);
            if (InCloak)
                return;             // мир ещё за подкладкой
            float walked = Climbed(out LadderStop kind, out float since, out int n);
            Rise();
            Board();

            if (Timer < LadderStart)
            {
                // врата вливают в него свет: полоска здоровья наполняется вместе с лестницей
                if (NPC.life < _startLife)
                    NPC.dontTakeDamage = true;
                NPC.life = Math.Max(NPC.life, (int)(_startLife * Ease(Ramp(Timer, LadderCall, LadderStart - 16))));
            }
            if (kind == LadderStop.Slam && !SlamStands(since, n))
            {
            }
            else if (Timer < LadderCall || kind != LadderStop.None)
                FaceTarget(target);
            else if (_slip == 0)
                NPC.direction = -MathF.Sin(StairTurn(walked / StepTicks)) * StairWay < 0f ? -1 : 1;

            // Пора, но к вратам он рвётся только с лестницы и на сильной доле: её назначает .Turn.cs
            if (_slip > 0)
                _slip++;
            else if (Server && Timer >= LadderStart)
            {
                if (TurnDue)
                {
                    NPC.life = Math.Min(NPC.life, (int)EndLife);
                    _slip = 1;
                    ForgetTurn();
                    NPC.netUpdate = true;
                }
                else if (_turnIn == 0 && NPC.life <= EndLife + _startLife * LastNear)
                    PlanTurn();
            }
            if (_slip > 0)
                NPC.dontTakeDamage = true;

            Vector2 stair = StairPoint(StairStep, 0f, out _, out _) - new Vector2(0f, FeetBelow);
            if (_slip > 0)
            {
                if (Slip(stair))
                    return;
            }
            else if (kind == LadderStop.Slam)
                SlamMove(target, n, since, stair);
            else if (Timer < LadderStart)
            {
                FlyTo(stair, 0.09f, 15f);
                NPC.velocity.Y -= _lift;            // круг рвётся вверх вместе с ним
            }
            else
                FlyTo(stair, 1f, 26f);

            if (kind == LadderStop.Ballast)
                BallastMove(target, n, since);
            else if (kind == LadderStop.Beasts)
                BeastsMove(target, n, since);
            if (Server && Timer % 40f == 0f)
                NPC.netUpdate = true;
            LadderBurns(kind, n, since);
            BlowsTick();
        }

        private void FlyTo(Vector2 spot, float share, float fastest)
        {
            NPC.velocity = (spot - NPC.Center) * share;
            if (NPC.velocity.Length() > fastest)
                NPC.velocity = Vector2.Normalize(NPC.velocity) * fastest;
        }

        private float Launch => MathF.Min(LaunchHigh, RiseTotal * 0.7f);      // в маленьком мире до неба близко: деревья обязаны уйти из кадра и там

        // Путь по небу, 0..1: взлёт — первая четверть, остальное — дорога после него. От высоты мира не зависит
        private const float LaunchShare = 0.24f, RoadLong = 3300f;
        private float SkyWay => LaunchShare * Ramp(_rise, 0f, Launch) + (1f - LaunchShare) * Ramp(_rise, Launch, RiseTotal * 0.84f);

        // Скорость взлёта: рвётся с места, к концу стихает. Площадь под кривой — ровно Launch
        private float LaunchSpeed
        {
            get
            {
                const float up = 18f, down = 52f;
                float t = Timer - LaunchFrom;
                return Launch / (LaunchTicks - up / 2f - down / 2f) * Ease(Ramp(t, 0f, up)) * (1f - Ease(Ramp(t, LaunchTicks - down, LaunchTicks)));
            }
        }

        // Круг едет вверх: за ударом — быстрее, но никогда не стоит
        private void Rise()
        {
            float was = SceneAt.Y;
            Climb();
            _lift = was - SceneAt.Y;
        }

        private void Climb()
        {
            if (Timer < LaunchFrom)
                return;
            float total = RiseTotal, want;
            if (_slip >= SlipDisc)
            {
                _riseSpeed = MathHelper.Lerp(_riseSpeed, -DropSpeed, 0.09f);
                _rise += _riseSpeed;
                return;
            }
            if (_slip > 0)
                want = _slip < SlipRush ? 0.4f : _slip < SlipReach - 20 ? RiseRush : 0f;
            else
            {
                float hurt = 1f - LadderLeft;
                want = MathHelper.Clamp((MathHelper.Lerp(Launch, total * 0.8f, hurt) - _rise) * 0.02f, RiseMin * Ramp(total * 0.84f - Launch, 0f, RoadLong), RiseMax);     // короткую дорогу не пробегать сразу
                want *= 1f - Ramp(_rise, total * 0.74f, total * 0.84f);     // остаток пути — для рывка
            }
            want *= 1f - Ramp(_rise, total - 140f, total);
            _riseSpeed = MathHelper.Lerp(_riseSpeed, want, _slip > 0 ? 0.07f : 0.04f);
            if (Timer < LaunchFrom + LaunchTicks)
                _riseSpeed = MathF.Max(MathF.Max(_riseSpeed, RiseMin) * Ramp(Timer, LaunchFrom, LaunchFrom + 10), LaunchSpeed);
            _rise += _riseSpeed;
            _riseTop = _rise;
        }

        // --- Дорогу не проскочить ---

        // Насколько удары сейчас вязнут, 0..1: впереди первого круга — больше
        private float PaceDrag
        {
            get
            {
                if (State != EState.Ladder || _rehearse != LadderStop.None || _slip > 0)
                    return 0f;
                // с запасом на PaceLead: и самый сильный кончит не раньше, чем пройден весь круг
                float due = 1f - Ramp(Timer, LadderStart, LadderStart + LapTicks / (1f - PaceLead));
                return Ramp(due - LadderLeft, 0f, PaceLead);
            }
        }

        public override void ModifyIncomingHit(ref NPC.HitModifiers modifiers)
        {
            if (Finale)
            {
                modifiers.HideCombatText();     // здесь важно не сколько, а что ударили
                return;
            }
            HoldEnd(ref modifiers);
            if (State != EState.Ladder || _rehearse != LadderStop.None)
                return;
            float drag = PaceDrag;
            modifiers.FinalDamage *= MathHelper.Lerp(1f, PaceGrip, drag);
            modifiers.SetMaxDamage(Math.Max(1, (int)(_startLife * MathHelper.Lerp(PaceHit, PaceHitLeast, drag))));
        }

        // --- Игрок этой машины ---

        // Везёт игрока с собой. Зовётся до хода босса, поэтому сдвиг — прошлого тика: ноги и круг не расходятся
        private void LadderHolds(Player me)
        {
            if (Timer < LadderStart - 24 || !OnLadder(me))
                return;
            // Клавиш игрок мог и не менять, а место меняется
            if (Main.netMode == NetmodeID.MultiplayerClient && (int)Timer % 6 == 0)
                NetMessage.SendData(MessageID.PlayerControls, -1, -1, null, me.whoAmI);
            me.fallStart = me.fallStart2 = (int)(me.position.Y / 16f);
            float lift = Even(_rise + _riseSpeed) - Even(_rise), floor = SceneAt.Y - lift, feet = me.Bottom.Y;
            Vector2 carried = me.position - new Vector2(0f, lift);
            if (!Collision.SolidCollision(carried, me.width, me.height))
                me.position = carried;
            else if (feet > floor + 120f)
            {
                WandererHoldPlayer.Return(me, SceneAt - new Vector2(0f, 60f), SceneAt - new Vector2(0f, 260f));     // застрял под чужой крышей
                return;
            }

            if (_slip >= SlipDisc)
                return;             // круга больше нет: падают вместе

            feet = me.position.Y + me.height;
            float dx = me.Center.X - _anchor.X;
            bool over = MathF.Abs(dx) < DiscHalf;
            if (over && me.velocity.Y >= 0f && feet <= floor + 18f && feet + me.velocity.Y >= floor - 1f)
            {
                me.position.Y = floor - me.height;
                me.velocity.Y = 0f;
            }
            else if (feet > floor + 18f)
            {
                // сорвался: поток подхватывает и несёт обратно
                float deep = Ramp(feet - floor, 18f, 260f);
                me.velocity.Y = MathHelper.Lerp(me.velocity.Y, -9f - 10f * deep, 0.16f);
                if (!over)
                    me.velocity.X -= MathF.Sign(dx) * 0.5f;
                if (Main.rand.NextBool(2))
                    Spark(me.Bottom + new Vector2(Main.rand.NextFloat(-14f, 14f), 4f), new Vector2(0f, 5f), 1.1f);
                if (feet > floor + 900f)
                    WandererHoldPlayer.Return(me, SceneAt - new Vector2(0f, 60f), SceneAt - new Vector2(0f, 260f));
            }

            // Купол: половина эллипса над кругом, ниже круга — отвесные стенки. Углов у него нет: в них не доставали лучи и клешни
            var spot = new Vector2(dx, MathF.Min(feet - floor, 0f));
            float reach = new Vector2(spot.X / SideRoom, spot.Y / TopRoom).Length();
            if (reach <= 1f)
                return;
            Vector2 edge = spot / reach;
            float beyond = Vector2.Distance(spot, edge);
            if (beyond > 160f)
            {
                float low = Math.Max(feet - floor, 0f);
                WandererHoldPlayer.Return(me, new Vector2(_anchor.X + edge.X, floor + edge.Y + low - me.height / 2f), new Vector2(_anchor.X, floor - 260f));
                return;
            }
            Vector2 inward = -Vector2.Normalize(new Vector2(edge.X / (SideRoom * SideRoom), edge.Y / (TopRoom * TopRoom)));
            WandererHoldPlayer.Bounce(me, inward, 1.5f + beyond * 0.08f);
            if (Main.rand.NextBool(2))
                Spark(me.Center - inward * 20f, inward * 2f, 1.1f);
        }
    }
}
