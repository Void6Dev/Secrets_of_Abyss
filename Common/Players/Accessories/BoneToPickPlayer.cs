using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;
using SoADev.Content.Buffs;

namespace SoADev.Common.Players
{
    // КОСТЬ В ГОРЛЕ. 30% каждого полученного удара не снимается сразу, а застревает «комом»
    // и уходит за 4 секунды (каждый удар — своим куском, как Stagger). Пока ком в горле:
    //   • урон выше: +2% за каждый 1% макс. здоровья в коме, не больше +30%, и держится 10 с после удара;
    //   • пока ком не ушёл, зелья лечения лечат на 25% меньше.
    // Ком уходит через ванильную потерю здоровья (lifeRegen): красные цифры, как при горении.
    // Дожрал до нуля — смерть «подавился». Сколько застряло и какой бонус — в дебаффе LumpInThroat.
    //
    // Эффекты — ванильной пылью (кость + теневое пламя), чтобы не выбиваться из игры:
    //   • удар: тёмное пламя стягивается в горло, хруст, крошки кости изо рта;
    //   • ком: персонаж темнеет, в горле тлеет фиолетовый свет, поднимаются язычки пламени,
    //     персонаж давится — чем больше ком, тем чаще;
    //   • бонус: глаза горят и оставляют пиксельный бело-розово-фиолетовый след (BoneToPickEyeLayer), удары по врагам хрустят костью
    //     и рассыпают пламя, цифры урона фиолетовые;
    //   • бонус кончился — выдох серым дымом.
    public class BoneToPickPlayer : AccessoryPlayer
    {
        public const float DeferredShare = 0.3f;
        public const int DrainTicks = 240;
        public const float BonusPerLifeShare = 2f;   // +2% урона за 1% макс. здоровья в коме
        public const float MaxBonus = 0.3f;
        public const float PotionPenalty = 0.25f;
        public const int BonusTicks = 600;           // бонус к урону держится 10 с после последнего удара

        public const int EyeTrailTicks = 10;          // след глаз помнит столько последних тиков
        private const float EyeGlowIn = 1f / 6f;      // за тик: разгорается за 6 тиков, гаснет за 20
        private const float EyeGlowOut = 1f / 20f;
        private const float EyeTrailBreak = 64f;      // скачок дальше этого (телепорт) — след начинается заново
        private const int HitFxCooldown = 5;          // полная вспышка удара не чаще раза в столько тиков
        private const float LumpFullShare = 1f / 8f;  // ком в 12,5% макс. здоровья — эффекты на полную

        private static readonly Color LumpLight = new(150, 70, 220);
        private static readonly Color EyeLight = new(200, 70, 255);
        private static readonly Color HitText = new(200, 140, 255);      // ванильные: 255,160,80 / 255,100,30
        private static readonly Color HitTextCrit = new(232, 80, 255);
        private static readonly Color BoneLight = new(227, 227, 227);     // из спрайта черепа
        private static readonly Color BoneShade = new(152, 153, 157);

        private struct Chunk
        {
            public float Left;      // ещё не ушло, ед. здоровья
            public float PerTick;
        }

        private readonly List<Chunk> _chunks = new();

        // Сколько урона сейчас застряло
        public float Lump { get; private set; }

        // Бонус считается по кому сразу после удара и держится BonusTicks, не тая вместе с комом.
        // Новый удар обновляет таймер и поднимает бонус, если ком стал больше
        public float DamageBonus => _bonusTime > 0 ? _bonus : 0f;
        public int BonusTime => _bonusTime;
        private float _bonus;
        private int _bonusTime;

        // След глаз под бонусом: позиции глаза за последние тики, [0] — самая свежая. Рисует BoneToPickEyeLayer
        private readonly Vector2[] _eyeTrail = new Vector2[EyeTrailTicks];
        public int EyeTrailCount { get; private set; }
        public Vector2 EyeTrailAt(int age) => _eyeTrail[age];
        public float EyeGlow { get; private set; }   // 0..1: след разгорается и гаснет плавно
        private int _coughTimer;
        private int _quietCoughs;   // столько следующих приступов — без голоса: крошки летят чаще, чем уместно кашлять вслух
        private static readonly SoundStyle Cough = new("SoADev/Assets/Sounds/BoneToPick/BoneCough") { Volume = 0.5f, PitchVariance = 0.12f, MaxInstances = 2 };
        private int _hitFxTimer;

