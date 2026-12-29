using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Buffs
{
    // «Сбит»: так брызгун сбивает насекомое с ветки. Струя Брызгуна попадает во врага в воздухе
    // (летуна или прыгнувшего) — его тянет вниз на время дебаффа, летун теряет высоту.
    // Шлёпнулся о землю на скорости — получает удар о землю (один раз за сбивание): урон
    // наносит клиент того, кто сбил, остальные видят только всплеск.
    // Сбитого не сбивают заново (продление держало бы летуна на земле под очередью без конца),
    // а после конца сбивания ImmuneTicks он неуязвим к нему: успевает снова взлететь.
    // Боссы, сегменты червей и враги без отбрасывания не сбиваются
    public class KnockedDownDebuff : ModBuff
    {
        public const int Ticks = 75;
        public const int ImmuneTicks = 120;

        // Иконка у NPC нигде не видна — ванильная «Мокрый» как заглушка
        public override string Texture => "Terraria/Images/Buff_" + BuffID.Wet;

        public override void SetStaticDefaults()
        {
            Main.debuff[Type] = true;
            Main.buffNoSave[Type] = true;
        }

        public static bool CanKnock(NPC npc) =>
            !TideStunDebuff.BossLike(npc) && npc.knockBackResist > 0f && !npc.townNPC;

        // Летун всегда в воздухе; наземный — пока не стоит на земле
        public static bool Airborne(NPC npc) => npc.noGravity || npc.velocity.Y != 0f;

        // Вызывать там, где был удар (клиент стрелка): он и нанесёт удар о землю
        public static void Apply(NPC npc, Player knocker, int slamDamage)
        {
            if (!CanKnock(npc) || !Airborne(npc) || npc.HasBuff<KnockedDownDebuff>())
                return;
            var state = npc.GetGlobalNPC<KnockedDownGlobalNPC>();
            if (state.Immune)
                return;
            npc.AddBuff(ModContent.BuffType<KnockedDownDebuff>(), Ticks);
            state.Knocker = knocker.whoAmI;
            state.SlamDamage = slamDamage;
        }
    }

    public class KnockedDownGlobalNPC : GlobalNPC
    {
        private const float Pull = 0.55f;               // доп. «тяжесть» за тик при полной отбрасываемости
        private const float MinPullScale = 0.8f;        // стойкого к отбрасыванию тянет почти как всех: одно сбивание должно доводить до земли
        private const float MaxFall = 12f;
        private const float AirDrag = 0.96f;
        private const float SlamSpeed = 5f;             // медленнее — просто приземлился, не шлёпнулся
        private const int DripChance = 4;

        public override bool InstancePerEntity => true;

        public int Knocker = -1;
        public int SlamDamage;
        private bool _slammed;
        private bool _wasKnocked;
        private uint _immuneUntil;

        public bool Immune => Main.GameUpdateCount < _immuneUntil;

        private static bool Knocked(NPC npc) => npc.HasBuff<KnockedDownDebuff>();

        // Столкновение с тайлами прошлого тика видно до ИИ: oldVelocity — скорость до него
        // (velocity у пола ваниль обрезает до остатка пути, а не до нуля). Летуны вроде
        // Демонического глаза потом сами отскакивают в своём ИИ — удар засчитан раньше
        public override bool PreAI(NPC npc)
        {
            if (!Knocked(npc))
            {
                if (_wasKnocked)
                    _immuneUntil = Main.GameUpdateCount + KnockedDownDebuff.ImmuneTicks;
                _wasKnocked = false;
                Knocker = -1;
                _slammed = false;
                return true;
            }
            _wasKnocked = true;
            if (!_slammed && !npc.noTileCollide && npc.collideY && npc.oldVelocity.Y >= SlamSpeed && npc.velocity.Y < npc.oldVelocity.Y)
                Slam(npc, npc.oldVelocity.Y);
            return true;
        }

        // После своего ИИ враг ещё раз получает вниз: летун, который сам набирает высоту,
        // всё равно проседает. Сервер ведёт позицию, клиенты повторяют то же по буфу
        public override void PostAI(NPC npc)
        {
            if (!Knocked(npc))
                return;
            float scale = Math.Max(npc.knockBackResist, MinPullScale);
            npc.velocity.Y = Math.Min(npc.velocity.Y + Pull * scale, MaxFall);
            npc.velocity.X *= AirDrag;

            if (!Main.dedServ && Main.rand.NextBool(DripChance))
            {
                Dust drip = Dust.NewDustDirect(npc.position, npc.width, npc.height, DustID.Water, 0f, 0f, 0, default, 1.1f);
                drip.velocity = new Vector2(drip.velocity.X * 0.3f, -npc.velocity.Y * 0.15f);
            }
        }

        private void Slam(NPC npc, float speed)
        {
            _slammed = true;
            Vector2 feet = npc.Bottom;

            if (!Main.dedServ)
            {
                SoundEngine.PlaySound(SoundID.DD2_OgreGroundPound with { Volume = 0.45f, Pitch = 0.4f, PitchVariance = 0.15f }, feet);
                SoundEngine.PlaySound(SoundID.SplashWeak with { Pitch = -0.2f }, feet);
                // Пыль самого грунта под ногами (ванильные «трещины»), брызги в стороны
                Collision.HitTiles(feet - new Vector2(npc.width * 0.5f, 8f), new Vector2(0f, speed), npc.width, 16);
                for (int i = 0; i < 14; i++)
                {
                    float side = i % 2 == 0 ? 1f : -1f;
                    Dust d = Dust.NewDustDirect(feet - new Vector2(npc.width * 0.5f, 4f), npc.width, 4, DustID.Water, 0f, 0f, 0, default, 1.3f);
                    d.velocity = new Vector2(side * Main.rand.NextFloat(1.5f, 4f), -Main.rand.NextFloat(1.5f, 3.5f));
                }
            }

            if (Knocker == Main.myPlayer && SlamDamage > 0 && npc.active && !npc.dontTakeDamage)
                npc.SimpleStrikeNPC(SlamDamage, 0, false, 0f, DamageClass.Ranged);
        }
    }
}
