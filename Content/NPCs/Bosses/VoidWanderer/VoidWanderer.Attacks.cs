using System;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Systems.CloakArena;

namespace SoADev.Content.NPCs.Bosses
{
    // Порядок атак и всё общее для них. Между атаками — рывок или связка рывков (.Pace.cs), одно и то же подряд не повторяется.
    //   Дорога: мешок, созвездие, комета; с PatchLife — ещё заплатки и шнурок.
    //   Внутри мешка: три скитальца, созвездие, пушки, переворот; один раз на SunLife — солнце.
    //   После: вознесение и срыв от врат (.Ladder.cs, .Fall.cs), а в самом конце — Полярная звезда: он неуязвим, надо
    //   продержаться (.Pole.cs). За ней он падает, и дальше решает игрок (.End.cs, .Plea.cs, .Verdict.cs).
    // Что опасно, видно по телу, вспышке и звуку; зон-рамок и текста нет. Убежать от атаки нельзя: её середина
    // идёт за игроком, пока не ударит, или держит его сама (.Hold.cs). Углы и места каждый раз другие.
    //
    // Середину атаки и узор (_anchor, _seed) сервер выбирает в Enter и рассылает вместе с состоянием, дальше
    // все машины считают одно и то же. Урон «по фигуре» (линии, дуги, двойники) каждый клиент
    // проверяет по своему игроку — как ванильное касание; летящее — обычные враждебные снаряды.
    public partial class VoidWanderer
    {
        private const float PatchLife = 0.8f, SunLife = 0.45f;
        private const int MaxFlips = 2;

        // Урон в обычном режиме. Снарядам ванилла сама удваивает
        private const int StarDamage = 22, MoteDamage = 18, StaffDamage = 28, LuggageDamage = 20, BallDamage = 30;
        private const int FigureDamage = 58, ArcDamage = 48, DoubleDamage = 55;

        private const int DazedTicks = 130;
        private const float DazedDamage = 1.3f;

        private Vector2 _anchor;        // середина атаки
        private int _seed;

        // Нужны только серверу
        private bool _dashNext;
        private bool _sunDone;
        private int _flips;
        private EState _last = EState.Walk;
        private EState _queued = EState.Walk;       // заказанная командой атака; Walk — нет

        private void SendAttacks(BinaryWriter writer)
        {
            writer.WriteVector2(_anchor);
            writer.Write(_seed);
            writer.Write((byte)State);      // что едет дальше, зависит от атаки
            switch (State)
            {
                case EState.Sack: SendMeal(writer); break;
                case EState.Comet: SendComet(writer); break;
                case EState.Cord: SendCord(writer); break;
                case EState.Cannons: SendGuns(writer); break;
                case EState.Pole: SendPole(writer); break;
                case EState.Ladder: SendAscent(writer); break;
                case >= EState.End: SendEnd(writer); break;
            }
        }

        private void ReceiveAttacks(BinaryReader reader)
        {
            _anchor = reader.ReadVector2();
            _seed = reader.ReadInt32();
            switch ((EState)reader.ReadByte())
            {
                case EState.Sack: ReceiveMeal(reader); break;
                case EState.Comet: ReceiveComet(reader); break;
                case EState.Cord: ReceiveCord(reader); break;
                case EState.Cannons: ReceiveGuns(reader); break;
                case EState.Pole: ReceivePole(reader); break;
                case EState.Ladder: ReceiveAscent(reader); break;
                case >= EState.End: ReceiveEnd(reader); break;
            }
        }

        // --- Выбор ---

