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

namespace SoA.Content.Items.Accessories
{
    // Ставка игрока и её последствия. Колесо тикает: в одиночной — пока время стоит (UpdateAutopause),
    // в сети — обычным PostUpdate у всех клиентов и сервера по событиям владельца (GlovePacket)
    public class GamblingGlovePlayer : ModPlayer
    {
        private const int ResultDuration = 60 * 30;
        private const int CooldownDuration = 60 * 35;      // только после проигрыша
        private const int BrokenBetCooldown = 60 * 8;   // ставку сорвал удар
        private const int CanceledCooldown = 60 * 3;    // в сети остановку нельзя мигать туда-сюда
        private const int NetChoiceTicks = 60 * 8;      // в сети мир ждёт недолго: потом ставит сама перчатка

        private const float LuckyCritChance = 25f;
        private const float LuckyCritDamage = 2f;

        // Тильт: перчатка дёргает героя за руку
        private const int PullWaitMin = 45;
        private const int PullWaitMax = 85;
        private const int PullWarnTicks = 18;
        private const int PullTicks = 12;
        private const float PullSpeed = 9.5f;

        public bool Equipped;

        private GloveRoulette _roulette;
        private int _hoverBefore = -1;
        private int _choiceTicks;
        private bool _mouseWas;
        private int _directionBefore;
        private bool _wasBroke;
        private int _pullClock;
        private Vector2 _pullDirection;

        public GloveRoulette Roulette => _roulette ??= new GloveRoulette(Player);
        public bool Betting => _roulette?.Active == true;

        // Расстояние последней ставки: сила удачи и сколько тузов кружит вокруг героя
        public int LuckDistance { get; private set; } = -1;
        public bool Lucky => Player.HasBuff<HotHandBuff>();
        public bool Tilted => Player.HasBuff<TiltDebuff>();
        public float CardFlash { get; private set; }    // крит в ударе: карты вспыхивают
        public int CardAge { get; private set; }

        private bool IsLocal => Player.whoAmI == Main.myPlayer;
        private bool Pulling => _pullClock < 0;

        // Чем дальше выпал сектор, тем слабее награда
        public static float LuckAt(int distance) => distance switch
        {
            0 => 1f,
            1 => 0.5f,
            2 => 0.35f,
            3 => 0.25f,
            _ => 0f,
        };

        private float Luck => Lucky ? LuckAt(LuckDistance) : 0f;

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
                    if (Roulette.Hovered != _hoverBefore)
                    {
                        _hoverBefore = Roulette.Hovered;
                        if (Roulette.Hovered >= 0)
                            SoundEngine.PlaySound(SoundID.MenuTick with { Pitch = 0.15f });
                    }
                    bool late = Main.netMode != NetmodeID.SinglePlayer && ++_choiceTicks > NetChoiceTicks;
                    if (clicked && Roulette.Hovered >= 0)
                        PlaceBet(Roulette.Hovered);
                    else if (late)
                        PlaceBet(Main.rand.Next(GloveRoulette.Sectors));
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

        public void PlaceBet(int sector) => PlaceBet(sector, Main.rand.Next(GloveRoulette.Sectors));

        // Исход решает владелец в миг ставки; колесо только доигрывает его
        internal void PlaceBet(int sector, int result)
        {
            Roulette.Place(sector, result);
            Send(GlovePacket.Place);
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
            int distance = Roulette.Distance;
            if (distance < 0)
                return;

            LuckDistance = distance;
            CardAge = 0;
            _pullClock = PullWarnTicks + 20;
            if (!IsLocal)
                return;

            if (Main.mouseLeft)
                Player.delayUseItem = true;
            if (LuckAt(distance) > 0f)
            {
                // Выигрыш карманы не опустошает: можно сразу рискнуть текущей удачей ещё раз
                Player.AddBuff(ModContent.BuffType<HotHandBuff>(), ResultDuration);
                return;
            }

            Player.ClearBuff(ModContent.BuffType<HotHandBuff>());
            Player.AddBuff(ModContent.BuffType<EmptyPocketsDebuff>(), CooldownDuration);
            if (distance >= 5)
            {
                Player.AddBuff(ModContent.BuffType<TiltDebuff>(), ResultDuration);
                ScreenShake.Punch(Player.Center, Vector2.UnitY, 7f, 9f, 18);
            }
        }

