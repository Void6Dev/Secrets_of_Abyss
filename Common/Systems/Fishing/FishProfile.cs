using System;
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

    // Характер рыбы в схватке. Зависит от редкости и от ступени мира (FishingStage):
    // у каждой редкости два набора чисел — в начале игры и после Лунного лорда, между ними
    // ступень. Мелочь вытаскивается за несколько секунд, легендарная рыба — за полминуты.
    // ReelSeconds — за сколько рыбу вытащит идеальная тяга на полную силу; манёвры
    // рыбы растягивают это примерно в полтора раза.
    // MatchDegrees — в каком угле от стрелки тяга засчитывается полностью.
    // CalmSeconds — сколько рыба спокойно держит курс между манёврами, WarnTicks — сколько
    // манёвр предупреждает о себе. Манёвры: поворот (стрелка плывёт со скоростью
    // TurnSpeed градусов в секунду; FarTurnChance — шанс развернуться на другую сторону,
    // FeintChance — шанс сначала дёрнуться в ложную сторону, ChainTurnChance — шанс сразу
    // за поворотом повернуть ещё раз), рывок (DashWeight — доля среди манёвров, DashSeconds,
    // DashHeat — нагрев лески за тик рывка при полной тяге), бросок к берегу (SlackWeight,
    // SlackSeconds — леску надо отпустить, иначе крючок вырвется) и метания (ThrashWeight,
    // ThrashSeconds — стрелка часто и резко мечется). JerkHeat — толчок без предупреждения.
    // Нагрев делится на прочность лески. RunDistance — насколько далеко рыба уводит поплавок.
    // FinalRuns — сколько раз рыба у самого берега разворачивается в последнем рывке.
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
        float ChainTurnChance,
        float DashWeight,
        float DashSeconds,
        float DashHeat,
        float SlackWeight,
        float SlackSeconds,
        float ThrashWeight,
        float ThrashSeconds,
        float JerkHeat,
        float RunDistance,
        int FinalRuns,
        int SchoolRolls,
        float SchoolChance,
        float ByCatchChance)
    {
        // Новые манёвры приходят со ступенями: к берегу — после первой печати, финты и двойные
        // повороты — в хардмоде, метания — после Плантеры, второй последний рывок у крупной
        // рыбы — после Лунного лорда
        private const int SlackFromStage = FishingStage.FirstSeal;
        private const int FeintFromStage = FishingStage.Hardmode;
        private const int ThrashFromStage = FishingStage.Plantera;
        private const int SecondFinalRunFromStage = FishingStage.MoonLord;

        public static FishProfile For(FishTier tier, int stage)
        {
            stage = Math.Clamp(stage, FishingStage.Start, FishingStage.Max);
            (FishProfile early, FishProfile late) = Range(tier);
            FishProfile fish = Lerp(early, late, stage / (float)FishingStage.Max);

            if (stage < SlackFromStage)
                fish = fish with { SlackWeight = 0f };
            if (stage < FeintFromStage)
                fish = fish with { FeintChance = 0f, ChainTurnChance = 0f };
            if (stage < ThrashFromStage)
                fish = fish with { ThrashWeight = 0f };
            if (stage >= SecondFinalRunFromStage && tier >= FishTier.VeryRare)
                fish = fish with { FinalRuns = 2 };
            return fish;
        }

        private static (FishProfile Early, FishProfile Late) Range(FishTier tier) => tier switch
        {
            FishTier.Uncommon => (
                new(ReelSeconds: 6f, MatchDegrees: 28f, CalmSeconds: 1.8f, WarnTicks: 33,
                    TurnSpeed: 90f, FarTurnChance: 0.25f, FeintChance: 0.05f, ChainTurnChance: 0f,
                    DashWeight: 0.28f, DashSeconds: 0.6f, DashHeat: 0.0045f, SlackWeight: 0.15f, SlackSeconds: 0.8f,
                    ThrashWeight: 0f, ThrashSeconds: 0.9f, JerkHeat: 0.04f, RunDistance: 28f, FinalRuns: 1,
                    SchoolRolls: 1, SchoolChance: 0.45f, ByCatchChance: 0.2f),
                new(ReelSeconds: 7.5f, MatchDegrees: 21f, CalmSeconds: 1.15f, WarnTicks: 22,
                    TurnSpeed: 145f, FarTurnChance: 0.45f, FeintChance: 0.2f, ChainTurnChance: 0.15f,
                    DashWeight: 0.32f, DashSeconds: 0.75f, DashHeat: 0.0075f, SlackWeight: 0.2f, SlackSeconds: 0.7f,
                    ThrashWeight: 0.12f, ThrashSeconds: 1f, JerkHeat: 0.075f, RunDistance: 38f, FinalRuns: 1,
                    SchoolRolls: 1, SchoolChance: 0.45f, ByCatchChance: 0.2f)),
            FishTier.Rare => (
                new(ReelSeconds: 8.5f, MatchDegrees: 25f, CalmSeconds: 1.6f, WarnTicks: 30,
                    TurnSpeed: 110f, FarTurnChance: 0.35f, FeintChance: 0.1f, ChainTurnChance: 0f,
                    DashWeight: 0.3f, DashSeconds: 0.65f, DashHeat: 0.0055f, SlackWeight: 0.18f, SlackSeconds: 0.75f,
                    ThrashWeight: 0f, ThrashSeconds: 1f, JerkHeat: 0.05f, RunDistance: 36f, FinalRuns: 1,
                    SchoolRolls: 1, SchoolChance: 0.25f, ByCatchChance: 0.25f),
                new(ReelSeconds: 10.5f, MatchDegrees: 19f, CalmSeconds: 1f, WarnTicks: 20,
                    TurnSpeed: 170f, FarTurnChance: 0.55f, FeintChance: 0.3f, ChainTurnChance: 0.2f,
                    DashWeight: 0.3f, DashSeconds: 0.8f, DashHeat: 0.009f, SlackWeight: 0.22f, SlackSeconds: 0.65f,
                    ThrashWeight: 0.15f, ThrashSeconds: 1.1f, JerkHeat: 0.085f, RunDistance: 46f, FinalRuns: 1,
                    SchoolRolls: 1, SchoolChance: 0.25f, ByCatchChance: 0.25f)),
            FishTier.VeryRare => (
                new(ReelSeconds: 11f, MatchDegrees: 22f, CalmSeconds: 1.4f, WarnTicks: 27,
                    TurnSpeed: 130f, FarTurnChance: 0.45f, FeintChance: 0.2f, ChainTurnChance: 0f,
                    DashWeight: 0.32f, DashSeconds: 0.75f, DashHeat: 0.0068f, SlackWeight: 0.2f, SlackSeconds: 0.7f,
                    ThrashWeight: 0f, ThrashSeconds: 1.1f, JerkHeat: 0.065f, RunDistance: 44f, FinalRuns: 1,
                    SchoolRolls: 0, SchoolChance: 0f, ByCatchChance: 0.3f),
                new(ReelSeconds: 13.5f, MatchDegrees: 16f, CalmSeconds: 0.9f, WarnTicks: 17,
                    TurnSpeed: 200f, FarTurnChance: 0.65f, FeintChance: 0.4f, ChainTurnChance: 0.25f,
                    DashWeight: 0.35f, DashSeconds: 0.9f, DashHeat: 0.0105f, SlackWeight: 0.25f, SlackSeconds: 0.6f,
                    ThrashWeight: 0.18f, ThrashSeconds: 1.2f, JerkHeat: 0.1f, RunDistance: 54f, FinalRuns: 1,
                    SchoolRolls: 0, SchoolChance: 0f, ByCatchChance: 0.3f)),
            FishTier.Legendary => (
                new(ReelSeconds: 14f, MatchDegrees: 19f, CalmSeconds: 1.25f, WarnTicks: 24,
                    TurnSpeed: 150f, FarTurnChance: 0.55f, FeintChance: 0.3f, ChainTurnChance: 0f,
                    DashWeight: 0.35f, DashSeconds: 0.85f, DashHeat: 0.008f, SlackWeight: 0.22f, SlackSeconds: 0.65f,
                    ThrashWeight: 0f, ThrashSeconds: 1.2f, JerkHeat: 0.08f, RunDistance: 52f, FinalRuns: 1,
                    SchoolRolls: 0, SchoolChance: 0f, ByCatchChance: 0.4f),
                new(ReelSeconds: 17f, MatchDegrees: 14f, CalmSeconds: 0.8f, WarnTicks: 15,
                    TurnSpeed: 230f, FarTurnChance: 0.75f, FeintChance: 0.5f, ChainTurnChance: 0.3f,
                    DashWeight: 0.38f, DashSeconds: 1f, DashHeat: 0.012f, SlackWeight: 0.28f, SlackSeconds: 0.55f,
                    ThrashWeight: 0.2f, ThrashSeconds: 1.3f, JerkHeat: 0.11f, RunDistance: 62f, FinalRuns: 1,
                    SchoolRolls: 0, SchoolChance: 0f, ByCatchChance: 0.4f)),
            _ => (
                new(ReelSeconds: 4f, MatchDegrees: 32f, CalmSeconds: 2f, WarnTicks: 36,
                    TurnSpeed: 70f, FarTurnChance: 0.15f, FeintChance: 0f, ChainTurnChance: 0f,
                    DashWeight: 0.25f, DashSeconds: 0.5f, DashHeat: 0.0035f, SlackWeight: 0.12f, SlackSeconds: 0.8f,
                    ThrashWeight: 0f, ThrashSeconds: 0.8f, JerkHeat: 0.03f, RunDistance: 20f, FinalRuns: 1,
                    SchoolRolls: 2, SchoolChance: 0.6f, ByCatchChance: 0.15f),
                new(ReelSeconds: 5f, MatchDegrees: 24f, CalmSeconds: 1.3f, WarnTicks: 24,
                    TurnSpeed: 120f, FarTurnChance: 0.35f, FeintChance: 0.1f, ChainTurnChance: 0.1f,
                    DashWeight: 0.3f, DashSeconds: 0.65f, DashHeat: 0.006f, SlackWeight: 0.15f, SlackSeconds: 0.75f,
                    ThrashWeight: 0.1f, ThrashSeconds: 0.9f, JerkHeat: 0.06f, RunDistance: 28f, FinalRuns: 1,
                    SchoolRolls: 2, SchoolChance: 0.6f, ByCatchChance: 0.15f)),
        };

        private static FishProfile Lerp(in FishProfile a, in FishProfile b, float t)
        {
            float L(float x, float y) => x + (y - x) * t;
            return new FishProfile(
                L(a.ReelSeconds, b.ReelSeconds),
                L(a.MatchDegrees, b.MatchDegrees),
                L(a.CalmSeconds, b.CalmSeconds),
                (int)MathF.Round(L(a.WarnTicks, b.WarnTicks)),
                L(a.TurnSpeed, b.TurnSpeed),
                L(a.FarTurnChance, b.FarTurnChance),
                L(a.FeintChance, b.FeintChance),
                L(a.ChainTurnChance, b.ChainTurnChance),
                L(a.DashWeight, b.DashWeight),
                L(a.DashSeconds, b.DashSeconds),
                L(a.DashHeat, b.DashHeat),
                L(a.SlackWeight, b.SlackWeight),
                L(a.SlackSeconds, b.SlackSeconds),
                L(a.ThrashWeight, b.ThrashWeight),
                L(a.ThrashSeconds, b.ThrashSeconds),
                L(a.JerkHeat, b.JerkHeat),
                L(a.RunDistance, b.RunDistance),
                a.FinalRuns,
                a.SchoolRolls,
                L(a.SchoolChance, b.SchoolChance),
                L(a.ByCatchChance, b.ByCatchChance));
        }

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
