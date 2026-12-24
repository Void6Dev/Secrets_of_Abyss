using System;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Common.Graphics;
using SoA.Content.Buffs;
using SoA.Content.Projectiles;

namespace SoA.Content.Items.Accessories
{
    // Ставка игрока и её последствия. Выигрыши копят тузов (GloveHand): рискнуть ими ещё раз, держать или сбросить во врага
    // щелчком по середине колеса. Проигрыш сжигает серию, а с перчаткой на тильте можно отыграться. Колесо тикает: в одиночной — пока время стоит (UpdateAutopause),
    // в сети — обычным PostUpdate у всех клиентов и сервера по событиям владельца (GlovePacket)
    public class GamblingGlovePlayer : ModPlayer
    {
        private const int ResultDuration = 60 * 30;
        private const int CooldownDuration = 60 * 35;      // только после проигрыша
        private const int BrokenBetCooldown = 60 * 8;   // ставку сорвал удар
        private const int CanceledCooldown = 60 * 3;    // в сети остановку нельзя мигать туда-сюда
        private const int NetChoiceTicks = 60 * 8;      // в сети мир ждёт недолго: потом ставит сама перчатка

        private const int FoldCooldown = 60 * 12;       // тузы сброшены
        private const float StakePart = 0.15f;          // цена одной фишки здоровья, доля от полного

        // Сброс: чем больше тузов, тем больнее каждый
        private const float ThrowRange = 1000f;
        private const float ThrowKnockback = 6f;
        private static readonly int[] AceDamage = { 0, 150, 230, 330, 450 };

        private const int AceDefense = 6;
        private const float AceMoveSpeed = 0.08f;
        private const float LuckyCritChance = 25f;
        private const float LuckyCritDamage = 2f;

        // Тильт: перчатка дёргает героя за руку
        private const int PullWaitMin = 45;
        private const int PullWaitMax = 85;
        private const int PullWarnTicks = 18;
        private const int PullTicks = 12;
        private const float PullSpeed = 9.5f;
        private const float PullSpeedPerAce = 0.9f;     // чем длиннее была серия, тем злее
        private const float PullHastePerAce = 0.1f;
        private const float PullRange = 640f;
        private const int PaybackTicks = 20;            // после рывка ещё можно успеть
        public const int PaybacksNeeded = 3;

        private const int StrikeWait = 9;               // туз на крите — не чаще

        public bool Equipped;

        private GloveRoulette _roulette;
        private int _hoverBefore = -1;
        private int _choiceTicks;
        private bool _mouseWas;
        private int _directionBefore;
        private bool _wasBroke;
        private int _pullClock;
        private Vector2 _pullDirection;
        private int _strikeWait;
        private int _strikes;
        private bool _wasLucky;
        private bool _folding;
        private int _acesLost;
        private int _payClock;
        private bool _paid;
        private int _paybacks;

        public GloveRoulette Roulette => _roulette ??= new GloveRoulette(Player);
        public bool Betting => _roulette?.Active == true;

        public GloveHand Hand { get; } = new();
        public int Stake { get; private set; }          // сколько фишек здоровья поверх обычной
        public int StringsLeft => PaybacksNeeded - _paybacks;
        // Тузы полетят только в кого-то: без цели сбросить их нельзя
        public NPC ThrowTarget => Hand.Count > 0 && Lucky ? FindTarget(Player.Center, ThrowRange) : null;
        public bool Lucky => Player.HasBuff<HotHandBuff>();
        public bool Tilted => Player.HasBuff<TiltDebuff>();
        public float CardFlash { get; private set; }    // крит в ударе: карты вспыхивают
        public int CardAge { get; private set; }

        // Доля времени на раздумья: в одиночной игре спешить некуда. По ней гаснут засечки вокруг колеса
        public float ChoiceLeft => Main.netMode == NetmodeID.SinglePlayer ? 1f : MathHelper.Clamp(1f - _choiceTicks / (float)NetChoiceTicks, 0f, 1f);

