using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using SoADev.Common.Systems.Fishing;

namespace SoADev.Common.Players
{
    // Запоминает редкость последнего броска рыбалки. Сам поплавок в CatchFish не виден,
    // поэтому FishingFight забирает значение сразу после FishingCheck своего поплавка.
    // Здесь же живёт изгиб удочки: поплавок в схватке каждый тик сообщает нагрузку и жар
    // лески, перестал сообщать — удочка плавно распрямляется (FishingRodPose).
    // GearBonus — множители снасти от аксессуаров, собираются каждый тик.
    // Серия — сколько схваток подряд выиграно чисто; сорвалась рыба или вытащена кое-как —
    // серия начинается заново. Лучшая серия хранится: за неё рыбак выдаёт бирки.
    // Catches — всего вытащено за жизнь героя, без мусора: по нему смотрительница
    // меняет наживку в лавке. Считается и с выключенными схватками
    public class FishingFightPlayer : ModPlayer
    {
        public const float MaxBend = 0.55f;
        private const float BendResponse = 0.18f;
        private const float RestBend = 0.005f;

        public FishTier RolledTier;

        // Ящик для мастерского вылова: следующий бросок FishingCheck обязан дать ящик
        public bool ForceCrate;

        public float RodBend { get; private set; }
        public float LineHeat { get; private set; }
        public FishingRodStats GearBonus = FishingRodStats.Neutral;

        public int Streak { get; private set; }
        public int BestStreak { get; private set; }
        public int Catches { get; private set; }

        // Поплавок выдаёт добавку к улову: вся схватка — один вылов
        public bool ReceivingExtras;

        // Игра стояла на паузе: путь мыши за это время — не рывок
        public bool HandLost;

        public override void UpdateAutopause() => HandLost = true;

        // Какие бирки рыбак уже выдал: биты по AnglerTags.Thresholds
        public int ClaimedTags;

        private float _loadTarget;
        private float _heatTarget;

        public void StrainRod(float load, float heat)
        {
            _loadTarget = MathF.Max(_loadTarget, load);
            _heatTarget = MathF.Max(_heatTarget, heat);
        }

        // Итог схватки для серии: clean — вытащена чисто
        public void CountFight(bool clean)
        {
            Streak = clean ? Streak + 1 : 0;
            BestStreak = Math.Max(BestStreak, Streak);
        }

        // Ваниль зовёт это у владельца поплавка на каждый вытащенный предмет
        public override void ModifyCaughtFish(Item fish)
        {
            if (!ReceivingExtras && ContentSamples.ItemsByType[fish.type].rare != ItemRarityID.Gray)
                Catches++;
        }

        public override void ResetEffects()
        {
            GearBonus = FishingRodStats.Neutral;
        }

        public override void PostUpdate()
        {
            RodBend += (_loadTarget * MaxBend - RodBend) * BendResponse;
            if (_loadTarget == 0f && RodBend < RestBend)
                RodBend = 0f;

            LineHeat = _heatTarget;
            _loadTarget = 0f;
            _heatTarget = 0f;
        }

        public override void ModifyFishingAttempt(ref FishingAttempt attempt)
        {
            if (ForceCrate)
                attempt.crate = true;
        }

        public override void CatchFish(FishingAttempt attempt, ref int itemDrop, ref int npcSpawn,
            ref AdvancedPopupRequest sonar, ref Vector2 sonarPosition)
            => RolledTier = FishProfile.TierOf(attempt);

        public override void SaveData(TagCompound tag)
        {
            if (Streak > 0)
                tag["fishingStreak"] = Streak;
            if (BestStreak > 0)
                tag["fishingBestStreak"] = BestStreak;
            if (Catches > 0)
                tag["fishingCatches"] = Catches;
            if (ClaimedTags != 0)
                tag["anglerTags"] = ClaimedTags;
        }

        public override void LoadData(TagCompound tag)
        {
            Streak = tag.GetInt("fishingStreak");
            BestStreak = Math.Max(Streak, tag.GetInt("fishingBestStreak"));
            Catches = tag.GetInt("fishingCatches");
            ClaimedTags = tag.GetInt("anglerTags");
        }
    }
}
