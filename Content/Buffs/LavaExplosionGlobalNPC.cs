using System;
using Terraria;
using Terraria.ModLoader;
using Terraria.GameContent;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Content.Projectiles;

namespace SoADev.Content.Buffs
{
    // Лавовая метка Когтей на враге: копит урон ударов и взрывается, когда удары прекратились
    // (метка истекла) или враг погиб. Урон копится на машине игрока, который бьёт, — там же
    // и взрыв: он спавнит LavaClawBurst от своего имени, и сеть синхронизирует его как любой снаряд
    public class LavaExplosionGlobalNPC : GlobalNPC
    {
        private static readonly Color EmberColor = new(255, 120, 30);
        private static readonly Color HeatColor = new(255, 70, 20);

        private const int MaxScars = 7;
        private const float ScarCoolTicks = 40f;      // за сколько ожог остывает до тления
        private const float ScarMinHeat = 0.2f;
        private const float ScarLength = 22f;         // полудлина штриха у врага 40 px
        private const float ScarSpacing = 10f;
        private const float ScarWidth = 4.4f;
        private const float ScarHeavyMul = 1.3f;
        private const int FlashTicks = 7;
        private const int WeakFlashTicks = 3;
        private const float TextPopDecay = 0.8f;
        private const float WeakTextPop = 0.4f;

        private struct Scar
        {
            public Vector2 Offset;       // от центра врага
            public float Angle;
            public uint Born;
            public bool Heavy;
        }

        public int cumulativeDamage = 0;
        private int _markOwner = -1;
        private bool _wasMarked;

        private readonly Scar[] _scars = new Scar[MaxScars];
        private int _scarCount;
        private int _scarNext;
        private float _lastAngle;
        private float _textPop;
        private int _flash;
        private bool _flashHeavy;

        public override bool InstancePerEntity => true;

        private static bool HasMark(NPC npc) => npc.HasBuff(ModContent.BuffType<LavaExplosionDebuff>());
        private float Intensity => MathHelper.Clamp(cumulativeDamage / LavaClawBurst.FullIntensityDamage, 0f, 1f);

        // Зовётся на машине атакующего (OnHitNPC снаряда удара или следа). angle — куда шёл коготь.
        // weak — касание следа: копит, но заметно тише и не вытесняет ожоги от настоящих ударов
        public void AddMark(NPC npc, int owner, int damage, float angle, bool heavy, bool weak = false)
        {
            if (_markOwner != owner)
            {
                cumulativeDamage = 0; // чужая метка не наследуется
                _scarCount = 0;
            }
            _markOwner = owner;
            // Невосприимчивый метку не носит: копить нечего, иначе урон всего боя рванул бы разом при смерти
            if (!npc.buffImmune[ModContent.BuffType<LavaExplosionDebuff>()])
                cumulativeDamage += damage;

            bool firstScar = _scarCount == 0;
            if (weak)
            {
                _textPop = Math.Max(_textPop, WeakTextPop);
                if (_flash < WeakFlashTicks)
                {
                    _flash = WeakFlashTicks;
                    _flashHeavy = false;
                }
                if (!firstScar)
                    return;
            }
            else
            {
                _textPop = 1f;
                _flash = FlashTicks;
                _flashHeavy = heavy;
            }
            _lastAngle = angle;

            // Новый ожог ложится на тело врага и вытесняет самый старый
            Vector2 spread = npc.Size * 0.26f;
            _scars[_scarNext] = new Scar
            {
                Offset = new Vector2(Main.rand.NextFloat(-spread.X, spread.X), Main.rand.NextFloat(-spread.Y, spread.Y)),
                Angle = angle + Main.rand.NextFloat(-0.25f, 0.25f),
                Born = Main.GameUpdateCount,
                Heavy = heavy,
            };
            _scarNext = (_scarNext + 1) % MaxScars;
            _scarCount = Math.Min(_scarCount + 1, MaxScars);
        }