        // 0..1: насколько густы эффекты кома
        private float LumpStrength => Lump <= 0f ? 0f : Math.Min(1f, Lump / Player.statLifeMax2 / LumpFullShare);

        // Точки на голове — как у ванильного следа глаз: центр + покачивание шлема по кадру тела
        public Vector2 Eye
        {
            get
            {
                int frame = Player.bodyFrame.Y / 56;
                Vector2 bob = frame >= 0 && frame < Main.OffsetsPlayerHeadgear.Length
                    ? Main.OffsetsPlayerHeadgear[frame] * Player.Directions : Vector2.Zero;
                return Player.MountedCenter + bob
                    + new Vector2(3 * Player.direction - (Player.direction == 1 ? 1 : 0), -11.5f * Player.gravDir + Player.gfxOffY);
            }
        }

        private Vector2 Mouth => Eye + new Vector2(Player.direction * 2f, 5f * Player.gravDir);
        private Vector2 Throat => Eye + new Vector2(-Player.direction * 1f, 9f * Player.gravDir);

        public override void ModifyHurt(ref Player.HurtModifiers modifiers)
        {
            if (Equipped)
                modifiers.FinalDamage *= 1f - DeferredShare;
        }

        public override void OnHurt(Player.HurtInfo info)
        {
            if (!Equipped || info.Damage <= 0)
                return;

            // Снято 70%; оставшиеся 30% от исходного удара — это info.Damage * 0.3 / 0.7
            float stuck = info.Damage * DeferredShare / (1f - DeferredShare);
            _chunks.Add(new Chunk { Left = stuck, PerTick = stuck / DrainTicks });
            Lump += stuck;
            float bonus = Math.Min(MaxBonus, Lump / Player.statLifeMax2 * BonusPerLifeShare);
            _bonus = _bonusTime > 0 ? Math.Max(_bonus, bonus) : bonus;
            _bonusTime = BonusTicks;
            _coughTimer = 20;
            _quietCoughs = 0;

            if (!Main.dedServ)
                SwallowFx(Math.Min(1f, stuck / Player.statLifeMax2 / LumpFullShare), info.HitDirection);
        }

        public override void PostUpdateBuffs()
        {
            if (_bonusTime > 0 && --_bonusTime == 0 && !Main.dedServ)
                ExhaleFx();
            int buffTime = Math.Max(_bonusTime, Lump > 0f ? 2 : 0);
            if (buffTime <= 0)
                return;
            int type = ModContent.BuffType<LumpInThroat>();
            int idx = Player.FindBuffIndex(type);
            if (idx >= 0)
                Player.buffTime[idx] = buffTime; // таймер дебаффа = сколько ещё держится бонус
            else
                Player.AddBuff(type, buffTime);
        }

        public override void PostUpdate()
        {
            if (_hitFxTimer > 0)
                _hitFxTimer--;
            if (Main.dedServ)
                return;
            UpdateEyeTrail();
            if (Player.dead)
                return;
            if (Lump > 0f)
                LumpFx();
            if (EyeGlow > 0f)
                Lighting.AddLight(Eye, EyeLight.ToVector3() * 0.3f * EyeGlow);
        }

        // Мёртвому PostUpdate не зовётся: глаз висел бы в воздухе до возрождения
        public override void UpdateDead()
        {
            if (!Main.dedServ)
                UpdateEyeTrail();
        }

