using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SoADev.Common.Graphics;
using SoADev.Common.Utils;

namespace SoADev.Content.Buffs
{
    // Адское пламя: горение втрое сильнее ванильного огня и замедление на 25%.
    // Урон и замедление ведёт HellFireGlobalNPC, вид — HellfireFx и частицы здесь же
    public class HellFireDebuff : ModBuff
    {
        public override void SetStaticDefaults()
        {
            Main.debuff[Type] = true;
        }
    }

    public class HellFireGlobalNPC : GlobalNPC
    {
        // Через lifeRegen, как ванильный огонь: урон идёт тиками игры на всех машинах одинаково
        // и не удваивается в сети. Раньше тут был StrikeNPC раз в 10 тиков (24 урона/с мимо защиты)
        private const int LifeRegenDrain = 24;   // полусекундные единицы: 12 урона/с
        private const int DamageNumber = 4;      // число над врагом при каждом тике горения
        private const float SlowFraction = 0.25f;

        private static bool IsBurning(NPC npc) => npc.HasBuff(ModContent.BuffType<HellFireDebuff>());

        public override void UpdateLifeRegen(NPC npc, ref int damage)
        {
            if (!IsBurning(npc))
                return;

            if (npc.lifeRegen > 0)
                npc.lifeRegen = 0;
            npc.lifeRegen -= LifeRegenDrain;
            if (damage < DamageNumber)
                damage = DamageNumber;
        }

        // Видимые эффекты горения: только на клиенте и только пока горит. Частицы — ванильная
        // пыль факела, как у ванильного адского пламени, свет — его же
        private const int FadeInTicks = 8;
        private const int FadeOutTicks = 20;
        private static readonly Vector3 LightColor = new(1f, 0.3f, 0.1f);

        private int _burnTicks;

        public override bool InstancePerEntity => true;

        // Насколько враг сейчас горит, 0..1: для тех, кто рисует этот огонь сам (IOwnHellfire)
        internal static float OpacityOf(NPC npc) => npc.TryGetGlobalNPC(out HellFireGlobalNPC fire) ? fire.FireOpacity(npc) : 0f;

        private float FireOpacity(NPC npc)
        {
            int index = npc.FindBuffIndex(ModContent.BuffType<HellFireDebuff>());
            if (index < 0)
                return 0f;
            float fadeIn = MathHelper.Clamp(_burnTicks / (float)FadeInTicks, 0f, 1f);
            float fadeOut = MathHelper.Clamp(npc.buffTime[index] / (float)FadeOutTicks, 0f, 1f);
            // Полупрозрачные (слизни, alpha ~175) горят в полную силу; гаснет только почти невидимый
            float visible = MathHelper.Clamp((255 - npc.alpha) / 55f, 0f, 1f);
            return fadeIn * fadeOut * visible;
        }

        public override void PostAI(NPC npc)
        {
            if (IsBurning(npc))
                SoACombat.SlowStep(npc, SlowFraction);
            if (Main.dedServ)
                return;
            if (!IsBurning(npc))
            {
                _burnTicks = 0;
                return;
            }

            if (_burnTicks == 0)
                TorchBurst(npc, 10, 2.5f);
            _burnTicks++;

            Lighting.AddLight(npc.Center, LightColor * FireOpacity(npc));
            SpawnTorchDust(npc, HellfireFx.CanTrace(npc));
        }

        // Ванильная пыль факела с горящего врага. Языки по силуэту уже рисуют огонь,
        // поэтому пыли меньше, чем у ванили; без силуэта (боссы, черви) — как у ванили
        private static void SpawnTorchDust(NPC npc, bool traced)
        {
            if (Main.rand.Next(4) >= (traced ? 1 : 3))
                return;
            Dust d = Dust.NewDustDirect(npc.position - new Vector2(2f), npc.width + 4, npc.height + 4, DustID.Torch,
                npc.velocity.X * 0.4f, npc.velocity.Y * 0.4f, 100, default, traced ? 2.2f : 3.5f);
            d.noGravity = true;
            d.velocity *= 1.8f;
            d.velocity.Y -= 0.5f;
            if (Main.rand.NextBool(4))
            {
                d.noGravity = false;
                d.scale *= 0.5f;
            }
        }

        // Вспышка пыли факела: при поджоге и когда враг сгорает
        private static void TorchBurst(NPC npc, int count, float speed)
        {
            for (int i = 0; i < count; i++)
            {
                Dust d = Dust.NewDustDirect(npc.position, npc.width, npc.height, DustID.Torch, 0f, 0f, 100, default,
                    Main.rand.NextFloat(2f, 3.2f));
                d.noGravity = true;
                d.velocity = Main.rand.NextVector2Circular(speed, speed) - new Vector2(0f, 1f);
            }
        }

        public override void HitEffect(NPC npc, NPC.HitInfo hit)
        {
            if (Main.dedServ || npc.life > 0 || !IsBurning(npc))
                return;
            TorchBurst(npc, (int)MathHelper.Clamp(npc.width * npc.height / 80f, 12f, 30f), 4f);
        }

        public override bool PreDraw(NPC npc, SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            float opacity = FireOpacity(npc);
            if (opacity > 0f && HellfireFx.CanTrace(npc))
            {
                SoAVfx.BeginPixelImmediate(spriteBatch);
                HellfireFx.DrawFlames(spriteBatch, npc, opacity);
                SoAVfx.EndPixelBatch(spriteBatch);
            }
            return true;
        }

        public override void PostDraw(NPC npc, SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            float opacity = FireOpacity(npc);
            if (opacity > 0f && HellfireFx.CanTrace(npc))
            {
                SoAVfx.BeginPixelImmediate(spriteBatch);
                HellfireFx.DrawRim(spriteBatch, npc, opacity);
                SoAVfx.EndPixelBatch(spriteBatch);
            }
        }

        public override void DrawEffects(NPC npc, ref Color drawColor)
        {
            if (!IsBurning(npc))
                return;

            drawColor = Color.Lerp(drawColor, new Color(255, 90, 30), 0.3f);
        }
    }
}
