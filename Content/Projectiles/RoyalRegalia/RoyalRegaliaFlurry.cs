using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Players;
using static SoADev.Content.Projectiles.RoyalRegaliaProjectile;

namespace SoADev.Content.Projectiles
{
    // ЛКМ Королевского копья. Живёт с нажатия кнопки до последнего удара:
    //   короткий клик (отпустил раньше TapTicks) — связка: укол, взмах, тяжёлый выпад;
    //   зажатие — замах: копьё отведено, игрок придержан, каждые TicksPerExtraStrike
    //   к шквалу прибавляется удар (от MinFlurryStrikes до MaxFlurryStrikes за 3 с);
    //   отпустил — шквал частых уколов веером, последним идёт тяжёлый выпад.
    // Сами удары — RoyalRegaliaProjectile; здесь только замах и расписание.
    //
    //   ai[0] — фаза (PhaseHold / PhaseStrikes)
    //   ai[1] — в замахе: сколько тиков держат кнопку; в ударах: тиков с начала серии
    //   ai[2] — сколько ударов в серии, фиксируется в момент отпускания
    // Решения (отпустил ли кнопку, куда целиться, когда бить) принимает владелец;
    // удары он же создаёт через NewProjectile, и те уходят остальным пакетом сами.
    public class RoyalRegaliaFlurry : ModProjectile
    {
        private const float PhaseHold = 0f;
        private const float PhaseStrikes = 1f;

        // Кнопку отпустили раньше — это клик, а не замах
        private const int TapTicks = 12;

        public const int MaxChargeTicks = 180;
        private const int MinFlurryStrikes = 3;
        private const int MaxFlurryStrikes = 12;
        private const float TicksPerExtraStrike =
            (float)MaxChargeTicks / (MaxFlurryStrikes - MinFlurryStrikes);

        // Шквал: удар каждые FlurryInterval тиков, каждый живёт дольше интервала, так что
        // в воздухе одновременно пара копий. Перед выпадом — пауза, чтобы он читался
        private const int FlurryInterval = 4;
        private const int FinisherDelay = 5;
        private const float FlurrySpread = 0.24f;

        // Связка из клика: формы по порядку
        private static readonly StrikeStyle[] TapCombo = { StrikeStyle.Jab, StrikeStyle.Sweep, StrikeStyle.Lunge };

        // Урон удара от урона предмета. Шквал бьёт часто, поэтому каждый укол слабее,
        // а финал растёт с зарядом: долгий замах обязан окупаться последним ударом
        private const float JabDamage = 1.15f;
        private const float SweepDamage = 1.25f;
        private const float LungeDamage = 1.7f;
        private const float FlurryDamage = 0.8f;
        private const float FlurryFinisherMinDamage = 1.8f;
        private const float FlurryFinisherMaxDamage = 3f;

        // Разброс прицела обычной связки: удары не должны выглядеть штамповкой
        private const float ComboAimJitter = 0.045f;

        // Копьё в замахе отходит назад по мере набора
        private const float HoldDistance = 22f;
        private const float PullbackDistance = 16f;

        // Капли, которыми на копье видно число накопленных ударов: орбита снаружи бура,
        // чуть позади острия
        private const float CounterBack = 20f;
        private const float CounterOrbitRadius = 31f;

        // Когда в серии уходит следующий удар и какой он по счёту — считает только
        // владелец, остальные видят готовые удары
        private int nextStrikeAt;
        private int strikesLaunched;

        // Шквал из трёх ударов (минимальный замах) по числу совпадает со связкой —
        // различаем их по тому, как отпустили кнопку
        private bool flurry;
        private bool releasing;

        // Сила замаха в момент отпускания: после смены фазы Power уже не посчитать
        private float releasedPower;

        private int announcedStrikes = MinFlurryStrikes;
        private bool fullChargeAnnounced;

        // Вспышка силуэта: слабая на каждой прибавленной ступени, полная — на пределе
        private const int StageFlashTicks = RoyalRegaliaCharge.FlashTicks / 2;
        private int _flash;
        private float _spin;

        public override string Texture => "SoADev/Content/Projectiles/RoyalRegalia/RoyalRegaliaProjectile";

        private float Phase => Projectile.ai[0];

        private int HeldTicks => (int)Projectile.ai[1];

        // Замах пошёл всерьёз: до TapTicks это ещё может оказаться кликом
        private bool Charging => Phase == PhaseHold && HeldTicks >= TapTicks;

        private float Power => MathHelper.Clamp(HeldTicks / (float)MaxChargeTicks, 0f, 1f);

        // Бур виден с первых тиков замаха и дорастает к полному
        private float SheathPower => Power >= 1f ? 1f : 0.2f + 0.75f * Power;

        private int ChargedStrikes => Math.Min(MaxFlurryStrikes,
            MinFlurryStrikes + (int)(HeldTicks / TicksPerExtraStrike));

        private Vector2 Aim => Projectile.velocity.SafeNormalize(Vector2.UnitX);

