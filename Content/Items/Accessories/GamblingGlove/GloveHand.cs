using System;
using System.Collections.Generic;
using System.IO;
using Terraria;

namespace SoADev.Content.Items.Accessories
{
    // Серия выигрышей: тузы на руках и выгоревшие сектора колеса. Красные тузы дают крит, чёрные — ход и защиту;
    // цвет туза — цвет сектора, на который ставили. Пока тузы на руках, их можно сбросить во врага или рискнуть ими ещё раз
    public class GloveHand
    {
        public const int MaxAces = 4;
        public const int MaxStake = 2;
        private const int MaxBurnt = 6;     // дальше самый старый сектор загорается снова

        // Масти — строки листа карт
        private const byte Spade = 0, Heart = 1, Diamond = 2, Club = 3;

        private static readonly int[] AcesByDistance = { 3, 2, 1, 1 };
        private static readonly float[] Strength = { 0f, 0.25f, 0.4f, 0.6f, 1f };

        private readonly List<byte> _aces = new();
        private readonly List<byte> _burnt = new();

        public int Count => _aces.Count;
        public int Suit(int index) => _aces[index];
        public int Red { get; private set; }
        public int Black => Count - Red;
        public int BurntMask { get; private set; }

        // 0..1 — сила красных и всей руки
        public float RedLuck => Strength[Red];
        public float Luck => Strength[Count];

        public static bool IsRedSector(int sector) => sector % 2 == 0;
        public static bool IsRedSuit(int suit) => suit is Heart or Diamond;
        public bool IsBurnt(int sector) => (BurntMask >> sector & 1) != 0;

        // Сколько тузов даёт лунка на таком расстоянии от ставки
        public static int Worth(int distance, int stake)
            => distance is >= 0 and <= 3 ? Math.Min(AcesByDistance[distance] + stake, MaxAces) : 0;

        // Выгоревшая лунка закрыта: шарик отскакивает от неё к соседям. bounce — от какой лунки его отбросило, считая от выпавшей
        public int Roll(out int bounce)
        {
            int result = Main.rand.Next(GloveRoulette.Sectors);
            int side = Main.rand.NextBool() ? 1 : -1;
            bounce = 0;
            while (IsBurnt(result))
            {
                result = (result + side + GloveRoulette.Sectors) % GloveRoulette.Sectors;
                bounce -= side;
            }
            return result;
        }

        public int RandomOpenSector()
        {
            int sector = Main.rand.Next(GloveRoulette.Sectors);
            while (IsBurnt(sector))
                sector = (sector + 1) % GloveRoulette.Sectors;
            return sector;
        }

        public void Win(int bet, int result, int stake)
        {
            int won = Worth(GloveRoulette.CircularDistance(bet, result), stake);
            for (int i = 0; i < won; i++)
            {
                bool odd = _aces.Count % 2 == 1;
                _aces.Add(IsRedSector(bet) ? (odd ? Diamond : Heart) : (odd ? Club : Spade));
                if (_aces.Count > MaxAces)
                    _aces.RemoveAt(0);
            }
            _burnt.Remove((byte)result);
            _burnt.Add((byte)result);
            if (_burnt.Count > MaxBurnt)
                _burnt.RemoveAt(0);
            Recount();
        }

        public void Clear()
        {
            _aces.Clear();
            _burnt.Clear();
            Recount();
        }

        private void Recount()
        {
            Red = BurntMask = 0;
            foreach (byte suit in _aces)
                Red += IsRedSuit(suit) ? 1 : 0;
            foreach (byte sector in _burnt)
                BurntMask |= 1 << sector;
        }

        public void Write(BinaryWriter writer)
        {
            writer.Write((byte)_aces.Count);
            _aces.ForEach(writer.Write);
            writer.Write((byte)_burnt.Count);
            _burnt.ForEach(writer.Write);
        }

        // Читает пакет до конца, даже если в нём мусор
        public void Read(BinaryReader reader)
        {
            ReadList(reader, _aces, MaxAces, Club);
            ReadList(reader, _burnt, MaxBurnt, GloveRoulette.Sectors - 1);
            Recount();
        }

        private static void ReadList(BinaryReader reader, List<byte> list, int max, int highest)
        {
            list.Clear();
            int count = reader.ReadByte();
            for (int i = 0; i < count; i++)
            {
                byte value = reader.ReadByte();
                if (list.Count < max && value <= highest)
                    list.Add(value);
            }
        }
    }
}
