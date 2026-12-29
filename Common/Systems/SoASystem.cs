using Terraria.Graphics.Shaders;
using Terraria.ModLoader;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using ReLogic.Content;
using SoADev.Common.Graphics;

namespace SoADev.Common.Systems
{
    public class SoASystem : ModSystem
    {
        public override void Load()
        {
            if (Main.dedServ)
                return;

            GameShaders.Misc["SoADev:BeamGlow"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/BeamDistortion", AssetRequestMode.ImmediateLoad),
                "GlowPass"
            );

            GameShaders.Misc["SoADev:ImpactRing"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/BeamDistortion", AssetRequestMode.ImmediateLoad),
                "RingPass"
            );

            GameShaders.Misc["SoADev:LighthouseBeam"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/LighthouseBeam", AssetRequestMode.ImmediateLoad),
                "BeamPass"
            );

            GameShaders.Misc["SoADev:ShardedBeam"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/ShardedBeam", AssetRequestMode.ImmediateLoad),
                "BeamPass"
            );
            GameShaders.Misc["SoADev:ShardedFlare"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/ShardedBeam", AssetRequestMode.ImmediateLoad),
                "FlarePass"
            );

             GameShaders.Misc["SoADev:WaveNoise"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/WaveNoise", AssetRequestMode.ImmediateLoad),
                "WavePass"
            );

            GameShaders.Misc["SoADev:FireTornado"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/FireTornado", AssetRequestMode.ImmediateLoad),
                "TornadoPass"
            );

            GameShaders.Misc["SoADev:SteamGeyser"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/FireTornado", AssetRequestMode.ImmediateLoad),
                "SteamPass"
            );

            GameShaders.Misc["SoADev:CrabBubble"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/CrabBubble", AssetRequestMode.ImmediateLoad),
                "BubblePass"
            );
            GameShaders.Misc["SoADev:CrabWaterDome"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/CrabWaterDome", AssetRequestMode.ImmediateLoad),
                "WaterDomePass"
            );
            GameShaders.Misc["SoADev:CrabPlayerBubble"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/CrabPlayerBubble", AssetRequestMode.ImmediateLoad),
                "PlayerBubblePass"
            );

            GameShaders.Misc["SoADev:BubblePop"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/CrabBubble", AssetRequestMode.ImmediateLoad),
                "PopPass"
            );

            // Плита первых врат с оживающим водоворотом (TideGateView)
            GameShaders.Misc["SoADev:TideGate"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/TideGate", AssetRequestMode.ImmediateLoad),
                "GatePass"
            );

            // Вращающийся рисунок печати прилива (TideSeal_tile)
            GameShaders.Misc["SoADev:SealSigil"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/SealSigil", AssetRequestMode.ImmediateLoad),
                "SigilPass"
            );

            // Зона удара: общий телеграф атак босса (рамка, полосы, заливка-таймер)
            GameShaders.Misc["SoADev:DangerZone"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/DangerZone", AssetRequestMode.ImmediateLoad),
                "ZonePass"
            );

            Asset<Effect> crabGeyser = Mod.Assets.Request<Effect>("Assets/Effects/CrabGeyser", AssetRequestMode.ImmediateLoad);
            GameShaders.Misc["SoADev:CrabGeyser"] = new MiscShaderData(crabGeyser, "ColumnPass");
            // Лужа заряда посоха краба-мага: из неё бьёт тот же столб (CrabStaffFx.DrawPool)
            GameShaders.Misc["SoADev:StaffPool"] = new MiscShaderData(crabGeyser, "PoolPass");

            // Барьер колыбельной Смотрительницы: кромка купола, соты проявляются у подошедших
            GameShaders.Misc["SoADev:LullabyBarrier"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/LullabyBarrier", AssetRequestMode.ImmediateLoad),
                "BarrierPass"
            );

            // Электрическое поле: телеграф разряда медузы-тени (рваная кромка, трескучие нити)
            GameShaders.Misc["SoADev:ElectricField"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/ElectricField", AssetRequestMode.ImmediateLoad),
                "FieldPass"
            );

            // Ударная волна короля: грунт вздымается шипами у фронта и оседает позади
            GameShaders.Misc["SoADev:GroundRupture"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/GroundRupture", AssetRequestMode.ImmediateLoad),
                "RupturePass"
            );

            GameShaders.Misc["SoADev:BurrowBurst"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/BurrowBurst", AssetRequestMode.ImmediateLoad),
                "BurstPass"
            );

            // Собственные эффекты боя с Королём-крабом — заменили универсальные
            // BeamGlow/ImpactRing из BeamDistortion.fx
            GameShaders.Misc["SoADev:CrabAura"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/CrabRegalia", AssetRequestMode.ImmediateLoad),
                "AuraPass"
            );

            // Рассыпание короля в сцене смерти: раскалённая кромка (King_crab.DeathFx.cs)
            GameShaders.Misc["SoADev:CrabDissolve"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/CrabRegalia", AssetRequestMode.ImmediateLoad),
                "DissolvePass"
            );

            GameShaders.Misc["SoADev:CrabRing"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/CrabRegalia", AssetRequestMode.ImmediateLoad),
                "RingPass"
            );

            // Гейзер Королевского трезубца: струя и пенный венец у точки удара
            GameShaders.Misc["SoADev:TideGeyser"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/TideGeyser", AssetRequestMode.ImmediateLoad),
                "GeyserPass"
            );

            // Гейзер: струю рисует спрайт с наложенным ColumnPass, всё остальное —
            // отдельные процедурные слои вокруг неё (порядок см. TideGeyserFx.Draw)
            Asset<Effect> geyser = Mod.Assets.Request<Effect>("Assets/Effects/TideGeyser",
                AssetRequestMode.ImmediateLoad);
            GameShaders.Misc["SoADev:TideColumn"] = new MiscShaderData(geyser, "ColumnPass");
            GameShaders.Misc["SoADev:TideSplash"] = new MiscShaderData(geyser, "SplashPass");
            GameShaders.Misc["SoADev:TideDroplets"] = new MiscShaderData(geyser, "DropletPass");
            GameShaders.Misc["SoADev:TidePuddle"] = new MiscShaderData(geyser, "PuddlePass");
            GameShaders.Misc["SoADev:TideMist"] = new MiscShaderData(geyser, "MistPass");

            // Шлейф разогнанного снаряда: включается за порогом скорости
            GameShaders.Misc["SoADev:SpeedRush"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/SpeedRush", AssetRequestMode.ImmediateLoad),
                "RushPass"
            );

            // «Ярость океана»: красная энергия по силуэту каждой части короля
            GameShaders.Misc["SoADev:CrabRage"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/CrabRegalia", AssetRequestMode.ImmediateLoad),
                "RagePass"
            );

            // Короля бьёт током: силуэт части, залитый светом разряда
            GameShaders.Misc["SoADev:CrabElectric"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/CrabRegalia", AssetRequestMode.ImmediateLoad),
                "ShockPass"
            );

            // Приливная стена короля (Tide Call): одна большая волна, рисует её верхний вал
            GameShaders.Misc["SoADev:TideCurtain"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/TideCurtain", AssetRequestMode.ImmediateLoad),
                "CurtainPass"
            );

            // Ударный набор короля: кадр удара, вал пыли, кольцо, столб грунта, штрихи скорости (SoAImpactFx)
            Asset<Effect> impact = Mod.Assets.Request<Effect>("Assets/Effects/CrabImpact",
                AssetRequestMode.ImmediateLoad);
            GameShaders.Misc["SoADev:ImpactBurst"] = new MiscShaderData(impact, "BurstPass");
            GameShaders.Misc["SoADev:ImpactDust"] = new MiscShaderData(impact, "DustPass");
            GameShaders.Misc["SoADev:ImpactArc"] = new MiscShaderData(impact, "ArcPass");
            GameShaders.Misc["SoADev:ImpactPillar"] = new MiscShaderData(impact, "PillarPass");
            GameShaders.Misc["SoADev:ImpactSmear"] = new MiscShaderData(impact, "SmearPass");
            GameShaders.Misc["SoADev:ImpactHorn"] = new MiscShaderData(impact, "HornPass");

            // Вода и песок короля: рваный ударный фронт, выброс комьями (SoAImpactFx), ленты (SoASurge)
            Asset<Effect> surge = Mod.Assets.Request<Effect>("Assets/Effects/CrabSurge", AssetRequestMode.ImmediateLoad);
            GameShaders.Misc["SoADev:CrabShock"] = new MiscShaderData(surge, "ShockPass");
            GameShaders.Misc["SoADev:CrabPlume"] = new MiscShaderData(surge, "PlumePass");
            GameShaders.Misc["SoADev:CrabSplash"] = new MiscShaderData(surge, "SplashPass");

            // Телепорт Портального камня: щель, воронка, спиральные рукава (PortalRiftFx)
            GameShaders.Misc["SoADev:PortalRift"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/PortalRift", AssetRequestMode.ImmediateLoad), "RiftPass");

            // Красная вода: всплеск от удара сваи (SoAImpactFx.Crown)
            Asset<Effect> bloodWater = Mod.Assets.Request<Effect>("Assets/Effects/BloodWater",
                AssetRequestMode.ImmediateLoad);
            GameShaders.Misc["SoADev:BloodCrown"] = new MiscShaderData(bloodWater, "CrownPass");
            // Чаша Злого языка расплывается кровью (MotherTongueMaw)
            GameShaders.Misc["SoADev:BloodMelt"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/BloodMelt", AssetRequestMode.ImmediateLoad), "MeltPass");
            // Огонь Косы огненной бури (ScytheFireFx)
            Asset<Effect> scythe = Mod.Assets.Request<Effect>("Assets/Effects/ScytheFire", AssetRequestMode.ImmediateLoad);
            foreach (string pass in new[] { "Blade", "Heat", "Sweep", "Crescent" })
                GameShaders.Misc["SoADev:Scythe" + pass] = new MiscShaderData(scythe, pass + "Pass");
            // Серп замаха дубин (ClubProjectile.SwingSweep)
            GameShaders.Misc["SoADev:ClubSweep"] = new MiscShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/ClubSweep", AssetRequestMode.ImmediateLoad), "SweepPass");

            // Финал боя с королём: большая волна
            Asset<Effect> finale = Mod.Assets.Request<Effect>("Assets/Effects/CrabFinale",
                AssetRequestMode.ImmediateLoad);
            GameShaders.Misc["SoADev:CrabWave"] = new MiscShaderData(finale, "WavePass");
            GameShaders.Misc["SoADev:CrabWaveSprite"] = new MiscShaderData(finale, "SpritePass");
            GameShaders.Misc["SoADev:CrabBeacon"] = new MiscShaderData(finale, "BeaconPass");

            // Лавовые когти: разрезы, взрыв метки, искра попадания, ожог, след рывка
            Asset<Effect> lavaClaw = Mod.Assets.Request<Effect>("Assets/Effects/LavaClaw",
                AssetRequestMode.ImmediateLoad);
            GameShaders.Misc["SoADev:LavaSlash"] = new MiscShaderData(lavaClaw, "SlashPass");
            GameShaders.Misc["SoADev:LavaBurst"] = new MiscShaderData(lavaClaw, "BurstPass");
            GameShaders.Misc["SoADev:LavaImpact"] = new MiscShaderData(lavaClaw, "ImpactPass");
            GameShaders.Misc["SoADev:LavaScar"] = new MiscShaderData(lavaClaw, "ScarPass");
            GameShaders.Misc["SoADev:LavaDash"] = new MiscShaderData(lavaClaw, "DashPass");

            // Адское пламя на враге: языки из силуэта за спрайтом и раскалённая кромка поверх
            Asset<Effect> hellfire = Mod.Assets.Request<Effect>("Assets/Effects/HellfireAura",
                AssetRequestMode.ImmediateLoad);
            GameShaders.Misc["SoADev:HellfireFlame"] = new MiscShaderData(hellfire, "FlamePass");
            GameShaders.Misc["SoADev:HellfireRim"] = new MiscShaderData(hellfire, "RimPass");

            // Королевское копьё: лезвие выпада, серп взмаха, всплеск попадания (TideSpearFx)
            Asset<Effect> tideSpear = Mod.Assets.Request<Effect>("Assets/Effects/TideSpear",
                AssetRequestMode.ImmediateLoad);
            GameShaders.Misc["SoADev:SpearThrust"] = new MiscShaderData(tideSpear, "ThrustPass");
            GameShaders.Misc["SoADev:SpearSweep"] = new MiscShaderData(tideSpear, "SweepPass");
            GameShaders.Misc["SoADev:SpearHit"] = new MiscShaderData(tideSpear, "HitPass");
            GameShaders.Misc["SoADev:SpearImpact"] = new MiscShaderData(tideSpear, "ImpactPass");
            GameShaders.Misc["SoADev:SpearVortex"] = new MiscShaderData(tideSpear, "VortexPass");
            GameShaders.Misc["SoADev:SpearSheath"] = new MiscShaderData(tideSpear, "SheathPass");
            GameShaders.Misc["SoADev:SpearWake"] = new MiscShaderData(tideSpear, "WakePass");
            GameShaders.Misc["SoADev:SpearDash"] = new MiscShaderData(tideSpear, "DashPass");
            GameShaders.Misc["SoADev:SpearForge"] = new MiscShaderData(tideSpear, "ForgePass");
            // Круг рун посоха краба-мага: у навершия и на грунте (CrabStaffFx.DrawSigil)
            GameShaders.Misc["SoADev:StaffSigil"] = new MiscShaderData(tideSpear, "SigilPass");

            // Брызгун: струя, удары о врага и о блок, кольцо давления у пасти (ArcherfishFx)
            Asset<Effect> archerfish = Mod.Assets.Request<Effect>("Assets/Effects/Archerfish",
                AssetRequestMode.ImmediateLoad);
            GameShaders.Misc["SoADev:ArcherJet"] = new MiscShaderData(archerfish, "JetPass");
            GameShaders.Misc["SoADev:ArcherSplat"] = new MiscShaderData(archerfish, "SplatPass");
            GameShaders.Misc["SoADev:ArcherWall"] = new MiscShaderData(archerfish, "WallPass");
            GameShaders.Misc["SoADev:ArcherRing"] = new MiscShaderData(archerfish, "RingPass");

            // Врата Эфира: спрайт в свете жемчужины и лучи в ход (AetherGate_tile), перелив ключа (AetherKey)
            Asset<Effect> aetherGate = Mod.Assets.Request<Effect>("Assets/Effects/AetherGate",
                AssetRequestMode.ImmediateLoad);
            GameShaders.Misc["SoADev:AetherGate"] = new MiscShaderData(aetherGate, "GatePass");
            GameShaders.Misc["SoADev:AetherGateHalo"] = new MiscShaderData(aetherGate, "HaloPass");
            GameShaders.Misc["SoADev:AetherKey"] = new MiscShaderData(aetherGate, "KeyPass");
        }
    }
}
