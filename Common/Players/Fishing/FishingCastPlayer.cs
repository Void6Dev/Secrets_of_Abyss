using System;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Config;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Systems;
using SoADev.Common.Systems.Fishing;

namespace SoADev.Common.Players
{
    public enum CastQuality : byte
    {
        None,
        Good,
        Perfect,
    }

    // Заброс с замахом. Нажатие ЛКМ с удочкой (пока поплавка нет) не бросает сразу:
    // персонаж держит удочку и замахивается, поплавок на леске раскручивается у кончика,
    // а над головой качается стрелка шкалы силы. На шкале каждый раз в новом месте —
    // зона хорошего заброса и узкая середина идеального. Отпустил кнопку — заброс:
    // сила шкалы решает дальность, попадание в зону — бонус к силе ловли на весь этот
    // заброс. Бонус умножает итоговую силу, в которую уже вошли зелья, наживка и луна.
    //
    // Кнопку перехватываем в SetControls: пока идёт замах, игра её не видит, а в кадр
    // отпускания мы сами «нажимаем» её — дальше ванильный заброс как обычно, только
    // скорость поплавка FishingRodPose.ModifyShootStats домножает на силу шкалы.
    //
    // Ввод локальный, поэтому замах ведёт владелец, а остальным шлёт только перемены
    // (RodWindUp): начался, сменил сторону, кончился броском, сорвался. Стрелка и раскрутка
    // считаются от числа тиков замаха, так что у каждого клиента они идут сами
    public class FishingCastPlayer : ModPlayer
    {
        // Стрелка шкалы идёт 0 → 1 за SwingTicks и обратно
        private const int SwingTicks = 45;

        // Где на шкале бывает середина зоны и какой ширины зоны (половина ширины,
        // в долях шкалы; чуткая удочка расширяет обе)
        private const float ZoneCenterMin = 0.4f;
        private const float ZoneCenterMax = 0.85f;
        private const float GoodHalfWidth = 0.08f;
        private const float PerfectHalfWidth = 0.025f;

        private const float GoodPowerBonus = 1.15f;
        private const float PerfectPowerBonus = 1.3f;

        // Дальность: слабый замах бросает под ноги, полный — дальше ванильного
        private const float MinThrow = 0.45f;
        private const float MaxThrow = 1.15f;

        // Раскрутка поплавка: разгоняется за полторы секунды, в радианах в секунду
        private const int SpinUpTicks = 90;
        private const float SpinSlow = 5f;
        private const float SpinFast = 18f;

        // Сколько ждать появления поплавка после броска, прежде чем забыть бонус
        private const int CastWaitTicks = 30;

        // Замах: насколько удочка откинута назад в начале и на пике шкалы, в радианах
        private const float WindUpMin = 0.15f;
        private const float WindUpMax = 0.7f;
        private const float WindUpShake = 0.04f;

        // Что видят остальные клиенты
        private enum WindUp : byte
        {
            None,
            Spinning,
            Thrown,
        }

        public bool Charging { get; private set; }
        public float Power { get; private set; }
        public float ZoneCenter { get; private set; }
        public float GoodHalf { get; private set; }
        public float PerfectHalf { get; private set; }
        public float Spin { get; private set; }
        public float SpinAngle { get; private set; }
        public CastQuality Quality { get; private set; }

        // Насколько удочка откинута назад на замахе: вслед за стрелкой шкалы, с дрожью
        // от крутящегося поплавка. Догоняет её FishingRodMotion
        public float WindUpTarget => WindUpMin + (WindUpMax - WindUpMin) * Power + WindUpShake * Spin * MathF.Sin(SpinAngle);

        private int _chargeTicks;
        private float _spinTravel;
        private int _direction = 1;
        private WindUp _sentWindUp;
        private int _sentDirection;
        private bool _heldLastFrame;
        private bool _swallowUntilRelease;
        private float _throwScale = 1f;
        private int _castWait;

        public override void Load()
        {
            On_Player.ItemCheck_HackHoldStyles += HoldRodWhileCharging;
        }

        // Ванилла показывает удочку в руке, только пока поплавок в воде; на замахе — тоже.
        // На броске ванилла держание снимает, а с ним и леску (она рисуется, только пока
        // holdStyle не 0): наш бросок длиннее ванильного, и поплавок летел бы без лески
        private static void HoldRodWhileCharging(On_Player.orig_ItemCheck_HackHoldStyles orig, Player self, Item sItem)
        {
            orig(self, sItem);
            if (FishingRodStats.IsRod(sItem) && (self.GetModPlayer<FishingCastPlayer>().Charging || self.itemAnimation > 0))
                sItem.holdStyle = 1;
        }

