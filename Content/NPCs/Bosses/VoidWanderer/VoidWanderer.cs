using System;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent.ItemDropRules;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Systems;
using SoADev.Common.Systems.CloakArena;
using SoADev.Content.Items.Consumables;
using SoADev.Content.Items.Consumables.Keys;
using SoADev.Content.Items.Placeables;
using SoADev.Content.Items.Tools;

namespace SoADev.Content.NPCs.Bosses
{
    // Пустотный скиталец — секретный босс: созвездие-путник, которое носит за спиной мешок размером
    // с ночь. С него падает Карманная пустота (Items/Tools/PocketVoid). С Владыкой из Docs/Story.md
    // это разные персонажи.
    //
    // Ход боя:
    //   Arrive  — звёзды падают с неба и загораются по одной, между ними тянутся линии, проступает тело;
    //   Walk    — шагает по воздуху рядом с игроком, выбирает следующую атаку;
    //   Dash    — нацеливает посох и рвёт ночь насквозь, сквозь игрока на другую сторону (.Dash.cs);
    //   Swallow — на SwallowLife распахивает мешок и накрывает им всех, кто рядом: вокруг изнанка
    //             мешка с тем, что он унёс (CloakArenaSystem). Мешок теперь — арена, на нём его нет;
    //   Release — на ReleaseLife (или добит внутри) выпускает всех туда, где накрыл; мешок снова на нём;
    //   Ladder  — вознесение: поднимается к вратам в небе, а игрок с ним. Они захлопываются перед ним, и все летят вниз (.Ladder.cs, .Fall.cs);
    //   Pole    — последнее, Полярная звезда: рассеялся в созвездие и неуязвим, ночь кружит узорами под музыку, а он догорает (.Pole.cs);
    //   End     — падает на землю и гаснет звезда за звездой; мешок остаётся игроку (.End.cs);
    //   Leave   — некого ждать: гаснет, добычи нет.
    // Темп — передышки и связки — .Pace.cs, смена частей под музыку — .Turn.cs. Атаки: какие и когда — .Attacks.cs. Дорога до мешка — .Sack.cs, .Road.cs, .Comet.cs, .Cord.cs; внутри —
    // .Three.cs, .Cloak.cs, .Sun.cs; после — .Ladder.cs и .LadderStops.cs, .Pole.cs. Чем он занят телом в каждый миг — .Acts.cs.
    // Вознесение: порядок шести атак — .LadderStops.cs, «Балласт» — .Ballast.cs, «Звери неба» — .Beasts.cs (рисует SkyBeast),
    // удары по кругу — .Blows.cs, небо и врата — AscensionSky. Полярная звезда: узоры — PoleDance, небо — PoleSky. Прорехи за ним — NightRifts, звезда фигуры — ConstellationStar.
    // Солнце — Projectiles/VoidWanderer/StolenSun*.cs (шейдеры StolenSun.fx, StarDeath.fx).
    // Игрока в атаке держит WandererHoldPlayer (клетка, петля, полюс, лестница).
    // Призыв — поймать его созвездие в телескоп в полночь (Common/Systems/Telescope), рисунок на небе — .Sky.cs. Бой один
    // на мир: после победы созвездия на небе больше нет (TelescopeSummon.InSky).
    // Музыка — WandererMusic, одна песня на весь бой.
    // Ещё не сделано: созвездие на обычном небе, дыра в небе после победы. Призвать
    // сразу — /soavoid (сборка разработчика), любую атаку — /soavoid <имя>.
    //
    // Рисунок и звук — .Visuals.cs, рисунок атак — .AttackVisuals.cs, точки созвездия — .Stars.cs.
    // Спрайты — Docs/art_sources/VoidWanderer.aseprite, слой sack — VoidWanderer.png, body — _Body (тело в
    // мешке), bare — _Bare (тело без мешка), mask — _Mask (R — свет подкладки, G и B — плотность газа body и bare):
    //   aseprite -b --layer sack VoidWanderer.aseprite --sheet VoidWanderer.png --sheet-type rows --sheet-columns 8
    // Листы в масштабе 1 арт-пиксель = 1 пиксель файла, вдвое их увеличивает DrawSheet.
    // Чисто белый пиксель в body и bare — звезда: плотная и мерцает, какой бы ни была маска.
    // Пространство имён без папки: иначе оно совпало бы с именем класса
    [AutoloadBossHead]
    public partial class VoidWanderer : ModNPC
    {
        internal enum EState
        {
            Arrive, Walk, Dash, Three, Swallow, Release, Leave, Dazed,
            Sack, Stars, Patches, Comet, Cord,          // дорога
            Flip, Sun, Cannons,                         // внутри мешка
            Ladder, Pole, End                           // под конец
        }

