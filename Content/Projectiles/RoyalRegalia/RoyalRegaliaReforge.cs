using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Players;

namespace SoADev.Content.Projectiles
{
    // Пересборка Королевского копья: пока зажата ПКМ, воткнутое где-то копьё переливается
    // песком в руку хозяина — каждый пиксель древка летит рекой и встаёт в тот же пиксель
    // копья в руке (SpearForge). Копьё собирается от кулака к концам, остриё последним,
    // за секунду, откуда угодно.
    //
    // Живёт только пока игрок держит кнопку: отпустил — река течёт обратно, и копьё
    // остаётся торчать там же. Реку и уходящее копьё рисует RoyalRegaliaThrown, здесь — только
    // копьё в руке.
    public class RoyalRegaliaReforge : ModProjectile
    {
        public const int ForgeTicks = 60;

        private const float HoldDistance = 22f;

        // Дрожь почти собранного копья: последняя четверть шкалы
        private const float ShakeFrom = 0.75f;

        private const int TrickleEvery = 8;

        public override string Texture => "SoADev/Content/Projectiles/RoyalRegalia/RoyalRegaliaProjectile";

        public float Progress => MathHelper.Clamp(Projectile.ai[0] / ForgeTicks, 0f, 1f);

        private Vector2 Aim => Projectile.velocity.SafeNormalize(Vector2.UnitX);

        // Активная пересборка этого игрока: воткнутое копьё читает из неё шкалу и позу
        // копья в руке, чтобы река песка текла точно в руку
        public static Projectile FindFor(Player owner)
        {
            int type = ModContent.ProjectileType<RoyalRegaliaReforge>();
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile proj = Main.projectile[i];
                if (proj.active && proj.type == type && proj.owner == owner.whoAmI)
                    return proj;
            }
            return null;
        }

        public override void SetDefaults()
        {
            Projectile.width = 20;
            Projectile.height = 20;
            Projectile.aiStyle = -1;
            Projectile.friendly = false;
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

            // Оглушили, разоружили, умер — песок осыпается, копьё остаётся в мире
            if (!owner.active || owner.dead || owner.noItems || owner.CCed)
            {
                Projectile.Kill();
                return;
            }

            Projectile.timeLeft = 60;
            owner.heldProj = Projectile.whoAmI;
            owner.SetDummyItemTime(2);

            if (Projectile.owner == Main.myPlayer && !UpdateOwner(owner))
                return;

            // Счётчик крутят все стороны: иначе на чужих экранах копьё собиралось бы
            // рывками — только в тики, когда владелец прислал пакет
            Projectile.ai[0]++;

            float shake = Progress >= ShakeFrom ? Main.rand.NextFloat(-1.4f, 1.4f) : 0f;
            RoyalRegaliaPlayer.HoldSpearInHand(owner, Projectile, Aim, HoldDistance + shake);

            Lighting.AddLight(Projectile.Center, 0.26f * Progress, 0.22f * Progress, 0.12f * Progress);

            if (Main.dedServ)
                return;

            // Песок шуршит, садясь на место: тон растёт вместе с копьём
            int ticks = (int)Projectile.ai[0];
            if (ticks % TrickleEvery == 0 && Progress > SpearForge.Flight * 0.5f && Progress < 0.97f)
            {
                SoundEngine.PlaySound(SoundID.Dig with
                {
                    Volume = 0.22f,
                    Pitch = -0.3f + 0.9f * Progress,
                    MaxInstances = 2,
                }, Projectile.Center);
            }
            if (Main.rand.NextBool(2))
                SpearForge.EmitArrivals(TextureAssets.Projectile[Type].Value, Progress, Pose());
        }

        private SpearForge.Pose Pose()
        {
            Texture2D tex = TextureAssets.Projectile[Type].Value;
            return new SpearForge.Pose(Projectile.Center, Projectile.rotation,
                new Vector2(tex.Width / 2f, tex.Height - RoyalRegaliaProjectile.GripOffset), Projectile.scale);
        }

        // Последнее зерно легло: вспышка, всплеск и блик на острие. Собралось ли копьё, а не
        // брошена ли пересборка в последний миг, видно по воткнутому: при сборке его уже нет
        // (владелец убивает его раньше пересборки, пакеты приходят в том же порядке)
        public override void OnKill(int timeLeft)
        {
            Player owner = Main.player[Projectile.owner];
            if (Main.dedServ || Progress < 0.9f || RoyalRegaliaThrown.FindOwned(owner, stuckOnly: true) != null)
                return;
            SpearForge.Complete(owner, Pose(), TextureAssets.Projectile[Type].Value);
            SoundEngine.PlaySound(SoundID.Item29 with { Volume = 0.45f, Pitch = 0.5f }, Projectile.Center);
        }

        // Решения владельца: куда целиться, не отпустил ли кнопку, не собралось ли копьё.
        // Возвращает false, если снаряд в этом тике уже мёртв
        private bool UpdateOwner(Player owner)
        {
            RoyalRegaliaPlayer.AimAtMouse(owner, Projectile);

            // Копьё вытащили ногами или оно сорвалось в полёт — собирать нечего
            RoyalRegaliaThrown thrown = RoyalRegaliaThrown.FindOwned(owner, stuckOnly: true);
            if (thrown == null)
            {
                Projectile.Kill();
                return false;
            }

            if (!RoyalRegaliaPlayer.HoldingAltFire(owner))
            {
                SoundEngine.PlaySound(SoundID.Dig with { Pitch = -0.4f, Volume = 0.6f }, owner.Center);
                Projectile.Kill();
                return false;
            }

            if (Projectile.ai[0] < ForgeTicks)
                return true;

            // Последнее зерно легло — копьё в руке, а от воткнутого остаётся холмик песка
            thrown.CrumbleAway();
            SoundEngine.PlaySound(SoundID.Item37, owner.Center);
            Projectile.Kill();
            return false;
        }

        // Копьё в руке собирается фронтом песка: встаёт ровно то, что уже долетело.
        // Последние кадры перед посадкой силуэт наливается пеной
        public override bool PreDraw(ref Color lightColor)
        {
            Texture2D tex = TextureAssets.Projectile[Type].Value;
            Player owner = Main.player[Projectile.owner];
            float flash = MathHelper.Clamp((Progress - 0.9f) / 0.1f, 0f, 1f) * 0.5f;
            SpearForge.Pose pose = Pose();
            pose.Center += new Vector2(0f, owner.gfxOffY);
            SpearForge.DrawSprite(tex, pose, Progress, true, lightColor, flash, owner.heldProj == Projectile.whoAmI);
            return false;
        }
    }
}
