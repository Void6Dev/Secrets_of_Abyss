using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace SoADev.Common.Systems
{
    // Где в данже комната с проклятым черепом (SkullRoomPass). По этому месту рисуется решётка
    // с горой костей (BoneCageView), и сюда же придёт босс следующей версии: миры из 0.3 ему подойдут
    public class SkullRoomSystem : ModSystem
    {
        // Внутренность комнаты в тайлах, без стен. Пусто — комнаты в этом мире нет
        public static Rectangle Room { get; internal set; }

        public override void ClearWorld() => Room = Rectangle.Empty;

        public override void SaveWorldData(TagCompound tag)
        {
            if (Room != Rectangle.Empty)
                tag["room"] = new List<int> { Room.X, Room.Y, Room.Width, Room.Height };
        }

        public override void LoadWorldData(TagCompound tag)
        {
            IList<int> room = tag.GetList<int>("room");
            if (room.Count == 4)
                Room = new Rectangle(room[0], room[1], room[2], room[3]);
        }

        // Комнату рисуют клиенты, а в сохранении мира её читает только сервер
        public override void NetSend(BinaryWriter writer)
        {
            writer.Write(Room.X);
            writer.Write(Room.Y);
            writer.Write(Room.Width);
            writer.Write(Room.Height);
        }

        public override void NetReceive(BinaryReader reader)
            => Room = new Rectangle(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
    }
}
