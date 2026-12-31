using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Systems.BlackForest;
using SoADev.Common.Utils;
using SoADev.Common.Weapons;

namespace SoADev.Content.Projectiles
{
    // Ловушка из обманного пузыря (FalseBubble). Пузырь с огоньком внутри срывается с удочки (FalseBubbleRod), летит на место
    // и раздувается, огонёк гаснет; дальше он висит, как у
    // Обманки, и подтягивает врагов. Чем ближе добыча, тем яснее за пузырём глаз и зубы. Кто коснулся, на того из темноты
    // бросается пасть: кусает всех, кто в неё попал, раз и насмерть для самой ловушки.
    // ai[0] — тики с укуса, 0 — ждёт. ai[1] — сторона, с которой придёт пасть. Пузырь рисует AirBubbles
    public class FalseBubbleTrap : ModProjectile, IBubbleDecoy
    {
        private const int LifeTicks = 1800, GrowTicks = 22, PopTicks = 15;
        private const int CastLeast = 10, CastMost = 26;
        private const float CastPxPerTick = 20f;
        private const int BiteAt = 8, BiteTicks = 7, SnapTicks = 38;
        private const float TouchRange = 24f, LureRange = 300f, LurePull = 0.22f, MenaceRange = 190f;
        private const int BiteSize = 96;
        private static readonly Vector3 Light = new(0.06f, 0.15f, 0.19f);
        internal static readonly Color BubbleColor = new(190, 235, 255), MoteColor = new(255, 150, 104);
        private static readonly Color MotePale = new(255, 226, 180);
        internal const float CastGrowth = 0.4f;       // таким он висит на удочке и летит

        // ---------- Пасть ----------
        // Кадры Обманки: раскрывается, раскрыта, полузакрыта, сомкнута. Нарисована мордой влево
        private const int FrameW = 112, FrameH = 84;
        private const int OpeningFrame = 5, OpenFrame = 6, ClosingFrame = 7, ShutFrame = 8;
        private static readonly Vector2 Lurk = new(84f, 34f), Strike = new(34f, 2f), Leave = new(92f, 40f);     // от пузыря до середины рыбы
        private static readonly Color Bone = new(252, 240, 214), BoneShade = new(196, 164, 158), Gum = new(206, 70, 82), Blood = new(150, 30, 52);
        private const int FangHalf = 21, FangStep = 6, FangTicks = 13;

        private static Asset<Texture2D> _glow;

        public override string Texture => "SoADev/Content/NPCs/Enemies/Fibber";

        public override void Load() => _glow = ModContent.Request<Texture2D>(Texture + "_Glow");
        public override void Unload() => _glow = null;

        private ref float Snap => ref Projectile.ai[0];
        private ref float Side => ref Projectile.ai[1];
        private int Age => LifeTicks - Projectile.timeLeft;
        private float Growth => MathHelper.Clamp((Age - _castTicks) / (float)GrowTicks, 0f, 1f);
        private float _menace;                         // 0 — никого, 1 — вот-вот
        private Vector2 _from;                         // откуда сорвался; каждый видит свою удочку
        private int _castTicks;                        // 0 — ещё не считали

        public override void SetStaticDefaults() => ProjectileID.Sets.NoLiquidDistortion[Type] = true;

        public override void SetDefaults()
        {
            Projectile.width = Projectile.height = 40;
            Projectile.friendly = true;
            Projectile.DamageType = DamageClass.Generic;
            Projectile.penetrate = -1;
            Projectile.timeLeft = LifeTicks;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = -1;
        }

        public override bool? CanDamage() => Snap >= BiteAt && Snap < BiteAt + BiteTicks ? null : false;

        public override void ModifyDamageHitbox(ref Rectangle hitbox) => hitbox.Inflate((BiteSize - hitbox.Width) / 2, (BiteSize - hitbox.Height) / 2);

        public override void ModifyHitNPC(NPC target, ref NPC.HitModifiers modifiers) => modifiers.HitDirectionOverride = Side >= 0f ? 1 : -1;

        #region Поведение