        // Где идёт бой: до мешка, внутри него, после
        private enum EStage { Road, Cloak, Spent }

        private const float SwallowLife = 0.6f;
        private const float ReleaseLife = 0.25f;
        private const float LoseRange = 4200f;
        private const int LoseTicks = 90;

        private const int ArriveTicks = 118;

        // Шаг
        private const float WalkDistance = 310f, WalkHeight = 70f;
        private const float WalkSpeed = 9f, WalkInertia = 18f;
        private const float CatchUpFrom = 900f, CatchUpSpeed = 17f;

        // Распад и сбор
        private const int ScatterTicks = 66;

        // Мешок накрывает
        private const int SwallowOpen = 26;         // подошёл и раскрывает
        private const int SwallowCover = 92;        // пустота пошла наружу
        private const int CoverTicks = 50;
        private const int SwallowSwap = SwallowCover + CoverTicks;
        private const int HoldTicks = 20;           // вокруг только космос
        private const int RevealTicks = 56;
        private const int SwallowEnd = SwallowSwap + HoldTicks + RevealTicks;
        private const float SwallowDistance = 190f;
        private const int StepBackFrom = SwallowCover + 20;     // накрыл — и в пустоте отходит от игрока
        private const float StepBackDistance = 240f;
        private const float SwallowRange = LoseRange;   // кого заберёт: всех, кто в бою
        private const float PullAccel = 0.55f, PullSpeed = 7.5f;

        // Мешок выпускает
        private const int ReleaseCover = 16;        // открывается на 86-м тике: столько длится связка TOROAD, и вступает тема
        private const int ReleaseSwap = ReleaseCover + CoverTicks;
        private const int ReleaseEnd = ReleaseSwap + HoldTicks + RevealTicks;

        internal EState State
        {
            get => (EState)NPC.ai[0];
            private set => NPC.ai[0] = (float)value;
        }

        private ref float Timer => ref NPC.ai[1];

        private EStage Stage
        {
            get => (EStage)NPC.ai[2];
            set => NPC.ai[2] = (float)value;
        }

        // По какую сторону от игрока держится: -1 или 1
        private ref float Side => ref NPC.ai[3];

        private Vector2 _outside;       // где стоял, когда накрыл
        private Vector2 _scatterFrom;
        private bool _dying;            // добит внутри: выпустит всех и погаснет
        private int _lost;

        internal static bool Server => Main.netMode != NetmodeID.MultiplayerClient;

        private bool InCloak => Stage == EStage.Cloak;

        // Арена занята боем: строится, открыта или из неё ещё не все вышли
        internal static bool HoldsArena
        {
            get
            {
                foreach (NPC npc in Main.ActiveNPCs)
                {
                    if (npc.ModNPC is VoidWanderer w && (w.InCloak || w.State is EState.Swallow or EState.Release || w._turnCalled && w.Stage == EStage.Road))
                        return true;
                }
                return false;
            }
        }

        public override string Texture => "SoADev/Content/NPCs/Bosses/VoidWanderer/VoidWanderer";