        // Нити тильта: 0..1 натяжение перед рывком, 1 — тянет (GloveStringsLayer)
        public float PullTaut => !Tilted || _pullClock > PullWarnTicks ? 0f : Pulling ? 1f : 1f - _pullClock / (float)PullWarnTicks;
        public Vector2 PullDirection => _pullDirection;

        private bool IsLocal => Player.whoAmI == Main.myPlayer;
        private bool Pulling => _pullClock < 0;

        private float Luck => Lucky ? Hand.Luck : 0f;
        private float RedLuck => Lucky ? Hand.RedLuck : 0f;
        private int StakeLife(int stake) => (int)(Player.statLifeMax2 * StakePart * stake);

        public override void ResetEffects() => Equipped = false;

        // ---------- ставка ----------

        public override void ProcessTriggers(TriggersSet triggersSet)
        {
            if (GloveRouletteSystem.ActivateKey?.JustPressed != true || Player.dead)
                return;
            if (Betting)
            {
                if (Main.netMode != NetmodeID.SinglePlayer)
                    TryCancel();
                return;
            }
            if (!Equipped || Player.CCed)
                return;
            if (Player.HasBuff<EmptyPocketsDebuff>())
            {
                // Карманы пусты: вместо строки — сломанная монета над головой
                WorldIconPing.ShowTexture(Player.Top - new Vector2(0f, 22f), ModContent.GetInstance<EmptyPocketsDebuff>().Texture);
                SoundEngine.PlaySound(SoundID.MenuClose with { Pitch = -0.3f });
                return;
            }
            OpenBet();
        }

        public void OpenBet()
        {
            Main.playerInventory = false;
            _mouseWas = true;
            StartBet();
            Send(GlovePacket.Open);
        }

        private void StartBet()
        {
            _choiceTicks = 0;
            _hoverBefore = -1;
            _directionBefore = Player.direction;
            _folding = false;
            Stake = 0;
            Roulette.Open();
            if (IsLocal)
                GloveTimeFx.Stop();
        }

        // Время стоит: в одиночной игре больше ничего не тикает, а PostUpdate молчит до конца ставки
        public override void UpdateAutopause()
        {
            if (Betting)
                TickBet();
        }

        public override void PostUpdate()
        {
            if (Betting)
                TickBet();

            if (CardFlash > 0f)
                CardFlash = Math.Max(0f, CardFlash - 0.07f);
            CardAge = Lucky ? CardAge + 1 : 0;
            if (_wasLucky && !Lucky)
                Hand.Clear();
            _wasLucky = Lucky;
            if (_strikeWait > 0)
                _strikeWait--;
            // С карт осыпается золото
            if (Luck > 0f && CardAge % 5 == 0 && !Main.dedServ)
            {
                int cards = Hand.Count;
                Vector2 card = GloveCardsLayer.Orbit(CardAge, Main.rand.Next(cards), cards, 1f);
                GloveParticles.Sparks(Player.Center + card, Vector2.UnitY, 1, 0.9f, GloveParticles.Gold, 1f);
            }
            if (Lucky)
                Lighting.AddLight(Player.Center, new Vector3(0.55f, 0.36f, 0.12f) * (0.4f + 0.6f * Luck + CardFlash));
            else if (Tilted)
                Lighting.AddLight(Player.Center, 0.35f, 0.02f, 0.06f);

            bool broke = Player.HasBuff<EmptyPocketsDebuff>();
            if (_wasBroke && !broke && IsLocal && Equipped && !Player.dead)
                ShowReady();
            _wasBroke = broke;
        }

        private void TickBet()
        {
            if (IsLocal)
            {
                if (Player.dead || !Equipped && Main.netMode != NetmodeID.SinglePlayer)
                {
                    BreakBet(BrokenBetCooldown);
                    return;
                }
                Control();
            }

            GloveStage before = Roulette.Stage;
            bool finished = Roulette.Tick();
            if (!Main.dedServ)
                Celebrate(before);
            if (finished)
                Finish();
            else if (!Main.dedServ)
                Pose();
        }