        public override void SetControls()
        {
            bool held = Player.controlUseItem;
            bool pressed = held && !_heldLastFrame;
            _heldLastFrame = held;

            // Замах сорвался (сменил предмет, оглушили) — кнопку глотаем до отпускания,
            // иначе удочка бросила бы сама
            if (_swallowUntilRelease)
            {
                if (held)
                    Player.controlUseItem = false;
                else
                    _swallowUntilRelease = false;
                return;
            }

            if (Charging)
            {
                if (!CanKeepCharging())
                {
                    Charging = false;
                    _swallowUntilRelease = held;
                    Player.controlUseItem = false;
                    return;
                }

                if (held)
                {
                    Player.controlUseItem = false;
                    return;
                }

                Release();
                Player.controlUseItem = true;
                Player.releaseUseItem = true;
                return;
            }

            if (pressed && CanStartCharging())
            {
                StartCharge();
                Player.controlUseItem = false;
            }
        }

        private bool CanKeepCharging()
            => FishingRodStats.IsRod(Player.HeldItem) && !Player.CCed && !Player.noItems && !Player.dead && !Player.pulley && !Main.mapFullscreen;

        private bool CanStartCharging()
            => SoAClientConfig.Instance.ChargedCasts && CanKeepCharging() && !Player.mouseInterface
                && !(DevMouseCapture.Active && Player.whoAmI == Main.myPlayer) // клик по ручке редактора — не замах
                && Player.itemAnimation == 0 && !HasBobber();

        private bool HasBobber()
        {
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                if (projectile.active && projectile.bobber && projectile.owner == Player.whoAmI)
                    return true;
            }
            return false;
        }

        private void StartCharge()
        {
            float sensitivity = FishingRodStats.For(Player).Sensitivity;
            StartSpin();
            Quality = CastQuality.None;
            ZoneCenter = Main.rand.NextFloat(ZoneCenterMin, ZoneCenterMax);
            GoodHalf = GoodHalfWidth * sensitivity;
            PerfectHalf = PerfectHalfWidth * sensitivity;
        }

        private void StartSpin()
        {
            Charging = true;
            Power = 0f;
            Spin = 0f;
            SpinAngle = MathHelper.PiOver2;
            _chargeTicks = 0;
            _spinTravel = 0f;
        }

        private void Release()
        {
            Charging = false;
            float miss = MathF.Abs(Power - ZoneCenter);
            Quality = miss <= PerfectHalf ? CastQuality.Perfect
                : miss <= GoodHalf ? CastQuality.Good
                : CastQuality.None;
            _throwScale = MathHelper.Lerp(MinThrow, MaxThrow, Power);
            _castWait = CastWaitTicks;

            // Попадание в зону — искры у руки с удочкой: золото за точный бросок, зелень за хороший
            if (Quality == CastQuality.Perfect)
            {
                SoundEngine.PlaySound(SoundID.MaxMana, Player.Center);
                CastSparks(new Color(255, 220, 90), 10, 7f);
            }
            else if (Quality == CastQuality.Good)
            {
                SoundEngine.PlaySound(SoundID.MenuTick with { Pitch = 0.4f }, Player.Center);
                CastSparks(new Color(130, 235, 150), 5, 4.5f);
            }
        }

        private void CastSparks(Color color, int count, float size)
        {
            if (Main.dedServ)
                return;
            Vector2 hand = Player.Center + new Vector2(Player.direction * 14f, -10f);
            for (int k = 0; k < count; k++)
                SoAParticles.SpawnGlint(hand + Main.rand.NextVector2Circular(14f, 12f), color,
                    Main.rand.NextFloat(size * 0.6f, size), Main.rand.Next(12, 22));
        }

        // Забирается один раз — броском, который сделала эта удочка
        public float TakeThrowScale()
        {
            float scale = _throwScale;
            _throwScale = 1f;
            return scale;
        }

        public override void PostUpdate()
        {
            ForgetBonusWithoutBobber();
            if (Player.whoAmI == Main.myPlayer)
            {
                if (Charging)
                    _direction = Main.MouseWorld.X >= Player.Center.X ? 1 : -1;
                SyncWindUp();
            }
            else if (Player.itemAnimation > 0 || !FishingRodStats.IsRod(Player.HeldItem))
                Charging = false; // чужой бросок или смена предмета пришли раньше пакета о замахе

            if (Charging)
                SpinBobber();
        }

        // Смерть обрывает замах: PostUpdate у мёртвых не идёт
        public override void UpdateDead()
        {
            if (!Charging)
                return;
            Charging = false;
            _swallowUntilRelease = true;
        }