        private EState NextAttack(float life)
        {
            if (_queued != EState.Walk)
            {
                EState wanted = _queued;
                _queued = EState.Walk;
                return _last = wanted;
            }
            if (InCloak && life <= SunLife && !_sunDone)
            {
                _sunDone = true;
                return _last = EState.Sun;
            }

            _dashNext = !_dashNext;
            if (_dashNext)
            {
                PlanChain();
                return EState.Dash;
            }

            Span<EState> pool = stackalloc EState[6];
            int count = 0;
            if (InCloak)
            {
                pool[count++] = EState.Three;
                pool[count++] = EState.Stars;
                pool[count++] = EState.Cannons;
                if (_flips < MaxFlips)
                    pool[count++] = EState.Flip;
            }
            else
            {
                pool[count++] = EState.Sack;
                pool[count++] = EState.Stars;
                pool[count++] = EState.Comet;
                if (life <= PatchLife)
                {
                    pool[count++] = EState.Patches;
                    pool[count++] = EState.Cord;
                }
            }
            EState next;
            do
                next = pool[Main.rand.Next(count)];
            while (next == _last);
            if (next == EState.Flip)
                _flips++;
            return _last = next;
        }

        // Команда разработчика: следующая атака — эта. Переводит бой в ту часть, где атака возможна; false — такой нет
        internal bool Order(string name)
        {
            if (name is "kill" or "spare")         // приговор без игрока: где стоит, там и вынесли
            {
                if (State != EState.Plea)
                    return false;
                _struck = name == "kill" ? StrikesToKill : _struck;
                Judge(name == "kill" ? EState.Slain : EState.Spared);
                return true;
            }
            (string Name, LadderStop Only) = name.ToLowerInvariant() switch
            {
                "burn" => ("Sun", LadderStop.None),
                "trail" => ("Comet", LadderStop.None),
                "chime" => ("Ladder", LadderStop.Chime),
                "ballast" => ("Ladder", LadderStop.Ballast),
                "rays" => ("Ladder", LadderStop.Rays),
                "slam" => ("Ladder", LadderStop.Slam),
                "crumble" => ("Ladder", LadderStop.Crumble),
                "beasts" => ("Ladder", LadderStop.Beasts),
                "fall" => ("Ladder", LadderStop.None),
                ['p', 'o', 'l', 'e', >= '1' and <= '7'] => ("Pole", LadderStop.None),       // с этой части
                _ => (name, LadderStop.None),
            };
            if (!Enum.TryParse(Name, ignoreCase: true, out EState wanted) || wanted < EState.Dash || wanted > EState.Plea)
                return false;
            _rehearse = Only;
            _hurry = name.Equals("fall", StringComparison.OrdinalIgnoreCase);       // сразу срыв
            _poleSkip = wanted == EState.Pole && char.IsAsciiDigit(name[^1]) ? name[^1] - '1' : 0;
            switch (wanted)
            {
                case EState.Sack or EState.Patches or EState.Comet or EState.Cord when InCloak:
                    return false;
                case EState.Three or EState.Flip or EState.Sun or EState.Cannons when !InCloak:
                    if (Stage == EStage.Spent)
                        return false;
                    NPC.life = Math.Min(NPC.life, (int)(NPC.lifeMax * SwallowLife));
                    break;
                case EState.Pole or EState.Ladder or >= EState.End:
                    NPC.life = Math.Min(NPC.life, (int)(NPC.lifeMax * AscentLife));
                    if (Stage == EStage.Road)
                        Stage = EStage.Spent;
                    else if (InCloak && wanted != EState.Ladder)
                        (wanted, _hurry) = (EState.Ladder, true);       // из мешка дорога одна: через срыв, прямо к полюсу
                    break;
                case EState.Swallow or EState.Leave or EState.Dazed:
                    return false;
            }
            _queued = wanted;
            NPC.netUpdate = true;
            return true;
        }

        // --- Ход ---

        // Зовётся из Enter, только сервер
        private void PlaceAttack()
        {
            Player target = Target;
            Vector2 was = _anchor;
            if (State != EState.Leave && !(Finale && _fell))      // рисунок прошлой атаки ещё тает на своём месте; место падения одно на весь конец
            {
                _anchor = target.Center;
                _seed = Main.rand.Next(1, 10000);
            }
            _meal.Clear();
            _fed = 0f;
            _caught = -1;
            Array.Clear(_cometFrom);
            if (State == EState.Pole)
                FindPole(target, was);
            if (State == EState.Ladder)
                FindLadder(target);
            if (Finale && !_fell)
                FindEnd();
            if (State == EState.Three)
                _scatterFrom = NPC.Center;
        }

