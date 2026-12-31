using System;
using System.Collections.Generic;
using System.Linq;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace SoADev.Common.Systems.Cooldowns
{
    // Перезарядки персонажа. Считает только владелец: способность всегда решает он сам, в сеть не уходит ничего
    public class CooldownPlayer : ModPlayer
    {
        public class Entry
        {
            public Cooldown Kind { get; init; }
            public int Left { get; set; }
            public int Total { get; init; }
        }

        // Снова готово: тот же ванильный звон, что у полного заряда оружия, но тихо
        public static readonly SoundStyle ReadySound = SoundID.MaxMana with { Volume = 0.35f, Pitch = 0.35f };

        private readonly List<Entry> _running = new();

        public IReadOnlyList<Entry> Running => _running;

        public bool Has<T>() where T : Cooldown => Left<T>() > 0;

        // Сколько тиков осталось, 0 — перезарядки нет
        public int Left<T>() where T : Cooldown
        {
            foreach (Entry entry in _running)
            {
                if (entry.Kind is T)
                    return entry.Left;
            }
            return 0;
        }

        public void Start<T>(int ticks) where T : Cooldown
        {
            _running.RemoveAll(entry => entry.Kind is T);
            _running.Add(new Entry { Kind = ModContent.GetInstance<T>(), Left = ticks, Total = ticks });
        }

        // PreUpdate идёт и у мёртвого: ожидание возрождения тоже считается
        public override void PreUpdate()
        {
            if (Player.whoAmI != Main.myPlayer)
                return;
            for (int i = _running.Count - 1; i >= 0; i--)
            {
                if (--_running[i].Left > 0)
                    continue;
                _running.RemoveAt(i);
                SoundEngine.PlaySound(ReadySound);
            }
        }

        public override void SaveData(TagCompound tag)
        {
            if (_running.Count == 0)
                return;
            tag["cooldowns"] = _running.Select(entry => new TagCompound
            {
                ["kind"] = entry.Kind.FullName,
                ["left"] = entry.Left,
                ["total"] = entry.Total
            }).ToList();
        }

        public override void LoadData(TagCompound tag)
        {
            _running.Clear();
            foreach (TagCompound saved in tag.GetList<TagCompound>("cooldowns"))
            {
                int left = saved.GetInt("left");
                if (left > 0 && ModContent.TryFind(saved.GetString("kind"), out Cooldown kind))
                    _running.Add(new Entry { Kind = kind, Left = left, Total = Math.Max(left, saved.GetInt("total")) });
            }
        }
    }
}