        private void UpdateEyeTrail()
        {
            bool on = _bonusTime > 0 && !Player.dead && (!Equipped || ShowVisual);
            EyeGlow = MathHelper.Clamp(EyeGlow + (on ? EyeGlowIn : -EyeGlowOut), 0f, 1f);
            if (EyeGlow <= 0f)
            {
                EyeTrailCount = 0;
                return;
            }
            Vector2 eye = Eye;
            if (EyeTrailCount > 0 && Vector2.Distance(eye, _eyeTrail[0]) > EyeTrailBreak)
                EyeTrailCount = 0;
            for (int i = Math.Min(EyeTrailCount, EyeTrailTicks - 1); i > 0; i--)
                _eyeTrail[i] = _eyeTrail[i - 1];
            _eyeTrail[0] = eye;
            EyeTrailCount = Math.Min(EyeTrailCount + 1, EyeTrailTicks);
        }

        // Герой утонул с Тёплым осколком: застрявшее смыло, иначе ком от смертельного удара добил бы после всплытия
        public void WashAway()
        {
            _chunks.Clear();
            Lump = 0f;
        }

        // Сколько уходит в этот тик; сами куски тают здесь, а здоровье снимает lifeRegen
        private float TickDrain()
        {
            float drain = 0f;
            for (int i = _chunks.Count - 1; i >= 0; i--)
            {
                Chunk c = _chunks[i];
                float step = Math.Min(c.PerTick, c.Left);
                c.Left -= step;
                drain += step;
                if (c.Left <= 0.001f)
                    _chunks.RemoveAt(i);
                else
                    _chunks[i] = c;
            }
            Lump = Math.Max(0f, Lump - drain);
            if (_chunks.Count == 0)
                Lump = 0f;
            return drain;
        }

        public override void UpdateBadLifeRegen()
        {
            if (_chunks.Count == 0)
                return;

            // lifeRegen: -2 = минус 1 здоровья в секунду. Скорость ухода кома — сумма кусков
            float perSecond = TickDrain() * 60f;
            if (Player.lifeRegen > 0)
                Player.lifeRegen = 0;
            Player.lifeRegenTime = 0;
            Player.lifeRegen -= Math.Max(1, (int)MathF.Round(perSecond * 2f));
        }

        public override void ModifyHitNPC(NPC target, ref NPC.HitModifiers modifiers)
        {
            if (DamageBonus <= 0f)
                return;
            modifiers.FinalDamage *= 1f + DamageBonus;
        }

        // Вызывается на любой удар игрока раньше WithItem/WithProj — здесь только цифра урона. Ванильную не прячем,
        // а перекрашиваем: спрятанную не увидели бы и другие игроки. scale 0 — цифра создана в этом тике
        public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone)
        {
            if (DamageBonus <= 0f || hit.HideCombatText || Main.dedServ)
                return;
            Color vanilla = hit.Crit ? CombatText.DamagedHostileCrit : CombatText.DamagedHostile;
            string number = hit.Damage.ToString();
            foreach (CombatText text in Main.combatText)
            {
                if (text.active && text.scale == 0f && text.color == vanilla && text.text == number)
                    text.color = hit.Crit ? HitTextCrit : HitText;
            }
        }

        public override void OnHitNPCWithItem(Item item, NPC target, NPC.HitInfo hit, int damageDone)
        {
            if (DamageBonus > 0f && !Main.dedServ)
                ScoreFx(Vector2.Clamp(Player.Center, target.TopLeft, target.BottomRight), hit);
        }

        public override void OnHitNPCWithProj(Projectile proj, NPC target, NPC.HitInfo hit, int damageDone)
        {
            if (DamageBonus > 0f && !Main.dedServ)
                ScoreFx(Vector2.Clamp(proj.Center, target.TopLeft, target.BottomRight), hit);
        }

        public override void GetHealLife(Item item, bool quickHeal, ref int healValue)
        {
            if (Lump > 0f && item.potion)
                healValue = (int)(healValue * (1f - PotionPenalty));
        }

        // Ком на персонаже: тёмный оттенок, как у ванильного яда; сама пыль — в PostUpdate, раз в тик
        public override void DrawEffects(PlayerDrawSet drawInfo, ref float r, ref float g, ref float b, ref float a, ref bool fullBright)
        {
            if (Lump <= 0f || drawInfo.shadow != 0f)
                return;
            float k = LumpStrength;
            r *= 1f - 0.3f * k;
            g *= 1f - 0.55f * k;
            b *= 1f - 0.15f * k;
        }

