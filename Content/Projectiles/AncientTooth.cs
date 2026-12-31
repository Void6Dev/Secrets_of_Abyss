using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;
using SoADev.Content.Buffs;

namespace SoADev.Content.Projectiles
{
    // Зуб с ожерелья (AncientToothNecklace). Сидит во враге и снижает его защиту для всех игроков (AncientToothNPC).
    // Враг погиб — зуб летит в соседа, ранит и застревает уже в нём; с каждым перелётом урон меньше.
    //
    // Смену состояния решает владелец, остальным она приходит обычной синхронизацией снаряда. Место в теле — угол
    // от середины врага в его собственных осях: зуб поворачивается и отражается вместе с ним, у всех одинаково.
    // ai[0] — враг, в котором сидит или в которого летит (-1 — никого), ai[1] — состояние, ai[2] — угол
    public class AncientTooth : ModProjectile
    {
        public const int MaxInBody = 5;
        public const int DefensePerTooth = 2;

        public const float Stuck = 0f;
        private const float Flying = 1f;

        private const int StuckTicks = 600;
        private const int FlightTicks = 150;
        private const int BurstTicks = 9;              // разлёт из тела: ещё не наводится и не бьётся о блоки
        private const float BurstSpeed = 7f;
        private const float BurstLift = 2.5f;
        private const float MinRise = 0.45f;
        private const float HomingSpeed = 14f;
        private const float HomingPull = 0.14f;
        private const float SeekRange = 480f;
        private const float Gravity = 0.3f;
        private const float MaxFallSpeed = 14f;
        private const float FlightDamageKept = 0.8f;
        private const float BodyShare = 0.44f;         // где в теле сидит зуб: доля размера врага от середины
        private const float Scatter = 1.5f;            // разброс вокруг стороны удара, рад
        private const int PlaceTries = 6;
        private const int BuriedPx = 8;                // столько кончика ушло в тело

        // Ночью светится след, и без своего света зуб перед ним чёрный
        private static readonly Vector3 FlightLight = new(0.2f, 0.38f, 0.46f);

        private int _age;
        private float _shownState = -1f;

        private NPC Target => Main.npc.IndexInRange((int)Projectile.ai[0]) ? Main.npc[(int)Projectile.ai[0]] : null;

        #region Зубы в теле

        private static bool SitsIn(Projectile projectile, NPC npc)
            => projectile.type == ModContent.ProjectileType<AncientTooth>()
                && projectile.ai[1] == Stuck && (int)projectile.ai[0] == npc.whoAmI;

        public static int CountIn(NPC npc)
        {
            int count = 0;
            foreach (Projectile projectile in Main.ActiveProjectiles)
            {
                if (SitsIn(projectile, npc))
                    count++;
            }
            return Math.Min(count, MaxInBody);
        }

        // Чужие зубы не трогает: снять их может только их владелец
        public static bool DropOldest(NPC npc, int owner)
        {
            AncientTooth oldest = null;
            foreach (Projectile projectile in Main.ActiveProjectiles)
            {
                if (projectile.owner == owner && SitsIn(projectile, npc) && projectile.ModProjectile is AncientTooth tooth
                    && (oldest == null || tooth._age > oldest._age))
                    oldest = tooth;
            }
            oldest?.Projectile.Kill();
            return oldest != null;
        }

        // Место для нового зуба: со стороны удара, из нескольких случайных — самое далёкое от уже сидящих,
        // иначе пять зубов слипаются в кучу
        public static float FreePlace(NPC npc, Vector2 from)
        {
            float facing = PlaceFacing(npc, from), best = facing, widest = -1f;
            for (int i = 0; i < PlaceTries; i++)
            {
                float place = facing + Main.rand.NextFloat(-Scatter, Scatter), room = MathHelper.Pi;
                foreach (Projectile projectile in Main.ActiveProjectiles)
                {
                    if (SitsIn(projectile, npc))
                        room = Math.Min(room, Math.Abs(MathHelper.WrapAngle(projectile.ai[2] - place)));
                }
                if (room <= widest)
                    continue;
                widest = room;
                best = place;
            }
            return best;
        }

