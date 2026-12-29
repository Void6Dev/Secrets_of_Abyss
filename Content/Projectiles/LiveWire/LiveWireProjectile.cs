using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.Audio;
using Terraria.Utilities;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Content.Buffs;
using SoADev.Content.Items.Weapons;

namespace SoADev.Content.Projectiles
{
    // Удар кнута-угря. Рисуется по точкам ванильного кнута: хвост в руке, тело, голова на конце.
    // Лист спрайта вертикальный, кадры сверху вниз: хвост, три куска тела, голова.
    // Голова смотрит вниз — по ходу кнута.
    // Электричество (только вид, у всех клиентов):
    //   взмах  — по телу от руки к голове бежит разряд: короткие пиксельные дуги вдоль угря
    //            (PixelLightning) и мелкие дуги в случайных местах, голова светится и сыплет искрами;
    //   щелчок — когда угорь вытянут (CrackAt взмаха, ванильный звук щелчка раньше — угорь ещё
    //            свёрнут над головой) на голове вспышка, лучи-разряды веером по ходу, искры и треск;
    //   удар   — искры и вспышка на враге
    // ai[1] — прирост длины от откорма (LiveWire.Growth): длиннее и дальность, и число звеньев,
    // чтобы куски угря не растягивались
    public class LiveWireProjectile : ModProjectile
    {
        private const int Segments = 18;
        private const float RangeMultiplier = 1.05f;
        private const int TagTicks = 240;
        private const float MultiHitFalloff = 0.6f;

        private const int FrameWidth = 14;
        private static readonly Rectangle TailFrame = new(0, 0, FrameWidth, 22);
        private static readonly Rectangle BodyFrameA = new(0, 22, FrameWidth, 14);
        private static readonly Rectangle BodyFrameB = new(0, 36, FrameWidth, 14);
        private static readonly Rectangle BodyFrameC = new(0, 50, FrameWidth, 14);
        private static readonly Rectangle HeadFrame = new(0, 64, FrameWidth, 20);
        // Хвост держат за середину, остальные куски цепляются верхним краем
        private static readonly Vector2 TailOrigin = new(FrameWidth / 2f, 8f);
        private static readonly Vector2 SegmentOrigin = new(FrameWidth / 2f, 2f);

        public static readonly Color ArcCore = new(235, 250, 255);
        public static readonly Color ArcEdge = new(110, 190, 255);
        public static readonly Color ArcHalo = new(60, 120, 255, 110);
        public static readonly Color SparkColor = new(190, 235, 255);

        private const float ChargeShown = 0.15f;       // ниже — дуг на теле нет
        private const int ArcSpan = 3;                  // дуга накрывает столько звеньев
        private const int ArcFlickerTicks = 2;          // форма дуги меняется раз в столько тиков
        private const float CrackAt = 0.65f;
        private const int CrackFlashTicks = 5;
        private const int CrackRays = 3;
        private const float CrackRayLength = 30f;
        private const float HeadGlowSize = 30f;

        private readonly List<Vector2> _points = [];
        private int _crackLife;
        private int _crackSeed;
        private Vector2 _crackDir;

        private Item _sourceItem;

        private float Timer => Projectile.ai[0];
        private float Growth => Projectile.ai[1];

        public override string Texture => "SoADev/Content/Projectiles/LiveWire/LiveWireProjectile";

        public override void SetStaticDefaults()
        {
            ProjectileID.Sets.IsAWhip[Type] = true;
        }

        public override void SetDefaults()
        {
            Projectile.DefaultToWhip();
            Projectile.WhipSettings.Segments = Segments;
            Projectile.WhipSettings.RangeMultiplier = RangeMultiplier;
        }

        public override void OnSpawn(IEntitySource source)
        {
            if (source is EntitySource_ItemUse use)
                _sourceItem = use.Item;
        }

        public override bool PreAI()
        {
            Projectile.WhipSettings.RangeMultiplier = RangeMultiplier * (1f + Growth);
            Projectile.WhipSettings.Segments = (int)MathF.Round(Segments * (1f + Growth));
            return true;
        }

