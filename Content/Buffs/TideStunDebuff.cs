using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;

namespace SoADev.Content.Buffs
{
    // Моб со своей позой оглушения: вместо заморозки ИИ он входит в неё на время дебаффа,
    // и анимация играет. ИИ при этом крутится — моб сам держит позу ticks тиков.
    // false — позы сейчас нет (например, моб под землёй): тогда обычная заморозка
    public interface IStunReactive
    {
        bool TryEnterStun(int ticks);
    }

    public class TideStunDebuff : ModBuff
    {
        public const int NormalTicks = 180;
        public const int BossTicks = 30;

        // Иконка у NPC нигде не видна, поэтому ванильная «Оглушённость» как заглушка
        public override string Texture => "Terraria/Images/Buff_" + BuffID.Dazed;

        public override void SetStaticDefaults()
        {
            Main.debuff[Type] = true;
            Main.buffNoSave[Type] = true;
        }

        // Боссы и сегменты червей оглушаются коротко и без своей анимации: полная пауза
        // и чужой стейт посреди атаки ломали бы их фазы
        public static bool BossLike(NPC npc) => npc.boss || NPCID.Sets.ShouldBeCountedAsBoss[npc.type] || npc.realLife >= 0;

        // Сколько после конца оглушения цель нельзя оглушить снова: иначе тяжёлое оружие,
        // чей цикл короче оглушения, держало бы врага в нём без конца
        public const int ImmuneTicks = 120;

        // Уже оглушённого не продлеваем, только что очнувшегося не трогаем.
        // false — оглушения не было
        public static bool Apply(NPC npc, int normalTicks = NormalTicks)
        {
            if (npc.HasBuff<TideStunDebuff>() || npc.GetGlobalNPC<TideStunGlobalNPC>().StunImmune)
                return false;
            npc.AddBuff(ModContent.BuffType<TideStunDebuff>(), BossLike(npc) ? BossTicks : normalTicks);
            return true;
        }
    }

    public class TideStunGlobalNPC : GlobalNPC
    {
        private const int Sparks = 3;
        private const float SparkOrbitHeight = 7f;
        private static readonly Color SparkColor = new(120, 205, 255, 0);

        public override bool InstancePerEntity => true;

        // Моб сам играет позу оглушения (IStunReactive) — тогда его ИИ не замораживаем
        private bool _ownPose;
        private int _lastStunTime;
        private uint _immuneUntil;

        public bool StunImmune => Main.GameUpdateCount < _immuneUntil;

        private static bool Stunned(NPC npc) => npc.HasBuff<TideStunDebuff>();

        // Без своей позы ИИ не крутится вовсе: цель не бьёт, не стреляет и не бежит. Физику
        // оставляем — наземный враг тормозит и падает, летающий зависает, а не замирает в рывке.
        // Начало оглушения ловим здесь, а не в Apply: PreAI идёт на всех сторонах, а Apply —
        // только у того, кто ударил, и сервер о позе бы не узнал
        public override bool PreAI(NPC npc)
        {
            int index = npc.FindBuffIndex(ModContent.BuffType<TideStunDebuff>());
            if (index < 0)
            {
                if (_lastStunTime > 0)
                    _immuneUntil = Main.GameUpdateCount + TideStunDebuff.ImmuneTicks;
                _ownPose = false;
                _lastStunTime = 0;
                return true;
            }

            // Новое оглушение или продлённое повторным ударом — поза заново на весь срок
            int time = npc.buffTime[index];
            if (_lastStunTime == 0)
                SoundEngine.PlaySound(SoundID.Item35 with { Volume = 0.3f, Pitch = 0.5f, PitchVariance = 0.1f, MaxInstances = 2 }, npc.Top);
            if (time > _lastStunTime)
                _ownPose = !TideStunDebuff.BossLike(npc) && npc.ModNPC is IStunReactive reactive && reactive.TryEnterStun(time);
            _lastStunTime = time;

            if (_ownPose)
                return true;

            npc.velocity.X *= 0.85f;
            if (npc.noGravity)
                npc.velocity.Y *= 0.85f;
            else
                npc.velocity.Y = Math.Min(npc.velocity.Y + 0.3f, 10f);
            return false;
        }

        public override bool CanHitPlayer(NPC npc, Player target, ref int cooldownSlot) => !Stunned(npc);

        // Искры по кругу над головой — классическое «звёзды из глаз», только водяные.
        // Батч сущностей обычный, аддитив даёт цвет с A = 0
        public override void PostDraw(NPC npc, SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            int index = npc.FindBuffIndex(ModContent.BuffType<TideStunDebuff>());
            if (index < 0)
                return;

            // Последние полсекунды искры гаснут, чтобы конец оглушения читался заранее
            float fade = MathHelper.Clamp(npc.buffTime[index] / 30f, 0f, 1f);
            float spin = Main.GlobalTimeWrappedHourly * 5f;
            float radius = Math.Max(npc.width * 0.45f, 10f);
            Vector2 crown = npc.Top + new Vector2(0f, -10f + npc.gfxOffY);

            for (int i = 0; i < Sparks; i++)
            {
                float angle = spin + MathHelper.TwoPi * i / Sparks;
                Vector2 at = crown + new Vector2((float)Math.Cos(angle) * radius,
                    (float)Math.Sin(angle) * SparkOrbitHeight);

                // Дальняя половина круга тусклее — кольцо читается объёмным
                float depth = 0.55f + 0.45f * (float)Math.Sin(angle);
                Color color = SparkColor * (fade * depth);

                SoAVfx.DrawTintedGlow(spriteBatch, at, new Vector2(18f), color * 0.6f);
                SoAVfx.DrawTintedQuad(spriteBatch, at, new Vector2(14f, 3f), 0f, color);
                SoAVfx.DrawTintedQuad(spriteBatch, at, new Vector2(14f, 3f), MathHelper.PiOver2, color);
            }
        }
    }
}
