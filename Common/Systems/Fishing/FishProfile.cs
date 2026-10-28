using Terraria.DataStructures;

namespace SoA.Common.Systems.Fishing
{
    // Насколько редким вышел улов. Берётся из бросков самой рыбалки, а не из редкости
    // предмета: так модовые и ванильные рыбы дерутся по одной шкале
    public enum FishTier : byte
    {
        None,
        Common,
        Uncommon,
        Rare,
        VeryRare,
        Legendary,
    }

    // Характер рыбы в схватке.
    // ReelSeconds — за сколько рыбу вытащит идеальная тяга на полную силу; живая игра
    // с манёврами рыбы растягивает это до 15-20 секунд. Редкая рыба манёврами отнимает
    // больше времени, поэтому сама по себе идёт быстрее — по часам схватки выходят
    // примерно одинаковыми, а различаются трудностью.
    // MatchDegrees — в каком угле от стрелки тяга засчитывается полностью (у редкой рыбы уже).
    // CalmSeconds — сколько рыба спокойно держит курс между манёврами, WarnTicks — сколько
    // манёвр предупреждает о себе. Манёвры: поворот (стрелка плывёт со скоростью
    // TurnSpeed градусов в секунду; FarTurnChance — шанс развернуться на другую сторону,
    // FeintChance — шанс сначала дёрнуться в ложную сторону), рывок (DashWeight — доля
    // среди манёвров, DashSeconds, DashHeat — нагрев лески за тик рывка при полной тяге)
    // и бросок к берегу (SlackWeight, SlackSeconds — леску надо отпустить, иначе крючок
    // вырвется). JerkHeat — толчок без предупреждения. Нагрев делится на прочность лески.
    // RunDistance — насколько далеко рыба уводит поплавок.
    // SchoolRolls и SchoolChance — сколько раз и с каким шансом за чистую схватку
    // приходит ещё одна такая же рыба (мелочь ходит косяками), ByCatchChance — шанс
    // вытащить вместе с рыбой что-то ещё из того же водоёма
    public readonly record struct FishProfile(
        float ReelSeconds,
        float MatchDegrees,
        float CalmSeconds,
        int WarnTicks,
        float TurnSpeed,
        float FarTurnChance,
        float FeintChance,
        float DashWeight,
        float DashSeconds,
        float DashHeat,
        float SlackWeight,
        float SlackSeconds,
        float JerkHeat,
        float RunDistance,
        int SchoolRolls,
        float SchoolChance,
        float ByCatchChance)
    {
        public static FishProfile For(FishTier tier) => tier switch
        {
            FishTier.Uncommon => new(ReelSeconds: 14.5f, MatchDegrees: 25f, CalmSeconds: 1.4f, WarnTicks: 27,
                TurnSpeed: 110f, FarTurnChance: 0.35f, FeintChance: 0.1f,
                DashWeight: 0.3f, DashSeconds: 0.65f, DashHeat: 0.0058f, SlackWeight: 0.18f, SlackSeconds: 0.75f,
                JerkHeat: 0.06f, RunDistance: 32f, SchoolRolls: 1, SchoolChance: 0.45f, ByCatchChance: 0.2f),
            FishTier.Rare => new(ReelSeconds: 14f, MatchDegrees: 22f, CalmSeconds: 1.25f, WarnTicks: 24,
                TurnSpeed: 135f, FarTurnChance: 0.45f, FeintChance: 0.2f,
                DashWeight: 0.3f, DashSeconds: 0.7f, DashHeat: 0.007f, SlackWeight: 0.2f, SlackSeconds: 0.7f,
                JerkHeat: 0.07f, RunDistance: 40f, SchoolRolls: 1, SchoolChance: 0.25f, ByCatchChance: 0.25f),
            FishTier.VeryRare => new(ReelSeconds: 13.5f, MatchDegrees: 19f, CalmSeconds: 1.1f, WarnTicks: 21,
                TurnSpeed: 160f, FarTurnChance: 0.55f, FeintChance: 0.3f,
                DashWeight: 0.32f, DashSeconds: 0.8f, DashHeat: 0.0082f, SlackWeight: 0.22f, SlackSeconds: 0.65f,
                JerkHeat: 0.08f, RunDistance: 48f, SchoolRolls: 0, SchoolChance: 0f, ByCatchChance: 0.3f),
            FishTier.Legendary => new(ReelSeconds: 13f, MatchDegrees: 16f, CalmSeconds: 1f, WarnTicks: 18,
                TurnSpeed: 190f, FarTurnChance: 0.65f, FeintChance: 0.4f,
                DashWeight: 0.35f, DashSeconds: 0.9f, DashHeat: 0.0095f, SlackWeight: 0.25f, SlackSeconds: 0.6f,
                JerkHeat: 0.09f, RunDistance: 56f, SchoolRolls: 0, SchoolChance: 0f, ByCatchChance: 0.4f),
            _ => new(ReelSeconds: 15f, MatchDegrees: 28f, CalmSeconds: 1.6f, WarnTicks: 30,
                TurnSpeed: 90f, FarTurnChance: 0.25f, FeintChance: 0f,
                DashWeight: 0.25f, DashSeconds: 0.6f, DashHeat: 0.0045f, SlackWeight: 0.15f, SlackSeconds: 0.8f,
                JerkHeat: 0.05f, RunDistance: 24f, SchoolRolls: 2, SchoolChance: 0.6f, ByCatchChance: 0.15f),
        };

        // Ящики не дерутся: это груз, а не рыба
        public static FishTier TierOf(in FishingAttempt attempt)
        {
            if (attempt.crate)
                return FishTier.None;
            if (attempt.legendary)
                return FishTier.Legendary;
            if (attempt.veryrare)
                return FishTier.VeryRare;
            if (attempt.rare)
                return FishTier.Rare;
            if (attempt.uncommon)
                return FishTier.Uncommon;
            return attempt.common ? FishTier.Common : FishTier.None;
        }
    }
}