        // Заряд взмаха 0..1: как раздувание головы у ванильных кнутов
        private float Charge()
        {
            Projectile.GetWhipSettings(Projectile, out float timeToFlyOut, out _, out _);
            float swing = Timer / timeToFlyOut;
            return Utils.GetLerpValue(0.1f, 0.7f, swing, true) * Utils.GetLerpValue(0.9f, 0.7f, swing, true);
        }

        public override void AI()
        {
            if (Main.dedServ)
                return;
            _points.Clear();
            Projectile.FillWhipControlPoints(Projectile, _points);
            if (_points.Count < 2)
                return;
            Vector2 tip = _points[^1];
            Vector2 tipDir = (tip - _points[^2]).SafeNormalize(Vector2.UnitY);
            float charge = Charge();

            Projectile.GetWhipSettings(Projectile, out float timeToFlyOut, out _, out _);
            if ((int)Timer == (int)(timeToFlyOut * CrackAt))
                Crack(tip, tipDir);
            if (_crackLife > 0)
                _crackLife--;

            // Голова светит и сыплет искрами, пока кнут летит
            Lighting.AddLight(tip, ArcEdge.ToVector3() * (0.25f + 0.55f * charge));
            if (charge > ChargeShown && Main.rand.NextFloat() < charge * 0.7f)
                SoAParticles.SpawnStreak(tip, tipDir.RotatedByRandom(1.2f) * Main.rand.NextFloat(1.5f, 4f), SparkColor,
                    2f, 0.12f, Main.rand.Next(8, 14), 2f);
            if (Main.rand.NextBool(4))
            {
                Dust spark = Dust.NewDustPerfect(tip, DustID.Electric, Main.rand.NextVector2Circular(1.5f, 1.5f), 0, default, 0.6f);
                spark.noGravity = true;
            }
        }

        // Щелчок: вспышка на голове, лучи-разряды веером по ходу кнута, искры, треск
        private void Crack(Vector2 tip, Vector2 tipDir)
        {
            _crackLife = CrackFlashTicks;
            _crackSeed = Main.rand.Next(1 << 20);
            _crackDir = tipDir;
            SoAImpactFx.Burst(tip, 24f, ArcCore, ArcEdge, 6);
            SoAParticles.AddLight(tip, ArcEdge, 1.1f, 8);
            for (int i = 0; i < 6; i++)
                SoAParticles.SpawnStreak(tip, tipDir.RotatedByRandom(1.4f) * Main.rand.NextFloat(3f, 6.5f), SparkColor,
                    2f, 0.15f, Main.rand.Next(10, 18), 2f);
            SoundEngine.PlaySound(SoundID.Item93 with { Volume = 0.25f, Pitch = 0.5f, PitchVariance = 0.2f }, tip);
        }

        public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone)
        {
            target.AddBuff(ModContent.BuffType<LiveWireTag>(), TagTicks);
            Main.player[Projectile.owner].MinionAttackTargetNPC = target.whoAmI;
            Projectile.damage = (int)(Projectile.damage * MultiHitFalloff);
            if (target.life <= 0 && Projectile.owner == Main.myPlayer && _sourceItem?.ModItem is LiveWire wire)
                wire.Feed(Main.player[Projectile.owner], target);
            if (Main.dedServ)
                return;

            // Разряд по врагу: вспышка в точке удара и искры во все стороны
            Vector2 at = _points.Count > 0 ? Vector2.Clamp(_points[^1], target.TopLeft, target.BottomRight) : target.Center;
            SoAImpactFx.Burst(at, 22f, ArcCore, ArcEdge, 5);
            for (int i = 0; i < 4; i++)
                SoAParticles.SpawnStreak(at, Main.rand.NextVector2Unit() * Main.rand.NextFloat(2f, 4.5f), SparkColor,
                    2f, 0.15f, Main.rand.Next(8, 14), 2f);
            for (int i = 0; i < 4; i++)
            {
                Dust spark = Dust.NewDustDirect(target.position, target.width, target.height, DustID.Electric, 0f, 0f, 0, default, 0.7f);
                spark.noGravity = true;
                spark.velocity *= 1.5f;
            }
        }

