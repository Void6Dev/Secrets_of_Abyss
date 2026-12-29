using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace SoADev.Common.Utils
{
    // Единая проверка «промок» для водяного оружия Ничьего берега: годится и физический
    // контакт с жидкостью, и метка, которую оставляет само оружие. Раньше каждый снаряд
    // проверял только target.wet, из-за чего на суше водяные бонусы не работали вообще.
    public static class SoACombat
    {
        public const int SoakDuration = 240;

        // Бонус водяного оружия по промокшим целям
        public const float SoakedDamageMultiplier = 1.25f;

        public static bool IsSoaked(NPC npc)
        {
            return npc.wet || npc.HasBuff(BuffID.Wet);
        }

        public static void Soak(NPC npc, int ticks = SoakDuration)
        {
            npc.AddBuff(BuffID.Wet, ticks);
        }

        // Для ModifyHitNPC водяных снарядов: одна строка вместо своей копии множителя
        public static void ApplySoakBonus(NPC target, ref NPC.HitModifiers modifiers)
        {
            if (IsSoaked(target))
                modifiers.FinalDamage *= SoakedDamageMultiplier;
        }

        // Замедление от дебаффа, звать каждый тик из PostAI. Без накопления: скорость не трогаем
        // (иначе AI с разгоном тормозит почти до нуля), а отнимаем долю шага этого тика.
        // Боссов и сегменты составных врагов (черви) не замедляем
        public static void SlowStep(NPC npc, float fraction)
        {
            if (npc.friendly || npc.boss || npc.realLife >= 0 || NPCID.Sets.ShouldBeCountedAsBoss[npc.type])
                return;

            // Сдвиг назад по ходу может задеть стену, от которой враг только что развернулся
            Vector2 slowed = npc.position - npc.velocity * fraction;
            if (npc.noTileCollide || !Collision.SolidCollision(slowed, npc.width, npc.height))
                npc.position = slowed;
        }

        // Точка в воде (не в лаве и не в мёде) — для снарядов, которые меняют поведение под водой
        public static bool IsInWater(Vector2 worldPosition)
        {
            Point tilePos = worldPosition.ToTileCoordinates();
            Tile tile = Framing.GetTileSafely(tilePos.X, tilePos.Y);

            return tile.LiquidAmount > 0 && tile.LiquidType == LiquidID.Water;
        }

        // Точка под поверхностью любой жидкости — с учётом уровня в тайле: у поверхности тайл
        // заполнен частично, и верхняя его часть — воздух. Для косметики на границе воды
        // (верёвка, наполовину ушедшая под воду, пузыри, капли)
        public static bool IsUnderLiquidSurface(Vector2 worldPosition)
        {
            Point tilePos = worldPosition.ToTileCoordinates();
            if (!WorldGen.InWorld(tilePos.X, tilePos.Y, 2))
                return false;
            Tile tile = Main.tile[tilePos.X, tilePos.Y];
            if (tile.LiquidAmount == 0)
                return false;
            float surface = tilePos.Y * 16f + 16f - tile.LiquidAmount / 16f;
            return worldPosition.Y >= surface;
        }

        // Ближайший враг, по которому можно стрелять; null если никого в радиусе.
        // requireLineOfSight отсеивает цели за стенами — иначе самонаведение тащит снаряд в грунт.
        // excludeWhoAmI — цель, которую пропустить (например, от которой рикошетим)
        public static NPC FindClosestNPC(Vector2 center, float maxDistance, bool requireLineOfSight = false,
            int excludeWhoAmI = -1)
        {
            NPC closest = null;
            float closestDistance = maxDistance;

            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC npc = Main.npc[i];

                if (i == excludeWhoAmI || !npc.CanBeChasedBy())
                    continue;

                float distance = Vector2.Distance(center, npc.Center);

                if (distance >= closestDistance)
                    continue;

                if (requireLineOfSight && !Collision.CanHitLine(center, 1, 1, npc.position, npc.width, npc.height))
                    continue;

                closestDistance = distance;
                closest = npc;
            }

            return closest;
        }
    }
}
