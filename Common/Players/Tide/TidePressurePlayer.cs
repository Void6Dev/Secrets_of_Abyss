using System;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using SoADev.Common.Systems;
using SoADev.Common.Systems.BlackForest;
using SoADev.Content.Buffs;
using SoADev.Content.Biomes;

namespace SoADev.Common.Players
{
    // Давление глубины. Начинается под первой печатью: выше неё — и галеон с алтарём, и арена Короля-краба.
    //
    // Ниже печати без полного костюма ныряльщика (DivingSuitPlayer) делать нечего, в воде или вне её: тело
    // раздувает (Strain), и через пару секунд оно взрывается (PressureBurstPlayer). Чем глубже, тем скорее. Успел
    // подняться — отпускает. Не давит только под водолазными колоколами Чёрного леса, а сапоги Кунки
    // принимают давление на себя, но ненадолго.
    //
    // Вторая половина глубины — воздух: обычный там не годится (PlayerAir), а запас уходит тем быстрее, чем
    // глубже. Давление ускоряет ванильный отсчёт дыхания; этот расход гасят жемчужины глубины, но четверть
    // остаётся всегда.
    // Кончился воздух — жизнь утекает целиком за SuffocateTicks, сколько бы её ни было.
    //
    // Это не запрет входа: проход держит сама печать, по убитому боссу.
    public class TidePressurePlayer : ModPlayer
    {
        public const int MaxPearls = 4;
        private const float PearlRelief = 0.75f;        // сколько уровня снимает одна жемчужина
        private const float MinPressureShare = 0.25f;   // эта доля давления остаётся всегда

        private const float BurstTicks = 150f;          // столько тело держится у самой печати; глубже — во столько раз меньше
        private const float ReliefTicks = 90f;          // за столько отпускает
        private const int SuffocateTicks = 5 * 60;      // без воздуха полная жизнь уходит за это время
        private const float HeadHalfPx = 8f;
        private const int DrownedReason = 1;            // ванильные строки об утонувших

        // Съеденные жемчужины глубины. Сохраняются и синхронизируются
        public int Pearls;

        // Святилища, из которых игрок уже взял жемчужину: ступень N — бит (N-1).
        // Нужно только самому игроку, по сети не ходит
        private int _shrinesTaken;
        private float _breathDebt;
        private float _lifeDebt;
        private float _rawPressure;

        // Давление самого места, как есть: его вбирает жемчужина (PearlPressurePlayer)
        public float Raw => _rawPressure;

        // Давление в точке игрока после жемчужин. 0 — не давит
        public float Pressure { get; private set; }

        // Тело без защиты: игрок на глубине, без костюма и не под колоколом
        public bool Exposed { get; private set; }

        // Насколько тело уже раздуло: 0 — цело, 1 — взрыв
        public float Strain { get; private set; }

        // Воздух кончился, жизнь утекает
        public bool Suffocating { get; private set; }

        // Во сколько раз быстрее обычного уходит воздух
        public float AirHaste => 1f + Pressure;

        public bool HasTakenShrine(int step) => (_shrinesTaken & (1 << (step - 1))) != 0;

        public void MarkShrineTaken(int step) => _shrinesTaken |= 1 << (step - 1);

        public override void PostUpdateEquips()
        {
            _rawPressure = RawPressure();
            Pressure = EffectivePressure(_rawPressure);
            // В мирах до таблицы стенки чаши след известен только прямоугольником, и в него попадают
            // сухие пещеры джунглей — там тело рвало бы зря
            Exposed = Pressure > 0f && NobodysShoreWorldData.HasExactFootprint && !Player.creativeGodMode
                && !Player.GetModPlayer<DivingSuitPlayer>().Worn && !Player.GetModPlayer<CrabTransitPlayer>().Held
                && !BlackForestSystem.InBell(HeadCenter);
            if (Pressure > 0f)
                Player.AddBuff(ModContent.BuffType<CrushingPressureDebuff>(), 2);
            else
                _breathDebt = 0f;
        }

        public override void UpdateBadLifeRegen()
        {
            if (!Suffocating)
                return;
            Player.lifeRegen = Math.Min(Player.lifeRegen, 0);
            Player.lifeRegenTime = 0f;
        }

        public override void PostUpdate()
        {
            UpdateStrain();
            // Воздух — забота владельца персонажа: на чужом клиенте отсчёт задвоился бы
            if (Player.whoAmI != Main.myPlayer)
                return;
            Suffocating = Pressure > 0f && Player.breath <= 0 && !Player.creativeGodMode;
            if (Suffocating)
                Suffocate();
            else if (Pressure > 0f)
                DrainBreath();
        }

        public override void UpdateDead()
        {
            Pressure = Strain = _rawPressure = 0f;
            Exposed = Suffocating = false;
            _breathDebt = _lifeDebt = 0f;
        }