        // Мышь: навести, поставить, поторопить
        private void Control()
        {
            bool mouse = Main.mouseLeft;
            bool clicked = mouse && !_mouseWas;
            _mouseWas = mouse;

            switch (Roulette.Stage)
            {
                case GloveStage.Opening:
                case GloveStage.Choosing:
                    Roulette.Hovered = GloveRouletteDraw.SectorAtMouse(Player, Roulette);
                    bool overHub = Roulette.Stage == GloveStage.Choosing && GloveRouletteDraw.MouseOverHub(Player) && ThrowTarget != null;
                    if (overHub && !Roulette.HubHovered)
                        SoundEngine.PlaySound(GloveSounds.Ready with { Volume = 0.35f, Pitch = 0.3f });
                    Roulette.HubHovered = overHub;
                    if (Roulette.Hovered != _hoverBefore)
                    {
                        _hoverBefore = Roulette.Hovered;
                        if (Roulette.Hovered >= 0)
                            SoundEngine.PlaySound(GloveSounds.Tick);
                    }
                    bool late = Main.netMode != NetmodeID.SinglePlayer && ++_choiceTicks > NetChoiceTicks;
                    if (clicked && Roulette.Hovered >= 0)
                        PlaceBet(Roulette.Hovered);
                    else if (clicked && overHub)
                        Fold();
                    else if (late)
                        PlaceBet(Hand.RandomOpenSector());
                    else if (Main.mouseRight)
                        TryCancel();
                    break;

                case GloveStage.Spinning:
                case GloveStage.Reveal:
                    // В сети шарик у всех катится одинаково, торопить его нельзя
                    if (clicked && Main.netMode == NetmodeID.SinglePlayer)
                        Roulette.Skipping = true;
                    break;
            }
        }

        // Исход решает владелец в миг ставки; колесо только доигрывает его
        public void PlaceBet(int sector)
        {
            int result = Hand.Roll(out int bounce);
            PlaceBet(sector, result, bounce);
        }

        internal void PlaceBet(int sector, int result) => PlaceBet(sector, result, 0);

        private void PlaceBet(int sector, int result, int bounce)
        {
            Roulette.Place(sector, result, bounce);
            Send(GlovePacket.Place);
        }

        // Колесо мыши: добавить к фишке здоровья или забрать. На последние жизни играть нельзя
        public void ChangeStake(int by)
        {
            if (Roulette.Stage is not (GloveStage.Opening or GloveStage.Choosing))
                return;
            int stake = Math.Clamp(Stake + by, 0, GloveHand.MaxStake);
            if (stake == Stake || stake > Stake && Player.statLife <= StakeLife(stake))
            {
                SoundEngine.PlaySound(GloveSounds.Tick with { Pitch = -0.5f });
                return;
            }
            Stake = stake;
            SoundEngine.PlaySound(GloveSounds.Chip with { Volume = 0.45f, Pitch = -0.1f + stake * 0.15f });
        }

        // Забрать выигрыш: колесо складывается, и тузы летят во врага
        public void Fold()
        {
            if (Roulette.Stage != GloveStage.Choosing || Hand.Count == 0)
                return;
            StartFold();
            Send(GlovePacket.Fold);
        }

        private void StartFold()
        {
            _folding = true;
            CardFlash = 1f;
            Roulette.Cancel();
            if (IsLocal)
                GloveTimeFx.Resume(GloveTimeFx.NoOutcome);
        }

        public void TryCancel()
        {
            if (Roulette.Stage is not (GloveStage.Opening or GloveStage.Choosing))
                return;
            Roulette.Cancel();
            GloveTimeFx.Resume(GloveTimeFx.NoOutcome);
            Send(GlovePacket.Cancel);
            if (Main.netMode != NetmodeID.SinglePlayer)
                Player.AddBuff(ModContent.BuffType<EmptyPocketsDebuff>(), CanceledCooldown);
        }

        private void BreakBet(int cooldown)
        {
            if (!Betting)
                return;
            Roulette.Abort();
            Player.ChangeDir(_directionBefore);
            if (!IsLocal)
                return;
            GloveTimeFx.Resume(GloveTimeFx.NoOutcome);
            Send(GlovePacket.Abort);
            if (cooldown > 0 && !Player.dead)
                Player.AddBuff(ModContent.BuffType<EmptyPocketsDebuff>(), cooldown);
        }

