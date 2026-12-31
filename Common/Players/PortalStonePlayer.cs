using System;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using SoADev.Common.Graphics;
using SoADev.Common.Systems.Cooldowns;
using SoADev.Common.Systems.PocketRoom;
using SoADev.Content.Cooldowns;
using SoADev.Content.Items.Tools;

namespace SoADev.Common.Players
{
    // Личный портал Портального камня: у игрока он один на все миры, новый закрывает прежний.
    // Хранится у персонажа вместе с миром, где открыт. Открывает портал сам игрок и рассылает
    // состояние; переносит сервер — он же заранее шлёт клиенту куски мира вокруг портала
    public class PortalStonePlayer : ModPlayer
    {
        private const int FreeSpotRadius = 12;   // тайлы: портал могли застроить
        private const int WorldMargin = 10;
        private const int SettledAge = 600;      // портал из сохранения уже стоит, без сборки
        private const float SamePlace = 4f;
        private const int OpenCooldownTicks = 2 * 60 * 60;   // новый портал
        private const int TeleportCooldownTicks = 15 * 60;   // перенос к порталу или к союзнику
        private const int FlashTicks = 24;                   // вспышка иконки, когда перезарядка кончилась

        private static readonly Vector3 PortalLight = new(0.45f, 0.2f, 0.75f);

        private Guid portalWorld;                // пусто — портала нет
        private int openFlash;
        private int teleportFlash;
        private bool teleportCharging;

        public Vector2 PortalFeet { get; private set; }   // низ игрока в момент открытия
        public Vector2 PortalCenter => PortalFeet - new Vector2(0f, PortalRiftFx.DiscHalfHeight);
        public int PortalAge { get; private set; }        // тики с открытия, для сборки кольца
        public int KickAge { get; private set; } = SettledAge;   // тики с последнего выхода из портала

        // Перезарядки на игроке, а не на предмете: второй камень их не обходит. Считает только владелец,
        // с персонажем сохраняются — перезаход их не сбрасывает. Перенос — в общем ряду под баффами
        // (StoneTeleportCooldown), портал — только на иконке камня
        public int OpenCooldown { get; private set; }
        public int TeleportCooldown => Player.GetModPlayer<CooldownPlayer>().Left<StoneTeleportCooldown>();
        public bool OpenReady => OpenCooldown <= 0;
        public bool TeleportReady => TeleportCooldown <= 0;

        // Для иконки: сколько зарядилось (1 — готово) и вспышка готовности, гаснет от 1 к 0
        public float OpenCharge => 1f - OpenCooldown / (float)OpenCooldownTicks;
        public float TeleportCharge => 1f - TeleportCooldown / (float)TeleportCooldownTicks;
        public float OpenFlash => openFlash / (float)FlashTicks;
        public float TeleportFlash => teleportFlash / (float)FlashTicks;

        public void StartTeleportCooldown()
            => Player.GetModPlayer<CooldownPlayer>().Start<StoneTeleportCooldown>(TeleportCooldownTicks);

        public bool PortalHere => portalWorld != Guid.Empty && portalWorld == PocketRoomSystem.WorldId;

        public void OpenPortal()
        {
            SetPortal(PocketRoomSystem.WorldId, Player.Bottom);
            OpenCooldown = OpenCooldownTicks;
        }

        private void SetPortal(Guid world, Vector2 feet)
        {
            if (world == portalWorld && feet == PortalFeet)
                return;
            if (PortalHere)
                PortalRiftFx.Close(PortalCenter, fromFull: true);
            portalWorld = world;
            PortalFeet = feet;
            PortalAge = 0;
            KickAge = SettledAge;
            if (PortalHere)
                PortalRiftFx.Open(PortalCenter);
        }

        // Игрок вышел из своего портала: кольцо вздрагивает. false — он появился в другом месте
        public bool TryKick()
        {
            if (!PortalHere || Vector2.DistanceSquared(Player.Bottom, PortalFeet) > SamePlace * SamePlace)
                return false;
            KickAge = 0;
            return true;
        }

        // Зовётся у владельца
        public void ReturnToPortal()
        {
            if (!PortalHere || Player.dead || !TeleportReady)
                return;
            StartTeleportCooldown();
            Player.velocity = Vector2.Zero;
            if (Main.netMode == NetmodeID.SinglePlayer)
            {
                Player.Teleport(ArrivalPosition(), TeleportationStyleID.RecallPotion);
                return;
            }
            ModPacket packet = Mod.GetPacket();
            packet.Write((byte)SoAPacketType.StonePortalReturn);
            packet.Send();
        }

