using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Content.Projectiles.VoidWandererFight;

namespace SoADev.Content.NPCs.Bosses
{
    // Украденное солнце: скиталец уходит вглубь, на дальний план, за постройки арены, хватается за край темноты и в три рывка
    // вытаскивает оттуда огромное солнце. Одной рукой ведёт его за нить, как куклу, другой заводит на него луну — и не
    // удерживает: луна лопается, звезда гибнет. Отдав все силы, он возвращается с её угольком и стоит оглушённый.
    // Жизнь звезды, лучи и ожоги — в StolenSun. Вдали его не достать: сперва здесь главное — тень, пока она
    // не сгорела, потом — успеть уйти от дыры.
    public partial class VoidWanderer
    {
        private const int SunAway = 36, SunPull = 48;                       // ушёл, ухватился
        private const int SunTug = 24, SunTugs = 3;                         // рывки; третий — вырвал
        private const int SunHeave = SunPull + 14 + SunTug * SunTugs;
        private const int SunMoon = SunHeave + StolenSun.MoonFrom, SunBurst = SunHeave + StolenSun.BurstAt, SunFall = SunHeave + StolenSun.FallAt;
        private const int SunNova = SunHeave + StolenSun.NovaAt;
        private const int SunBack = SunNova + 34, SunEnd = SunBack + 44;
        private const int SunDaze = 100;                                    // сколько стоит без сил после
        private const int SunStarFrom = SunHeave + 120, SunStarGap = 84;
        private const float FarScale = 0.5f;
        private const float FarParallax = 0.35f;        // насколько он отстаёт от камеры: дальний план

        // Насколько он вдали: 0 — здесь, 1 — за постройками арены
        internal float Far => State switch
        {
            EState.Sun => Ease(Ramp(Timer, 8f, SunAway)) * (1f - Ease(Ramp(Timer, SunBack, SunBack + 30f))),
            EState.Leave => _farLeft,
            _ => 0f,
        };
        private float _farLeft;         // уходит прямо с дальнего плана: возвращается плавно

        // Сколько тиков назад он дёрнул; больше SunTug — не дёргал
        private float SinceTug => Timer < SunPull + 14 || Timer >= SunHeave ? SunTug + 1f : (Timer - SunPull - 14) % SunTug;

        private int SunAct
        {
            get
            {
                if (Timer < SunAway || Timer >= SunBack)
                    return -1;
                // тянет: рванул — и снова перехватил
                if (Timer < SunHeave)
                    return HeaveFirst + (SinceTug < 9f ? 1 : 0);
                if (Timer < SunHeave + 30)
                    return HeaveFirst + 1;
                // луну тащит из темноты тем же рывком
                if (Timer >= SunMoon && Timer < SunMoon + 52)
                    return HeaveFirst + (Timer < SunMoon + 22 ? 0 : 1);
                if (Timer >= SunNova)
                    return Timer < SunNova + 22 ? PuppetFirst + 3 : BowFirst;       // всё кончено — снимает шляпу
                if (Timer >= SunFall)
                    return SkidFirst;                                               // дыра тянет и его: упёрся посохом
                if (Timer >= SunBurst)
                    return PuppetFirst;                                             // заслоняется
                // ведёт: руки поднимаются и падают по очереди
                return PuppetFirst + (int)((Timer - SunHeave) / 34f) % 3;
            }
        }

        private float SunFlare => Timer < SunStarFrom - 18 || Timer >= SunMoon ? 0f : Pulse((Timer - SunStarFrom + 18f) % SunStarGap / 24f);

        private void Sun(Player target)
        {
            FaceTarget(target);
            StepTo(target.Center + new Vector2(Side * (WalkDistance + 20f) * (1f - 0.4f * Far), -20f - 130f * Far));
            if (Server && Timer == SunHeave)
                Throw(ModContent.ProjectileType<StolenSun>(), NPC.Center, Vector2.Zero, 0, _seed, NPC.whoAmI);
            // В полдень он изредка бросает звезду: и пока тень цела, столбом в ней не стоять
            if (Server && Timer >= SunStarFrom && Timer < SunMoon && (Timer - SunStarFrom) % SunStarGap == 0f)
            {
                Vector2 from = FarPoint(NPC.Center);
                Throw(ModContent.ProjectileType<SpatShot>(), from, (target.Center + target.velocity * 20f - from).SafeNormalize(Vector2.UnitY) * 3f, StarDamage);
            }
            if (Timer < SunEnd)
                return;
            Side = SideOf(NPC.Center.X - target.Center.X);
            Daze(SunDaze);
        }

        private static StolenSun FindSun()
        {
            foreach (Projectile proj in Main.ActiveProjectiles)
            {
                if (proj.ModProjectile is StolenSun found)
                    return found;
            }
            return null;
        }

        // Скиталец, который сейчас занят солнцем
        private static VoidWanderer SunThief
        {
            get
            {
                foreach (NPC npc in Main.ActiveNPCs)
                {
                    if (npc.ModNPC is VoidWanderer { State: EState.Sun } boss)
                        return boss;
                }
                return null;
            }
        }