        // Удар застрял: тёмное пламя кольцом стягивается в горло, хруст, изо рта летят крошки кости
        private void SwallowFx(float s, int hitDirection)
        {
            Vector2 throat = Throat;
            SoundEngine.PlaySound(SoundID.Item2 with { Volume = 0.45f, Pitch = -0.6f }, throat);
            SoundEngine.PlaySound(SoundID.NPCHit2 with { Volume = 0.25f + 0.2f * s, Pitch = -0.45f, PitchVariance = 0.15f }, throat);

            int ring = 8 + (int)(10 * s);
            float spin = Main.rand.NextFloat(MathHelper.TwoPi);
            for (int i = 0; i < ring; i++)
            {
                Vector2 dir = (spin + MathHelper.TwoPi * i / ring).ToRotationVector2();
                float dist = Main.rand.NextFloat(20f, 30f);
                Dust d = Dust.NewDustPerfect(throat + dir * dist, DustID.Shadowflame,
                    -dir * dist * 0.11f + Player.velocity, 0, default, Main.rand.NextFloat(1.1f, 1.5f));
                d.noGravity = true;
            }

            int crumbs = 2 + (int)(4 * s);
            Vector2 mouth = Mouth;
            for (int i = 0; i < crumbs; i++)
            {
                Vector2 v = new(-hitDirection * Main.rand.NextFloat(0.5f, 2.2f), Main.rand.NextFloat(-2.5f, -0.5f) * Player.gravDir);
                Dust d = Dust.NewDustPerfect(mouth, DustID.Bone, v + Player.velocity * 0.5f, 0, default, Main.rand.NextFloat(0.8f, 1.1f));
                d.noGravity = false;
            }
            SoAParticles.AddLight(throat, LumpLight, 0.8f + 0.8f * s, 16);
        }

        // Пока ком в горле: свет и язычки пламени у горла, персонаж давится — тем чаще, чем больше ком
        private void LumpFx()
        {
            float k = LumpStrength;
            Vector2 throat = Throat;
            Lighting.AddLight(throat, LumpLight.ToVector3() * (0.15f + 0.3f * k));

            if (Main.rand.NextFloat() < 0.06f + 0.24f * k)
            {
                Dust d = Dust.NewDustPerfect(throat + Main.rand.NextVector2Circular(4f, 3f), DustID.Shadowflame,
                    new Vector2(Main.rand.NextFloat(-0.3f, 0.3f), Main.rand.NextFloat(-1.3f, -0.5f) * Player.gravDir) + Player.velocity * 0.6f,
                    100, default, Main.rand.NextFloat(0.8f, 1.15f));
                d.noGravity = true;
            }

            if (--_coughTimer > 0)
                return;
            _coughTimer = (int)MathHelper.Lerp(44f, 16f, k) + Main.rand.Next(10);
            Vector2 mouth = Mouth;
            if (--_quietCoughs < 0)
            {
                _quietCoughs = Main.rand.Next(1, 3);
                SoundEngine.PlaySound(Cough, mouth);
            }
            int crumbs = 1 + (int)(2.5f * k) + Main.rand.Next(2);
            for (int i = 0; i < crumbs; i++)
            {
                Vector2 v = new(Player.direction * Main.rand.NextFloat(0.6f, 1.8f), Main.rand.NextFloat(-1.6f, -0.2f) * Player.gravDir);
                Dust d = Dust.NewDustPerfect(mouth, DustID.Bone, v + Player.velocity * 0.7f, 0, default, Main.rand.NextFloat(0.7f, 0.95f));
                d.noGravity = false;
            }
            Dust puff = Dust.NewDustPerfect(mouth, DustID.Shadowflame,
                new Vector2(Player.direction * Main.rand.NextFloat(1f, 2f), -0.4f * Player.gravDir) + Player.velocity * 0.7f,
                0, default, 1.1f + 0.3f * k);
            puff.noGravity = true;
        }