        public override void PostAI(NPC npc)
        {
            bool marked = HasMark(npc);
            if (_wasMarked && !marked)
                Detonate(npc);
            _wasMarked = marked;

            _textPop *= TextPopDecay;
            if (_flash > 0)
                _flash--;

            if (marked && !Main.dedServ)
                SpawnMarkEmbers(npc);
        }

        // Добитый помеченный враг взрывается сразу, не дожидаясь конца метки
        public override void HitEffect(NPC npc, NPC.HitInfo hit)
        {
            if (npc.life <= 0 && cumulativeDamage > 0)
                Detonate(npc);
        }

        private void Detonate(NPC npc)
        {
            int damage = cumulativeDamage;
            int owner = _markOwner;
            cumulativeDamage = 0;
            _markOwner = -1;
            _scarCount = 0;
            if (damage <= 0 || owner != Main.myPlayer)
                return;

            Projectile.NewProjectile(npc.GetSource_FromThis(), npc.Center, Vector2.Zero,
                ModContent.ProjectileType<LavaClawBurst>(), damage, 4f, owner, LavaClawBurst.RadiusFor(damage), _lastAngle);
        }

        // Раскалённый враг «дымится»: угольки поднимаются тем гуще, чем больше накоплено
        private void SpawnMarkEmbers(NPC npc)
        {
            if (Main.rand.NextFloat() > 0.25f + 0.6f * Intensity)
                return;
            Vector2 at = new Vector2(Main.rand.NextFloat(npc.position.X, npc.position.X + npc.width),
                Main.rand.NextFloat(npc.position.Y, npc.position.Y + npc.height));
            SoAParticles.SpawnStreak(at, new Vector2(Main.rand.NextFloatDirection() * 0.6f, -Main.rand.NextFloat(1.2f, 2.8f)),
                EmberColor, Main.rand.NextFloat(1.6f, 2.6f), gravity: -0.02f, life: Main.rand.Next(18, 32), lengthPerSpeed: 2f);
        }

        // Чем больше накоплено, тем краснее враг
        public override void DrawEffects(NPC npc, ref Color drawColor)
        {
            if (cumulativeDamage <= 0 || !npc.HasBuff(ModContent.BuffType<LavaExplosionDebuff>()))
                return;

            float intensity = MathHelper.Clamp(cumulativeDamage / 350f, 0f, 1f);
            drawColor = Color.Lerp(drawColor, new Color(255, 30, 30), intensity * 0.72f);
        }