        // Колесо сложилось, время пошло: теперь исход настоящий
        private void Finish()
        {
            Player.ChangeDir(_directionBefore);
            if (IsLocal && Main.mouseLeft)
                Player.delayUseItem = true;
            if (_folding)
            {
                _folding = false;
                ThrowAces();
                return;
            }
            int distance = Roulette.Distance;
            if (distance < 0)
                return;

            CardAge = 0;
            _pullClock = PullWarnTicks + 20;
            _payClock = _paybacks = 0;
            bool won = GloveHand.Worth(distance, 0) > 0;
            if (won)
                Hand.Win(Roulette.Bet, Roulette.Result, Stake);
            else
                BurnHand();
            if (!IsLocal)
                return;

            if (won)
            {
                // Выигрыш карманы не опустошает: можно сразу рискнуть текущей удачей ещё раз
                Player.AddBuff(ModContent.BuffType<HotHandBuff>(), ResultDuration);
                return;
            }

            Player.ClearBuff(ModContent.BuffType<HotHandBuff>());
            Player.AddBuff(ModContent.BuffType<EmptyPocketsDebuff>(), CooldownDuration);
            if (distance >= 5)
            {
                PayStake();
                Player.AddBuff(ModContent.BuffType<TiltDebuff>(), ResultDuration);
                ScreenShake.Punch(Player.Center, Vector2.UnitY, 7f, 9f, 18);
            }
        }

        // Серия сгорела: карты осыпаются с героя, а перчатка запоминает, сколько потеряла
        private void BurnHand()
        {
            _acesLost = Hand.Count;
            if (!Main.dedServ)
            {
                for (int i = 0; i < Hand.Count; i++)
                    GloveParticles.Card(Player.Center + GloveCardsLayer.Orbit(CardAge, i, Hand.Count, 1f), Main.rand.NextVector2Circular(3f, 2f) - Vector2.UnitY * 2f, Hand.Suit(i));
            }
            Hand.Clear();
        }

        // Поставленное здоровье проиграно, но не до смерти
        private void PayStake()
        {
            int life = Math.Min(StakeLife(Stake), Player.statLife - 1);
            if (life <= 0)
                return;
            Player.statLife -= life;
            CombatText.NewText(Player.Hitbox, CombatText.DamagedFriendly, life);
            SoundEngine.PlaySound(Player.Male ? SoundID.PlayerHit : SoundID.FemaleHit, Player.Center);
            GloveParticles.Sparks(Player.Center, -Vector2.UnitY, 10 + 8 * Stake, 5f, GloveParticles.Ruby, 1.2f);
        }

        private void ThrowAces()
        {
            int count = Hand.Count;
            NPC target = ThrowTarget;
            if (IsLocal && count > 0)
            {
                int damage = (int)Player.GetTotalDamage(DamageClass.Generic).ApplyTo(AceDamage[count]);
                for (int i = 0; i < count; i++)
                {
                    float fan = count == 1 ? 0f : MathHelper.Lerp(-0.7f, 0.7f, i / (count - 1f));
                    Vector2 velocity = (-Vector2.UnitY).RotatedBy(fan) * 6f;
                    Projectile.NewProjectile(Player.GetSource_FromThis(), Player.Center, velocity, ModContent.ProjectileType<GloveAce>(),
                        damage, ThrowKnockback, Player.whoAmI, Hand.Suit(i), i, target == null ? 0f : target.whoAmI + 1);
                }
                Player.ClearBuff(ModContent.BuffType<HotHandBuff>());
                Player.AddBuff(ModContent.BuffType<EmptyPocketsDebuff>(), FoldCooldown);
                SoundEngine.PlaySound(GloveSounds.Deal with { Volume = 0.8f, Pitch = 0.15f }, Player.Center);
            }
            Hand.Clear();
        }

        // Ближайший враг, но босс важнее свиты
        public static NPC FindTarget(Vector2 from, float range)
        {
            NPC best = null;
            float bestScore = float.MaxValue;
            foreach (NPC npc in Main.ActiveNPCs)
            {
                float distance = npc.Distance(from);
                if (distance > range || !npc.CanBeChasedBy())
                    continue;
                float score = npc.boss ? distance - range : distance;
                if (score >= bestScore)
                    continue;
                bestScore = score;
                best = npc;
            }
            return best;
        }