        private Vector2 Tip => Projectile.Center + Aim * ((SpriteLength - GripOffset) * Projectile.scale);

        public override void SetDefaults()
        {
            Projectile.width = 20;
            Projectile.height = 20;
            Projectile.aiStyle = -1;
            Projectile.friendly = false;
            Projectile.DamageType = DamageClass.Melee;
            Projectile.penetrate = -1;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.scale = 1.2f;
            Projectile.netImportant = true;
            Projectile.timeLeft = 60;
        }

        public override void AI()
        {
            Player owner = Main.player[Projectile.owner];

            // Оглушили, разоружили, умер — серия обрывается
            if (!owner.active || owner.dead || owner.noItems || owner.CCed)
            {
                Projectile.Kill();
                return;
            }

            Projectile.timeLeft = 60;
            owner.SetDummyItemTime(2);

            if (Projectile.owner == Main.myPlayer)
                RoyalRegaliaPlayer.AimAtMouse(owner, Projectile);

            if (Phase == PhaseHold)
                UpdateHold(owner);
            else
                UpdateStrikes(owner);
        }

        private void UpdateHold(Player owner)
        {
            owner.heldProj = Projectile.whoAmI;

            if (Projectile.owner == Main.myPlayer && !owner.channel)
            {
                Release();
                return;
            }

            // Счётчик крутят все стороны: иначе на чужих экранах замах набирался бы
            // только в тики, когда владелец прислал пакет
            Projectile.ai[1]++;
            if (_flash > 0)
                _flash--;

            RoyalRegaliaPlayer.HoldSpearInHand(owner, Projectile, Aim,
                RoyalRegaliaPlayer.PulledReach(HoldDistance, PullbackDistance, Power)
                + RoyalRegaliaPlayer.StrainShake(Power, HeldTicks));

            if (!Charging)
                return;

            owner.GetModPlayer<RoyalRegaliaPlayer>().KeepStrikeCharge();
            AnnounceStages();
            _spin = RoyalRegaliaCharge.AdvanceSpin(_spin, Power);
            RoyalRegaliaCharge.EmitGatherDust(Tip, Aim, Power);
            Lighting.AddLight(Projectile.Center, 0.14f * Power, 0.26f * Power, 0.38f * Power);
        }

        // Каждый прибавленный удар — звон с растущим тоном и всплеск капель,
        // полный замах — тот же сигнал, что у броска ПКМ
        private void AnnounceStages()
        {
            int strikes = ChargedStrikes;
            if (strikes > announcedStrikes)
            {
                announcedStrikes = strikes;
                _flash = Math.Max(_flash, StageFlashTicks);
                if (!Main.dedServ)
                {
                    float stage = (strikes - MinFlurryStrikes) / (float)(MaxFlurryStrikes - MinFlurryStrikes);
                    SoundEngine.PlaySound(SoundID.MaxMana with { Volume = 0.55f, Pitch = -0.3f + 0.9f * stage },
                        Projectile.Center);
                    TideSpearFx.RingBurst(Tip, 6 + (int)(4 * stage), 2.5f + 2f * stage, 4f);
                    SoAParticles.SpawnGlint(Tip, TideSpearFx.Foam, 10f + 8f * stage, 9);
                }
            }

            if (!fullChargeAnnounced && Power >= 1f)
            {
                fullChargeAnnounced = true;
                _flash = RoyalRegaliaCharge.FlashTicks;
                RoyalRegaliaCharge.EmitReadyBurst(Tip, Aim);
            }
        }

        // Отпустил кнопку: клик превращается в связку, замах — в шквал
        private void Release()
        {
            // Всё, что зависит от замаха, читаем ДО смены фазы: Charging и Power смотрят
            // на ai[0] и ai[1], и после переключения замах для них уже кончился
            flurry = Charging;
            releasedPower = Power;
            int strikes = flurry ? ChargedStrikes : TapCombo.Length;
            if (flurry)
                SoundEngine.PlaySound(SoundID.Item7 with { Pitch = -0.1f + 0.4f * Power, Volume = 0.7f },
                    Projectile.Center);

            Projectile.ai[0] = PhaseStrikes;
            Projectile.ai[1] = 0f;
            Projectile.ai[2] = strikes;
            Projectile.netUpdate = true;

            releasing = true;
            nextStrikeAt = 0;
            strikesLaunched = 0;
        }

        private void UpdateStrikes(Player owner)
        {
            // Копьё рисуют сами удары; контроллер только держит предмет занятым
            if (Projectile.owner != Main.myPlayer)
                return;

            releasing = false;
            int ticks = (int)Projectile.ai[1]++;
            if (ticks < nextStrikeAt)
                return;

            int total = (int)Projectile.ai[2];
            if (strikesLaunched >= total)
            {
                Projectile.Kill();
                return;
            }

            LaunchStrike(owner, strikesLaunched, total);
            strikesLaunched++;
        }

