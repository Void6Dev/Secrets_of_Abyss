using Terraria.Graphics.Shaders;
using Terraria.ModLoader;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using ReLogic.Content;
using SoA.Common.Graphics;

namespace SoA.Common.Systems
{
    public class SoASystem : ModSystem
    {
        public override void Load()
        {
            if (Main.dedServ)
                return;

            GameShaders.Misc["SoA:BeamGlow"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/BeamDistortion", AssetRequestMode.ImmediateLoad),
                "GlowPass"
            );

            GameShaders.Misc["SoA:ImpactRing"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/BeamDistortion", AssetRequestMode.ImmediateLoad),
                "RingPass"
            );

            GameShaders.Misc["SoA:LighthouseBeam"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/LighthouseBeam", AssetRequestMode.ImmediateLoad),
                "BeamPass"
            );

            GameShaders.Misc["SoA:ShardedBeam"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/ShardedBeam", AssetRequestMode.ImmediateLoad),
                "BeamPass"
            );
            GameShaders.Misc["SoA:ShardedFlare"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/ShardedBeam", AssetRequestMode.ImmediateLoad),
                "FlarePass"
            );

             GameShaders.Misc["SoA:WaveNoise"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/WaveNoise", AssetRequestMode.ImmediateLoad),
                "WavePass"
            );

            GameShaders.Misc["SoA:FireTornado"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/FireTornado", AssetRequestMode.ImmediateLoad),
                "TornadoPass"
            );

            GameShaders.Misc["SoA:SteamGeyser"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/FireTornado", AssetRequestMode.ImmediateLoad),
                "SteamPass"
            );

            GameShaders.Misc["SoA:CrabBubble"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/CrabBubble", AssetRequestMode.ImmediateLoad),
                "BubblePass"
            );
            GameShaders.Misc["SoA:CrabWaterDome"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/CrabWaterDome", AssetRequestMode.ImmediateLoad),
                "WaterDomePass"
            );
            GameShaders.Misc["SoA:CrabPlayerBubble"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/CrabPlayerBubble", AssetRequestMode.ImmediateLoad),
                "PlayerBubblePass"
            );

            GameShaders.Misc["SoA:BubblePop"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/CrabBubble", AssetRequestMode.ImmediateLoad),
                "PopPass"
            );

            // Плита первых врат с оживающим водоворотом (TideGateView)
            GameShaders.Misc["SoA:TideGate"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/TideGate", AssetRequestMode.ImmediateLoad),
                "GatePass"
            );

            // Вращающийся рисунок печати прилива (TideSeal_tile)
            GameShaders.Misc["SoA:SealSigil"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/SealSigil", AssetRequestMode.ImmediateLoad),
                "SigilPass"
            );

            // Зона удара: общий телеграф атак босса (рамка, полосы, заливка-таймер)
            GameShaders.Misc["SoA:DangerZone"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/DangerZone", AssetRequestMode.ImmediateLoad),
                "ZonePass"
            );

            Asset<Effect> crabGeyser = Mod.Assets.Request<Effect>("Assets/Effects/CrabGeyser", AssetRequestMode.ImmediateLoad);
            GameShaders.Misc["SoA:CrabGeyser"] = new MiscShaderData(crabGeyser, "ColumnPass");
            // Лужа заряда посоха краба-мага: из неё бьёт тот же столб (CrabStaffFx.DrawPool)
            GameShaders.Misc["SoA:StaffPool"] = new MiscShaderData(crabGeyser, "PoolPass");

            // Барьер колыбельной Смотрительницы: кромка купола, соты проявляются у подошедших
            GameShaders.Misc["SoA:LullabyBarrier"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/LullabyBarrier", AssetRequestMode.ImmediateLoad),
                "BarrierPass"
            );

            // Электрическое поле: телеграф разряда медузы-тени (рваная кромка, трескучие нити)
            GameShaders.Misc["SoA:ElectricField"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/ElectricField", AssetRequestMode.ImmediateLoad),
                "FieldPass"
            );

            // Ударная волна короля: грунт вздымается шипами у фронта и оседает позади
            GameShaders.Misc["SoA:GroundRupture"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/GroundRupture", AssetRequestMode.ImmediateLoad),
                "RupturePass"
            );

            GameShaders.Misc["SoA:BurrowBurst"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/BurrowBurst", AssetRequestMode.ImmediateLoad),
                "BurstPass"
            );

            // Собственные эффекты боя с Королём-крабом — заменили универсальные
            // BeamGlow/ImpactRing из BeamDistortion.fx
            GameShaders.Misc["SoA:CrabAura"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/CrabRegalia", AssetRequestMode.ImmediateLoad),
                "AuraPass"
            );

            // Рассыпание короля в сцене смерти: раскалённая кромка (King_crab.DeathFx.cs)
            GameShaders.Misc["SoA:CrabDissolve"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/CrabRegalia", AssetRequestMode.ImmediateLoad),
                "DissolvePass"
            );

            GameShaders.Misc["SoA:CrabRing"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/CrabRegalia", AssetRequestMode.ImmediateLoad),
                "RingPass"
            );

            // Гейзер Королевского трезубца: струя и пенный венец у точки удара
            GameShaders.Misc["SoA:TideGeyser"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/TideGeyser", AssetRequestMode.ImmediateLoad),
                "GeyserPass"
            );

            // Гейзер: струю рисует спрайт с наложенным ColumnPass, всё остальное —
            // отдельные процедурные слои вокруг неё (порядок см. TideGeyserFx.Draw)
            Asset<Effect> geyser = Mod.Assets.Request<Effect>("Assets/Effects/TideGeyser",
                AssetRequestMode.ImmediateLoad);
            GameShaders.Misc["SoA:TideColumn"] = new MiscShaderData(geyser, "ColumnPass");
            GameShaders.Misc["SoA:TideSplash"] = new MiscShaderData(geyser, "SplashPass");
            GameShaders.Misc["SoA:TideDroplets"] = new MiscShaderData(geyser, "DropletPass");
            GameShaders.Misc["SoA:TidePuddle"] = new MiscShaderData(geyser, "PuddlePass");
            GameShaders.Misc["SoA:TideMist"] = new MiscShaderData(geyser, "MistPass");

            // Шлейф разогнанного снаряда: включается за порогом скорости
            GameShaders.Misc["SoA:SpeedRush"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/SpeedRush", AssetRequestMode.ImmediateLoad),
                "RushPass"
            );

            // «Ярость океана»: красная энергия по силуэту каждой части короля
            GameShaders.Misc["SoA:CrabRage"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/CrabRegalia", AssetRequestMode.ImmediateLoad),
                "RagePass"
            );

            // Удар током в сцене смерти короля: силуэт части, залитый светом разряда
            GameShaders.Misc["SoA:CrabShock"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/CrabRegalia", AssetRequestMode.ImmediateLoad),
                "ShockPass"
            );

            // Приливная стена короля (Tide Call): одна большая волна, рисует её верхний вал
            GameShaders.Misc["SoA:TideCurtain"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/TideCurtain", AssetRequestMode.ImmediateLoad),
                "CurtainPass"
            );

            // Ударный набор короля: кадр удара, вал пыли, кольцо, столб грунта, штрихи скорости (SoAImpactFx)
            Asset<Effect> impact = Mod.Assets.Request<Effect>("Assets/Effects/CrabImpact",
                AssetRequestMode.ImmediateLoad);
            GameShaders.Misc["SoA:ImpactBurst"] = new MiscShaderData(impact, "BurstPass");
            GameShaders.Misc["SoA:ImpactDust"] = new MiscShaderData(impact, "DustPass");
            GameShaders.Misc["SoA:ImpactArc"] = new MiscShaderData(impact, "ArcPass");
            GameShaders.Misc["SoA:ImpactPillar"] = new MiscShaderData(impact, "PillarPass");
            GameShaders.Misc["SoA:ImpactSmear"] = new MiscShaderData(impact, "SmearPass");
            GameShaders.Misc["SoA:ImpactHorn"] = new MiscShaderData(impact, "HornPass");

            // Вода и песок короля: рваный ударный фронт, выброс комьями (SoAImpactFx), ленты (SoASurge)
            Asset<Effect> surge = Mod.Assets.Request<Effect>("Assets/Effects/CrabSurge", AssetRequestMode.ImmediateLoad);
            GameShaders.Misc["SoA:CrabShock"] = new MiscShaderData(surge, "ShockPass");
            GameShaders.Misc["SoA:CrabPlume"] = new MiscShaderData(surge, "PlumePass");
            GameShaders.Misc["SoA:CrabSplash"] = new MiscShaderData(surge, "SplashPass");

            // Телепорт Портального камня: щель, воронка, спиральные рукава (PortalRiftFx)
            GameShaders.Misc["SoA:PortalRift"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/PortalRift", AssetRequestMode.ImmediateLoad), "RiftPass");

            // Красная вода: всплеск от удара сваи (SoAImpactFx.Crown)
            Asset<Effect> bloodWater = Mod.Assets.Request<Effect>("Assets/Effects/BloodWater",
                AssetRequestMode.ImmediateLoad);
            GameShaders.Misc["SoA:BloodCrown"] = new MiscShaderData(bloodWater, "CrownPass");
            // Чаша Злого языка расплывается кровью (HandBellMaw)
            GameShaders.Misc["SoA:BloodMelt"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/BloodMelt", AssetRequestMode.ImmediateLoad), "MeltPass");
            // Огонь Косы огненной бури (ScytheFireFx)
            Asset<Effect> scythe = Mod.Assets.Request<Effect>("Assets/Effects/ScytheFire", AssetRequestMode.ImmediateLoad);
            foreach (string pass in new[] { "Blade", "Heat", "Sweep", "Crescent" })
                GameShaders.Misc["SoA:Scythe" + pass] = new MiscShaderData(scythe, pass + "Pass");
            // Серп замаха дубин (ClubProjectile.SwingSweep)
            GameShaders.Misc["SoA:ClubSweep"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/ClubSweep", AssetRequestMode.ImmediateLoad), "SweepPass");

            // Финал боя с королём: большая волна, луч сквозь тучи над копьём, радуга
            Asset<Effect> finale = Mod.Assets.Request<Effect>("Assets/Effects/CrabFinale",
                AssetRequestMode.ImmediateLoad);
            GameShaders.Misc["SoA:CrabWave"] = new MiscShaderData(finale, "WavePass");
            GameShaders.Misc["SoA:CrabRays"] = new MiscShaderData(finale, "RaysPass");
            GameShaders.Misc["SoA:CrabWaveSprite"] = new MiscShaderData(finale, "SpritePass");
            GameShaders.Misc["SoA:CrabBeacon"] = new MiscShaderData(finale, "BeaconPass");
            GameShaders.Misc["SoA:CrabRainbow"] = new MiscShaderData(finale, "RainbowPass");

            // Когти Лавовой Тени: разрезы, взрыв метки, искра попадания, ожог, след рывка
            Asset<Effect> lavaClaw = Mod.Assets.Request<Effect>("Assets/Effects/LavaClaw",
                AssetRequestMode.ImmediateLoad);
            GameShaders.Misc["SoA:LavaSlash"] = new MiscShaderData(lavaClaw, "SlashPass");
            GameShaders.Misc["SoA:LavaBurst"] = new MiscShaderData(lavaClaw, "BurstPass");
            GameShaders.Misc["SoA:LavaImpact"] = new MiscShaderData(lavaClaw, "ImpactPass");
            GameShaders.Misc["SoA:LavaScar"] = new MiscShaderData(lavaClaw, "ScarPass");
            GameShaders.Misc["SoA:LavaDash"] = new MiscShaderData(lavaClaw, "DashPass");

            // Адское пламя на враге: языки из силуэта за спрайтом и раскалённая кромка поверх
            Asset<Effect> hellfire = Mod.Assets.Request<Effect>("Assets/Effects/HellfireAura",
                AssetRequestMode.ImmediateLoad);
            GameShaders.Misc["SoA:HellfireFlame"] = new MiscShaderData(hellfire, "FlamePass");
            GameShaders.Misc["SoA:HellfireRim"] = new MiscShaderData(hellfire, "RimPass");

            // Королевское копьё: лезвие выпада, серп взмаха, всплеск попадания (TideSpearFx)
            Asset<Effect> tideSpear = Mod.Assets.Request<Effect>("Assets/Effects/TideSpear",
                AssetRequestMode.ImmediateLoad);
            GameShaders.Misc["SoA:SpearThrust"] = new MiscShaderData(tideSpear, "ThrustPass");
            GameShaders.Misc["SoA:SpearSweep"] = new MiscShaderData(tideSpear, "SweepPass");
            GameShaders.Misc["SoA:SpearHit"] = new MiscShaderData(tideSpear, "HitPass");
            GameShaders.Misc["SoA:SpearImpact"] = new MiscShaderData(tideSpear, "ImpactPass");
            GameShaders.Misc["SoA:SpearVortex"] = new MiscShaderData(tideSpear, "VortexPass");
            GameShaders.Misc["SoA:SpearSheath"] = new MiscShaderData(tideSpear, "SheathPass");
            GameShaders.Misc["SoA:SpearWake"] = new MiscShaderData(tideSpear, "WakePass");
            GameShaders.Misc["SoA:SpearDash"] = new MiscShaderData(tideSpear, "DashPass");
            GameShaders.Misc["SoA:SpearForge"] = new MiscShaderData(tideSpear, "ForgePass");
            // Круг рун посоха краба-мага: у навершия и на грунте (CrabStaffFx.DrawSigil)
            GameShaders.Misc["SoA:StaffSigil"] = new MiscShaderData(tideSpear, "SigilPass");

            // Брызгун: струя, удары о врага и о блок, кольцо давления у пасти (ArcherfishFx)
            Asset<Effect> archerfish = Mod.Assets.Request<Effect>("Assets/Effects/Archerfish",
                AssetRequestMode.ImmediateLoad);
            GameShaders.Misc["SoA:ArcherJet"] = new MiscShaderData(archerfish, "JetPass");
            GameShaders.Misc["SoA:ArcherSplat"] = new MiscShaderData(archerfish, "SplatPass");
            GameShaders.Misc["SoA:ArcherWall"] = new MiscShaderData(archerfish, "WallPass");
            GameShaders.Misc["SoA:ArcherRing"] = new MiscShaderData(archerfish, "RingPass");

            // Врата Эфира: спрайт в свете жемчужины и лучи в ход (AetherGate_tile), перелив ключа (AetherKey)
            Asset<Effect> aetherGate = Mod.Assets.Request<Effect>("Assets/Effects/AetherGate",
                AssetRequestMode.ImmediateLoad);
            GameShaders.Misc["SoA:AetherGate"] = new MiscShaderData(aetherGate, "GatePass");
            GameShaders.Misc["SoA:AetherGateHalo"] = new MiscShaderData(aetherGate, "HaloPass");
            GameShaders.Misc["SoA:AetherKey"] = new MiscShaderData(aetherGate, "KeyPass");
        }
    }
}