        public override void AI()
        {
            if (Snap > 0f)
            {
                Bite();
                return;
            }
            if (Flying)
            {
                Cast();
                return;
            }
            Lighting.AddLight(Projectile.Center, Light * Growth);
            if (Growth < 1f)
                return;

            NPC closest = null;
            float least = LureRange;
            foreach (NPC npc in Main.ActiveNPCs)
            {
                if (!npc.CanBeChasedBy(Projectile) || !npc.wet)
                    continue;
                Vector2 to = Projectile.Center - npc.Center;
                float away = Vector2.Distance(Projectile.Center, npc.Hitbox.ClosestPointInRect(Projectile.Center));
                if (away < TouchRange)
                {
                    if (Projectile.owner == Main.myPlayer)
                        Close(npc);
                    return;
                }
                if (away >= LureRange)
                    continue;
                if (away < least)
                    (closest, least) = (npc, away);
                if (!npc.boss && npc.knockBackResist > 0f)
                    npc.velocity += to.SafeNormalize(Vector2.Zero) * LurePull;
            }
            float menace = closest == null ? 0f : MathHelper.Clamp(1f - (least - TouchRange) / MenaceRange, 0f, 1f);
            // Пока никого не видно, пасть заходит с той стороны, откуда плывёт добыча
            if (_menace < 0.05f && closest != null)
                Side = closest.Center.X < Projectile.Center.X ? -1f : 1f;
            _menace += (menace - _menace) * 0.12f;
            Beckon(closest != null);
        }

        // Летит ли ещё. Рисуют пузырь и до первого тика ИИ, поэтому начало пути ищется здесь
        private bool Flying
        {
            get
            {
                if (_castTicks == 0)
                {
                    Player owner = Main.player[Projectile.owner];
                    _from = HeldProjectiles.FindHoldout<FalseBubbleRod>(owner)?.BubbleAt ?? owner.MountedCenter;
                    _castTicks = (int)MathHelper.Clamp(Vector2.Distance(_from, Projectile.Center) / CastPxPerTick, CastLeast, CastMost);
                }
                return Age <= _castTicks;
            }
        }

        // Пузырь летит с удочки дугой и вязнет в воде у цели. Сам снаряд уже на месте
        private Vector2 MoteAt(float age)
        {
            float t = SoAEasing.QuadOut(MathHelper.Clamp(age / _castTicks, 0f, 1f));
            float arch = Math.Min(Vector2.Distance(_from, Projectile.Center) * 0.18f, 50f) * Main.player[Projectile.owner].gravDir;
            return Vector2.Lerp(_from, Projectile.Center, t) - new Vector2(0f, MathF.Sin(t * MathHelper.Pi) * arch);
        }

        private void Cast()
        {
            Vector2 at = MoteAt(Age);
            Lighting.AddLight(at, MoteColor.ToVector3() * 0.35f);
            if (Main.dedServ)
                return;
            if (Age % 2 == 0)
                SoAParticles.SpawnBubble(at, Main.rand.NextVector2Circular(0.5f, 0.5f), Main.rand.NextFloat(2f, 4f), BubbleColor, 34);
            if (Age != _castTicks)
                return;
            SoundEngine.PlaySound(SoundID.Item86 with { Pitch = -0.3f, Volume = 0.6f }, at);
            for (int i = 0; i < 8; i++)
            {
                Vector2 way = (MathHelper.TwoPi * i / 8f).ToRotationVector2();
                SoAParticles.SpawnDroplet(at + way * 4f, way * Main.rand.NextFloat(1.2f, 2.6f), i % 2 == 0 ? MoteColor : MotePale, 2f, 22, 0.02f, 0.9f);
            }
        }

        // Воду тянет к пузырю: видно, что он манит
        private void Beckon(bool seen)
        {
            if (Main.dedServ || !Main.rand.NextBool(seen ? 4 : 10))
                return;
            Vector2 way = Main.rand.NextVector2Unit();
            float from = Main.rand.NextFloat(44f, 84f);
            SoAParticles.SpawnDroplet(Projectile.Center + way * from, -way.RotatedBy(0.5f) * from * 0.045f, seen && Main.rand.NextBool(3) ? MoteColor : BubbleColor,
                2f, 26, 0f, 0.985f);
        }

        private void Close(NPC npc)
        {
            Snap = 1f;
            // Уже показала зубы — оттуда и бросится
            if (_menace < 0.05f || Side == 0f)
                Side = npc.Center.X >= Projectile.Center.X ? 1f : -1f;
            Projectile.velocity = Vector2.Zero;
            Projectile.netUpdate = true;
        }

        private void Bite()
        {
            Projectile.timeLeft = Math.Max(Projectile.timeLeft, 2);
            if (Snap == 1f && !Main.dedServ)
            {
                SoundEngine.PlaySound(SoundID.Item54 with { Pitch = -0.9f, Volume = 0.8f }, Projectile.Center);
                for (int i = 0; i < 12; i++)
                {
                    Vector2 way = Main.rand.NextVector2CircularEdge(1f, 1f);
                    SoAParticles.SpawnBubble(Projectile.Center + way * 26f, -way * Main.rand.NextFloat(1f, 2.6f), Main.rand.NextFloat(3f, 7f), BubbleColor, 34);
                }
            }
            if (Snap == BiteAt && !Main.dedServ)
                Crunch();
            if (++Snap > SnapTicks)
                Projectile.Kill();
        }

