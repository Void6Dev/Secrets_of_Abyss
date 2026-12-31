using System.IO;
using SoADev.Common.Systems.PocketRoom;
using SoADev.Common.Systems.Telescope;
using Terraria.ModLoader;
using SoADev.Common.Players;
using SoADev.Common.Systems;
using SoADev.Common.Systems.CloakArena;
using SoADev.Common.Systems.Verses;
using SoADev.Content.Items.Accessories;
using SoADev.Content.NPCs.Bosses;
using SoADev.Content.NPCs.Bosses.KingCrab;
using SoADev.Content.NPCs.Enemies;
using SoADev.Content.Projectiles;
using SoADev.Content.Projectiles.Harpooner;
using SoADev.Content.Tiles.Furniture;
using SoADev.Content.Tiles.Lighthouse;

namespace SoADev
{
    // Первый байт каждого пакета мода
    public enum SoAPacketType : byte
    {
        FlinxAura,
        SealActivate,   // клиент -> сервер: игрок активировал готовую печать
        SealRitual,     // сервер -> клиенты: начался ритуал, играть сцену
        SealCracked,    // сервер -> клиенты: босс ступени пал, далёкий треск печати
        DepthPearls,
        LighthouseState,   // клиент -> сервер: игрок повернул луч цепью или щёлкнул лампу
        CrabSummonRequest, // клиент -> сервер: игрок ткнул в королевский алтарь
        CrabSummonState,   // сервер -> клиенты: смена фазы призыва короля
        CrabAttackLanded,  // клиент -> сервер: атака короля достала игрока (для оглушения на промахе)
        CrabBubblePop,     // клиент -> сервер: игрок сбил пузырь оружием
        LeechShake,        // клиент -> сервер: игрок рывком стряхнул с себя пиявок
        CrabGripCatch,     // клиент -> сервер: пинцер короля схватил этого игрока
        CrabGripEscape,    // клиент -> сервер: игрок вырвался из пинцера
        HarpoonHook,       // клиент -> сервер: гарпун гарпунщика зацепил этого игрока
        HarpoonBreak,      // клиент -> сервер: игрок рывком вырвался с гарпуна
        BarnaclePry,       // клиент -> сервер: игрок поддел раскрытого балянуса вплотную
        CabinUnlock,       // клиент -> сервер: игрок отпер ключом люк каюты капитана
        CrabAltarRefused,  // сервер -> клиент: алтарь не нашёл королю места, показать осечку
        HouseUnlock,       // клиент -> сервер: игрок отпер ключом дом в деревне на озере
        DrownedPhase,      // клиент -> сервер -> клиенты: игрок с Тёплым осколком утонул, всплыл или ушёл на дно
        PocketOpen,        // клиент -> сервер: развернуть комнату Карманной пустоты (снимок комнаты из сумки)
        PocketClose,       // клиент -> сервер: свернуть комнату обратно в сумку
        PocketResult,      // сервер -> клиент: комната развёрнута / свёрнута (со снимком) / место не годится
        WandererCall,      // клиент -> сервер: поймал Скитальца в телескоп в полночь; сервер -> клиенты: он сходит с неба
        WandererFed,       // клиент -> сервер: мешок Скитальца проглотил снаряды этого игрока
        WandererFreed,     // клиент -> сервер: игрок распустил узлы и вырвался из петли Скитальца
        GloveBet,          // клиент -> сервер -> клиенты: ставка Перчатки азарта открыта, сделана, снята или сорвана
        RodWindUp,         // клиент -> сервер -> клиенты: замах удочкой начался, сменил сторону, кончился броском или сорвался
        StonePortal,       // клиент -> сервер -> клиенты: игрок открыл портал Портального камня
        StonePortalReturn, // клиент -> сервер: перенести игрока к его порталу
        CinderCrystals,    // клиент -> сервер -> клиенты: сколько Тлеющих кристаллов съел игрок
        AetherGateOpen,    // клиент -> сервер: игрок отпер ключом врата камеры с мерцанием; сервер -> клиенты: кто отпер, сцена пошла
        CrabCrownThrow,    // клиент -> сервер: игрок с короной Короля-краба бросил её к курсору
        ChitinBreak,       // клиент -> сервер -> клиенты: панцирь хитинового комплекта принял удар и лопнул
        ChitinLegs,        // клиент -> сервер -> клиенты: крабьи ноги хитинового комплекта вышли, толкнули или убрались
        BuriedFindDig,     // клиент -> сервер: игрок с металлоискателем выкопал находку
        BuriedFindDug,     // сервер -> клиент: яма засчитана, был ли в ней мушкетон
        CrabClashStart,    // клиент -> сервер: клешня Короля-краба вцепилась в корону этого игрока
        CrabClashEnd,      // клиент -> сервер: схватка за корону кончилась, пересилил ли игрок
        LavaWormCatch,     // клиент -> сервер: лавовый червь схватил этого игрока
        LavaWormEscape,    // клиент -> сервер: игрок вырвался из крючьев лавового червя
        WandererBurn,      // сервер -> клиенты: какие клетки арены Скитальца сгорели или сорваны дырой
        VerseAwaken,       // клиент -> сервер: игрок прошёл испытание поющей раковины; сервер -> клиенты: она проснулась
        VerseRootCut,      // сервер -> клиенты: срублен один из корней, что держат раковину чащи
        VerseGuide,        // клиент -> сервер: игрок просит разбуженную раковину показать дорогу; сервер -> клиенты: дорога к алтарю
        VerseSung,         // клиент -> сервер: игрок доиграл куплет у алтаря Чёрного леса; сервер -> клиенты: куплет спет
        PearlPressure,     // клиент -> сервер -> клиенты: жемчужина глубины набирает давление, набрала или выпустила
        GorgonGrip,        // клиент -> сервер: Горгона схватила этого игрока или он вырвался
        BeastHunt,         // клиент -> сервер: за этим игроком охотится змей или уже нет
    }

