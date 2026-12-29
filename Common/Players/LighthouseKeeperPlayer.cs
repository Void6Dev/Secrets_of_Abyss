using System.Collections.Generic;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Systems;
using Terraria.ModLoader.IO;

namespace SoADev.Common.Players
{
    // Что этот игрок знает о Смотрительнице маяка. Хранится у игрока, а не у мира: знакомство —
    // его, а она во всех мирах одна и та же.
    //   Met        — уже говорил с ней (первая реплика звучит один раз);
    //   Introduced — спросил «Кто ты?»: до этого вместо её звания показывается «???»;
    //   Heard      — сколько кусков каждой темы «Расспросить» она уже рассказала;
    //   SawLight   — уже видел сцену «луч маяка на игроке» (KeeperGreetingSystem)
    public class LighthouseKeeperPlayer : ModPlayer
    {
        public bool Met;
        public bool Introduced;
        public bool SawLight;
        public readonly Dictionary<string, int> Heard = new();

        public int HeardOf(string topic) => Heard.TryGetValue(topic, out int n) ? n : 0;

        public override void SaveData(TagCompound tag)
        {
            if (Met)
                tag["met"] = true;
            if (Introduced)
                tag["introduced"] = true;
            if (SawLight)
                tag["sawLight"] = true;
            if (Heard.Count > 0)
            {
                var heard = new TagCompound();
                foreach ((string topic, int n) in Heard)
                    heard[topic] = n;
                tag["heard"] = heard;
            }
        }

        // Сцена первой встречи с маяком — игрок стоит и смотрит
        public override void SetControls()
        {
            if (Player.whoAmI != Main.myPlayer || !KeeperGreetingSystem.LocksControls)
                return;
            Player.controlLeft = Player.controlRight = Player.controlUp = Player.controlDown = false;
            Player.controlJump = Player.controlUseItem = Player.controlUseTile = Player.controlHook = false;
            Player.controlMount = Player.controlThrow = Player.controlQuickHeal = Player.controlQuickMana = false;
        }

        public override void LoadData(TagCompound tag)
        {
            Met = tag.ContainsKey("met");
            Introduced = tag.ContainsKey("introduced");
            SawLight = tag.ContainsKey("sawLight");
            Heard.Clear();
            if (tag.TryGet("heard", out TagCompound heard))
                foreach (KeyValuePair<string, object> pair in heard)
                    if (pair.Value is int n)
                        Heard[pair.Key] = n;
        }
    }
}