        public override void SetStaticDefaults()
        {
            Main.npcFrameCount[Type] = SheetRows;
            NPCID.Sets.MustAlwaysDraw[Type] = true;     // лестница, клетка и нити видны и тогда, когда сам он за краем экрана
            // Секретный: в бестиарии его нет, пока нет и самого боя
            NPCID.Sets.NPCBestiaryDrawOffset[Type] = new NPCID.Sets.NPCBestiaryDrawModifiers { Hide = true };
            NPCID.Sets.MPAllowedEnemies[Type] = true;
            NPCID.Sets.TeleportationImmune[Type] = true;
            NPCID.Sets.SpecificDebuffImmunity[Type][BuffID.Confused] = true;
            LoadSheets();
        }

        public override void SetDefaults()
        {
            NPC.width = CloakedWidth;
            NPC.height = BodyHeight;
            NPC.lifeMax = 43000;            // как Близнецы вместе: 20000 + 23000
            NPC.damage = 60;
            NPC.defense = 20;
            NPC.knockBackResist = 0f;
            NPC.aiStyle = -1;
            NPC.boss = true;
            NPC.noGravity = true;
            NPC.noTileCollide = true;
            NPC.npcSlots = 10f;
            NPC.HitSound = SoundID.NPCHit5;
            NPC.DeathSound = SoundID.NPCDeath7;
            NPC.value = Item.buyPrice(gold: 10);
            if (!Main.dedServ)
                Music = WandererMusic.Slot;
        }

        // Как у ванильных механических боссов
        public override void ApplyDifficultyAndPlayerScaling(int numPlayers, float balance, float bossAdjustment)
            => NPC.lifeMax = (int)(NPC.lifeMax * 0.75f * balance * bossAdjustment);

        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.WriteVector2(_dash);
            writer.Write(_dashPass);
            writer.Write(_dashPower);
            writer.WriteVector2(_outside);
            writer.WriteVector2(_scatterFrom);
            writer.Write(_dying);
            writer.Write((short)_turnIn);
            writer.Write(_turnCalled);
            SendAttacks(writer);
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            _dash = reader.ReadVector2();
            _dashPass = reader.ReadSingle();
            _dashPower = reader.ReadSingle();
            _outside = reader.ReadVector2();
            _scatterFrom = reader.ReadVector2();
            _dying = reader.ReadBoolean();
            _turnIn = reader.ReadInt16();
            _turnCalled = reader.ReadBoolean();
            ReceiveAttacks(reader);
        }

        // Состояния меняет сервер; клиент ждёт его пакет, досчитывая таймер дальше
        private void Enter(EState next, float timer = 0f)
        {
            if (!Server)
                return;
            if (next == EState.Walk)
                PlanBreath(State);
            else if (next != EState.Dash)
                ForgetTurn();
            State = next;
            Timer = timer;
            PlaceAttack();
            NPC.netUpdate = true;
        }

        // --- Ход ---

        public override void AI()
        {
            Player target = FindTarget();
            NPC.hide = false;                       // под пустотой спрячет Cover
            NPC.dontTakeDamage = TickIntroGuard() || State is EState.Arrive or EState.Swallow or EState.Release or EState.Pole or EState.End || Scattered || Far > 0.3f;
            NPC.takenDamageMultiplier = State == EState.Dazed ? DazedDamage : 1f;
            Timer++;
            TickTurn();

            switch (State)
            {
                case EState.Arrive:
                    Arrive(target);
                    break;
                case EState.Walk:
                    Walk(target);
                    break;
                case EState.Dash:
                    Dash(target);
                    break;
                case EState.Swallow:
                    Swallow(target);
                    break;
                case EState.Release:
                    Release(target);
                    break;
                case EState.Leave:
                    Leave();
                    break;
                default:
                    Attack(target);
                    break;
            }
            _farLeft = State == EState.Sun ? Far : State == EState.Leave ? MathF.Max(0f, _farLeft - 1f / 30f) : 0f;
            if (InCloak)
                NPC.velocity = StayIn(NPC.Center, NPC.velocity);
            Resize();
            UpdateVisuals();
        }

