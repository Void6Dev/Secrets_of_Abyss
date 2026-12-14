using System;
using System.Collections.Generic;
using Terraria;
using SoA.Common.Players;
using SoA.Common.Systems;

namespace SoA.Content.NPCs.Town
{
    // «Расспросить»: игрок сам выбирает, о чём спросить. Каждая тема — несколько кусков, она
    // рассказывает по одному за раз, по порядку; всё рассказала — дальше повторяет по кругу.
    // Сколько кусков игрок уже слышал, хранит LighthouseKeeperPlayer. Тема, где есть новое,
    // подсвечена в окне (KeeperDialogue). Часть тем и кусков открывается после краба.
    //
    // «Кто ты?» — знакомство: до него над ней и в окне вместо звания «???» (ModifyTypeName).
    // «Погода» — прогноз, его собирает KeeperWeatherSystem.
    //
    // В ванильном окне (геймпад или выключенная настройка) выбора нет: кнопка рассказывает
    // следующий новый кусок из первой темы, где он есть, а когда нового нет — погоду
    public partial class LighthouseKeeper
    {
        public sealed class Topic
        {
            public readonly string Id;
            private readonly Func<bool> _available;
            private readonly Func<int> _pieces;

            public Topic(string id, Func<bool> available, Func<int> pieces)
            {
                Id = id;
                _available = available;
                _pieces = pieces;
            }

            public bool Available => _available();
            public int Pieces => _pieces();
            public bool IsWeather => Id == WeatherTopic;
            public string Label => Line($"Ask.Topics.{Id}");
            public bool Fresh => !IsWeather && Keeper.HeardOf(Id) < Pieces;
        }

        private const string WeatherTopic = "Weather";

        private static bool Crab => DownedBossSystem.downedKingCrab;

        private static DeepBeastPlayer Beast => Main.LocalPlayer.GetModPlayer<DeepBeastPlayer>();

        public static readonly Topic[] Topics =
        {
            new("Who", () => true, () => 2),
            new("Village", () => true, () => 3),
            new("Grandma", () => true, () => 2),
            new("Lighthouse", () => true, () => Crab ? 2 : 1),
            new("Seal", () => Crab, () => 1),
            new("Beast", () => Beast.Meetings > 0 || Beast.TookEye, () => Beast.TookEye ? 3 : DeepBeastPlayer.EyeLoose ? 2 : 1),
            new(WeatherTopic, () => true, () => 0),
        };

        // Повтор уже рассказанного идёт по кругу; счётчик на сессию, его не сохраняем
        private static readonly Dictionary<string, int> _repeat = new();

        private static LighthouseKeeperPlayer Keeper => Main.LocalPlayer.GetModPlayer<LighthouseKeeperPlayer>();

        public static bool AnyFresh()
        {
            foreach (Topic t in Topics)
                if (t.Available && t.Fresh)
                    return true;
            return false;
        }

        public static string AskPrompt() => Line($"Ask.Prompt{Main.rand.Next(1, 3)}");

        public static string Tell(Topic topic)
        {
            if (topic.IsWeather)
            {
                NPC npc = Main.LocalPlayer.talkNPC >= 0 ? Main.npc[Main.LocalPlayer.talkNPC] : null;
                int seaSide = npc != null && npc.Center.X < Main.maxTilesX * 8f ? -1 : 1;
                return KeeperWeatherSystem.Forecast(seaSide);
            }

            LighthouseKeeperPlayer keeper = Keeper;
            if (topic.Id == "Who")
                keeper.Introduced = true;

            int pieces = Math.Max(1, topic.Pieces);
            int heard = keeper.HeardOf(topic.Id);
            int piece;
            if (heard < pieces)
            {
                piece = heard;
                keeper.Heard[topic.Id] = heard + 1;
            }
            else
            {
                _repeat.TryGetValue(topic.Id, out int r);
                piece = r % pieces;
                _repeat[topic.Id] = r + 1;
            }
            return Line($"Ask.{topic.Id}.{piece + 1}");
        }

        // Ванильное окно: первое новое, иначе погода
        private static string TellNext()
        {
            foreach (Topic t in Topics)
                if (t.Available && t.Fresh)
                    return Tell(t);
            return Tell(Topics[^1]);
        }
    }
}
