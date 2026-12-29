using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Projectiles.HellStar;

namespace SoADev.Common.Systems
{
    // Звёзды ада падают в Преисподней, пока в ней кто-то есть: раз в минуту-полторы, рядом с игроком.
    // Место выбирается так, чтобы звезда легла на землю, а не в лаву, и летела по открытому воздуху
    public class HellStarfall : ModSystem
    {
        private const int MinTicks = 50 * 60, MaxTicks = 110 * 60;
        private const int RetryTicks = 60;              // подходящего места не нашлось — скоро ещё раз
        private const int Tries = 40;
        private const float SidePx = 850f;
        private const int LookUpTiles = 18, LookDownTiles = 55;
        private const float MinFallPx = 320f, MaxFallPx = 1100f;
        private const float MaxLean = 0.55f;            // наклон полёта от вертикали
        private const float Speed = 8.5f;               // за шаг, а шагов у снаряда два в тик

        private readonly List<Player> _here = [];
        private int _wait;

        public override void OnWorldLoad() => _wait = Main.rand.Next(MinTicks / 3, MinTicks);

        public override void PostUpdateWorld()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;
            _here.Clear();
            foreach (Player player in Main.ActivePlayers)
                if (!player.dead && player.position.Y / 16f > Main.UnderworldLayer)
                    _here.Add(player);
            if (_here.Count == 0 || --_wait > 0)
                return;
            _wait = Drop(Main.rand.Next(_here)) ? Main.rand.Next(MinTicks, MaxTicks) : RetryTicks;
        }

        private static bool Drop(Player player)
        {
            for (int i = 0; i < Tries; i++)
            {
                float x = player.Center.X + Main.rand.NextFloat(-SidePx, SidePx);
                if (!TryLanding((int)(x / 16f), (int)(player.Center.Y / 16f), out Vector2 landing))
                    continue;
                Vector2 way = Vector2.UnitY.RotatedBy(Main.rand.NextFloat(-MaxLean, MaxLean));
                float height = OpenSky(landing, way);
                if (height < MinFallPx)
                    continue;
                Projectile.NewProjectile(new EntitySource_WorldEvent(), landing - way * height, way * Speed,
                    ModContent.ProjectileType<FallingHellStar>(), 0, 0f, Main.myPlayer);
                return true;
            }
            return false;
        }

        private static bool TryLanding(int x, int nearY, out Vector2 landing)
        {
            landing = default;
            int from = nearY - LookUpTiles;
            if (!WorldGen.InWorld(x, from, 20) || WorldGen.SolidTile(x, from))
                return false;
            for (int y = from; y < nearY + LookDownTiles && WorldGen.InWorld(x, y, 20); y++)
            {
                if (Framing.GetTileSafely(x, y).LiquidAmount > 0)
                    return false;
                if (!WorldGen.SolidTile(x, y))
                    continue;
                landing = new Vector2(x * 16f + 8f, y * 16f - 8f);
                return true;
            }
            return false;
        }

        // Сколько пикселей назад по пути свободно от блоков
        private static float OpenSky(Vector2 landing, Vector2 way)
        {
            float gone = 16f;
            while (gone < MaxFallPx)
            {
                Vector2 at = landing - way * (gone + 16f);
                if (!WorldGen.InWorld((int)(at.X / 16f), (int)(at.Y / 16f), 20) || Collision.SolidCollision(at - new Vector2(8f), 16, 16))
                    break;
                gone += 16f;
            }
            return gone;
        }
    }
}