        // Смена стадии: фонтан монет в миг исхода, волна возвращает цвет, когда колесо складывается
        private void Celebrate(GloveStage before)
        {
            if (Roulette.Stage == before || Roulette.Canceled)
                return;
            if (Roulette.Stage == GloveStage.Reveal)
                GloveRouletteDraw.Payout(Player, Roulette);
            else if (Roulette.Stage == GloveStage.Closing && IsLocal)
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
            SoundEngine.PlaySound(SoundID.CoinPickup with { Pitch = 0.2f });
            Vector2 hand = Player.Center + new Vector2(Player.direction * 8f, 4f);
            for (int i = 0; i < 8; i++)
            {
                Vector2 velocity = (MathHelper.TwoPi * i / 8f).ToRotationVector2() * 1.6f;
                Dust dust = Dust.NewDustPerfect(hand, DustID.GemRuby, velocity, 80, default, 0.9f);
                dust.noGravity = true;
            }
        }

        // ---------- удар ----------

        public override void ModifyWeaponCrit(Item item, ref float crit) => crit += LuckyCritChance * Luck;

        public override void ModifyHitNPC(NPC target, ref NPC.HitModifiers modifiers) => modifiers.CritDamage += LuckyCritDamage * Luck;

        public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone)
        {
            if (!hit.Crit || Luck <= 0f)
                return;
            CardFlash = 1f;
            int coins = (int)MathHelper.Lerp(3f, 11f, Luck);
            for (int i = 0; i < coins; i++)
            {
                Vector2 velocity = new(Main.rand.NextFloat(-3f, 3f), Main.rand.NextFloat(-5f, -1.5f));
                Dust.NewDustPerfect(target.Center + Main.rand.NextVector2Circular(target.width, target.height) * 0.25f,
                    DustID.GoldCoin, velocity, 0, default, Main.rand.NextFloat(0.9f, 1.3f));
            }
            SoundEngine.PlaySound(SoundID.CoinPickup with { Volume = 0.35f, PitchVariance = 0.3f, MaxInstances = 2 }, target.Center);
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
            LuckDistance = -1;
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
                return;
            }

            _pullClock--;
            if (_pullClock == PullWarnTicks)
            {
                float side = Main.rand.NextBool() ? 1f : -1f;
                _pullDirection = new Vector2(side, 0f).RotatedBy(-side * Main.rand.NextFloat(0f, 0.85f));
                SoundEngine.PlaySound(SoundID.Item152 with { Pitch = -0.4f, Volume = 0.5f }, Player.Center);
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
                SoundEngine.PlaySound(SoundID.Item152 with { Pitch = 0.1f }, Player.Center);
            if (Pulling)
            {
                Player.velocity = Vector2.Lerp(Player.velocity, _pullDirection * PullSpeed, 0.5f);
                Player.fallStart = (int)(Player.position.Y / 16f);
                if (_pullClock <= -PullTicks)
                    _pullClock = Main.rand.Next(PullWaitMin, PullWaitMax) + PullWarnTicks;
            }
        }

        // ---------- сеть ----------

        private enum GlovePacket : byte { Open, Place, Cancel, Abort }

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
            packet.Send(-1, ignoreClient);
        }

        internal static void ReceivePacket(BinaryReader reader, int whoAmI)
        {
            int index = reader.ReadByte();
            var action = (GlovePacket)reader.ReadByte();
            int bet = reader.ReadSByte();
            int result = reader.ReadSByte();
            if (Main.netMode == NetmodeID.Server)
                index = whoAmI;
            bool placeable = bet is >= 0 and < GloveRoulette.Sectors && result is >= 0 and < GloveRoulette.Sectors;
            if (index >= Main.maxPlayers || action == GlovePacket.Place && !placeable)
                return;

            GamblingGlovePlayer glove = Main.player[index].GetModPlayer<GamblingGlovePlayer>();
            switch (action)
            {
                case GlovePacket.Open:
                    glove.StartBet();
                    break;
                case GlovePacket.Place:
                    glove.Roulette.Place(bet, result);
                    break;
                case GlovePacket.Cancel:
                    glove.Roulette.Cancel();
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