        // Гаснет до конца, даже если все отошли
        public override bool CheckActive() => State != EState.End;

        // Внутри мешка целью может быть только тот, кто тоже внутри
        private Player FindTarget()
        {
            NPC.TargetClosest(faceTarget: false);
            if (InCloak && !CloakArenaSystem.InRect(Main.player[NPC.target].Center))
            {
                // Ближе всех оказался тот, кто снаружи: берём ближайшего из тех, кто внутри
                float near = float.MaxValue;
                foreach (Player player in Main.ActivePlayers)
                {
                    float far = NPC.Distance(player.Center);
                    if (player.dead || player.ghost || far >= near || !CloakArenaSystem.InRect(player.Center))
                        continue;
                    near = far;
                    NPC.target = player.whoAmI;
                }
            }
            Player target = Main.player[NPC.target];
            bool here = target.active && !target.dead
                && (InCloak ? CloakArenaSystem.InRect(target.Center) : NPC.Distance(target.Center) < LoseRange);
            _lost = here ? 0 : _lost + 1;
            if (_lost > LoseTicks && !(State == EState.Ladder && _slip > 0) && State is not (EState.Arrive or EState.Swallow or EState.Release or EState.Leave or EState.End))
                Enter(EState.Leave);
            return target;
        }

        private static int SideOf(float dx) => dx < 0f ? -1 : 1;

        private void Arrive(Player target)
        {
            NPC.velocity = new Vector2(0f, 1.5f * (1f - Timer / ArriveTicks));   // спускается с неба
            NPC.direction = SideOf(target.Center.X - NPC.Center.X);
            if (Side == 0f)
                Side = -NPC.direction;
            if (Timer >= ArriveTicks)
                Enter(EState.Walk);
        }

        private void Walk(Player target)
        {
            NPC.direction = SideOf(target.Center.X - NPC.Center.X);
            StepTo(target.Center + new Vector2(Side * WalkDistance, -WalkHeight));

            if (!Server)
                return;
            EState part = NextPart;
            if (part != EState.Walk && (_queued == EState.Walk || part != EState.Ladder))
                AwaitTurn(target, part);
            else if (Timer >= _breath && NPC.Distance(target.Center) < CatchUpFrom)
                Enter(NextAttack(NPC.life / (float)NPC.lifeMax));
        }

        private void StepTo(Vector2 spot)
        {
            if (InCloak)
                spot = Within(spot);
            Vector2 way = spot - NPC.Center;
            float speed = way.Length() > CatchUpFrom ? CatchUpSpeed : WalkSpeed;
            Vector2 want = way * 0.08f;
            if (want.Length() > speed)
                want = Vector2.Normalize(want) * speed;
            NPC.velocity = (NPC.velocity * (WalkInertia - 1f) + want) / WalkInertia;
        }

        // Тело двумя кругами: шляпа с плечами и ноги. Ноги меньше — на полу арены он стоит, а не висит над ним
        private const float HeadRise = 34f, HeadRadius = 100f, LegsRadius = 92f;
        private const float WallPush = 6f;

        // Ближайшее место, где он целиком внутри мешка
        private static Vector2 Within(Vector2 center)
        {
            Vector2 head = new(0f, HeadRise);
            for (int i = 0; i < 3; i++)
                center = CloakArenaSystem.Fit(CloakArenaSystem.Fit(center - head, HeadRadius) + head, LegsRadius);
            return center;
        }

        // Шаг внутри мешка: блоки ему не помеха, а за стенку не выходит — скользит вдоль неё. Оказался снаружи — вернётся плавно
        private static Vector2 StayIn(Vector2 center, Vector2 step)
        {
            Vector2 next = center + step, push = Within(next) - next;
            float most = step.Length() + WallPush;
            return step + (push.Length() > most ? Vector2.Normalize(push) * most : push);
        }