        // События колеса: искры от шарика, фонтан монет в миг исхода; когда колесо складывается или рассыпается,
        // волна возвращает миру цвет
        private void Celebrate(GloveStage before)
        {
            if (Roulette.Age == GloveRoulette.RimClosedAt)
                GloveParticles.RimClosed(Player);
            if (Roulette.Canceled)
                return;
            if (Roulette.Stage == GloveStage.Spinning && Roulette.Timer == GloveRoulette.ChipTicks)
                GloveParticles.ChipLanded(Player, Roulette);
            if (Roulette.JustHopped || Roulette.JustDeflected)
                GloveParticles.BallHit(Player, Roulette, Roulette.JustHopped);
            if (Roulette.JustBurned)
                GloveParticles.SectorBurned(Player, Roulette);
            if (Roulette.Burst)
            {
                GloveParticles.Payout(Player, Roulette);
                if (IsLocal)
                    GloveTimeFx.Outcome(Roulette.Distance);
            }
            if (Roulette.Stage == before || Roulette.Stage != GloveStage.Closing)
                return;
            if (Roulette.Broken)
            {
                GloveParticles.Shatter(Player, Roulette);
                SoundEngine.PlaySound(GloveSounds.Shatter, Player.Center);
            }
            if (IsLocal)
                GloveTimeFx.Resume(Roulette.Distance);
        }

        // Рука ведёт ставку: указывает на сектор, ждёт шарик вытянутой, в конце сжимает удачу или падает
        private void Pose()
        {
            // Почти вперёд: поднятая выше кисть с рубином ложится на глаза
            float reach = -MathHelper.PiOver2 + 1.4f * Player.direction;
            float aim;
            var stretch = Player.CompositeArmStretchAmount.Full;
            switch (Roulette.Stage)
            {
                case GloveStage.Choosing when Roulette.Hovered >= 0:
                    aim = Roulette.SectorCenter(Roulette.Hovered);
                    break;
                case GloveStage.Spinning when Roulette.Timer < GloveRoulette.ChipTicks:
                    aim = Roulette.SectorCenter(Roulette.Bet);
                    break;
                case GloveStage.Reveal when Roulette.Distance >= 5:
                    return;
                case GloveStage.Reveal when Roulette.Distance <= 3:
                    aim = reach + 0.12f * MathF.Sin(Roulette.Timer * 0.45f);
                    break;
                case GloveStage.Closing:
                    aim = reach;
                    stretch = Player.CompositeArmStretchAmount.Quarter;
                    break;
                default:
                    aim = reach;
                    break;
            }

            float across = MathF.Cos(aim);
            if (Math.Abs(across) > 0.15f && Roulette.Stage is GloveStage.Choosing or GloveStage.Spinning)
                Player.ChangeDir(across > 0f ? 1 : -1);
            // Это не оружие и время стоит, поэтому поза ставится прямо, мимо WeaponPose и его тиков
            Player.SetCompositeArmFront(true, stretch, aim - MathHelper.PiOver2);
        }

        private void ShowReady()
        {
            SoundEngine.PlaySound(GloveSounds.Ready, Player.Center);
            Vector2 hand = Player.Center + new Vector2(Player.direction * 8f, 4f);
            for (int i = 0; i < 8; i++)
            {
                Vector2 velocity = (MathHelper.TwoPi * i / 8f).ToRotationVector2() * 1.6f;
                Dust dust = Dust.NewDustPerfect(hand, DustID.GemRuby, velocity, 80, default, 0.9f);
                dust.noGravity = true;
            }
        }

        // ---------- удар ----------

        public override void ModifyWeaponCrit(Item item, ref float crit) => crit += LuckyCritChance * RedLuck;

        public override void ModifyHitNPC(NPC target, ref NPC.HitModifiers modifiers)
        {
            modifiers.CritDamage += LuckyCritDamage * RedLuck;
            if (_payClock > 0)
                modifiers.SetCrit();
        }

