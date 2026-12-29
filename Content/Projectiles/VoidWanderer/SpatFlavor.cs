using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Projectiles.VoidWandererFight
{
    // Чем отзовётся проглоченный снаряд, когда мешок выплюнет его обратно
    internal enum SpatFlavor : byte
    {
        Plain,      // просто звезда
        Ichor,      // ихор: снимает броню
        Cursed,     // проклятое пламя
        Fire,
        Frost,
        Venom,      // яды
        Blast,      // взрывается возле игрока
        Pierce,     // быстрее и длиннее прочих
        Homing,     // доворачивает за игроком
        Crystal     // в полёте раскалывается натрое
    }

    internal static class SpatFlavors
    {
        private static readonly Color[] Tones =
        {
            new(159, 226, 255), new(255, 210, 60), new(150, 255, 60), new(255, 138, 50), new(120, 190, 255),
            new(190, 90, 235), new(255, 88, 62), new(226, 240, 255), new(96, 235, 150), new(255, 130, 220),
        };

        internal static Color Tone(SpatFlavor flavor) => Tones[(int)flavor];

        // Знакомые снаряды; у остальных вкус угадывается по повадкам (Of)
        private static readonly Dictionary<int, SpatFlavor> Known = new()
        {
            [ProjectileID.IchorArrow] = SpatFlavor.Ichor,
            [ProjectileID.IchorBullet] = SpatFlavor.Ichor,
            [ProjectileID.IchorDart] = SpatFlavor.Ichor,
            [ProjectileID.GoldenShowerFriendly] = SpatFlavor.Ichor,
            [ProjectileID.CursedArrow] = SpatFlavor.Cursed,
            [ProjectileID.CursedBullet] = SpatFlavor.Cursed,
            [ProjectileID.CursedDart] = SpatFlavor.Cursed,
            [ProjectileID.CursedDartFlame] = SpatFlavor.Cursed,
            [ProjectileID.CursedFlameFriendly] = SpatFlavor.Cursed,
            [ProjectileID.FireArrow] = SpatFlavor.Fire,
            [ProjectileID.BallofFire] = SpatFlavor.Fire,
            [ProjectileID.Flamelash] = SpatFlavor.Fire,
            [ProjectileID.Flamarang] = SpatFlavor.Fire,
            [ProjectileID.Flames] = SpatFlavor.Fire,
            [ProjectileID.Flare] = SpatFlavor.Fire,
            [ProjectileID.MolotovFire] = SpatFlavor.Fire,
            [ProjectileID.FrostburnArrow] = SpatFlavor.Frost,
            [ProjectileID.BallofFrost] = SpatFlavor.Frost,
            [ProjectileID.FrostBoltStaff] = SpatFlavor.Frost,
            [ProjectileID.FrostBoltSword] = SpatFlavor.Frost,
            [ProjectileID.IceBolt] = SpatFlavor.Frost,
            [ProjectileID.IceBoomerang] = SpatFlavor.Frost,
            [ProjectileID.SnowBallFriendly] = SpatFlavor.Frost,
            [ProjectileID.Blizzard] = SpatFlavor.Frost,
            [ProjectileID.VenomArrow] = SpatFlavor.Venom,
            [ProjectileID.VenomBullet] = SpatFlavor.Venom,
            [ProjectileID.VenomFang] = SpatFlavor.Venom,
            [ProjectileID.PoisonFang] = SpatFlavor.Venom,
            [ProjectileID.PoisonedKnife] = SpatFlavor.Venom,
            [ProjectileID.PoisonDartBlowgun] = SpatFlavor.Venom,
            [ProjectileID.PoisonDart] = SpatFlavor.Venom,
            [ProjectileID.ExplosiveBullet] = SpatFlavor.Blast,
            [ProjectileID.HellfireArrow] = SpatFlavor.Blast,
            [ProjectileID.ChlorophyteArrow] = SpatFlavor.Homing,
            [ProjectileID.ChlorophyteBullet] = SpatFlavor.Homing,
            [ProjectileID.CrystalBullet] = SpatFlavor.Crystal,
            [ProjectileID.CrystalDart] = SpatFlavor.Crystal,
            [ProjectileID.CrystalStorm] = SpatFlavor.Crystal,
            [ProjectileID.HolyArrow] = SpatFlavor.Crystal,
        };

        internal static SpatFlavor Of(Projectile shot)
        {
            if (Known.TryGetValue(shot.type, out SpatFlavor flavor))
                return flavor;
            if (ProjectileID.Sets.Explosive[shot.type] || ProjectileID.Sets.RocketsSkipDamageForPlayers[shot.type])
                return SpatFlavor.Blast;
            // у снарядов модов повадки видны по имени: кристальная стрела мода — тоже кристальная
            if (shot.ModProjectile is { } mod && ByName(mod.Name) is var named and not SpatFlavor.Plain)
                return named;
            if (ProjectileID.Sets.CultistIsResistantTo[shot.type])
                return SpatFlavor.Homing;
            return shot.penetrate is < 0 or > 2 ? SpatFlavor.Pierce : SpatFlavor.Plain;
        }

        private static SpatFlavor ByName(string name)
        {
            foreach ((string part, SpatFlavor flavor) in Names)
            {
                if (name.Contains(part, System.StringComparison.OrdinalIgnoreCase))
                    return flavor;
            }
            return SpatFlavor.Plain;
        }

        private static readonly (string, SpatFlavor)[] Names =
        {
            ("Ichor", SpatFlavor.Ichor), ("Cursed", SpatFlavor.Cursed), ("Frost", SpatFlavor.Frost), ("Ice", SpatFlavor.Frost),
            ("Venom", SpatFlavor.Venom), ("Poison", SpatFlavor.Venom), ("Toxic", SpatFlavor.Venom), ("Explo", SpatFlavor.Blast),
            ("Bomb", SpatFlavor.Blast), ("Rocket", SpatFlavor.Blast), ("Mortar", SpatFlavor.Blast), ("Crystal", SpatFlavor.Crystal),
            ("Fire", SpatFlavor.Fire), ("Flame", SpatFlavor.Fire), ("Inferno", SpatFlavor.Fire), ("Lava", SpatFlavor.Fire),
        };

        // Что остаётся на игроке после попадания: вид, тики
        internal static void Sting(SpatFlavor flavor, Player player)
        {
            switch (flavor)
            {
                case SpatFlavor.Ichor: player.AddBuff(BuffID.Ichor, 360); break;
                case SpatFlavor.Cursed: player.AddBuff(BuffID.CursedInferno, 120); break;
                case SpatFlavor.Fire: player.AddBuff(BuffID.OnFire, 240); break;
                case SpatFlavor.Frost:
                    player.AddBuff(BuffID.Frostburn, 150);
                    player.AddBuff(BuffID.Chilled, 70);
                    break;
                case SpatFlavor.Venom: player.AddBuff(BuffID.Venom, 120); break;
            }
        }

        internal static int DustOf(SpatFlavor flavor) => flavor switch
        {
            SpatFlavor.Ichor => DustID.Ichor,
            SpatFlavor.Cursed => DustID.CursedTorch,
            SpatFlavor.Fire or SpatFlavor.Blast => DustID.Torch,
            SpatFlavor.Frost => DustID.IceTorch,
            SpatFlavor.Venom => DustID.Venom,
            SpatFlavor.Crystal => DustID.PinkCrystalShard,
            SpatFlavor.Homing => DustID.ChlorophyteWeapon,
            _ => DustID.ShimmerSpark,
        };
    }
}