        // Угол в осях врага, смотрящий на точку from
        private static float PlaceFacing(NPC npc, Vector2 from)
        {
            Vector2 side = (from - npc.Center).RotatedBy(-npc.rotation);
            side.X *= FacingOf(npc);
            return side.ToRotation();
        }

        public static Vector2 PointOn(NPC npc, float place)
        {
            Vector2 offset = place.ToRotationVector2() * npc.Size * BodyShare;
            offset.X *= FacingOf(npc);
            return npc.Center + offset.RotatedBy(npc.rotation);
        }

        private static int FacingOf(NPC npc) => npc.spriteDirection < 0 ? -1 : 1;

        #endregion

        public override void SetStaticDefaults()
        {
            ProjectileID.Sets.TrailCacheLength[Type] = 5;
            ProjectileID.Sets.TrailingMode[Type] = 2;
        }

        public override void SetDefaults()
        {
            Projectile.width = Projectile.height = 10;
            Projectile.friendly = true;
            Projectile.DamageType = DamageClass.Generic;
            Projectile.penetrate = -1;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = -1;
            Projectile.timeLeft = StuckTicks;
        }

        public override bool? CanDamage() => Projectile.ai[1] == Flying ? null : false;

        public override bool? CanCutTiles() => false;

        public override void AI()
        {
            Projectile.timeLeft = 2;                   // срок считает владелец по _age: у остальных он сбился бы при смене состояния
            if (Projectile.ai[1] != _shownState)
            {
                _shownState = Projectile.ai[1];
                _age = 0;
                if (!Main.dedServ)
                    StateFx();
            }
            // Срок — до Sit: он может отпустить зуб в полёт, а _age ещё считает время в теле
            if (++_age > (Projectile.ai[1] == Stuck ? StuckTicks : FlightTicks) && Projectile.owner == Main.myPlayer)
            {
                Projectile.Kill();
                return;
            }
            if (Projectile.ai[1] == Stuck)
                Sit();
            else
                Fly();
        }

        private void Sit()
        {
            Projectile.tileCollide = false;
            Projectile.velocity = Vector2.Zero;
            NPC host = Target;
            if (host is not { active: true } || host.life <= 0)
            {
                if (Projectile.owner == Main.myPlayer)
                    BreakFree();
                return;
            }
            Projectile.Center = PointOn(host, Projectile.ai[2]);
            Projectile.rotation = (host.Center - Projectile.Center).ToRotation() - MathHelper.PiOver2;
        }

        // Rotation помнит, куда смотрел кончик: зуб вылетает корнем вперёд, туда, откуда вошёл
        private void BreakFree()
        {
            Vector2 outward = -(Projectile.rotation + MathHelper.PiOver2).ToRotationVector2();
            outward.Y = Math.Min(outward.Y, -MinRise);  // нижние зубы иначе сразу бьются о землю
            Projectile.velocity = outward.RotatedByRandom(0.35f) * BurstSpeed - Vector2.UnitY * BurstLift;
            Projectile.damage = Math.Max(1, (int)(Projectile.damage * FlightDamageKept));
            Array.Clear(Projectile.localNPCImmunity);  // место погибшего мог занять новый враг
            Projectile.ai[1] = Flying;
            Chase(FindPrey());
        }

        private void Chase(int prey)
        {
            Projectile.ai[0] = prey;
            Projectile.netUpdate = true;
        }

        private void Fly()
        {
            Projectile.tileCollide = _age > BurstTicks;
            NPC prey = Target;
            if (prey != null && !prey.CanBeChasedBy(Projectile))
            {
                if (Projectile.owner == Main.myPlayer)
                    Chase(FindPrey());
                prey = null;
            }

            if (prey == null || _age <= BurstTicks)
                Projectile.velocity.Y = Math.Min(Projectile.velocity.Y + Gravity, MaxFallSpeed);
            else
                Projectile.velocity = Vector2.Lerp(Projectile.velocity, Projectile.DirectionTo(prey.Center) * HomingSpeed, HomingPull);
            Projectile.rotation = Projectile.velocity.ToRotation() - MathHelper.PiOver2;
            Lighting.AddLight(Projectile.Center, FlightLight);
        }