        private void LaunchStrike(Player owner, int index, int total)
        {
            bool last = index == total - 1;

            StrikeStyle style;
            float damageMultiplier;
            float aimOffset;
            int duration;

            if (!flurry)
            {
                style = TapCombo[Math.Min(index, TapCombo.Length - 1)];
                damageMultiplier = style switch
                {
                    StrikeStyle.Sweep => SweepDamage,
                    StrikeStyle.Lunge => LungeDamage,
                    _ => JabDamage,
                };
                aimOffset = Main.rand.NextFloat(-1f, 1f) * ComboAimJitter;
                duration = DefaultDuration(style);
                nextStrikeAt += duration;
            }
            else if (last)
            {
                style = StrikeStyle.Lunge;
                damageMultiplier = MathHelper.Lerp(FlurryFinisherMinDamage, FlurryFinisherMaxDamage, releasedPower);
                aimOffset = 0f;
                duration = DefaultDuration(style);
                nextStrikeAt += duration;
            }
            else
            {
                style = StrikeStyle.Flurry;
                damageMultiplier = FlurryDamage;
                aimOffset = Main.rand.NextFloat(-1f, 1f) * FlurrySpread;
                duration = DefaultDuration(style);
                nextStrikeAt += index == total - 2 ? FlurryInterval + FinisherDelay : FlurryInterval;
            }

            // Разброс вылета бросаем здесь, у владельца: значение уезжает в ai удара
            // вместе с пакетом создания, и копьё машет одинаково у всех клиентов
            float variance = Main.rand.NextFloat(-1f, 1f);

            Projectile.NewProjectile(Projectile.GetSource_FromThis(), owner.MountedCenter,
                Aim.RotatedBy(aimOffset), ModContent.ProjectileType<RoyalRegaliaProjectile>(),
                (int)(Projectile.damage * damageMultiplier), Projectile.knockBack, Projectile.owner,
                (float)style, variance, duration);
        }

        public override Color? GetAlpha(Color lightColor)
        {
            return Color.Lerp(lightColor, new Color(200, 235, 255), 0.35f * Power);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            // В серии копьё в руке рисуют удары — контроллер невидим. Кроме тика, когда кнопку
            // отпустили, а первый удар ещё не вышел (releasing — только у владельца)
            if (Phase != PhaseHold && !releasing)
                return false;

            Texture2D tex = TextureAssets.Projectile[Type].Value;
            Vector2 origin = new(tex.Width / 2f, tex.Height - GripOffset);
            Vector2 gfx = new(0f, Main.player[Projectile.owner].gfxOffY);
            Vector2 drawPos = Projectile.Center + gfx - Main.screenPosition;

            float scale = Projectile.scale * (releasing ? 1f : RoyalRegaliaCharge.PopScale(HeldTicks));

            if (Charging)
            {
                DrawStrikeCounter(Tip + gfx, front: false);
                RoyalRegaliaCharge.DrawChargeSheath(Projectile, Tip + gfx, Aim, SheathPower, _spin, front: false);
            }

            Main.EntitySpriteDraw(tex, drawPos, null, Projectile.GetAlpha(lightColor),
                Projectile.rotation, origin, scale, SpriteEffects.None, 0);
            RoyalRegaliaCharge.DrawFlash(Projectile, tex, drawPos, origin, scale, _flash / (float)RoyalRegaliaCharge.FlashTicks);

            if (Charging)
            {
                RoyalRegaliaCharge.DrawChargeSheath(Projectile, Tip + gfx, Aim, SheathPower, _spin, front: true);
                DrawStrikeCounter(Tip + gfx, front: true);
            }
            return false;
        }

        // Накопленные сверх минимума удары кружат каплями вокруг острия: игрок видит,
        // сколько получит, не считая звонки. Капли — пиксель-арт на сетке 2 px, батч не
        // переключаем: копьё рисуется внутри прохода игрока
        private void DrawStrikeCounter(Vector2 tip, bool front)
        {
            int extra = ChargedStrikes - MinFlurryStrikes;
            if (extra <= 0)
                return;

            float spin = Main.GlobalTimeWrappedHourly * 3f;
            int slots = MaxFlurryStrikes - MinFlurryStrikes;

            for (int i = 0; i < extra; i++)
            {
                float angle = spin + MathHelper.TwoPi * i / slots;
                bool near = MathF.Cos(angle) >= 0f;
                if (near != front)
                    continue;
                // Орбита сплюснута, как витки бура: смотрим на неё сбоку
                Vector2 orbit = angle.ToRotationVector2() * CounterOrbitRadius;
                Vector2 at = tip + Aim * (orbit.X * 0.3f - CounterBack) + Aim.RotatedBy(MathHelper.PiOver2) * orbit.Y;
                TideSpearFx.DrawPixelDrop(at, 4, near ? TideSpearFx.Crest : TideSpearFx.Lite,
                    near ? TideSpearFx.Abyss : TideSpearFx.Deep);
            }
        }
    }
}