        private void Crunch()
        {
            Vector2 at = Projectile.Center;
            SoundEngine.PlaySound(SoundID.NPCHit2 with { Pitch = -0.55f, Volume = 1f }, at);
            SoundEngine.PlaySound(SoundID.Item1 with { Pitch = -0.7f, Volume = 0.8f }, at);
            SoAImpactFx.Arc(at, BiteSize * 1.7f, Bone, Blood, 12);
            SoAParticles.AddLight(at, MoteColor, 0.7f, 10);
            for (int i = 0; i < 14; i++)
                SoAParticles.SpawnDroplet(at + Main.rand.NextVector2Circular(16f, 10f), new Vector2(Side * Main.rand.NextFloat(0.5f, 6f), Main.rand.NextFloat(-3.4f, 3.4f)),
                    i % 3 == 0 ? Gum : Blood, i % 4 == 0 ? 4f : 2f, Main.rand.Next(24, 44), 0.04f, 0.91f);
            for (int i = 0; i < 6; i++)
                SoAParticles.SpawnShard(at, new Vector2(Side * Main.rand.NextFloat(-1f, 4f), Main.rand.NextFloat(-3f, 2f)), Bone, Main.rand.NextFloat(4f, 7f), 34);
            for (int i = 0; i < 10; i++)
                SoAParticles.SpawnBubble(at, Main.rand.NextVector2Circular(4f, 3f), Main.rand.NextFloat(3f, 7f), BubbleColor, 50);
            ScreenShake.Punch(at, new Vector2(Side, 0.2f), 3.5f, 8f, 9, uniqueIdentity: "SoAFalseBubble");
        }

        // Снят новым или выдохся: просто лопается
        public override void OnKill(int timeLeft)
        {
            if (Main.dedServ || Snap > 0f)
                return;
            Vector2 at = Flying ? MoteAt(Age) : Projectile.Center;
            SoundEngine.PlaySound(SoundID.Item54 with { Pitch = -0.5f, Volume = 0.6f }, at);
            for (int i = 0; i < 10; i++)
                SoAParticles.SpawnBubble(at, Main.rand.NextVector2Circular(2.5f, 2.5f), Main.rand.NextFloat(3f, 6f), BubbleColor, 40);
        }

        #endregion

        #region Рисунок

        public bool TryGetBubble(out Vector2 center, out float growth, out int pop)
        {
            bool flying = Flying;
            center = flying ? MoteAt(Age) : Projectile.Center + new Vector2(MathF.Sin((Age - _castTicks) * 0.03f) * 2f, 0f);
            growth = MathHelper.Lerp(CastGrowth, 1f, Growth);
            pop = (int)Snap;
            return Snap <= PopTicks;
        }

        public override bool PreDraw(ref Color lightColor)
        {
            if (Snap <= 0f)
            {
                if (Flying)
                    DrawMote();
                else if (_menace > 0.03f)
                    DrawLurker(lightColor);
                return false;
            }
            DrawFish(lightColor);
            if (Snap >= BiteAt - 5 && Snap < BiteAt - 5 + FangTicks)
                DrawFangs(Snap - (BiteAt - 5));
            return false;
        }

        // Огонёк внутри летящего пузыря и его хвост
        private void DrawMote()
        {
            Span<Vector2> tail = stackalloc Vector2[6];
            for (int i = 0; i < tail.Length; i++)
                tail[i] = MoteAt(Age - i * 0.9f);
            CellStroke.Draw(Main.spriteBatch, tail, t => t < 0.45f ? 2 : 1, _ => MoteColor);
            Vector2 at = new Vector2(MathF.Floor(tail[0].X / 2f), MathF.Floor(tail[0].Y / 2f)) * 2f - Main.screenPosition;
            Cell(at, -2f, -1f, 4f, 2f, MoteColor);
            Cell(at, -1f, -2f, 2f, 4f, MoteColor);
            Cell(at, -1f, -1f, 2f, 2f, MotePale);
        }

        private static Vector2 Offset(Vector2 offset, float side) => new(-side * offset.X, offset.Y);

        // Добыча близко: из темноты проступают глаз и зубы, за ними едва видный силуэт
        private void DrawLurker(Color light)
        {
            float shake = _menace > 0.7f ? MathF.Sin(Main.GameUpdateCount * 0.9f) * 1.2f : 0f;
            Vector2 at = Projectile.Center + Offset(Lurk + new Vector2(shake - 8f * _menace, MathF.Sin(Main.GameUpdateCount * 0.05f) * 3f), Side);
            int frame = _menace > 0.75f ? OpenFrame : _menace > 0.45f ? OpeningFrame : 4;
            DrawFrame(at, frame, light * (0.55f * _menace), Color.White * Math.Min(1f, _menace * 1.8f));
        }