        // Удар под бонусом: хруст кости, осколки по направлению удара, всплеск пламени; сила — от бонуса
        private void ScoreFx(Vector2 at, NPC.HitInfo hit)
        {
            float s = DamageBonus / MaxBonus;
            bool full = _hitFxTimer <= 0;
            int dir = hit.HitDirection == 0 ? Player.direction : hit.HitDirection;

            int flames = full ? 6 + (int)(8 * s) + (hit.Crit ? 6 : 0) : 2;
            for (int i = 0; i < flames; i++)
            {
                Vector2 v = Main.rand.NextVector2CircularEdge(1f, 1f) * Main.rand.NextFloat(2f, 4.5f) + new Vector2(dir * 1.5f, 0f);
                Dust d = Dust.NewDustPerfect(at, DustID.Shadowflame, v, 0, default, Main.rand.NextFloat(1.5f, 2.1f));
                d.noGravity = true;
            }
            int crumbs = full ? 3 + (int)(4 * s) : 1;
            for (int i = 0; i < crumbs; i++)
            {
                Vector2 v = new(dir * Main.rand.NextFloat(1.5f, 4f), Main.rand.NextFloat(-3f, -0.5f));
                Dust d = Dust.NewDustPerfect(at + Main.rand.NextVector2Circular(4f, 4f), DustID.Bone, v, 0, default, Main.rand.NextFloat(1f, 1.3f));
                d.noGravity = false;
            }
            if (!full)
                return;
            // Осколки кости кувыркаются и блестят гранями — то, чего не умеет ванильная пыль
            int shards = 2 + (int)(2 * s) + (hit.Crit ? 2 : 0);
            for (int i = 0; i < shards; i++)
            {
                Vector2 v = new(dir * Main.rand.NextFloat(1.5f, 4.5f), Main.rand.NextFloat(-4.5f, -1.5f));
                SoAParticles.SpawnShard(at, v, Color.Lerp(BoneLight, BoneShade, Main.rand.NextFloat()),
                    Main.rand.NextFloat(4f, 7f), Main.rand.Next(35, 55));
            }
            _hitFxTimer = HitFxCooldown;
            SoAParticles.AddLight(at, LumpLight, 0.7f + 0.9f * s + (hit.Crit ? 0.5f : 0f), 12);
            SoundEngine.PlaySound(SoundID.NPCHit2 with { Volume = 0.2f + 0.25f * s, Pitch = -0.2f, PitchVariance = 0.25f, MaxInstances = 2 }, at);
        }

        // Бонус кончился — выдох: серый дым изо рта, ком наконец проглочен
        private void ExhaleFx()
        {
            if (Player.dead)
                return;
            Vector2 mouth = Mouth;
            for (int i = 0; i < 10; i++)
            {
                Vector2 v = new(Player.direction * Main.rand.NextFloat(1f, 2.6f), Main.rand.NextFloat(-1.2f, 0f) * Player.gravDir);
                Dust d = Dust.NewDustPerfect(mouth + Main.rand.NextVector2Circular(2f, 2f), DustID.Smoke, v + Player.velocity * 0.5f,
                    50, default, Main.rand.NextFloat(1.2f, 1.7f));
                d.noGravity = true;
            }
            SoundEngine.PlaySound(SoundID.Item2 with { Volume = 0.3f, Pitch = 0.1f }, mouth); // проглотил
        }

        public override bool PreKill(double damage, int hitDirection, bool pvp, ref bool playSound,
            ref bool genDust, ref PlayerDeathReason damageSource)
        {
            // Умер от потери здоровья (ByOther 8–10), пока ком в горле, — подавился. Падение и лава — своя смерть
            if (Lump > 0f && damageSource.SourceOtherIndex is >= 8 and <= 10)
                damageSource = PlayerDeathReason.ByCustomReason(
                    NetworkText.FromKey("Mods.SoADev.DeathMessages.Choked", Player.name));
            return true;
        }

        public override void OnRespawn() => ClearLump();

        public override void OnEnterWorld() => ClearLump();

        private void ClearLump()
        {
            _chunks.Clear();
            Lump = 0f;
            _bonus = 0f;
            _bonusTime = 0;
        }
    }
}
