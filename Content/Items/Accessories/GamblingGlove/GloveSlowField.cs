using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;

namespace SoADev.Content.Items.Accessories
{
    // Вязкое время вокруг раскрытого колеса: снаряды врагов рядом с игроком идут втрое медленнее, всё остальное живёт
    // как обычно. Снаряд обновляется раз в Slowness тиков целиком — вместе с ИИ, таймерами и ударом, поэтому
    // замедляются и чужие, и модовые. Между обновлениями он доезжает свой шаг на экране, и рывков не видно
    public class GloveSlowField : GlobalProjectile
    {
        public const float Radius = 320f;
        private const int Slowness = 3;

        private static bool _anyBet;

        private int _held = Slowness - 1;    // тиков с последнего обновления; в круг снаряд входит без задержки
        private Vector2 _step;               // сколько он прошёл за последнее обновление

        public override bool InstancePerEntity => true;

        public override void Load()
        {
            On_Projectile.Update += Slow;
            On_Main.DrawProj += DrawBetweenSteps;
        }

        // Раз в тик, до снарядов: нет ни одной ставки — нечего и мерить
        internal static void FindBets()
        {
            _anyBet = false;
            foreach (Player player in Main.ActivePlayers)
                _anyBet |= player.GetModPlayer<GamblingGlovePlayer>().Betting;
        }

        // Колесо чьей-то ставки ближе, чем reach
        public static bool NearBet(Vector2 at, float reach)
        {
            if (!_anyBet)
                return false;
            foreach (Player player in Main.ActivePlayers)
            {
                if (player.DistanceSQ(at) < reach * reach && player.GetModPlayer<GamblingGlovePlayer>().Betting)
                    return true;
            }
            return false;
        }

        private static void Slow(On_Projectile.orig_Update orig, Projectile self, int i)
        {
            if (!self.active || !self.TryGetGlobalProjectile(out GloveSlowField field))
            {
                orig(self, i);
                return;
            }
            if (!self.hostile || !NearBet(self.Center, Radius))
            {
                field._held = Slowness - 1;
                field._step = Vector2.Zero;
                orig(self, i);
                return;
            }
            if (field._held < Slowness - 1)
            {
                field._held++;
                return;
            }

            field._held = 0;
            Vector2 before = self.position;
            orig(self, i);
            // Телепорт — не шаг: дорисовывать его нельзя
            Vector2 step = self.position - before;
            float longest = self.velocity.Length() * self.MaxUpdates * 1.5f + 8f;
            field._step = step.LengthSquared() > longest * longest ? Vector2.Zero : step;
        }

        private static void DrawBetweenSteps(On_Main.orig_DrawProj orig, Main self, int i)
        {
            Projectile projectile = Main.projectile[i];
            if (!projectile.active || !projectile.TryGetGlobalProjectile(out GloveSlowField field) || field._step == Vector2.Zero)
            {
                orig(self, i);
                return;
            }
            Vector2 real = projectile.position;
            projectile.position += field._step * (field._held / (float)Slowness);
            try
            {
                orig(self, i);
            }
            finally
            {
                projectile.position = real;
            }
        }
    }
}
