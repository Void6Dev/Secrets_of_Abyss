using System;
using System.IO;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Atmosphere;
using SoADev.Content.Biomes;
using SoADev.Content.NPCs.Bosses.KingCrab;

namespace SoADev.Common.Systems.Tide
{
    // Шторм на море Ничьего берега. Начинается ли он, решает сервер (Active), и пока повод один — погода
    // мира: идёт дождь и дует сильный ветер. Силу (Strength) каждый набирает у себя: по ней живут волны
    // (TideSwell), небо и прибой. Clock — часы волн, сервер раздаёт их вместе с Active, поэтому гребень
    // у всех игроков в одном месте.
    // В бою с Королём-крабом море утихает: у него свой шторм и свои волны (KingCrabStorm)
    public class TideStorm : ModSystem
    {
        private const float WindToLast = 0.3f;          // начавшийся шторм держится и на ветре послабее
        private const float FullWind = 0.9f;            // Main.windSpeedCurrent, с которого шторм в полную силу
        private const float WeakestStorm = 0.55f;       // сила самого слабого шторма
        private const float WindShare = 0.65f;          // остальное добавляет дождь
        private const float RisePerTick = 1f / 1200f;   // набирает силу за ~20 с
        private const float FallPerTick = 1f / 1800f;   // зыбь улегается дольше
        private const float BossCalmPerTick = 1f / 240f;
        private const float ClockSlack = 0.1f;          // часы клиента разошлись с сервером сильнее, чем на столько секунд — подводим
        private const float ClockCatchUp = 0.02f;

        private const float SkyShare = 0.72f;           // тучи и молнии над морем: доля неба боя с Королём (KingCrabStorm)

        public static bool Active { get; private set; }
        public static float Strength { get; private set; }
        public static double Clock { get; private set; }

        private static double _clockError;

        // Повод для шторма. Новый (предмет, босс, свой прогноз) добавлять сюда же
        // Дождь — тот, что виден: Main.raining молчит, когда тучи нагнали одним ползунком (DragonLens)
        private static bool Wanted()
            => NobodysShoreWorldData.HasBounds && Main.IsItRaining
            && Math.Abs(Main.windSpeedTarget) >= (Active ? WindToLast : KeeperWeatherSystem.StrongWind);

        public override void ClearWorld()
        {
            Active = false;
            Strength = 0f;
            Clock = _clockError = 0;
        }

        public override void NetSend(BinaryWriter writer)
        {
            writer.Write(Active);
            writer.Write(Clock);
        }

        public override void NetReceive(BinaryReader reader)
        {
            Active = reader.ReadBoolean();
            double clock = reader.ReadDouble();
            _clockError = 0;
            if (Strength <= 0f)
                Clock = clock;
            else if (Math.Abs(clock - Clock) > ClockSlack)
                _clockError = clock - Clock;
        }

        public override void PostUpdateWorld()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient || Wanted() == Active)
                return;

            Active = !Active;
            if (Main.netMode == NetmodeID.Server)
                NetMessage.SendData(MessageID.WorldData);
        }

        public override void PostUpdateEverything()
        {
            // Часы подводим понемногу: рывок сдвинул бы все волны разом
            double catchUp = _clockError * ClockCatchUp;
            _clockError -= catchUp;
            Clock += 1.0 / 60.0 + catchUp;

            bool king = Strength > 0f && NPC.AnyNPCs(ModContent.NPCType<King_crab>());
            float target = Active && !king ? TargetStrength() : 0f;
            if (Strength < target)
                Strength = Math.Min(target, Strength + RisePerTick);
            else if (Strength > target)
                Strength = Math.Max(target, Strength - (king ? BossCalmPerTick : FallPerTick));

            if (!Main.dedServ && Strength > 0f)
                KingCrabStorm.RequestSeaSky(Strength * SkyShare * TideAtmosphere.Presence);
        }

        private static float TargetStrength()
        {
            float wind = Math.Clamp((Math.Abs(Main.windSpeedCurrent) - WindToLast) / (FullWind - WindToLast), 0f, 1f);
            float gale = WindShare * wind + (1f - WindShare) * Math.Clamp(Main.maxRaining, 0f, 1f);
            return WeakestStorm + (1f - WeakestStorm) * gale;
        }
    }
}