        public override void PostUpdateEquips()
        {
            if (Lucky)
                Player.statDefense += AceDefense * Hand.Black;
        }

        public override void PostUpdateRunSpeeds()
        {
            if (!Lucky || Hand.Black == 0)
                return;
            float faster = 1f + AceMoveSpeed * Hand.Black;
            Player.maxRunSpeed *= faster;
            Player.accRunSpeed *= faster;
            Player.runAcceleration *= faster;
        }

        public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone)
        {
            PayBack(target);
            if (!hit.Crit || RedLuck <= 0f)
                return;
            CardFlash = 1f;
            int coins = (int)MathHelper.Lerp(3f, 11f, RedLuck);
            for (int i = 0; i < coins; i++)
            {
                Vector2 velocity = new(Main.rand.NextFloat(-3f, 3f), Main.rand.NextFloat(-5f, -1.5f));
                Dust.NewDustPerfect(target.Center + Main.rand.NextVector2Circular(target.width, target.height) * 0.25f,
                    DustID.GoldCoin, velocity, 0, default, Main.rand.NextFloat(0.9f, 1.3f));
            }

            // Быстрое оружие критует чаще, чем карта успевает долететь
            if (_strikeWait > 0)
                return;
            _strikeWait = StrikeWait;
            GloveParticles.Strike(Player, target, 1 + _strikes++ % 2);   // бьют красные
            SoundEngine.PlaySound(GloveSounds.CritCard, target.Center);
        }

        // Удар срывает ставку: колесо не укрытие (в одиночной игре бить некому — время стоит)
        public override void OnHurt(Player.HurtInfo info)
        {
            if (IsLocal)
                BreakBet(BrokenBetCooldown);
        }

        public override void UpdateDead()
        {
            BreakBet(0);
            Hand.Clear();
        }

        // ---------- тильт ----------

        public override void SetControls()
        {
            if (Betting || Pulling)
            {
                Player.controlLeft = Player.controlRight = Player.controlUp = Player.controlDown = false;
                Player.controlJump = Player.controlHook = Player.controlMount = false;
            }
            if (Betting)
                Player.controlUseItem = Player.controlUseTile = Player.controlThrow = Player.controlInv = false;
        }

        public override void PreUpdateMovement()
        {
            if (Betting)
            {
                Player.velocity = Vector2.Zero;
                return;
            }
            if (IsLocal)
                UpdateTilt();
        }

        // Перчатка тянет за руку: искры показывают куда, потом рывок. Крюк и ездовое держат крепче
        private void UpdateTilt()
        {
            bool held = Player.mount.Active || Player.grappling[0] >= 0 || Player.CCed;
            if (!Tilted || Player.dead || held)
            {
                _pullClock = PullWarnTicks + 10;
                _payClock = 0;
                return;
            }

            if (_payClock > 0)
                _payClock--;
            _pullClock--;
            if (_pullClock == PullWarnTicks)
            {
                _pullDirection = PullAim();
                SoundEngine.PlaySound(GloveSounds.Creak, Player.Center);
            }
            if (_pullClock > PullWarnTicks)
                return;

            if (Player.itemAnimation <= 0)
            {
                var stretch = Pulling ? Player.CompositeArmStretchAmount.Full : Player.CompositeArmStretchAmount.ThreeQuarters;
                Player.SetCompositeArmFront(true, stretch, _pullDirection.ToRotation() - MathHelper.PiOver2);
            }

            Vector2 hand = Player.MountedCenter + _pullDirection * 16f;
            Dust spark = Dust.NewDustPerfect(hand, DustID.GemRuby, _pullDirection * Main.rand.NextFloat(1.5f, 4f), 60, default, 1.1f);
            spark.noGravity = true;

            if (_pullClock == 0)
            {
                SoundEngine.PlaySound(GloveSounds.Yank, Player.Center);
                _payClock = PullTicks + PaybackTicks;
                _paid = false;
            }
            if (Pulling)
            {
                Player.velocity = Vector2.Lerp(Player.velocity, _pullDirection * (PullSpeed + PullSpeedPerAce * _acesLost), 0.5f);
                Player.fallStart = (int)(Player.position.Y / 16f);
                if (_pullClock <= -PullTicks)
                    _pullClock = (int)(Main.rand.Next(PullWaitMin, PullWaitMax) * (1f - PullHastePerAce * _acesLost)) + PullWarnTicks;
            }
        }

