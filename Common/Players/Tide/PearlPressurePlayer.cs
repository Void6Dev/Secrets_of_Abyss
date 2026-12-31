using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.Audio;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Atmosphere;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Systems.BlackForest;
using SoADev.Content.Projectiles;

namespace SoADev.Common.Players
{
    // Умение жемчужины глубины: унести давление с собой. Ниже первой печати держишь клавишу секунду — жемчужина
    // у пояса вбирает давление этого места: чем глубже, тем больше заряд. Второе нажатие выпускает его струёй
    // к курсору (PearlJet), весь сразу. Заряд потихоньку уходит, и далеко его не унести. Под колоколом
    // не давит — там и набрать нечего.
    // Воздуха умение не даёт и не тратит, костюма не заменяет.
    //
    // Решает владелец персонажа, остальным уходит только смена состояния: горящую жемчужину видят все
    public class PearlPressurePlayer : ModPlayer
    {
        private const int GatherTicks = 60;
        public const float LeakPerTick = 0.025f / 60f;     // уровня давления за тик
        private const float DamagePerCharge = 50f;
        private const float JetKnockback = 9f;
        private const float GatherRadius = 64f;             // отсюда вода стягивается к жемчужине
        private const float BubbleTicks = 26f;              // заряженная жемчужина пускает пузырь раз в столько тиков на единицу заряда

        private static readonly Color WaterStreak = new(150, 215, 255);
        private static readonly Color BubbleColor = new(190, 230, 255);

        private int _gatherTicks;
        private bool _held, _pressed;
        private bool _pressSpent;       // это нажатие уже сработало: набирать снова — только новым

        // Унесённое давление в тех же уровнях, что у TidePressurePlayer. 0 — жемчужина пуста
        public float Charge { get; private set; }

        public bool Gathering { get; private set; }

        // 0..1: сколько набрано из секунды
        public float GatherShare => Gathering ? Math.Min(_gatherTicks / (float)GatherTicks, 1f) : 0f;

        // Где горит жемчужина: на поясе, у переднего бедра
        public Vector2 PearlCenter => Player.Center + new Vector2(2f * Player.direction, 10f * Player.gravDir + Player.gfxOffY);

        private bool IsLocal => Player.whoAmI == Main.myPlayer;

        private bool CanGather
        {
            get
            {
                var deep = Player.GetModPlayer<TidePressurePlayer>();
                return deep.Pearls > 0 && deep.Raw > 0f && !Player.CCed && !Player.tongued
                    && !BlackForestSystem.InBell(deep.HeadCenter);
            }
        }

        public override void ProcessTriggers(TriggersSet triggersSet)
        {
            _held = PearlPressureSystem.Key?.Current == true;
            _pressed = PearlPressureSystem.Key?.JustPressed == true;
        }

        public override void UpdateDead()
        {
            _held = _pressed = _pressSpent = false;
            Gathering = false;
            Charge = 0f;
        }

        public override void PostUpdate()
        {
            if (Charge > 0f && Charge <= LeakPerTick) // заряд вытек сам
                SoundEngine.PlaySound(SoundID.Item85 with { Volume = 0.4f, Pitch = -0.9f }, Player.Center);
            Charge = Math.Max(0f, Charge - LeakPerTick);
            if (Gathering)
                _gatherTicks++;
            if (IsLocal)
                Steer();
            if (!Main.dedServ)
                SpawnEffects();
        }

        private void Steer()
        {
            if (!_held)
                _pressSpent = false;

            if (_pressed && Charge > 0f)
            {
                _pressSpent = true;
                Release();
                return;
            }

            if (Gathering && _gatherTicks >= GatherTicks)
            {
                _pressSpent = true;
                Change(false, Player.GetModPlayer<TidePressurePlayer>().Raw);
                return;
            }

            bool gather = _held && !_pressSpent && Charge <= 0f && CanGather;
            if (gather != Gathering)
                Change(gather, Charge);
        }

        private void Release()
        {
            Vector2 direction = (Main.MouseWorld - Player.MountedCenter).SafeNormalize(new Vector2(Player.direction, 0f));
            Projectile.NewProjectile(Player.GetSource_Misc("DepthPearl"), Player.MountedCenter, direction * PearlJet.Speed,
                ModContent.ProjectileType<PearlJet>(), (int)(Charge * DamagePerCharge), JetKnockback, Player.whoAmI, Charge);
            Player.ChangeDir(direction.X >= 0f ? 1 : -1);
            DeepBeast.HearJet();
            Change(false, 0f);
        }