        // Считают все клиенты — видно, как раздувает чужое тело и как держат сапоги, — а убивает себя
        // только владелец персонажа
        private void UpdateStrain()
        {
            if (!Exposed || Player.GetModPlayer<KunkasBootsPlayer>().TakePressure())
            {
                Strain = Math.Max(0f, Strain - 1f / ReliefTicks);
                return;
            }

            Strain = Math.Min(1f, Strain + _rawPressure / BurstTicks);
            if (Strain >= 1f && Player.whoAmI == Main.myPlayer)
                PressureBurstPlayer.Burst(Player);
        }

        // Ванильное утопление отнимает по две жизни, и с полутысячей под водой можно было гулять ещё полминуты.
        // Своё идёт долей полной жизни, а отсчёт ванильного стоит на нуле
        private void Suffocate()
        {
            Player.breathCD = 0;
            _lifeDebt += Player.statLifeMax2 / (float)SuffocateTicks;
            int lost = (int)_lifeDebt;
            _lifeDebt -= lost;
            Player.statLife -= lost;
            if (Player.statLife > 0)
                return;
            Player.statLife = 0;
            Player.KillMe(PlayerDeathReason.ByOther(DrownedReason), 10.0, 0);
        }

        public Vector2 HeadCenter => Player.gravDir > 0f ? Player.Top + new Vector2(0f, HeadHalfPx) : Player.Bottom - new Vector2(0f, HeadHalfPx);

        // Ванильный отсчёт дыхания растёт на 1 за тик, пока голова под водой; добавляем остальное
        private void DrainBreath()
        {
            if (Player.breathCD <= 0)
                return;

            _breathDebt += AirHaste - 1f;
            while (_breathDebt >= 1f)
            {
                Player.breathCD++;
                _breathDebt -= 1f;
            }
        }

        private float EffectivePressure(float raw)
        {
            if (raw <= 0f)
                return 0f;
            return Math.Max(raw - PearlRelief * Pearls, raw * MinPressureShare);
        }

        // Число печатей над игроком плюс то, насколько глубоко он в зоне под последней из них
        private float RawPressure() => RawPressureAt((int)(Player.Center.X / 16f), (int)(Player.Center.Y / 16f));

        public static float RawPressureAt(int tileX, int tileY)
        {
            // Вне биома не давит: та же глубина на другом конце мира — обычная пещера.
            // Проверка по следу, а не по прямоугольнику зоны: в прямоугольник
            // попадают пещеры джунглей за стенкой чаши, и давило бы в них
            if (!NobodysShoreWorldData.InsideFootprint(tileX, tileY))
                return 0f;

            int sealsAbove = TideSealSystem.SealsAbove(tileY);
            if (sealsAbove == 0)
                return 0f;

            // Под печатью N лежит зона N+1, её глубина в DepthLevelAt — от N до N+1
            float depth = NobodysShoreWorldData.DepthLevelAt(tileX, tileY);
            return sealsAbove + Math.Clamp(depth - sealsAbove, 0f, 1f);
        }

        #region Сохранение и сеть

        public override void SaveData(TagCompound tag)
        {
            tag["depthPearls"] = Pearls;
            tag["pearlShrinesTaken"] = _shrinesTaken;
        }

        public override void LoadData(TagCompound tag)
        {
            Pearls = Math.Clamp(tag.GetInt("depthPearls"), 0, MaxPearls);
            _shrinesTaken = tag.GetInt("pearlShrinesTaken");
        }

        public override void CopyClientState(ModPlayer targetCopy)
            => ((TidePressurePlayer)targetCopy).Pearls = Pearls;

        public override void SendClientChanges(ModPlayer clientPlayer)
        {
            if (((TidePressurePlayer)clientPlayer).Pearls != Pearls)
                SendPearls(-1, Main.myPlayer);
        }

        public override void SyncPlayer(int toWho, int fromWho, bool newPlayer) => SendPearls(toWho, fromWho);

        private void SendPearls(int toWho, int fromWho)
        {
            ModPacket packet = Mod.GetPacket();
            packet.Write((byte)SoAPacketType.DepthPearls);
            packet.Write((byte)Player.whoAmI);
            packet.Write((byte)Pearls);
            packet.Send(toWho, fromWho);
        }

        public static void ReceivePearls(BinaryReader reader, int sender)
        {
            int playerIndex = reader.ReadByte();
            int pearls = reader.ReadByte();

            // Сервер не верит клиенту на слово, чьё это состояние
            if (Main.netMode == NetmodeID.Server)
                playerIndex = sender;

            // Клиент ещё входит: игрок не подготовлен, состояние придёт повторно
            if (!Main.player[playerIndex].TryGetModPlayer(out TidePressurePlayer pressure))
                return;
            pressure.Pearls = Math.Clamp(pearls, 0, MaxPearls);
            if (Main.netMode == NetmodeID.Server)
                pressure.SendPearls(-1, playerIndex);
        }

        #endregion
    }
}