        // Тянет в драку: к ближайшему врагу, а если никого не видно — куда попало
        private Vector2 PullAim()
        {
            NPC prey = FindTarget(Player.Center, PullRange);
            if (prey != null && Collision.CanHitLine(Player.position, Player.width, Player.height, prey.position, prey.width, prey.height))
                return Player.DirectionTo(prey.Center).SafeNormalize(Vector2.UnitX);
            float side = Main.rand.NextBool() ? 1f : -1f;
            return new Vector2(side, 0f).RotatedBy(-side * Main.rand.NextFloat(0f, 0.85f));
        }

        // Удар на рывке рвёт одну нить. Порвались все — перчатка отыгралась и отпускает
        private void PayBack(NPC target)
        {
            if (_payClock <= 0 || _paid || !IsLocal || target.immortal || target.SpawnedFromStatue)
                return;
            _paid = true;
            _paybacks++;
            GloveParticles.Sparks(Player.Center + _pullDirection * 16f, _pullDirection, 14, 6f, GloveParticles.Ruby, 0.9f);
            SoundEngine.PlaySound(GloveSounds.Hop with { Pitch = -0.2f + 0.25f * _paybacks }, Player.Center);
            if (_paybacks < PaybacksNeeded)
                return;
            _payClock = 0;
            Player.ClearBuff(ModContent.BuffType<TiltDebuff>());
            Player.ClearBuff(ModContent.BuffType<EmptyPocketsDebuff>());
        }

        // ---------- сеть ----------

        private enum GlovePacket : byte { Open, Place, Cancel, Abort, Fold }

        private void Send(GlovePacket action, int ignoreClient = -1)
        {
            if (Main.netMode == NetmodeID.SinglePlayer)
                return;
            ModPacket packet = Mod.GetPacket();
            packet.Write((byte)SoAPacketType.GloveBet);
            packet.Write((byte)Player.whoAmI);
            packet.Write((byte)action);
            packet.Write((sbyte)Roulette.Bet);
            packet.Write((sbyte)Roulette.Result);
            packet.Write((sbyte)Roulette.Bounce);
            packet.Write((byte)Stake);
            Hand.Write(packet);
            packet.Send(-1, ignoreClient);
        }

        internal static void ReceivePacket(BinaryReader reader, int whoAmI)
        {
            int index = reader.ReadByte();
            var action = (GlovePacket)reader.ReadByte();
            int bet = reader.ReadSByte();
            int result = reader.ReadSByte();
            int bounce = Math.Clamp((int)reader.ReadSByte(), -GloveRoulette.Sectors, GloveRoulette.Sectors);
            int stake = Math.Min((int)reader.ReadByte(), GloveHand.MaxStake);
            if (Main.netMode == NetmodeID.Server)
                index = whoAmI;
            bool placeable = bet is >= 0 and < GloveRoulette.Sectors && result is >= 0 and < GloveRoulette.Sectors;
            GloveHand hand = index < Main.maxPlayers ? Main.player[index].GetModPlayer<GamblingGlovePlayer>().Hand : new GloveHand();
            hand.Read(reader);
            if (index >= Main.maxPlayers || action == GlovePacket.Place && !placeable)
                return;

            GamblingGlovePlayer glove = Main.player[index].GetModPlayer<GamblingGlovePlayer>();
            switch (action)
            {
                case GlovePacket.Open:
                    glove.StartBet();
                    break;
                case GlovePacket.Place:
                    glove.Stake = stake;
                    glove.Roulette.Place(bet, result, bounce);
                    break;
                case GlovePacket.Cancel:
                    glove.Roulette.Cancel();
                    break;
                case GlovePacket.Fold:
                    glove.StartFold();
                    break;
                case GlovePacket.Abort:
                    glove.BreakBet(0);
                    break;
            }
            if (Main.netMode == NetmodeID.Server)
                glove.Send(action, whoAmI);
        }
    }
}