    public class SoADev : Mod
    {
        // Горы лежат атласами, их режет и регистрирует GoreAtlases
        public SoADev() => GoreAutoloadingEnabled = false;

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
                case SoAPacketType.SealCracked:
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
                case SoAPacketType.CrabAltarRefused:
                    CrabSummonSystem.ReceiveAltarRefused(reader);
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
                    King_crab.ReceiveGripCatch(reader, whoAmI);
                    break;
                case SoAPacketType.CrabGripEscape:
                    King_crab.ReceiveGripEscape(reader, whoAmI);
                    break;
                case SoAPacketType.HarpoonHook:
                case SoAPacketType.HarpoonBreak:
                    HarpoonerHarpoon.ReceivePacket(type, reader, whoAmI);
                    break;
                case SoAPacketType.BarnaclePry:
                    BarnacleCannoneer.ReceivePry(reader);
                    break;
                case SoAPacketType.CabinUnlock:
                    SunkenShipSystem.ReceiveUnlock(whoAmI);
                    break;
                case SoAPacketType.AetherGateOpen:
                    ShimmerVaultSystem.ReceiveOpen(reader, whoAmI);
                    break;
                case SoAPacketType.HouseUnlock:
                    VillageLockSystem.ReceiveUnlock(reader, whoAmI);
                    break;
                case SoAPacketType.DrownedPhase:
                    WarmShardPlayer.ReceivePhase(reader, whoAmI);
                    break;
                case SoAPacketType.PocketOpen:
                case SoAPacketType.PocketClose:
                case SoAPacketType.PocketResult:
                    PocketRoomSystem.HandlePacket(type, reader, whoAmI);
                    break;
                case SoAPacketType.WandererCall:
                    TelescopeSummon.ReceiveCall(whoAmI);
                    break;
                case SoAPacketType.WandererFed:
                    VoidWanderer.ReceiveFed(reader);
                    break;
                case SoAPacketType.WandererFreed:
                    VoidWanderer.ReceiveFreed(reader, whoAmI);
                    break;
                case SoAPacketType.GloveBet:
                    GamblingGlovePlayer.ReceivePacket(reader, whoAmI);
                    break;
                case SoAPacketType.RodWindUp:
                    FishingCastPlayer.ReceiveWindUp(reader, whoAmI);
                    break;
                case SoAPacketType.StonePortal:
                    PortalStonePlayer.ReceivePortal(reader, whoAmI);
                    break;
                case SoAPacketType.StonePortalReturn:
                    PortalStonePlayer.ReceiveReturn(whoAmI);
                    break;
                case SoAPacketType.ChitinBreak:
                    ChitinSetPlayer.ReceiveBreak(reader, whoAmI);
                    break;
                case SoAPacketType.ChitinLegs:
                    ChitinLegsPlayer.Receive(reader, whoAmI);
                    break;
                case SoAPacketType.CinderCrystals:
                    CinderCrystalPlayer.ReceiveCrystals(reader, whoAmI);
                    break;
                case SoAPacketType.CrabCrownThrow:
                    King_crab.ReceiveCrownThrow(reader, whoAmI);
                    break;
                case SoAPacketType.CrabClashStart:
                    King_crab.ReceiveClashStart(reader, whoAmI);
                    break;
                case SoAPacketType.CrabClashEnd:
                    King_crab.ReceiveClashEnd(reader, whoAmI);
                    break;
                case SoAPacketType.BuriedFindDig:
                    BuriedFindSystem.ReceiveDig(reader, whoAmI);
                    break;
                case SoAPacketType.BuriedFindDug:
                    BuriedFindSystem.ReceiveDug(reader);
                    break;
                case SoAPacketType.LavaWormCatch:
                case SoAPacketType.LavaWormEscape:
                    LavaWorm.ReceivePacket(type, reader, whoAmI);
                    break;
                case SoAPacketType.WandererBurn:
                    CloakArenaBurn.Receive(reader);
                    break;
                case SoAPacketType.VerseAwaken:
                case SoAPacketType.VerseRootCut:
                case SoAPacketType.VerseGuide:
                case SoAPacketType.VerseSung:
                    VerseSystem.HandlePacket(type, reader, whoAmI);
                    break;
                case SoAPacketType.PearlPressure:
                    PearlPressurePlayer.Receive(reader, whoAmI);
                    break;
                case SoAPacketType.GorgonGrip:
                    GorgonStar.Receive(reader, whoAmI);
                    break;
                case SoAPacketType.BeastHunt:
                    DeepBeastPlayer.ReceiveHunt(reader, whoAmI);
                    break;
                default:
                    Logger.Warn($"Unknown packet type {type}");
                    break;
            }
        }
    }
}
