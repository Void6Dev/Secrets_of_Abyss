using System.IO;
using Terraria.ModLoader;
using SoA.Common.Players;
using SoA.Common.Systems;
using SoA.Content.NPCs.Bosses.KingCrab;
using SoA.Content.NPCs.Enemies;
using SoA.Content.Projectiles;
using SoA.Content.Tiles.Furniture;
using SoA.Content.Tiles.Lighthouse;

namespace SoA
{
    // Первый байт каждого пакета мода
    public enum SoAPacketType : byte
    {
        FlinxAura,
        SealActivate,   // клиент -> сервер: игрок активировал готовую печать
        SealRitual,     // сервер -> клиенты: начался ритуал, играть сцену
        DepthPearls,
        LighthouseState,   // клиент -> сервер: игрок повернул луч цепью или щёлкнул лампу
        CrabSummonRequest, // клиент -> сервер: игрок ткнул в королевский алтарь
        CrabSummonState,   // сервер -> клиенты: смена фазы призыва короля
        CrabAttackLanded,  // клиент -> сервер: атака короля достала игрока (для оглушения на промахе)
        CrabBubblePop,     // клиент -> сервер: игрок сбил пузырь оружием
        LeechShake,        // клиент -> сервер: игрок рывком стряхнул с себя пиявок
        CrabGripCatch,     // клиент -> сервер: пинцер короля схватил этого игрока
        CrabGripEscape,    // клиент -> сервер: игрок вырвался из пинцера
    }

    public class SoA : Mod
    {
        public override void HandlePacket(BinaryReader reader, int whoAmI)
        {
            var type = (SoAPacketType)reader.ReadByte();
            switch (type)
            {
                case SoAPacketType.FlinxAura:
                    FlinxArmorSetBonusPlayer.ReceiveAura(reader, whoAmI);
                    break;
                case SoAPacketType.SealActivate:
                case SoAPacketType.SealRitual:
                    TideSealSystem.HandlePacket(type, reader, whoAmI);
                    break;
                case SoAPacketType.DepthPearls:
                    TidePressurePlayer.ReceivePearls(reader, whoAmI);
                    break;
                case SoAPacketType.LighthouseState:
                    LighthouseLampEntity.ReceiveState(reader, whoAmI);
                    break;
                case SoAPacketType.CrabSummonRequest:
                    CrabSummonSystem.HandleRequest(reader, whoAmI);
                    break;
                case SoAPacketType.CrabSummonState:
                    CrabSummonSystem.ReceiveState(reader);
                    break;
                case SoAPacketType.CrabAttackLanded:
                    King_crab.ReportAttackLanded(reader.ReadByte());
                    break;
                case SoAPacketType.CrabBubblePop:
                    KingCrabBubble.ReceivePop(reader.ReadInt32());
                    break;
                case SoAPacketType.LeechShake:
                    MireLeech.ShakeOff(whoAmI);
                    break;
                case SoAPacketType.CrabGripCatch:
                    King_crab.ReceiveGripCatch(reader.ReadByte(), whoAmI);
                    break;
                case SoAPacketType.CrabGripEscape:
                    King_crab.ReceiveGripEscape(reader.ReadByte(), whoAmI);
                    break;
                default:
                    Logger.Warn($"Unknown packet type {type}");
                    break;
            }
        }
    }
}