        // Накопленный урон над головой врага
        public override void PostDraw(NPC npc, SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            if (npc.ModNPC is not (IOwnHellfire or IDrawsOwnBody) && !npc.boss && npc.realLife < 0 && npc.frame.Width > 0 && !BuffedBody.IsHidden(npc))
                DrawHitFlash(spriteBatch, BodyPose.Vanilla(npc));

            if (cumulativeDamage <= 0 || BuffedBody.IsHidden(npc))
                return;

            int buffIndex = npc.FindBuffIndex(ModContent.BuffType<LavaExplosionDebuff>());
            if (buffIndex < 0)
                return;

            bool aboutToExplode = npc.buffTime[buffIndex] <= 15;
            DrawScars(npc, spriteBatch, aboutToExplode);

            // Жар вокруг раскалённого врага; перед взрывом — частый яркий пульс
            float heatPulse = aboutToExplode
                ? 0.6f + 0.4f * (float)Math.Sin(Main.GameUpdateCount * 0.6f)
                : 0.85f + 0.15f * (float)Math.Sin(Main.GameUpdateCount * 0.15f);
            float heatSize = Math.Max(npc.width, npc.height) * (1.6f + 0.4f * Intensity);
            SoAVfx.BeginAdditive(spriteBatch);
            SoAVfx.DrawTintedGlow(spriteBatch, npc.Center, new Vector2(heatSize),
                HeatColor * ((0.25f + 0.4f * Intensity) * heatPulse));
            // Число — со сглаживанием: при точечном сэмплере буквы на пульсе рвутся
            SoAVfx.BeginAlphaImmediate(spriteBatch);
            string text = cumulativeDamage.ToString();
            var font = FontAssets.MouseText.Value;
            Vector2 textSize = font.MeasureString(text);
            Vector2 pos = npc.Top - screenPos - new Vector2(textSize.X * 0.5f, textSize.Y + 4f);

            if (aboutToExplode)
            {
                float pulse = (float)Math.Sin(Main.GameUpdateCount * 0.5f) * 0.5f + 0.5f;
                float scale = 1.1f + pulse * 0.25f;


                Color glow = new Color(255, 55, 0) * (0.38f + pulse * 0.38f);
                for (int ox = -2; ox <= 2; ox += 2)
                for (int oy = -2; oy <= 2; oy += 2)
                {
                    if (ox == 0 && oy == 0) continue;
                    Utils.DrawBorderString(spriteBatch, text, pos + new Vector2(ox, oy), glow, scale);
                }

                Color core = Color.Lerp(Color.OrangeRed, Color.White, pulse);
                Utils.DrawBorderString(spriteBatch, text, pos, core, scale);
            }
            else
            {
                float intensity = MathHelper.Clamp(cumulativeDamage / 350f, 0f, 1f);
                Color textColor = Color.Lerp(new Color(255, 210, 80), Color.OrangeRed, intensity);
                Color popped = Color.Lerp(textColor, Color.White, _textPop);
                Utils.DrawBorderString(spriteBatch, text, pos, popped, 1f + 0.35f * _textPop);
            }
            SoAVfx.EndAdditive(spriteBatch);
        }

        // Вспышка силуэтом в момент удара: оранжевая, у тяжёлого — белая. Только у врагов с
        // листом кадров: у рисованных по частям (боссы, черви) он не совпал бы с телом
        internal void DrawHitFlash(SpriteBatch spriteBatch, in BodyPose body)
        {
            if (_flash <= 0 || body.Sheet == null)
                return;

            float strength = _flash / (float)FlashTicks;
            Color color = SoAVfx.Additive(_flashHeavy ? Color.White : new Color(255, 170, 90)) * (strength * (_flashHeavy ? 0.9f : 0.55f));
            spriteBatch.Draw(SilhouetteCache.Get(body.Sheet), body.At - Main.screenPosition, body.Frame, color, body.Rotation, body.Origin,
                body.Scale, body.Flip, 0f);
        }

        // Ожоги от когтей на теле: свежие горят белым, старые тлеют, перед взрывом все вспыхивают
        private void DrawScars(NPC npc, SpriteBatch spriteBatch, bool aboutToExplode)
        {
            if (_scarCount == 0)
                return;

            float size = MathHelper.Clamp(Math.Min(npc.width, npc.height) / 40f, 0.7f, 1.6f);
            float flicker = aboutToExplode ? 0.75f + 0.25f * (float)Math.Sin(Main.GameUpdateCount * 0.9f) : 0f;
            SoAVfx.BeginPixelImmediate(spriteBatch);
            for (int i = 0; i < _scarCount; i++)
            {
                ref Scar scar = ref _scars[i];
                float heat = Math.Max(ScarMinHeat, 1f - (Main.GameUpdateCount - scar.Born) / ScarCoolTicks);
                float mul = size * (scar.Heavy ? ScarHeavyMul : 1f);
                LavaClawFx.DrawScar(npc.Center + scar.Offset + new Vector2(0f, npc.gfxOffY), scar.Angle, Math.Max(heat, flicker),
                    ScarLength * mul, ScarSpacing * mul, ScarWidth * mul, i * 0.37f % 1f);
            }
            SoAVfx.EndPixelBatch(spriteBatch);
        }
    }
}