        public override bool PreDraw(ref Color lightColor)
        {
            List<Vector2> points = [];
            Projectile.FillWhipControlPoints(Projectile, points);

            Texture2D texture = TextureAssets.Projectile[Type].Value;
            SpriteEffects flip = Projectile.spriteDirection < 0 ? SpriteEffects.None : SpriteEffects.FlipHorizontally;
            Projectile.GetWhipSettings(Projectile, out float timeToFlyOut, out _, out _);
            float swing = Timer / timeToFlyOut;

            Vector2 position = points[0];
            for (int i = 0; i < points.Count - 1; i++)
            {
                Rectangle frame;
                Vector2 origin = SegmentOrigin;
                float scale = 1f;
                bool body = false;
                if (i == 0)
                {
                    frame = TailFrame;
                    origin = TailOrigin;
                }
                else if (i == points.Count - 2)
                {
                    frame = HeadFrame;
                    // Голова чуть раздувается на пике взмаха, как у ванильных кнутов
                    scale = MathHelper.Lerp(0.9f, 1.25f,
                        Utils.GetLerpValue(0.1f, 0.7f, swing, true) * Utils.GetLerpValue(0.9f, 0.7f, swing, true));
                }
                else
                {
                    int segments = Projectile.WhipSettings.Segments;
                    frame = i > segments * 2 / 3 ? BodyFrameC : i > segments / 3 ? BodyFrameB : BodyFrameA;
                    body = true;
                }

                Vector2 toNext = points[i + 1] - points[i];
                float rotation = toNext.ToRotation() - MathHelper.PiOver2;
                // Вытянутый кнут расставляет точки дальше длины куска — тело тянем до следующей,
                // иначе угорь рвётся на пунктир
                var drawScale = new Vector2(scale);
                if (body)
                    drawScale.Y = MathHelper.Max(1f, (toNext.Length() + 1f) / (frame.Height - origin.Y));
                Color color = Lighting.GetColor(points[i].ToTileCoordinates());
                Main.EntitySpriteDraw(texture, position - Main.screenPosition, frame, color, rotation, origin, drawScale, flip);
                position += toNext;
            }

            DrawElectricity(points, swing);
            return false;
        }

        // Дуги по телу, свечение головы и лучи щелчка — поверх угря, аддитивом (A = 0)
        private void DrawElectricity(List<Vector2> points, float swing)
        {
            if (points.Count < ArcSpan + 2)
                return;
            float charge = Charge();
            Vector2 tip = points[^1];
            int flicker = (int)Timer / ArcFlickerTicks;
            int seedBase = Projectile.identity * 131 + flicker * 17;

            if (charge > ChargeShown)
            {
                Color core = SoAVfx.Additive(ArcCore) * charge;
                Color edge = SoAVfx.Additive(ArcEdge) * (0.8f * charge);
                // Бегущий разряд: от руки к голове за первую половину взмаха
                int last = points.Count - 1 - ArcSpan;
                int run = (int)MathHelper.Clamp(swing * 2f * last, 0f, last);
                PixelLightning.Draw(points[run], points[run + ArcSpan], seedBase, core, edge, 6f, 4f, 0.15f);
                // И случайная дуга где-то на теле
                int random = new UnifiedRandom(seedBase).Next(1, last);
                PixelLightning.Draw(points[random], points[random + ArcSpan], seedBase + 5, core * 0.8f, edge * 0.7f, 6f, 4f, 0f);

                Texture2D glow = SoAVfx.SoftGlow;
                Main.EntitySpriteDraw(glow, tip - Main.screenPosition, null, SoAVfx.Additive(ArcEdge) * (0.45f * charge), 0f,
                    glow.Size() / 2f, HeadGlowSize / glow.Width, SpriteEffects.None, 0);
            }

            if (_crackLife <= 0)
                return;
            float flash = _crackLife / (float)CrackFlashTicks;
            for (int i = 0; i < CrackRays; i++)
            {
                float spread = (i - (CrackRays - 1) / 2f) * 0.7f;
                float length = CrackRayLength * (0.7f + 0.3f * ((i + _crackSeed) % 3) / 2f);
                Vector2 end = tip + _crackDir.RotatedBy(spread) * length;
                PixelLightning.Draw(tip, end, _crackSeed + i * 7, SoAVfx.Additive(ArcCore) * flash, SoAVfx.Additive(ArcEdge) * flash,
                    7f, 5f, 0.3f, width: 1, halo: ArcHalo * flash);
            }
        }
    }
}