        // Как дальний план освещает подкладку мешка. Пока солнце не вырвано, светит прореха
        internal static StolenSun.Mood BackdropMood
        {
            get
            {
                foreach (NPC npc in Main.ActiveNPCs)
                {
                    if (npc.ModNPC is VoidWanderer { InCloak: true, State: EState.Ladder } torn)
                        return torn.BreachMood;
                }
                if (FindSun() is { } sun)
                    return sun.MoodNow;
                if (SunThief is not { } boss || boss.Timer >= SunHeave || boss.Timer < SunPull)
                    return default;
                float open = boss.RiftOpen, jolt = MathF.Exp(-boss.SinceTug / 5f);
                return new StolenSun.Mood
                {
                    At = boss.RiftAt,
                    Light = new Vector3(1f, 0.46f, 0.18f) * (0.55f * open + 0.9f * jolt),
                    Reach = 160f + 320f * open,
                    Shade = 0.45f * open,
                    Pull = 60f * open,
                };
            }
        }

        // Насколько тёплым стал свет на блоках, 0..1
        internal static float BackdropWarmth => FindSun()?.Warmth ?? 0f;

        // Точка мира на дальнем плане: к середине экрана сдвигается слабее, чем ближнее
        private Vector2 FarPoint(Vector2 world)
        {
            if (Main.dedServ)
                return world;
            Vector2 eye = Main.screenPosition + new Vector2(Main.screenWidth, Main.screenHeight) / 2f;
            return Vector2.Lerp(world, eye, FarParallax * Far);
        }

        // --- Рисунок и звук ---

        private void SunSounds()
        {
            if (Timer == 8f)
                SoundEngine.PlaySound(SoundID.DD2_EtherianPortalOpen with { Pitch = -0.4f, Volume = 0.8f }, NPC.Center);
            else if (Timer == SunHeave)
            {
                SoundEngine.PlaySound(SoundID.DD2_BetsyFireballShot with { Pitch = -0.7f, Volume = 1f });
                SoundEngine.PlaySound(SoundID.DD2_ExplosiveTrapExplode with { Pitch = -0.5f, Volume = 0.9f });
                Shake(Main.LocalPlayer.Center, 13f);
            }
            else if (SinceTug == 0f)
            {
                // с каждым рывком громче и выше
                int tug = (int)(Timer - SunPull - 14) / SunTug;
                SoundEngine.PlaySound(SoundID.DD2_OgreGroundPound with { Pitch = -0.5f + 0.2f * tug, Volume = 0.7f + 0.15f * tug });
                SoundEngine.PlaySound(SoundID.Item29 with { Pitch = -0.7f + 0.25f * tug, Volume = 0.8f }, NPC.Center);
                Shake(Main.LocalPlayer.Center, 4f + 2f * tug);
            }
        }

        // Из прорехи брызжет огонь
        private void SunDust()
        {
            if (Timer < SunPull || Timer > SunHeave)
                return;
            bool tug = SinceTug == 0f || Timer == SunHeave;
            Vector2 at = RiftAt;
            for (int i = tug ? 34 : 1; i > 0; i--)
            {
                Vector2 way = new(Main.rand.NextFloat(-1f, 1f), Main.rand.NextFloat(-1f, 0.35f));
                Dust.NewDustPerfect(at + new Vector2(way.X * 150f * RiftOpen, 0f), DustID.SolarFlare, way * (tug ? 11f : 3f), 0, default, Main.rand.NextFloat(0.9f, 1.6f)).noGravity = true;
            }
        }

        // Дальний план арены: солнце и скиталец, который его ведёт. Зовёт CloakArenaView — за стенами и блоками,
        // поверх изнанки мешка. Батч мира открыт и открытым остаётся. false — там пусто
        internal static bool DrawBackdrop(SpriteBatch sb)
        {
            StolenSun.WarmUp(sb);
            sb.End();
            StarRemnant.Draw(sb);
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState, DepthStencilState.None, Main.Rasterizer, null, Main.Transform);
            StolenSun sun = FindSun();
            sun?.DrawBody(sb);
            bool any = sun != null;
            foreach (NPC npc in Main.ActiveNPCs)
            {
                if (npc.ModNPC is not VoidWanderer { Far: > 0f } boss)
                    continue;
                boss.DrawFar(sb, sun);
                any = true;
            }
            return any;
        }