        private void SpinBobber()
        {
            _chargeTicks++;
            int phase = _chargeTicks % (SwingTicks * 2);
            Power = phase <= SwingTicks ? phase / (float)SwingTicks : 2f - phase / (float)SwingTicks;

            // Поплавок крутится всё быстрее; на каждом обороте свистит леска
            Spin = MathF.Min(1f, _chargeTicks / (float)SpinUpTicks);
            float step = MathHelper.Lerp(SpinSlow, SpinFast, Spin) / 60f;
            SpinAngle += step * Player.direction;
            _spinTravel += step;
            if (_spinTravel >= MathHelper.TwoPi)
            {
                _spinTravel -= MathHelper.TwoPi;
                SoundEngine.PlaySound(SoundID.Item1 with { Volume = 0.2f + 0.3f * Spin, Pitch = -0.3f + 0.6f * Spin }, Player.Center);
            }

            Player.ChangeDir(_direction);
        }

        // Бросок видно по начатой анимации: отпустил кнопку без наживки или над интерфейсом —
        // остальные видят, что замах просто сорвался
        private void SyncWindUp()
        {
            WindUp now = Charging ? WindUp.Spinning
                : _sentWindUp == WindUp.Spinning && Player.itemAnimation > 0 ? WindUp.Thrown
                : WindUp.None;
            bool changed = now == WindUp.Spinning
                ? _sentWindUp != WindUp.Spinning || _sentDirection != _direction
                : _sentWindUp == WindUp.Spinning;
            if (!changed)
                return;

            _sentWindUp = now;
            _sentDirection = _direction;
            if (Main.netMode == NetmodeID.MultiplayerClient)
                SendWindUp(Player.whoAmI, now, _direction, _chargeTicks);
        }

        private static void SendWindUp(int player, WindUp windUp, int direction, int ticks, int ignoreClient = -1)
        {
            ModPacket packet = ModContent.GetInstance<SoADev>().GetPacket();
            packet.Write((byte)SoAPacketType.RodWindUp);
            packet.Write((byte)player);
            packet.Write((byte)windUp);
            packet.Write(direction > 0);
            packet.Write(ticks);
            packet.Send(-1, ignoreClient);
        }

        internal static void ReceiveWindUp(BinaryReader reader, int whoAmI)
        {
            int index = reader.ReadByte();
            var windUp = (WindUp)reader.ReadByte();
            int direction = reader.ReadBoolean() ? 1 : -1;
            int ticks = Math.Max(0, reader.ReadInt32());
            if (Main.netMode == NetmodeID.Server)
            {
                SendWindUp(whoAmI, windUp, direction, ticks, whoAmI);
                return;
            }
            // Клиент ещё входит: игрок может быть не подготовлен
            if (index < Main.maxPlayers && index != Main.myPlayer && Main.player[index].TryGetModPlayer(out FishingCastPlayer caster))
                caster.ShowWindUp(windUp, direction, ticks);
        }

        private void ShowWindUp(WindUp windUp, int direction, int ticks)
        {
            _direction = direction;
            if (windUp == WindUp.Spinning)
            {
                if (!Charging)
                    StartSpin();
                Player.itemAnimation = 0; // хвост прошлого взмаха у нас мог отстать на пару тиков
                _chargeTicks = ticks;
                return;
            }

            Charging = false;

            // Кнопка броска нажата один тик, и пакет управления с ней легко теряется за
            // следующим — взмах начинаем сами, если его ещё нет
            Item rod = Player.HeldItem;
            if (windUp != WindUp.Thrown || Player.itemAnimation > 0 || !FishingRodStats.IsRod(rod))
                return;
            Player.ChangeDir(direction);
            Player.ApplyItemAnimation(rod);
            if (rod.UseSound.HasValue)
                SoundEngine.PlaySound(rod.UseSound.Value, Player.Center);
        }

        // Бонус живёт, пока в воде поплавок этого заброса. Бросок не состоялся (отпустил
        // кнопку над интерфейсом) — забываем и бонус, и силу замаха
        private void ForgetBonusWithoutBobber()
        {
            if (Charging)
                return;

            if (_castWait > 0)
            {
                if (HasBobber())
                    _castWait = 0;
                else if (--_castWait == 0)
                {
                    Quality = CastQuality.None;
                    _throwScale = 1f;
                }
                return;
            }

            if (Quality != CastQuality.None && !HasBobber())
                Quality = CastQuality.None;
        }

        public override void GetFishingLevel(Item fishingRod, Item bait, ref float fishingLevel)
        {
            if (Quality == CastQuality.Perfect)
                fishingLevel *= PerfectPowerBonus;
            else if (Quality == CastQuality.Good)
                fishingLevel *= GoodPowerBonus;
        }
    }
}