        // Зубы делятся между соседями: сперва тот, в кого их летит меньше, из равных — ближний
        private int FindPrey()
        {
            int best = -1, fewest = int.MaxValue;
            float nearest = SeekRange;
            foreach (NPC npc in Main.ActiveNPCs)
            {
                float distance = Projectile.Distance(npc.Center);
                if (distance > SeekRange || !npc.CanBeChasedBy(Projectile) || Projectile.localNPCImmunity[npc.whoAmI] != 0
                    || !Collision.CanHitLine(Projectile.position, Projectile.width, Projectile.height, npc.position, npc.width, npc.height))
                    continue;
                int chasing = ChasersOf(npc);
                if (chasing > fewest || chasing == fewest && distance >= nearest)
                    continue;
                best = npc.whoAmI;
                fewest = chasing;
                nearest = distance;
            }
            return best;
        }

        private int ChasersOf(NPC npc)
        {
            int count = 0;
            foreach (Projectile other in Main.ActiveProjectiles)
            {
                if (other.type == Type && other.whoAmI != Projectile.whoAmI && other.ai[1] == Flying && (int)other.ai[0] == npc.whoAmI)
                    count++;
            }
            return count;
        }

        public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone)
        {
            if (target.life <= 0)
            {
                Chase(FindPrey());
                return;
            }
            if (CountIn(target) >= MaxInBody)
            {
                Projectile.Kill();
                return;
            }
            Projectile.ai[2] = FreePlace(target, target.Center - Projectile.velocity);
            Projectile.ai[1] = Stuck;
            Chase(target.whoAmI);
        }

        #region Вид

        private void StateFx()
        {
            if (Projectile.ai[1] == Flying)
            {
                Array.Clear(Projectile.oldPos);        // иначе след потянулся бы от старого места в теле
                SoundEngine.PlaySound(SoundID.Item17 with { Volume = 0.4f, Pitch = -0.2f, PitchVariance = 0.2f, MaxInstances = 3 }, Projectile.Center);
                SoAParticles.SpawnGlint(Projectile.Center, Color.White, 14f, 10);
                return;
            }
            SoundEngine.PlaySound(SoundID.NPCHit2 with { Volume = 0.3f, Pitch = 0.4f, PitchVariance = 0.2f, MaxInstances = 3 }, Projectile.Center);
            ToothbreakerClub.ToothChips(Projectile.Center, 2);
        }

        public override void OnKill(int timeLeft)
        {
            if (Main.dedServ)
                return;
            if (Projectile.ai[1] == Flying)
                SoundEngine.PlaySound(SoundID.Tink with { Volume = 0.35f, Pitch = 0.4f, MaxInstances = 3 }, Projectile.Center);
            ToothbreakerClub.ToothChips(Projectile.Center, 3);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            Texture2D tex = TextureAssets.Projectile[Type].Value;
            if (Projectile.ai[1] == Flying)
            {
                ToothbreakerFang.DrawTrail(Projectile, tex);
                Main.EntitySpriteDraw(tex, Projectile.Center - Main.screenPosition, null, lightColor, Projectile.rotation,
                    tex.Size() / 2f, 1f, SpriteEffects.None, 0);
                return false;
            }

            if (Target is not { active: true } host || host.hide || BuffedBody.IsHidden(host)
                || host.behindTiles && WorldGen.SolidTile(Projectile.Center.ToTileCoordinates()))
                return false;
            Rectangle showing = new(0, 0, tex.Width, tex.Height - BuriedPx);
            Vector2 at = PointOn(host, Projectile.ai[2]) + host.netOffset + new Vector2(0f, host.gfxOffY) - Main.screenPosition;
            Main.EntitySpriteDraw(tex, at, showing, lightColor * host.Opacity, Projectile.rotation,
                new Vector2(showing.Width / 2f, showing.Height), 1f, SpriteEffects.None, 0);
            return false;
        }

        #endregion
    }

    // Урон считает клиент ударившего, а зубы видны всем, поэтому защита снижена для каждого игрока без своего пакета
    public class AncientToothNPC : GlobalNPC
    {
        public override void ModifyIncomingHit(NPC npc, ref NPC.HitModifiers modifiers)
            => modifiers.Defense.Flat -= AncientTooth.DefensePerTooth * AncientTooth.CountIn(npc);
    }
}
