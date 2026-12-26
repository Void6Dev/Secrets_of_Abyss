using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace SoA.Common.Systems
{
    // Где в данже комната с проклятым черепом (SkullRoomPass). Пока нигде не читается: место
    // запоминается заранее, чтобы боссу следующей версии подошли и миры, созданные в 0.3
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
    }
}
