using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;
using SoA.Common.Systems.Fishing;

namespace SoA.Common.Players
{
    // Запоминает редкость последнего броска рыбалки. Сам поплавок в CatchFish не виден,
    // поэтому FishingFight забирает значение сразу после FishingCheck своего поплавка.
    // Здесь же живёт изгиб удочки: поплавок в схватке каждый тик сообщает нагрузку и жар
    // лески, перестал сообщать — удочка плавно распрямляется (FishingRodPose)
    public class FishingFightPlayer : ModPlayer
    {
        public const float MaxBend = 0.55f;
        private const float BendResponse = 0.18f;
        private const float RestBend = 0.005f;

        public FishTier RolledTier;

        public float RodBend { get; private set; }
        public float LineHeat { get; private set; }

        private float _loadTarget;
        private float _heatTarget;

        public void StrainRod(float load, float heat)
        {
            _loadTarget = MathF.Max(_loadTarget, load);
            _heatTarget = MathF.Max(_heatTarget, heat);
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

        public override void CatchFish(FishingAttempt attempt, ref int itemDrop, ref int npcSpawn,
            ref AdvancedPopupRequest sonar, ref Vector2 sonarPosition)
            => RolledTier = FishProfile.TierOf(attempt);
    }
}