        private void Leave()
        {
            NPC.velocity = new Vector2(NPC.velocity.X * 0.95f, MathF.Max(NPC.velocity.Y - 0.05f, -2f));
            NPC.EncourageDespawn(10);
            if (Timer >= LeaveTicks)
            {
                NPC.active = false;
                NPC.netUpdate = true;
            }
        }

        // --- Мешок ---

        private bool Takes(Player player)
            => player.active && !player.dead && !player.ghost && (NPC.Distance(player.Center) < SwallowRange
                || State == EState.Swallow && InCloak && Vector2.Distance(_outside, player.Center) < SwallowRange);     // сам он уже внутри, а игрок ещё нет

        private void Swallow(Player target)
        {
            if (Timer < SwallowSwap)
            {
                if (Timer < SwallowCover)
                {
                    NPC.direction = SideOf(target.Center.X - NPC.Center.X);
                    StepTo(target.Center + new Vector2(Side * SwallowDistance, -20f));
                }
                else if (Timer < StepBackFrom)
                    NPC.velocity *= 0.9f;
                if (Timer > SwallowOpen + 8 && Timer < StepBackFrom)
                    Pull();
            }
            if (Timer >= StepBackFrom)
                StepTo(target.Center + new Vector2(Side * StepBackDistance, -50f));

            // Не «ровно в этот тик»: пакет сервера несёт уже сам SwallowSwap, и клиент его перескакивает
            if (Server && !InCloak && Timer >= SwallowSwap)
                TakeInside(target);
            if (InCloak)
                TakeMe();

            if (Timer >= SwallowCover)
                Cover(Timer - SwallowCover, inward: false);
            if (Timer >= SwallowEnd)
                Enter(EState.Walk);
        }

        // Тянет к мешку: каждый клиент — себя
        private void Pull()
        {
            Player me = Main.LocalPlayer;
            if (Main.dedServ || !Takes(me))
                return;
            Vector2 way = Mouth - me.Center;
            float grip = MathHelper.Clamp((Timer - SwallowOpen) / 50f, 0f, 1f);
            if (way.Length() > 70f)
            {
                me.velocity += Vector2.Normalize(way) * PullAccel * grip;
                if (me.velocity.Length() > PullSpeed)
                    me.velocity = Vector2.Lerp(me.velocity, Vector2.Normalize(me.velocity) * PullSpeed, 0.25f);
            }
            me.fallStart = (int)(me.position.Y / 16f);
        }

        // Только сервер: клиент узнаёт о переносе по Stage и переносит себя сам (TakeMe)
        private void TakeInside(Player target)
        {
            if (!CloakArenaSystem.Standing)
                return;
            _outside = NPC.Center;
            Jump(CloakArenaSystem.Start - target.Center);       // прыгает вместе с целью: под пустотой они не сдвинутся
            Stage = EStage.Cloak;
            NPC.netUpdate = true;
        }

        private void TakeMe()
        {
            Player me = Main.LocalPlayer;
            if (Main.dedServ || !CloakArenaSystem.Standing || !Takes(me) || CloakArenaSystem.InRect(me.Center))
                return;
            ForgetTrail();
            me.GetModPlayer<CloakArenaPlayer>().Enter(CloakArenaSystem.Start);
            SoundEngine.PlaySound(SoundID.Item6 with { Pitch = -0.5f, Volume = 0.8f });
        }

        private void Release(Player target)
        {
            if (Timer < ReleaseSwap)
            {
                NPC.direction = SideOf(target.Center.X - NPC.Center.X);
                StepTo(target.Center + new Vector2(Side * SwallowDistance, -40f));
            }
            else
                NPC.velocity *= 0.9f;

            if (Server && InCloak && Timer >= ReleaseSwap)
                LetOut();
            if (!InCloak)
                LetMeOut();
            if (Timer >= ReleaseCover)
                Cover(Timer - ReleaseCover, inward: true);
            if (Timer < ReleaseEnd)
                return;

            if (_dying)
            {
                NPC.dontTakeDamage = false;
                if (Server)
                    NPC.StrikeInstantKill();
                return;
            }
            Enter(EState.Walk);
        }