        private void Attack(Player target)
        {
            switch (State)
            {
                case EState.Dazed: Dazed(); break;
                case EState.Sack: Sack(target); break;
                case EState.Stars: ThrowFigure(target); break;
                case EState.Patches: Patches(target); break;
                case EState.Comet: Comet(target); break;
                case EState.Cord: Cord(target); break;
                case EState.Three: Three(target); break;
                case EState.Flip: Flip(target); break;
                case EState.Sun: Sun(target); break;
                case EState.Cannons: Cannons(target); break;
                case EState.Pole: Pole(target); break;
                case EState.Ladder: Ladder(target); break;
                case EState.End: End(target); break;
                case EState.Plea: Plea(target); break;
                case EState.Slain: Slain(); break;
                case EState.Spared: Spared(target); break;
            }
        }

        private void Finish(Player target)
        {
            Side = SideOf(NPC.Center.X - target.Center.X);
            Enter(EState.Walk);
        }

        // Прямо под ним — смотрит, куда смотрел: иначе вертелся бы на каждый шаг игрока
        private void FaceTarget(Player target)
        {
            float dx = target.Center.X - NPC.Center.X;
            if (NPC.direction == 0 || MathF.Abs(dx) > 30f)
                NPC.direction = SideOf(dx);
        }

        // Оглушён: стоит на месте, вокруг шляпы кружат звёзды, урона получает больше
        private void Dazed()
        {
            NPC.velocity *= 0.9f;
            NPC.velocity.Y += MathF.Sin(Timer * 0.12f) * 0.02f;
            if (Timer >= DazedTicks)
                Enter(EState.Walk);
        }

        // ticks — сколько простоит
        private void Daze(int ticks) => Enter(EState.Dazed, DazedTicks - ticks);

        private int ProjectileDamage(int normal) => NPC.GetAttackDamage_ForProjectiles(normal, normal * 0.8f);

        // Только сервер
        private Projectile Throw(int type, Vector2 at, Vector2 velocity, int damage, float ai0 = 0f, float ai1 = 0f, float ai2 = 0f)
            => Projectile.NewProjectileDirect(NPC.GetSource_FromAI(), at, velocity, type, damage > 0 ? ProjectileDamage(damage) : 0, 2f,
                Main.myPlayer, ai0, ai1, ai2);

        private static bool MeAlive => !Main.dedServ && Main.LocalPlayer.active && !Main.LocalPlayer.dead && !Main.LocalPlayer.ghost;

        // Удар по игроку этой машины
        private void Strike(int damage, float fromX)
        {
            Player me = Main.LocalPlayer;
            if (!MeAlive || me.immune)
                return;
            me.Hurt(PlayerDeathReason.ByNPC(NPC.whoAmI), NPC.GetAttackDamage_ScaledByStrength(damage), me.Center.X < fromX ? -1 : 1);
        }

        internal static float HashOf(int seed, int i) => Hash(seed * 7 + i * 31);

        // Случайное число атаки: одно и то же на всех машинах
        private float Roll(int i, float from, float to) => MathHelper.Lerp(from, to, HashOf(_seed, i));

        // Живой скиталец с этим номером — снарядам и звёздам, которые живут вместе с его атакой
        internal static VoidWanderer Of(float whoAmI)
        {
            int i = (int)whoAmI;
            return i >= 0 && i < Main.maxNPCs && Main.npc[i].active ? Main.npc[i].ModNPC as VoidWanderer : null;
        }

        internal float Clock => Timer;
        internal Player Target => Main.player[NPC.target];
    }
}
