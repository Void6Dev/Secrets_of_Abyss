using System;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Common.Systems
{
    // Босс со стадиями: ai[0] — стейт, ai[1] — таймер, ai[2] — подстадия, ai[3] — данные стадии.
    // Всё, что StageSync'у нужно знать о таком боссе
    public interface IStagedNpc
    {
        StageSync Sync { get; }

        // Темп стадии (фиксируется на входе, уезжает с пакетом) и убыль таймера за тик прямо сейчас
        float StageRate { get; set; }
        float StageStep { get; }

        // Таймер убывает в конце AI (true) или в начале (false)
        bool StageTimerLast { get; }

        // Стадию заканчивает событие (посадка, стена), а не таймер
        bool StageEndsByEvent { get; }

        // В конце стадии ничего не происходит: следующую можно начинать сразу
        bool StageNothingToFinish { get; }

        // Такая стадия обрывает текущую, доигрывать нечего
        bool StageInterrupts(float state, float subState);

        // Доиграть текущую стадию в этом же тике: таймер в ноль, один проход её AI
        void FinishStage();

        // Босса сейчас не видно: под землёй, растворился. Переносим сразу, без сглаживания
        bool StageHidden { get; }

        // Стадия пришла с сервера, а не из своего AI
        void StageAdopted();

        // Таймер перескочил вперёд на столько единиц: анимации пора догонять
        void StageSkipped(float timer);

        // Скорость поправлена сетью: это не толчок, пружинам на неё отвечать не нужно
        void VelocityCorrected(Vector2 delta);

        float MergeStageData(float local, float server);
    }

    // СТАДИИ БОССА ПО СЕТИ.
    //
    // Раньше пакет NPC просто затирал ai[] на клиенте. Пакет «началась следующая стадия» приходил за
    // тик до того, как клиент доигрывал текущую, — и сам удар, его звук и пыль пропадали. Опоздавший
    // пакет, наоборот, откатывал картинку назад, и клип начинался заново.
    //
    // Теперь у каждой стадии есть номер, и клиент знает, что пришло:
    //   • та же стадия — таймер не прыгает, расхождение лечится темпом (Pace), позиция — сглаживанием;
    //   • следующая — ждёт, пока клиент доиграет текущую (недолго), и встаёт на её место;
    //   • прошлая — клиент уже ушёл вперёд сам, пакет его не откатывает.
    // Что будет дальше, решает сервер: клиент в конце атаки ждёт его слова, а не угадывает.
    //
    // Исключение — предсказания (хват, схватка): их клиент начинает сам и шлёт серверу пакетом с номером.
    // Сервер отвечает на номер в любом случае, принял он предсказание или нет (Answer). Без ответа
    // отвергнутая схватка жила на экране игрока до полутора секунд, хотя босс давно был оглушён.
    //
    // В одиночной игре и на сервере модуль только считает номера.
    public sealed class StageSync
    {
        private const float FinishWindow = 24f;    // столько тиков текущей стадии клиент доигрывает
        private const float FinishPace = 1.5f;     // и быстрее обычного: сервер уже в следующей
        private const float LeadMove = 12f;        // на столько тиков вперёд или назад ведём позицию по скорости
        private const float MaxDrift = 10f;        // расхождение часов больше — прыгаем, меньше — догоняем темпом
        private const float StartLag = 4f;         // новая стадия начинается не позже сервера, чем на столько
        private const float DriftIdle = 3.5f;      // отставание, которое не трогаем
        private const int LeadTicks = 40;          // столько тиков верим своей стадии, если сервер ещё в прошлой
        private const int AwaitResume = 8;         // ждём, а сервер всё ещё в этой стадии — играем дальше
        private const int AwaitMax = 45;
        private const float OffsetDecay = 0.88f;   // поверх ванильных 2–4 px/тик: поправка гаснет за ~четверть секунды
        private const float OffsetMax = 480f;      // дальше — телепорт, тянуть тушу через экран незачем

        private struct Frame
        {
            public ushort Serial;
            public Vector2 Position, Velocity, NetOffset;
            public int Direction, SpriteDirection;
            public float State, Timer, SubState, Data;
            public float Rate;
            public bool NoTileCollide;
        }

        private readonly NPC _npc;
        private readonly IStagedNpc _owner;

        private ushort _serial;
        private Frame _kept;          // своё состояние: ваниль затирает его раньше, чем зовёт ReceiveExtraAI
        private bool _hasKept;
        private Frame _incoming;
        private Frame _next;          // стадия, которую сервер уже начал
        private bool _hasNext;
        private int _nextAge;
        private float _nextFull;      // её таймер в первом пакете: столько она длится

        private float _serverTimer;   // где сейчас таймер сервера по последнему пакету
        private bool _hasServerTimer;
        private int _sinceChange;
        private int _spentTicks;      // тиков с нулевым таймером
        private int _claimTicks;      // своё предсказание, о котором серверу уже сказано
        private bool _claiming;
        private byte _claimId;        // номер последнего предсказания этой машины
        private bool _answered;       // пакет, что сейчас разбираем, отправлен уже после ответа на него
        private byte _answerPlayer = byte.MaxValue, _answerId; // сервер: чьё предсказание разобрано последним
        private int _awaitAge;

        // Стадия кончилась, следующую назовёт сервер. AI стадии в это время не крутится
        public bool Awaiting { get; private set; }

        // Стейт, который сервер уже начал, пока мы доигрываем свой; -1 — такого нет
        public float NextState => _hasNext ? _next.State : -1f;

        // Во сколько раз быстрее идти часам стадии, чтобы сойтись с сервером
        public float Pace { get; private set; } = 1f;

        public StageSync(NPC npc, IStagedNpc owner)
        {
            _npc = npc;
            _owner = owner;
        }

        private static bool Client => Main.netMode == NetmodeID.MultiplayerClient;

        #region Смена стадии

        // Первой строкой в EnterState/EnterSubState. true — стадию поставил (или поставит) сервер, выходим.
        // decision — куда идти дальше, решает сервер; false — продолжение известно, клиент играет сам
        public bool Intercept(bool decision)
        {
            if (!Client)
                return false;
            if (_claiming)
            {
                _claiming = false;
                return false;
            }
            if (_hasNext)
            {
                Adopt(_next, _nextAge);
                return true;
            }
            if (!decision)
                return false;
            BeginAwait();
            return true;
        }

        // Последней строкой там же
        public void Changed()
        {
            _serial++;
            ResetStageClock();
            _npc.netUpdate = true;
            _npc.netSpam = 0; // смену стадии ваниль не должна придержать
            if (Client)
                Keep();
        }

        // Дальше решает сервер. На клиенте — true: стадия уже принята или ждём пакета
        public bool AwaitServer()
        {
            if (!Client)
                return false;
            if (_hasNext)
                Adopt(_next, _nextAge);
            else
                BeginAwait();
            return true;
        }

        // Номер для пакета о предсказании. Каждому пакету — свой, даже если Claim за ним не идёт
        public byte NextClaim() => ++_claimId;

        // Сервер разобрал пакет о предсказании. Звать и при отказе: стадия, которая уедет с ответом, —
        // правда, и клиент встанет в неё, а не будет держаться за своё
        public void Answer(int player, byte claim)
        {
            _answerPlayer = (byte)player;
            _answerId = claim;
            _npc.netUpdate = true;
            _npc.netSpam = 0;
        }

        // Клиент сам начал стадию и сообщил об этом серверу своим пакетом (NextClaim): до ответа верим себе
        public void Claim(int ticks)
        {
            if (!Client)
                return;
            _claimTicks = ticks;
            _claiming = true;
            _hasNext = false;
        }

        private void BeginAwait()
        {
            if (Awaiting)
                return;
            Awaiting = true;
            _awaitAge = 0;
        }

        private void ResetStageClock()
        {
            _sinceChange = 0;
            _spentTicks = 0;
            _hasServerTimer = false;
            Awaiting = false;
            Pace = 1f;
        }

        #endregion

        #region Тик

        // Начало AI
        public void Tick()
        {
            if (!Client)
                return;

            _npc.netOffset *= _owner.StageHidden ? 0f : OffsetDecay;
            _sinceChange++;
            _spentTicks = _npc.ai[1] <= 0f ? _spentTicks + 1 : 0;
            if (_claimTicks > 0 && --_claimTicks == 0)
                _sinceChange = LeadTicks; // сервер не подтвердил — следующий же пакет правее
            if (Awaiting && ++_awaitAge > AwaitMax)
                Awaiting = false;

            if (_hasNext)
            {
                _nextAge++;
                if (Awaiting || _spentTicks >= 2)
                    Adopt(_next, _nextAge);
                else if (_nextAge > FinishWindow)
                    FinishThenAdopt();
            }

            float step = Math.Max(0.05f, _owner.StageStep);
            if (_hasServerTimer)
                _serverTimer = Math.Max(0f, _serverTimer - step);
            float behind = _hasServerTimer && _npc.ai[1] > 0f ? (_npc.ai[1] - _serverTimer) / step : 0f;
            Pace = _hasNext ? FinishPace : behind > MaxDrift * 0.6f ? 1.3f : behind > DriftIdle ? 1.15f : behind < -1f ? 0.85f : 1f;
        }

        // Стадия на клиенте затянулась: заканчиваем её там, где закончил сервер, со всеми её ударами
        private void FinishThenAdopt()
        {
            MoveKeepingPicture(_next.Position);
            _owner.FinishStage();
            if (_hasNext)
                Adopt(_next, _nextAge);
        }

        // После движения NPC
        public void Keep()
        {
            _kept = Capture(_serial);
            _hasKept = true;
        }

        #endregion

        #region Пакет

        public void Write(BinaryWriter writer)
        {
            writer.Write(_serial);
            writer.Write(_owner.StageRate);
            writer.Write(_npc.noTileCollide);
            writer.Write(_answerPlayer);
            writer.Write(_answerId);
        }

        // Первым в ReceiveExtraAI
        public void Read(BinaryReader reader)
        {
            ushort serial = reader.ReadUInt16();
            float rate = reader.ReadSingle();
            bool noTileCollide = reader.ReadBoolean();
            byte player = reader.ReadByte(), claim = reader.ReadByte();
            _answered = player == Main.myPlayer && claim == _claimId;
            _incoming = Capture(serial);
            _incoming.Rate = rate;
            _incoming.NoTileCollide = noTileCollide;
        }

        // Последним в ReceiveExtraAI: остальные поля пакета уже прочитаны
        public void Resolve()
        {
            Frame server = _incoming;
            if (!Client || !_hasKept)
            {
                _serial = server.Serial;
                _owner.StageRate = server.Rate;
                _npc.noTileCollide = server.NoTileCollide;
                _serverTimer = server.Timer;
                _hasServerTimer = true;
                if (Client)
                    Keep();
                return;
            }

            Frame local = _kept;
            Restore(local);
            bool sameStage = server.State == local.State && server.SubState == local.SubState;

            if (_claimTicks > 0)
            {
                if (!sameStage && !_answered)
                    return; // отправлен раньше, чем сервер узнал о предсказании
                _claimTicks = 0;
                if (!sameStage)
                {
                    Adopt(server, 0); // отказал — или принял и успел уйти дальше
                    return;
                }
                _serial = server.Serial;
            }

            int ahead = (short)(server.Serial - _serial);
            if (ahead == 0 && sameStage)
            {
                Merge(server, local);
            }
            else if (ahead > 0)
            {
                if (!_hasNext || _next.Serial != server.Serial)
                    _nextFull = server.Timer;
                _next = server;
                _nextAge = 0;
                _hasNext = true;
                if (Awaiting || _spentTicks >= 2 || !WorthFinishing(server, local, ahead))
                    Adopt(server, 0);
            }
            else if (ahead == 0 || _sinceChange >= LeadTicks)
            {
                Adopt(server, 0); // предсказали не то
            }
            Keep();
        }

        private bool WorthFinishing(in Frame server, in Frame local, int ahead)
        {
            if (ahead > 2 || _owner.StageNothingToFinish || _owner.StageInterrupts(server.State, server.SubState))
                return false;
            return _owner.StageEndsByEvent || local.Timer / Math.Max(0.05f, _owner.StageStep) <= FinishWindow;
        }

        // Та же стадия: правим позицию и скорость, часы сводим темпом
        private void Merge(in Frame server, in Frame local)
        {
            float step = Math.Max(0.05f, _owner.StageStep);
            float behind = (local.Timer - server.Timer) / step;

            if (Awaiting)
            {
                if (_awaitAge <= AwaitResume || server.Timer <= 0f)
                    return;
                Awaiting = false; // сервер и не думал заканчивать
            }

            if (Math.Abs(behind) > MaxDrift)
            {
                _npc.ai[1] = server.Timer;
                if (behind > 0f)
                    _owner.StageSkipped(local.Timer - server.Timer);
                behind = 0f;
            }
            _serverTimer = server.Timer;
            _hasServerTimer = true;

            _npc.ai[3] = _owner.MergeStageData(local.Data, server.Data);
            _npc.direction = server.Direction;
            _npc.spriteDirection = server.SpriteDirection;
            if (server.NoTileCollide != _npc.noTileCollide && Math.Abs(behind) < 1f)
                _npc.noTileCollide = server.NoTileCollide;

            // Наши часы отстают на behind тиков — столько же туше ещё идти до точки сервера
            Vector2 drawn = _npc.position + _npc.netOffset;
            _npc.position = server.Position - server.Velocity * behind;
            KeepPicture(drawn);
            _owner.VelocityCorrected(server.Velocity - local.Velocity);
            _npc.velocity = server.Velocity;
        }

        private void Adopt(in Frame server, int age)
        {
            bool changed = _npc.ai[0] != server.State || _npc.ai[2] != server.SubState;
            float full = _hasNext ? Math.Max(_nextFull, server.Timer) : server.Timer;
            _hasNext = false;
            _claimTicks = 0;
            Vector2 drawn = _npc.position + _npc.netOffset;

            _npc.ai[0] = server.State;
            _npc.ai[1] = server.Timer;
            _npc.ai[2] = server.SubState;
            _npc.ai[3] = server.Data;
            _npc.direction = server.Direction;
            _npc.spriteDirection = server.SpriteDirection;
            _npc.velocity = server.Velocity;
            _npc.noTileCollide = server.NoTileCollide;
            _owner.StageRate = server.Rate;
            _serial = server.Serial;
            ResetStageClock();

            // Пока доигрывали прошлую стадию, сервер ушёл вперёд. Начинаем почти с начала и нагоняем
            float step = Math.Max(0.05f, _owner.StageStep);
            _serverTimer = Math.Max(0f, server.Timer - age * step);
            _hasServerTimer = true;
            if (_owner.StageTimerLast)
                full += step; // пакет ушёл уже после убыли таймера, а у нас она в этом тике ещё впереди
            float timer = Math.Min(full, _serverTimer + StartLag * step);
            _npc.ai[1] = timer;

            Vector2 travelled = server.Velocity * MathHelper.Clamp((server.Timer - timer) / step, -LeadMove, LeadMove);
            if (travelled != Vector2.Zero && !server.NoTileCollide)
                travelled = Collision.TileCollision(server.Position, travelled, _npc.width, _npc.height);
            _npc.position = server.Position + travelled;
            KeepPicture(drawn);

            if (changed)
                _owner.StageAdopted();
            if (full > timer)
                _owner.StageSkipped(full - timer);
            Keep();
        }

        private void MoveKeepingPicture(Vector2 position)
        {
            Vector2 drawn = _npc.position + _npc.netOffset;
            _npc.position = position;
            KeepPicture(drawn);
        }

        // Нарисованная туша остаётся, где была: разница уходит в netOffset и гаснет
        private void KeepPicture(Vector2 drawn)
        {
            Vector2 offset = drawn - _npc.position;
            bool smooth = !_owner.StageHidden && Main.multiplayerNPCSmoothingRange > 0 && offset.LengthSquared() < OffsetMax * OffsetMax;
            _npc.netOffset = smooth ? offset : Vector2.Zero;
        }

        private Frame Capture(ushort serial) => new()
        {
            Serial = serial,
            Position = _npc.position,
            Velocity = _npc.velocity,
            NetOffset = _npc.netOffset,
            Direction = _npc.direction,
            SpriteDirection = _npc.spriteDirection,
            State = _npc.ai[0],
            Timer = _npc.ai[1],
            SubState = _npc.ai[2],
            Data = _npc.ai[3],
            Rate = _owner.StageRate,
            NoTileCollide = _npc.noTileCollide,
        };

        private void Restore(in Frame frame)
        {
            _npc.position = frame.Position;
            _npc.velocity = frame.Velocity;
            _npc.netOffset = frame.NetOffset;
            _npc.direction = frame.Direction;
            _npc.spriteDirection = frame.SpriteDirection;
            _npc.ai[0] = frame.State;
            _npc.ai[1] = frame.Timer;
            _npc.ai[2] = frame.SubState;
            _npc.ai[3] = frame.Data;
        }

        #endregion
    }

    // Запоминает состояние каждого такого босса после движения: пакет приходит между тиками
    public class StageSyncSystem : ModSystem
    {
        public override void PostUpdateNPCs()
        {
            if (Main.netMode != NetmodeID.MultiplayerClient)
                return;
            foreach (NPC npc in Main.ActiveNPCs)
            {
                if (npc.ModNPC is IStagedNpc staged)
                    staged.Sync.Keep();
            }
        }
    }
}