        // Только сервер, как и TakeInside
        private void LetOut()
        {
            // В одиночной игре прыгает вместе с игроком; в сетевой каждый игрок возвращается к себе,
            // а босс — туда, где накрыл
            Vector2 shift = _outside - NPC.Center;
            if (Main.netMode == NetmodeID.SinglePlayer && MeAlive && CloakArenaSystem.InRect(Main.LocalPlayer.Center)
                && Main.LocalPlayer.GetModPlayer<CloakArenaPlayer>().ReturnTo is var home && home != Vector2.Zero)
                shift = home - Main.LocalPlayer.Center;
            Jump(shift);
            Stage = EStage.Spent;
            NPC.netUpdate = true;
        }

        private void LetMeOut()
        {
            if (!MeAlive || !CloakArenaSystem.InRect(Main.LocalPlayer.Center))
                return;
            ForgetTrail();
            Main.LocalPlayer.GetModPlayer<CloakArenaPlayer>().Leave();
            SoundEngine.PlaySound(SoundID.Item6 with { Pitch = -0.2f, Volume = 0.8f });
        }

        private void Jump(Vector2 shift)
        {
            NPC.position += shift;
            NPC.netOffset = Vector2.Zero;
            NPC.oldPosition = NPC.position;
            ForgetTrail();
        }

        // t — тиков с начала волны: накрыла, подержала, сошла
        private void Cover(float t, bool inward)
        {
            float opened = (t - CoverTicks - HoldTicks) / RevealTicks;
            if (Main.dedServ || opened >= 1f || !Takes(Main.LocalPlayer))
                return;
            NPC.hide = true;                        // рисует CloakArenaView, поверх пустоты
            if (opened < 0.35f && t > 10f)
                Main.LocalPlayer.GetModPlayer<CloakArenaPlayer>().Hold(2);
            CloakArenaView.Cover(Mouth, t / CoverTicks, opened, inward, Ring(t - CoverTicks, inward));
        }

        // Добит внутри: сначала выпускает всех, потом гаснет — добыча должна остаться снаружи
        public override bool CheckDead()
        {
            if (!InCloak)
                return DiesNow();
            NPC.life = 1;
            NPC.dontTakeDamage = true;
            _dying = true;
            if (State != EState.Release)
                Enter(EState.Release);
            return false;
        }

        // Бьёт только бегущий: рядом с шагающим можно стоять
        public override bool CanHitPlayer(Player target, ref int cooldownSlot)
            => Charging;

        // Бежит пригнувшись: шляпа и край мешка не ранят
        public override bool ModifyCollisionData(Rectangle victimHitbox, ref int immunityCooldownSlot, ref MultipliableFloat damageMultiplier, ref Rectangle npcHitbox)
        {
            if (Charging)
                npcHitbox = RunBox(NPC.Center);
            return true;
        }

        public override void BossLoot(ref int potionType) => potionType = ItemID.GreaterHealingPotion;

        public override void ModifyNPCLoot(NPCLoot npcLoot)
        {
            // Expert и Master — мешок, каждому игроку свой (VoidWandererBag); Classic — всё напрямую
            npcLoot.Add(ItemDropRule.BossBag(ModContent.ItemType<VoidWandererBag>()));
            npcLoot.Add(ItemDropRule.ByCondition(new Conditions.NotExpert(), ModContent.ItemType<PocketVoid>()));
            npcLoot.Add(ItemDropRule.ByCondition(new AetherKeyDrop(), ModContent.ItemType<AetherKey>()));
            npcLoot.Add(ItemDropRule.MasterModeCommonDrop(ModContent.ItemType<VoidWandererRelic>()));
        }

        public override void OnKill()
            => NPC.SetEventFlagCleared(ref DownedBossSystem.downedVoidWanderer, -1);
    }
}