        private void DrawFar(SpriteBatch sb, StolenSun sun)
        {
            float far = Far, scale = MathHelper.Lerp(1f, FarScale, far);
            Vector2 at = FarPoint(NPC.Center);
            Vector2 OnFar(Star star) => at + (StarWorld(star) - NPC.Center) * scale;

            SoAVfx.BeginPixelDeferred(sb);
            if (Timer < SunHeave + 10 && Timer >= SunPull)
                DrawRift(sb, (OnFar(Star.HandNear) + OnFar(Star.HandFar)) / 2f);
            if (sun != null)
            {
                // ближней рукой держит солнце, дальней — луну; пока луны нет, солнце в обеих
                DrawRein(sb, OnFar(Star.HandNear), sun.Projectile.Center, sun.Radius, 0.5f, sun.Led * sun.Alight);
                DrawRein(sb, OnFar(Star.HandFar), sun.Projectile.Center, sun.Radius, -0.5f, sun.Led * (1f - sun.MoonLed) * sun.Alight);
                DrawRein(sb, OnFar(Star.HandFar), sun.MoonAt, sun.MoonRadius, -0.5f, sun.MoonLed * sun.Alight);
            }
            if (Timer > SunNova + 12 && Timer < SunBack + 30)
                DrawEmber(sb, sun, OnFar(Star.HandNear));
            SoAVfx.EndPixelBatch(sb);

            sb.End();
            Matrix place = Matrix.CreateTranslation(new Vector3(-Anchor * 2f, 0f)) * Matrix.CreateScale(_facing * scale, scale, 1f)
                * Matrix.CreateTranslation(new Vector3(at - Main.screenPosition, 0f)) * Main.Transform;
            float lines = State == EState.Leave ? 1f - Ramp(Timer, 20f, 50f) : 1f;      // как в DrawConstellation: вернётся на передний план без скачка
            var pose = new SkyPose { Frame = _frame, Alpha = 1f, Lines = lines, Flesh = Flesh, Lit = -99f, Bare = true, Flare = AttackFlare };
            DrawInSky(sb, Vector2.Zero, pose, place);
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState, DepthStencilState.None, Main.Rasterizer, null, Main.Transform);
        }

        // Звёздная нить от руки к краю светила, по ней бегут искры
        private void DrawRein(SpriteBatch sb, Vector2 hand, Vector2 body, float radius, float turn, float alpha)
        {
            if (alpha <= 0f)
                return;
            Vector2 from = Snap(hand), to = Snap(body - (body - from).SafeNormalize(Vector2.UnitY).RotatedBy(turn) * radius * 0.96f);
            DrawLink(sb, from, to, alpha, new Color(255, 214, 140) * 0.35f, 2);
            DrawLink(sb, from, to, alpha, new Color(255, 246, 220) * 0.9f, 0);
            for (int k = 0; k < 4; k++)
                Cross(sb, Snap(Vector2.Lerp(from, to, (k / 4f + Timer * 0.012f) % 1f)), 1, Color.White * alpha);
        }

        // Всё, что осталось от солнца, — уголёк: слетает к нему в ладонь
        private void DrawEmber(SpriteBatch sb, StolenSun sun, Vector2 hand)
        {
            if (sun != null)
                _emberFrom = sun.Projectile.Center;
            float way = Ease(Ramp(Timer, SunNova + 14, SunBack + 8));
            Vector2 at = Vector2.Lerp(_emberFrom, hand, way) - new Vector2(0f, 90f * MathF.Sin(way * MathHelper.Pi));
            DrawStar(sb, Snap(at), 4, true, 0.5f + 0.5f * MathF.Sin(Timer * 0.4f), 0.3f, 1f - Ramp(Timer, SunBack + 18, SunBack + 30));
        }

        private Vector2 _emberFrom;

        // Середина прорехи: над руками, какими их видно на дальнем плане
        internal Vector2 RiftAt => FarPoint(NPC.Center) - new Vector2(0f, 60f);

        // Насколько раскрыта прореха: каждый рывок добавляет треть
        private float RiftOpen
        {
            get
            {
                if (Timer < SunPull)
                    return 0f;
                float tugs = Timer < SunPull + 14 ? 0f : MathF.Floor((Timer - SunPull - 14) / SunTug) + Ease(MathF.Min(1f, SinceTug / 7f));
                return MathHelper.Lerp(0.14f * Ramp(Timer, SunPull, SunPull + 14), 1f, MathF.Min(1f, tugs / SunTugs));
            }
        }

        // Прореха в темноте, откуда он тащит солнце: раскалённая щель, всё шире
        private void DrawRift(SpriteBatch sb, Vector2 hands)
        {
            float open = Timer >= SunHeave ? 1f : RiftOpen, close = 1f - Ramp(Timer, SunHeave, SunHeave + 10);
            int half = (int)(150f * open * close);
            for (int x = -half; x <= half; x += 2)
            {
                float edge = 1f - MathF.Abs(x) / (half + 1f);
                int high = (int)(edge * (5f + 13f * open) * (0.75f + 0.25f * Hash(x + (int)(Timer / 3f) * 17))) * 2;
                Vector2 at = Snap(hands + new Vector2(x, -10f));
                Pixels(sb, at - new Vector2(0f, high + 4), 2, high * 2 + 8, new Color(255, 108, 40) * (0.45f * close));
                Pixels(sb, at - new Vector2(0f, high), 2, high * 2, new Color(255, 196, 96) * close);
                if (edge > 0.35f)
                    Pixels(sb, at - new Vector2(0f, high / 2), 2, high, Color.White * close);
            }
        }
    }
}
