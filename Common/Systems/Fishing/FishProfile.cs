using System;
using Terraria.DataStructures;

namespace SoADev.Common.Systems.Fishing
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

    // Характер рыбы в схватке. Зависит от редкости и от ступени мира (FishingStage): у каждой
    // редкости два набора чисел — в начале игры и после Лунного лорда, между ними ступень.
    // Мелочь вытаскивается секунды за четыре, легендарная рыба — почти за полминуты.
    // Stamina — силы рыбы: точный рывок удочкой отнимает две, запоздалый — одну. Кончились —
    // рыба TiredSeconds лежит без сил, и её подматывают. ReelSeconds — за сколько её
    // вытащила бы подмотка без остановок.
    // PullTicks — сколько рыба тянет, прежде чем уйти с леской, SharpTicks — в начале рывка
    // ответ считается точным, TurnTicks — передышка между рывками. RunLoss и MissHeat — сколько
    // лески и жара стоит пропущенный рывок.
    // DiveChance — шанс нырнуть вглубь вместо рывка вбок, FeintChance — сначала дёрнуться
    // в ложную сторону, RepeatChance — рвануть дважды подряд в одну сторону.
    // LeapTicks — сколько рыба висит в последнем прыжке, Leaps — сколько прыжков надо поймать.
    // RunDistance — как далеко рыба уводит поплавок.
    // SchoolRolls и SchoolChance — сколько раз и с каким шансом за чистую схватку
    // приходит ещё одна такая же рыба (мелочь ходит косяками), ByCatchChance — шанс
    // вытащить вместе с рыбой что-то ещё из того же водоёма
    public readonly record struct FishProfile(
        int Stamina,
        float TiredSeconds,
        float ReelSeconds,
        int PullTicks,
        int SharpTicks,
        int TurnTicks,
        float RunLoss,
        float MissHeat,
        float DiveChance,
        float FeintChance,
        float RepeatChance,
        int LeapTicks,
        int Leaps,
        float RunDistance,
        int SchoolRolls,
        float SchoolChance,
        float ByCatchChance)
    {
        // Новые приёмы приходят со ступенями: нырок — после первой печати, финты и двойные
        // рывки — в хардмоде, второй прыжок у крупной рыбы — после Лунного лорда
        private const int DiveFromStage = FishingStage.FirstSeal;
        private const int FeintFromStage = FishingStage.Hardmode;
        private const int SecondLeapFromStage = FishingStage.MoonLord;

        public static FishProfile For(FishTier tier, int stage)
        {
            stage = Math.Clamp(stage, FishingStage.Start, FishingStage.Max);
            (FishProfile early, FishProfile late) = Range(tier);
            FishProfile fish = Lerp(early, late, stage / (float)FishingStage.Max);

            if (stage < DiveFromStage)
                fish = fish with { DiveChance = 0f };
            if (stage < FeintFromStage)
                fish = fish with { FeintChance = 0f, RepeatChance = 0f };
            if (stage >= SecondLeapFromStage && tier >= FishTier.VeryRare)
                fish = fish with { Leaps = 2 };
            return fish;
        }

        private static (FishProfile Early, FishProfile Late) Range(FishTier tier) => tier switch
        {
            FishTier.Uncommon => (
                new(Stamina: 4, TiredSeconds: 2.2f, ReelSeconds: 3.6f, PullTicks: 72, SharpTicks: 26, TurnTicks: 20,
                    RunLoss: 0.07f, MissHeat: 0.12f, DiveChance: 0.15f, FeintChance: 0.08f, RepeatChance: 0.05f,
                    LeapTicks: 52, Leaps: 1, RunDistance: 40f, SchoolRolls: 1, SchoolChance: 0.45f, ByCatchChance: 0.2f),
                new(Stamina: 6, TiredSeconds: 1.9f, ReelSeconds: 4.4f, PullTicks: 52, SharpTicks: 20, TurnTicks: 15,
                    RunLoss: 0.1f, MissHeat: 0.18f, DiveChance: 0.22f, FeintChance: 0.18f, RepeatChance: 0.15f,
                    LeapTicks: 44, Leaps: 1, RunDistance: 54f, SchoolRolls: 1, SchoolChance: 0.45f, ByCatchChance: 0.2f)),
            FishTier.Rare => (
                new(Stamina: 5, TiredSeconds: 2f, ReelSeconds: 5f, PullTicks: 66, SharpTicks: 24, TurnTicks: 18,
                    RunLoss: 0.09f, MissHeat: 0.15f, DiveChance: 0.2f, FeintChance: 0.12f, RepeatChance: 0.1f,
                    LeapTicks: 48, Leaps: 1, RunDistance: 50f, SchoolRolls: 1, SchoolChance: 0.25f, ByCatchChance: 0.25f),
                new(Stamina: 7, TiredSeconds: 1.8f, ReelSeconds: 6f, PullTicks: 47, SharpTicks: 18, TurnTicks: 14,
                    RunLoss: 0.12f, MissHeat: 0.22f, DiveChance: 0.25f, FeintChance: 0.25f, RepeatChance: 0.2f,
                    LeapTicks: 40, Leaps: 1, RunDistance: 64f, SchoolRolls: 1, SchoolChance: 0.25f, ByCatchChance: 0.25f)),
            FishTier.VeryRare => (
                new(Stamina: 6, TiredSeconds: 1.9f, ReelSeconds: 6.4f, PullTicks: 60, SharpTicks: 22, TurnTicks: 16,
                    RunLoss: 0.11f, MissHeat: 0.18f, DiveChance: 0.22f, FeintChance: 0.18f, RepeatChance: 0.12f,
                    LeapTicks: 44, Leaps: 1, RunDistance: 58f, SchoolRolls: 0, SchoolChance: 0f, ByCatchChance: 0.3f),
                new(Stamina: 8, TiredSeconds: 1.7f, ReelSeconds: 7.4f, PullTicks: 43, SharpTicks: 17, TurnTicks: 12,
                    RunLoss: 0.14f, MissHeat: 0.26f, DiveChance: 0.28f, FeintChance: 0.32f, RepeatChance: 0.22f,
                    LeapTicks: 37, Leaps: 1, RunDistance: 72f, SchoolRolls: 0, SchoolChance: 0f, ByCatchChance: 0.3f)),
            FishTier.Legendary => (
                new(Stamina: 7, TiredSeconds: 1.8f, ReelSeconds: 7.8f, PullTicks: 54, SharpTicks: 21, TurnTicks: 14,
                    RunLoss: 0.13f, MissHeat: 0.22f, DiveChance: 0.25f, FeintChance: 0.25f, RepeatChance: 0.15f,
                    LeapTicks: 40, Leaps: 1, RunDistance: 66f, SchoolRolls: 0, SchoolChance: 0f, ByCatchChance: 0.4f),
                new(Stamina: 9, TiredSeconds: 1.6f, ReelSeconds: 9f, PullTicks: 39, SharpTicks: 15, TurnTicks: 11,
                    RunLoss: 0.16f, MissHeat: 0.3f, DiveChance: 0.3f, FeintChance: 0.4f, RepeatChance: 0.25f,
                    LeapTicks: 34, Leaps: 1, RunDistance: 80f, SchoolRolls: 0, SchoolChance: 0f, ByCatchChance: 0.4f)),
            _ => (
                new(Stamina: 3, TiredSeconds: 2.6f, ReelSeconds: 2.8f, PullTicks: 80, SharpTicks: 28, TurnTicks: 22,
                    RunLoss: 0.06f, MissHeat: 0.1f, DiveChance: 0.1f, FeintChance: 0f, RepeatChance: 0f,
                    LeapTicks: 56, Leaps: 1, RunDistance: 30f, SchoolRolls: 2, SchoolChance: 0.6f, ByCatchChance: 0.15f),
                new(Stamina: 4, TiredSeconds: 2.3f, ReelSeconds: 3.2f, PullTicks: 58, SharpTicks: 22, TurnTicks: 17,
                    RunLoss: 0.08f, MissHeat: 0.15f, DiveChance: 0.15f, FeintChance: 0.1f, RepeatChance: 0.1f,
                    LeapTicks: 48, Leaps: 1, RunDistance: 42f, SchoolRolls: 2, SchoolChance: 0.6f, ByCatchChance: 0.15f)),
        };

        private static FishProfile Lerp(in FishProfile a, in FishProfile b, float t)
        {
            float L(float x, float y) => x + (y - x) * t;
            int I(int x, int y) => (int)MathF.Round(L(x, y));
            return new FishProfile(
                I(a.Stamina, b.Stamina),
                L(a.TiredSeconds, b.TiredSeconds),
                L(a.ReelSeconds, b.ReelSeconds),
                I(a.PullTicks, b.PullTicks),
                I(a.SharpTicks, b.SharpTicks),
                I(a.TurnTicks, b.TurnTicks),
                L(a.RunLoss, b.RunLoss),
                L(a.MissHeat, b.MissHeat),
                L(a.DiveChance, b.DiveChance),
                L(a.FeintChance, b.FeintChance),
                L(a.RepeatChance, b.RepeatChance),
                I(a.LeapTicks, b.LeapTicks),
                a.Leaps,
                L(a.RunDistance, b.RunDistance),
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
