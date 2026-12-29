using System;
using System.Collections.Generic;
using Terraria;
using SoADev.Common.Players;
using SoADev.Common.Systems;
using SoADev.Common.Systems.Verses;

namespace SoADev.Content.NPCs.Town
{
    // «Спросить»: игрок сам выбирает, о чём спросить. Каждая тема — несколько кусков, она
    // рассказывает по одному за раз, по порядку; всё рассказала — дальше повторяет по кругу.
    // Сколько кусков игрок уже слышал, хранит LighthouseKeeperPlayer. Тема, где есть новое,
    // подсвечена в окне (KeeperDialogue).
    //
    // Кусков в теме столько, сколько строк Ask.<тема>.1, 2, 3… подряд в Localization: дописал
    // строку — она сама встанет в очередь. Условие открывает кусок не сразу (маяк — после краба).
    //
    // «Кто ты?» — знакомство: до него над ней и в окне вместо звания «???» (ModifyTypeName).
    // «Прогноз погоды» собирает KeeperWeatherSystem.
    //
    // В ванильном окне (геймпад или выключенная настройка) выбора нет: кнопка рассказывает
    // следующий новый кусок из первой темы, где он есть, а когда нового нет — погоду
    public partial class LighthouseKeeper
    {
        public sealed class Topic
        {
            public readonly string Id;
            private readonly Func<bool> _available;
            private readonly Func<int, bool> _open;   // открыт ли кусок с этим номером, считая с 1

            public Topic(string id, Func<bool> available = null, Func<int, bool> open = null)
            {
                Id = id;
                _available = available;
                _open = open;
            }

            public bool Available => _available == null || _available();
            public bool IsWeather => Id == WeatherTopic;
            public string Label => Line($"Ask.Topics.{Id}");
            public int Heard => Math.Min(Keeper.HeardOf(Id), Pieces);
            public bool Fresh => Keeper.HeardOf(Id) < Pieces;

            public int Pieces
            {
                get
                {
                    int n = 0;
                    while (!IsWeather && Has($"Ask.{Id}.{n + 1}") && (_open == null || _open(n + 1)))
                        n++;
                    return n;
                }
            }
        }

        private const string WeatherTopic = "Weather";

        private static bool Crab => DownedBossSystem.downedKingCrab;

        private static DeepBeastPlayer Beast => Main.LocalPlayer.GetModPlayer<DeepBeastPlayer>();

        public static readonly Topic[] Topics =
        {
            new("Who"),
            new("Village"),
            new("Grandma"),
            new("Lighthouse", open: piece => piece < 2 || Crab),
            new("Seal", () => Crab),
            // Куплеты Чёрного леса: слышны из-под снятой печати I
            new("Song", () => VerseSystem.Placed && TideSealSystem.IsOpened(TideGate.Step),
                piece => piece < 4 || piece == 4 && VerseSystem.AllAwake || VerseSystem.Sung),
            new("Beast", () => Beast.Meetings > 0 || Beast.TookEye,
                piece => piece < 2 || Beast.TookEye || piece == 2 && DeepBeastPlayer.EyeLoose),
            new(WeatherTopic),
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

        public static string AskPrompt() => AnyOf("Ask.Prompt");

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