        private void DrawFish(Color light)
        {
            Color seen = Color.Lerp(light, Color.White, 0.5f);
            if (Snap < BiteAt)
            {
                // Рывок: за рыбой остаются три её тени
                for (int i = 3; i >= 0; i--)
                {
                    float t = SoAEasing.CubicIn(MathHelper.Clamp((Snap - i * 1.1f) / BiteAt, 0f, 1f));
                    float show = Math.Min(1f, 0.35f + Snap / BiteAt) * (i == 0 ? 1f : 0.26f - 0.06f * i);
                    DrawFrame(Projectile.Center + Offset(Vector2.Lerp(Lurk, Strike, t), Side), OpenFrame, seen * show, Color.White * show);
                }
                return;
            }
            float since = Snap - BiteAt, gone = SoAEasing.QuadIn(MathHelper.Clamp((since - 8f) / (SnapTicks - BiteAt - 8f), 0f, 1f));
            // Сомкнула и мотнула головой, потом пятится в темноту
            Vector2 jerk = new(MathF.Exp(-since / 3f) * -12f, MathF.Sin(since * 1.3f) * 5f * MathF.Exp(-since / 5f));
            DrawFrame(Projectile.Center + Offset(Vector2.Lerp(Strike, Leave, gone) + jerk, Side), since < 2f ? ClosingFrame : ShutFrame, seen * (1f - gone), Color.White * (1f - gone));
        }

        private void DrawFrame(Vector2 at, int frame, Color body, Color glow)
        {
            var source = new Rectangle(0, frame * FrameH, FrameW, FrameH);
            SpriteEffects flip = Side > 0f ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
            Vector2 corner = (at - Main.screenPosition).Floor();
            Main.EntitySpriteDraw(TextureAssets.Projectile[Type].Value, corner, source, body, 0f, source.Size() / 2f, 1f, flip);
            Main.EntitySpriteDraw(_glow.Value, corner, source, SoAVfx.Additive(glow), 0f, source.Size() / 2f, 1f, flip);
        }

        // След зубов: две дуги сходятся, смыкаются и рассыпаются через клетку. Зубы разной длины, верхний ряд сбит относительно нижнего
        private void DrawFangs(float tick)
        {
            float shut = SoAEasing.QuadIn(Math.Min(tick / 5f, 1f)), gone = MathHelper.Clamp((tick - 7f) / (FangTicks - 7f), 0f, 1f);
            float gap = MathHelper.Lerp(23f, -3f, shut);                          // от середины до дёсен, в клетках
            var center = new Vector2(MathF.Floor(Projectile.Center.X / 2f), MathF.Floor(Projectile.Center.Y / 2f)) * 2f - Main.screenPosition;
            for (int x = -FangHalf; x <= FangHalf; x++)
            {
                float bow = 1f - x * x / (float)((FangHalf + 2) * (FangHalf + 2));
                for (int row = -1; row <= 1; row += 2)
                {
                    int place = x + FangHalf + (row > 0 ? 3 : 0), tooth = place / FangStep, inside = Math.Abs(place % FangStep - FangStep / 2);
                    float height = (FangStep / 2 - inside) * (2.1f + 0.7f * MathF.Sin(tooth * 2.3f + row)) * (0.45f + 0.55f * bow);
                    int length = (int)MathF.Round(height);
                    if (gone > 0f && (tooth * 7 + inside * 3 + row) % 5 < gone * 6f)
                        continue;
                    // Дёсны выгнуты наружу, зубы смотрят внутрь
                    float root = gap * 0.55f + 11f * bow;
                    float top = row < 0 ? -root - 1f : root - length;
                    if (length > 0)
                        Cell(center, x, top + (row < 0 ? 1f : 0f), 1f, length, inside == 0 || x % FangStep == 0 ? Bone : inside == 1 ? Bone : BoneShade);
                    Cell(center, x, row < 0 ? top - 1f : root, 1f, 2f, bow > 0.25f ? Gum : Blood);
                }
            }
        }

        private static void Cell(Vector2 center, float x, float y, float w, float h, Color color)
            => Main.spriteBatch.Draw(TextureAssets.MagicPixel.Value, center + new Vector2(x, MathF.Round(y)) * 2f, CellStroke.Pixel, color, 0f, Vector2.Zero,
                new Vector2(w, h) * 2f, SpriteEffects.None, 0f);

        #endregion
    }
}
