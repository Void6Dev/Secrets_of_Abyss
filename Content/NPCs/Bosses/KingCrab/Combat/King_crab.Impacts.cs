using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // ==========================================================================================
    //  ЯЗЫК УДАРОВ. Раньше каждый удар сам выбирал тряску, стоп-кадр и вспышку, и в итоге всё било
    //  примерно одинаково сильно. Теперь есть пять уровней веса — и материал, который реагирует
    //  на удар по-своему. Каждый эффект собран слоями с разным временем жизни:
    //    контакт (вспышка, 2–3 тика) → выброс (комья, брызги, осколки) → фронт по поверхности →
    //    взвесь, которая висит и оседает → след на грунте.
    //  Экран не забивается: кульминаций за бой единицы, число частиц ограничено уровнем.
    // ==========================================================================================
    public partial class King_crab
    {
        private enum Tier
        {
            Tap,        // шаг, щелчок
            Light,      // выстрел, упор
            Medium,     // захлоп, удар в ярости
            Heavy,      // слэм, хлопок, стена
            Climax,     // приземление прыжка, выход из-под земли, смена фазы
        }

        private readonly struct TierFeel
        {
            public readonly float Shake;
            public readonly int ShakeTicks;
            public readonly int Stop;
            public readonly float Flash;
            public readonly float Shell;   // как сильно звенит панцирь
            public readonly int Budget;    // основной выброс, штук

            public TierFeel(float shake, int shakeTicks, int stop, float flash, float shell, int budget)
            {
                Shake = shake;
                ShakeTicks = shakeTicks;
                Stop = stop;
                Flash = flash;
                Shell = shell;
                Budget = budget;
            }
        }

        private static readonly TierFeel[] Feels =
        {
            new(0f, 0, 0, 0f, 0.4f, 6),
            new(1.6f, 6, 0, 110f, 0.8f, 12),
            new(3.8f, 12, 3, 220f, 1.8f, 22),
            new(6.5f, 18, 5, 400f, 3.2f, 36),
            new(10.5f, 26, 7, 560f, 4.5f, 56),
        };

        // ---------- ЯЗЫК ЦВЕТА (Docs/KingCrab_BattlePlan.md, 2.1) ----------
        // По цвету вспышки видно, чей это удар: король бьёт грунт — раскалённый оранжевый,
        // вода и прилив — белая пена с бирюзой, корона и слабое место — золото, ярость — красный
        internal static readonly Color HotCore = new(255, 184, 84);
        internal static readonly Color HotRim = new(255, 98, 30);
        internal static readonly Color FoamCore = new(226, 248, 255);
        internal static readonly Color FoamRim = new(84, 208, 255);
        internal static readonly Color RoyalCore = new(255, 232, 150);
        internal static readonly Color RoyalRim = new(255, 176, 56);
        internal static readonly Color RageCore = new(255, 132, 92);
        internal static readonly Color RageRim = new(255, 44, 30);
        internal static readonly Color ChitinCore = new(255, 236, 214);
        internal static readonly Color ChitinRim = new(238, 120, 84);

        // Пыль светлее своего грунта: на синем Tidesand пыль цвета грунта терялась на нём целиком
        internal static Color DustTone(Vector2 at) => Color.Lerp(GroundColor(at), new Color(236, 236, 255), 0.56f);
        internal static Color DustShade(Vector2 at) => Color.Lerp(GroundColor(at), new Color(200, 204, 255), 0.2f);

        // Отклик тела и камеры на удар: тряска затухает сама, стоп-кадр держит позу
        private void Feel(Tier tier, Vector2 punchDirection, bool reaction = false)
        {
            if (Main.dedServ)
                return;
            TierFeel feel = Feels[(int)tier];
            if (feel.Shake > 0f)
                ScreenPunch(feel.Shake, feel.ShakeTicks, punchDirection);
            if (feel.Stop > 0)
            {
                if (reaction)
                    ReactionHitStop(feel.Stop);
                else
                    HitStop(feel.Stop);
            }
            _shellWobble.Velocity += feel.Shell;
        }

        // ---------- ГРУНТ ----------

        // Куда на самом деле пришёл удар: под острием клешни, на настоящей поверхности
        private Vector2 ClawGroundPoint(int claw)
        {
            Vector2 contact = _clawFrame[claw].Contact;
            float ground = FindGroundY(contact.X, contact.Y - 60f, 260f, true);
            return new Vector2(contact.X, float.IsNaN(ground) ? contact.Y : ground);
        }

        // Туша наполовину в земле — её низ под грунтом, и пыль со всплеском рисовались поверх песка.
        // Точку под поверхностью поднимаем на поверхность
        private const int BuriedSearchTiles = 14;

        private static Vector2 OutOfGround(Vector2 at)
        {
            int x = (int)(at.X / 16f), y = (int)((at.Y - 2f) / 16f);
            if (!WorldGen.InWorld(x, y, BuriedSearchTiles + 2) || !WorldGen.SolidTile(x, y))
                return at;
            for (int i = 1; i <= BuriedSearchTiles; i++)
            {
                if (!WorldGen.SolidTile(x, y - i))
                    return new Vector2(at.X, (y - i + 1) * 16f);
            }
            return at;
        }

        // Удар в грунт в три такта: кадр удара (2–3 тика белого) → выброс по баллистике и вал пыли →
        // взвесь, которая висит секунду-две. dirX ≠ 0 — выброс косой, по ходу удара.
        // hot: false — холодный удар (шаг, толчок лап): без оранжевой звезды, только грунт
        private void SandImpact(Vector2 at, Tier tier, float dirX = 0f, bool hot = true)
        {
            if (Main.dedServ)
                return;
            at = OutOfGround(at);
            TierFeel feel = Feels[(int)tier];
            int level = (int)tier;
            float power = 0.6f + level * 0.28f;
            Color ground = GroundColor(at);
            Color dust = DustTone(at);
            Color shade = DustShade(at);
            Color pale = Color.Lerp(dust, Color.White, 0.3f);

            // 1. Контакт: звезда удара над точкой касания и полукольцо. Белая сердцевина держится
            // 2–3 тика, дальше звезда раскрывается и рассыпается
            if (tier >= Tier.Medium)
            {
                float star = 110f + 62f * level;
                if (hot)
                    SoAImpactFx.Burst(at, star, HotCore, HotRim, 9 + level, half: true);
                else
                    SoAImpactFx.Burst(at, star * 0.8f, pale, dust, 8 + level, half: true);
                SoAImpactFx.Shock(at, star * 1.7f, hot ? ChitinCore : pale, hot ? HotCore : dust, 14 + level * 2, half: true, delay: 1);
                if (hot)
                    SoAParticles.SpawnGlow(at - new Vector2(0f, 10f), Vector2.Zero, HotRim * 0.5f, star * 0.5f, star * 1.1f, 10 + level * 2);
            }
            else if (feel.Flash > 0f)
            {
                SpawnFlash(at - new Vector2(0f, 8f), feel.Flash, Color.Lerp(Color.White, dust, 0.25f), 2);
            }

            // 2. Вал пыли по грунту: расходится от точки удара, висит и оседает
            if (tier >= Tier.Light)
            {
                float width = 150f + 135f * level;
                SoAImpactFx.Dust(at, width, 30f + 17f * level, dust, shade, 44 + level * 10);
            }

            // 3. Выброс: комья летят крутой короной, песчинки — быстрым плоским веером
            int clods = feel.Budget / 2;
            for (int i = 0; i < clods; i++)
            {
                float spread = Main.rand.NextFloatDirection();
                Vector2 velocity = new Vector2(dirX * Main.rand.NextFloat(1f, 5f) + spread * 4.8f, -Main.rand.NextFloat(4f, 11.5f)) * power;
                Color color = Main.rand.NextBool(3)
                    ? new Color(136, 130, 132)
                    : Color.Lerp(ground, dust, Main.rand.NextFloat(0.1f, 0.75f));
                SoAParticles.SpawnClod(at + new Vector2(spread * 34f, -6f), velocity, color, Main.rand.NextFloat(4f, 11f), Main.rand.Next(60, 100));
            }
            for (int i = 0; i < feel.Budget; i++)
            {
                float side = Main.rand.NextBool() ? 1f : -1f;
                Vector2 velocity = new Vector2(side * Main.rand.NextFloat(3f, 12f) + dirX * 4f, -Main.rand.NextFloat(1f, 5.5f)) * power;
                SoAParticles.SpawnGrain(at + new Vector2(Main.rand.NextFloatDirection() * 26f, -4f), velocity, pale, Main.rand.Next(24, 44));
            }

            // Тяжёлый удар выбивает настоящие блоки: тяжёлые, летят низко и отскакивают
            if (tier >= Tier.Heavy)
            {
                int tileY = (int)(at.Y / 16f);
                int chunks = tier == Tier.Climax ? 9 : 5;
                for (int i = 0; i < chunks; i++)
                {
                    float spread = Main.rand.NextFloatDirection();
                    int tileX = (int)((at.X + spread * 40f) / 16f);
                    Vector2 velocity = new(spread * 5.5f + dirX * 2.5f, -Main.rand.NextFloat(6f, 12.5f) * (0.8f + 0.1f * level));
                    SoAParticles.SpawnTileChunk(new Vector2(tileX * 16f + 8f, at.Y - 8f), velocity, tileX, tileY + Main.rand.Next(2), ground, Main.rand.Next(70, 110));
                }
            }

            // Искры жара: только у горячего удара
            if (hot && tier >= Tier.Medium)
            {
                for (int i = 0; i < 4 + level * 3; i++)
                {
                    Vector2 velocity = new(Main.rand.NextFloatDirection() * (3f + level), -Main.rand.NextFloat(2f, 6.5f));
                    SoAParticles.SpawnEmber(at + new Vector2(Main.rand.NextFloatDirection() * 30f, -6f), velocity, HotRim, Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(30, 60));
                }
            }

            // 4. Взвесь: клубы висят и медленно оседают, уже после удара — долгий хвост
            if (tier >= Tier.Medium)
            {
                int haze = level + 1;
                ScheduleFx(12, () =>
                {
                    for (int i = 0; i < haze; i++)
                    {
                        Vector2 p = at + new Vector2(Main.rand.NextFloat(-120f, 120f) * power, -Main.rand.NextFloat(18f, 52f));
                        SoAParticles.SpawnCloud(p, new Vector2(Main.rand.NextFloatDirection() * 0.5f, -0.14f), dust, i % 2 == 0 ? 4 : 2, 0.62f, 80 + level * 8, drag: 0.97f);
                    }
                });
                ScheduleFx(26, () =>
                {
                    for (int i = 0; i < haze * 3; i++)
                    {
                        Vector2 p = at + new Vector2(Main.rand.NextFloat(-150f, 150f) * power, -Main.rand.NextFloat(40f, 120f));
                        SoAParticles.SpawnGrain(p, new Vector2(Main.rand.NextFloatDirection() * 0.4f, Main.rand.NextFloat(0.2f, 1f)), pale, Main.rand.Next(40, 70), 0.05f);
                    }
                });
            }

            // 5. Грунт: трещины на настоящих блоках, у горячего удара светятся изнутри и остывают
            if (tier >= Tier.Heavy)
                SpawnCracks(at, level, 60f + 24f * level, hot ? 70 + 20 * level : 0);
        }

        // ---------- ВОДА ----------

        // Всплеск: капли, пена, морось. Вода брызжет выше и рассыпается мельче, чем грунт
        private void WaterImpact(Vector2 at, Tier tier, Vector2 direction, float spread = 0.6f)
        {
            if (Main.dedServ)
                return;
            at = OutOfGround(at);
            TierFeel feel = Feels[(int)tier];
            direction = direction.SafeNormalize(-Vector2.UnitY);
            float power = 0.6f + (int)tier * 0.3f;
            float surface = FindGroundY(at.X, at.Y - 20f, 60f, true);
            bool low = !float.IsNaN(surface);

            // Контакт: пенная звезда и кольцо брызг; тяжёлый всплеск поднимает столб воды
            if (tier >= Tier.Medium)
            {
                float star = 90f + 50f * (int)tier;
                // У самого грунта звезда раскрывается вверх: нижняя половина рисовалась поверх песка
                SoAImpactFx.Burst(low ? new Vector2(at.X, surface) : at, low ? star * 1.4f : star, FoamCore, FoamRim, 8 + (int)tier, half: low);
                SoAImpactFx.Shock(at, star * 1.6f, FoamCore, FoamRim, 14 + (int)tier * 2, delay: 1);
                if (tier >= Tier.Heavy && direction.Y < -0.5f)
                    SoAImpactFx.Plume(at, 70f + 26f * (int)tier, 120f + 50f * (int)tier, FoamCore, FoamRim, 36 + (int)tier * 4, lit: false);
            }
            else if (feel.Flash > 0f)
            {
                SpawnFlash(at, feel.Flash * 0.7f, new Color(170, 225, 255), 2);
            }

            for (int i = 0; i < feel.Budget; i++)
            {
                Vector2 velocity = direction.RotatedBy(Main.rand.NextFloatDirection() * spread) * Main.rand.NextFloat(3f, 12f) * power;
                SoAParticles.SpawnDroplet(at + Main.rand.NextVector2Circular(14f, 8f), velocity,
                    WaterSprayColor * Main.rand.NextFloat(0.6f, 1f), Main.rand.NextBool(4) ? 4f : 2f, Main.rand.Next(24, 44));
            }
            for (int i = 0; i < 2 + (int)tier; i++)
            {
                Vector2 velocity = direction.RotatedBy(Main.rand.NextFloatDirection() * spread * 1.4f) * Main.rand.NextFloat(1f, 3f);
                Vector2 p = at + Main.rand.NextVector2Circular(30f, 14f);
                int cell = (int)tier >= 3 && i == 0 ? 4 : 2;
                if (low)
                {
                    p.Y = Math.Min(p.Y, surface - cell * SoAParticles.PuffLift);
                    velocity.Y = -Math.Abs(velocity.Y);
                }
                SoAParticles.SpawnCloud(p, velocity, new Color(215, 240, 255), cell, 0.7f, Main.rand.Next(24, 40), drag: 0.9f);
            }
        }

        // ---------- ХИТИН ----------

        // Панцирь о панцирь: звон. Сухие искры и осколки, почти без пыли
        // anchor — точка на клешне: туша ещё едет, и вспышка едет вместе с ней
        private void ChitinImpact(Vector2 at, Tier tier, Func<Vector2> anchor = null)
        {
            if (Main.dedServ)
                return;
            TierFeel feel = Feels[(int)tier];
            float power = 0.7f + (int)tier * 0.25f;

            // Сухая искра: маленькая белая звезда и тонкое кольцо — хитин звенит, а не пылит
            if (tier >= Tier.Light)
            {
                float star = 56f + 34f * (int)tier;
                SoAImpactFx.Burst(at, star, ChitinCore, ChitinRim, 7 + (int)tier, anchor: anchor);
                if (tier >= Tier.Medium)
                    SoAImpactFx.Shock(at, star * 1.9f, ChitinCore, ChitinRim, 12 + (int)tier * 2, delay: 1, anchor: anchor);
            }
            SoAParticles.SpawnGlint(at, new Color(255, 245, 225), 70f + 30f * (int)tier, 10);
            SpawnSparks(at, feel.Budget / 2, 6f + 2.2f * (int)tier);

            Color shell = new(178, 44, 36);
            for (int i = 0; i < feel.Budget / 4; i++)
            {
                Vector2 velocity = Main.rand.NextVector2Unit() * Main.rand.NextFloat(2f, 7f) * power - new Vector2(0f, 2f);
                SoAParticles.SpawnShard(at, velocity, Color.Lerp(shell, new Color(90, 18, 18), Main.rand.NextFloat()),
                    Main.rand.NextFloat(5f, 11f), Main.rand.Next(40, 70));
            }
        }

        // ---------- КОРОЛЕВСКОЕ ----------

        private void RoyalBurst(Vector2 at, int motes, float speed)
        {
            if (Main.dedServ)
                return;
            SoAImpactFx.Burst(at, 70f + motes * 5f, RoyalCore, RoyalRim, 10);
            SoAImpactFx.Shock(at, 130f + motes * 8f, RoyalCore, RoyalRim, 16, delay: 1);
            SoAParticles.SpawnGlint(at, new Color(255, 225, 150), 150f, 14);
            for (int i = 0; i < motes; i++)
            {
                Vector2 velocity = Main.rand.NextVector2Unit() * Main.rand.NextFloat(0.4f, 1f) * speed;
                SoAParticles.SpawnEmber(at + Main.rand.NextVector2Circular(16f, 12f), velocity, new Color(255, 205, 110), 2f, Main.rand.Next(34, 60));
            }
        }

        // ---------- ЖАР ----------

        // Угольки с панциря: летят от поверхности туши, а не со всего прямоугольника хитбокса
        private void EmitEmbers(int count, float speed)
        {
            if (Main.dedServ)
                return;
            for (int i = 0; i < count; i++)
            {
                Vector2 local = new(Main.rand.NextFloat(-105f, 105f), Main.rand.NextFloat(-65f, 35f));
                Vector2 at = BodyLocalToWorld(local);
                Vector2 velocity = new(Main.rand.NextFloatDirection() * speed, -Main.rand.NextFloat(0.6f, 1f) * speed);
                SoAParticles.SpawnEmber(at, velocity, new Color(255, 96, 40), Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(26, 54));
            }
        }

        // Плуг: на рывке клешня режет грунт — бурун перед ней, из-под задних лап бьёт веер, за тушей
        // тянутся штрихи скорости. Гребень из куч вдоль борозды убран по отзыву: отдельные кочки
        // читались как случайные треугольники на грунте


        private void PloughGround()
        {
            if (Main.dedServ)
                return;
            int dir = NPC.spriteDirection;
            Vector2 bow = NPC.Bottom + new Vector2(dir * 118f, -6f);
            Color ground = GroundColor(bow);
            Color dust = DustTone(bow);
            Color pale = Color.Lerp(dust, Color.White, 0.3f);
            float speed = Math.Abs(NPC.velocity.X);

            // Бурун перед клешнёй
            for (int i = 0; i < 4; i++)
            {
                Vector2 velocity = new(NPC.velocity.X * Main.rand.NextFloat(0.35f, 0.85f) + Main.rand.NextFloatDirection() * 2f, -Main.rand.NextFloat(2f, 8f));
                SoAParticles.SpawnGrain(bow, velocity, pale, Main.rand.Next(22, 36));
            }
            if (EveryTicks(2))
            {
                SoAParticles.SpawnCloud(bow - new Vector2(0f, 12f), new Vector2(NPC.velocity.X * 0.35f, -0.2f), dust, 2, 0.9f, 28);
                SoAParticles.SpawnClod(bow, new Vector2(NPC.velocity.X * Main.rand.NextFloat(0.3f, 0.6f), -Main.rand.NextFloat(3f, 7f)),
                    Color.Lerp(ground, dust, Main.rand.NextFloat(0.1f, 0.6f)), Main.rand.NextFloat(4f, 8f), Main.rand.Next(40, 70));
            }

            // Веер из-под задних лап: песок летит назад и вверх широкой дугой
            Vector2 rear = NPC.Bottom + new Vector2(-dir * 96f, -4f);
            for (int i = 0; i < 3; i++)
            {
                float lift = Main.rand.NextFloat(0.25f, 1f);
                Vector2 velocity = new(-dir * speed * (0.25f + 0.5f * lift), -lift * (4f + speed * 0.5f));
                SoAParticles.SpawnGrain(rear + new Vector2(Main.rand.NextFloatDirection() * 20f, 0f), velocity, pale, Main.rand.Next(24, 40));
            }
            if (EveryTicks(4))
                SoAParticles.SpawnCloud(rear - new Vector2(0f, 14f), new Vector2(-dir * 1.6f, -0.5f), dust, 4, 0.7f, 40, drag: 0.95f);

            _shellWobble.Velocity += 0.5f; // панцирь дрожит на полном ходу
        }

        private int _hitChipCooldown;

        // Попадание: осколки панциря и искры летят от точки удара, а не из всего прямоугольника.
        // Кулдаун: на скорострельном оружии частицы не должны множиться с каждой пулей
        private void SpawnHitChips(NPC.HitInfo hit)
        {
            if (Main.GameUpdateCount < (uint)_hitChipCooldown)
                return;
            _hitChipCooldown = (int)Main.GameUpdateCount + 3;

            float side = hit.HitDirection == 0 ? 1f : hit.HitDirection;
            Vector2 at = NPC.Center + new Vector2(-side * NPC.width * 0.42f, Main.rand.NextFloat(-60f, 40f));
            int chips = hit.Damage >= 45 ? 5 : hit.Damage >= 15 ? 3 : 1;
            for (int i = 0; i < chips; i++)
            {
                Vector2 velocity = new(side * Main.rand.NextFloat(1.5f, 6f), -Main.rand.NextFloat(1f, 5.5f));
                SoAParticles.SpawnShard(at, velocity, Color.Lerp(new Color(178, 44, 36), new Color(90, 18, 18), Main.rand.NextFloat()),
                    Main.rand.NextFloat(3f, 7f), Main.rand.Next(28, 50));
            }
            // Искра попадания: размер по урону, в окне ShellCrack — золотая (бить сейчас выгодно)
            float spark = 30f + Math.Min(hit.Damage, 120) * 0.5f;
            bool cracked = _vulnerableTimer > 0;
            SoAImpactFx.Burst(at, spark, cracked ? RoyalCore : ChitinCore, cracked ? RoyalRim : ChitinRim, 6);
            if (hit.Damage >= 45)
                SoAImpactFx.Shock(at, spark * 1.8f, cracked ? RoyalCore : ChitinCore, cracked ? RoyalRim : ChitinRim, 10);
            if (hit.Damage >= 15)
                SoAParticles.SpawnGlint(at, new Color(255, 235, 215), 50f + Math.Min(hit.Damage, 90), 7);
            if (Collision.WetCollision(NPC.position, NPC.width, NPC.height))
                SoAParticles.SpawnDroplet(at, new Vector2(side * 3f, -3f), WaterSprayColor);
        }

        // Плоское кольцо воздуха по грунту: две вспышки вытянуты вбок, а не круг
        private void FlatShock(Vector2 at, float width, Color color)
        {
            if (Main.dedServ)
                return;
            for (int i = 0; i < 3; i++)
            {
                int delay = 1 + i * 2;
                float w = width * (0.55f + i * 0.25f);
                float opacity = 0.6f - i * 0.14f;
                float drift = 3f + i;
                ScheduleFx(delay, () =>
                {
                    SoAParticles.SpawnGlow(at + new Vector2(-w * 0.28f, 0f), new Vector2(-drift, 0f), color * opacity, w * 0.4f, w * 0.8f, 14);
                    SoAParticles.SpawnGlow(at + new Vector2(w * 0.28f, 0f), new Vector2(drift, 0f), color * opacity, w * 0.4f, w * 0.8f, 14);
                });
            }
        }
    }
}