        public static void ReceiveReturn(int sender)
        {
            if (Main.netMode != NetmodeID.Server)
                return;
            Player player = Main.player[sender];
            var portal = player.GetModPlayer<PortalStonePlayer>();
            if (player.dead || !portal.PortalHere || !PortalStone.HasStone(player))
                return;

            const int style = TeleportationStyleID.RecallPotion;
            Vector2 position = portal.ArrivalPosition();
            player.Teleport(position, style);
            player.velocity = Vector2.Zero;
            RemoteClient.CheckSection(sender, position);
            NetMessage.SendData(MessageID.TeleportEntity, -1, -1, null, 0, sender, position.X, position.Y, style);
        }

        // Место портала, а если его застроили — ближайшее свободное. Совсем замуровали —
        // всё равно на место портала: камень не должен отказывать
        private Vector2 ArrivalPosition()
        {
            Vector2 exact = PortalFeet - new Vector2(Player.width / 2f, Player.height);
            Vector2 best = exact;
            float bestDistance = float.MaxValue;
            for (int x = -FreeSpotRadius; x <= FreeSpotRadius; x++)
            {
                for (int y = -FreeSpotRadius; y <= FreeSpotRadius; y++)
                {
                    float distance = x * x + y * y;
                    Vector2 spot = exact + new Vector2(x, y) * 16f;
                    if (distance < bestDistance && IsFree(spot))
                    {
                        best = spot;
                        bestDistance = distance;
                    }
                }
            }
            return best;
        }

        private bool IsFree(Vector2 position)
            => WorldGen.InWorld((int)(position.X / 16f), (int)(position.Y / 16f), WorldMargin)
            && !Collision.SolidCollision(position, Player.width, Player.height)
            && !Collision.LavaCollision(position, Player.width, Player.height);

        public override void PreUpdate()
        {
            openFlash = Math.Max(0, openFlash - 1);
            teleportFlash = Math.Max(0, teleportFlash - 1);
            if (OpenCooldown > 0 && --OpenCooldown == 0)
            {
                openFlash = FlashTicks;
                if (Player.whoAmI == Main.myPlayer)
                    SoundEngine.PlaySound(CooldownPlayer.ReadySound);
            }
            if (teleportCharging && TeleportReady)
                teleportFlash = FlashTicks;
            teleportCharging = !TeleportReady;
            if (Main.dedServ || !PortalHere)
                return;
            PortalAge++;
            KickAge++;
            Lighting.AddLight(PortalCenter, PortalLight);
        }

        // --- Хранение ---

        public override void SaveData(TagCompound tag)
        {
            if (OpenCooldown > 0)
                tag["portalOpenCooldown"] = OpenCooldown;
            if (portalWorld == Guid.Empty)
                return;
            tag["portalWorld"] = portalWorld.ToString();
            tag["portalFeet"] = PortalFeet;
        }

        public override void LoadData(TagCompound tag)
        {
            portalWorld = Guid.TryParse(tag.GetString("portalWorld"), out Guid world) ? world : Guid.Empty;
            PortalFeet = tag.Get<Vector2>("portalFeet");
            PortalAge = SettledAge;
            OpenCooldown = tag.GetInt("portalOpenCooldown");
        }

        // --- Сеть ---

        public override void CopyClientState(ModPlayer targetCopy)
        {
            var copy = (PortalStonePlayer)targetCopy;
            copy.portalWorld = portalWorld;
            copy.PortalFeet = PortalFeet;
        }

        public override void SendClientChanges(ModPlayer clientPlayer)
        {
            var old = (PortalStonePlayer)clientPlayer;
            if (old.portalWorld != portalWorld || old.PortalFeet != PortalFeet)
                SendPortal(-1, Main.myPlayer);
        }

        public override void SyncPlayer(int toWho, int fromWho, bool newPlayer) => SendPortal(toWho, fromWho);

        private void SendPortal(int toWho, int fromWho)
        {
            ModPacket packet = Mod.GetPacket();
            packet.Write((byte)SoAPacketType.StonePortal);
            packet.Write((byte)Player.whoAmI);
            packet.Write(portalWorld.ToByteArray());
            packet.WriteVector2(PortalFeet);
            packet.Send(toWho, fromWho);
        }

        public static void ReceivePortal(BinaryReader reader, int sender)
        {
            int playerIndex = reader.ReadByte();
            var world = new Guid(reader.ReadBytes(16));
            Vector2 feet = reader.ReadVector2();

            // Сервер не верит клиенту на слово, чей это портал
            if (Main.netMode == NetmodeID.Server)
                playerIndex = sender;

            // Клиент ещё входит: игрок не подготовлен, состояние придёт повторно
            if (!Main.player[playerIndex].TryGetModPlayer(out PortalStonePlayer portal))
                return;
            portal.SetPortal(world, feet);
            if (Main.netMode == NetmodeID.Server)
                portal.SendPortal(-1, playerIndex);
        }
    }
}