        private void Change(bool gathering, float charge)
        {
            Apply(gathering, charge);
            if (Main.netMode == NetmodeID.MultiplayerClient)
                Send(-1, -1);
        }

        private void Apply(bool gathering, float charge)
        {
            if (gathering && !Gathering)
            {
                _gatherTicks = 0;
                if (!Main.dedServ)
                    SoundEngine.PlaySound(SoundID.Item85 with { Volume = 0.6f, Pitch = -0.7f }, Player.Center);
            }
            bool filled = charge > 0f && Charge <= 0f;
            Gathering = gathering;
            Charge = charge;
            if (filled && !Main.dedServ)
                SpawnFilledEffects();
        }

        #region Эффекты

        // Цвет жемчужины и всего вокруг неё: холодный у печати, на глубине раскаляется добела
        public static Color Heat(float charge) => charge < 2f
            ? Color.Lerp(new Color(70, 160, 215), new Color(120, 235, 250), Math.Max(charge, 0f) / 2f)
            : Color.Lerp(new Color(120, 235, 250), new Color(255, 250, 225), Math.Min((charge - 2f) / 2f, 1f));

        private void SpawnEffects()
        {
            if (Gathering)
            {
                float share = GatherShare;
                for (int i = 0; i < 2; i++)
                {
                    Vector2 offset = Main.rand.NextVector2Unit() * GatherRadius * (1f - 0.45f * share) * Main.rand.NextFloat(0.8f, 1.1f);
                    SoAParticles.SpawnStreak(PearlCenter + offset, Player.velocity - offset * 0.085f, WaterStreak * (0.5f + 0.5f * share), 2f, 0f, 16);
                }
                Lighting.AddLight(PearlCenter, Heat(1f).ToVector3() * 0.5f * share);
                return;
            }
            if (Charge <= 0f)
                return;

            Lighting.AddLight(PearlCenter, Heat(Charge).ToVector3() * (0.35f + 0.25f * Charge));
            if (Player.wet && Main.rand.NextFloat() < Charge / BubbleTicks)
                SoAParticles.SpawnBubble(Player.Center + Main.rand.NextVector2Circular(20f, 26f), Main.rand.NextVector2Circular(1.2f, 0.6f),
                    Main.rand.NextFloat(3f, 5f), BubbleColor, 40);
        }

        private void SpawnFilledEffects()
        {
            Color heat = Heat(Charge);
            SoAParticles.SpawnGlow(PearlCenter, Player.velocity, heat, 20f, 90f, 18);
            SoAParticles.AddLight(PearlCenter, heat, 1.2f, 18);
            for (int i = 0; i < 10; i++)
                SoAParticles.SpawnBubble(PearlCenter, Main.rand.NextVector2Circular(3.5f, 3.5f), Main.rand.NextFloat(3f, 6f), BubbleColor, 45);
            SoundEngine.PlaySound(SoundID.Item86 with { Volume = 0.8f, Pitch = -0.3f }, Player.Center);
        }

        #endregion

        #region Сеть

        // Вошедшему позже нужна только горящая жемчужина: пустую он и так видит пустой
        public override void SyncPlayer(int toWho, int fromWho, bool newPlayer)
        {
            if (Charge > 0f)
                Send(toWho, fromWho);
        }

        private void Send(int toWho, int fromWho)
        {
            ModPacket packet = Mod.GetPacket();
            packet.Write((byte)SoAPacketType.PearlPressure);
            packet.Write((byte)Player.whoAmI);
            packet.Write(Gathering);
            packet.Write(Charge);
            packet.Send(toWho, fromWho);
        }

        public static void Receive(BinaryReader reader, int sender)
        {
            int playerIndex = reader.ReadByte();
            bool gathering = reader.ReadBoolean();
            float charge = reader.ReadSingle();
            if (Main.netMode == NetmodeID.Server)
                playerIndex = sender;

            // Клиент ещё входит: игрок не подготовлен
            if (!Main.player[playerIndex].TryGetModPlayer(out PearlPressurePlayer pearl))
                return;
            pearl.Apply(gathering, charge);
            if (Main.netMode == NetmodeID.Server)
                pearl.Send(-1, playerIndex);
        }

        #endregion
    }

    public class PearlPressureSystem : ModSystem
    {
        public static ModKeybind Key { get; private set; }

        public override void Load() => Key = KeybindLoader.RegisterKeybind(Mod, "PearlPressure", Keys.X);

        public override void Unload() => Key = null;
    }
}
