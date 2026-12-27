using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Common.Graphics;
using SoA.Common.Graphics.Particles;
using SoA.Common.Utils;

namespace SoA.Content.NPCs.Bosses
{
    // Рисунок червя. Листы собирает ~/.cache/soa-art/lava_beast/export.py, пиксель арта — 2x2:
    //   _Rings  — 26 колец по столбцам; строки: камень, раздутое 1–3, треснувшее, голая лава, ряд к хвосту;
    //   _Head   — голова, голова накалённая, крючья: дальние верхний и нижний, ближние верхний и нижний;
    //   _Feeler — девять звеньев усика и уголёк; верхняя строка — контур, нижняя — заливка;
    //   _Glow   — только лавовые пиксели тех же листов: горят и в темноте
    public partial class LavaWorm
    {
        private const int RingWidth = 132, RingHeight = 40;
        private const int RowStone = 0, RowCracked = 4, RowBare = 5, RowTapered = 6;
        private const int SwollenColumns = 16;
        private const int HeadWidth = 132, HeadHeight = 128;
        private const int FrameHead = 0, FrameHot = 1, FrameFarUp = 2, FrameFarLow = 3, FrameNearUp = 4, FrameNearLow = 5;
        private const int LinkWidth = 20, LinkHeight = 16;
        private static readonly Vector2 NeckInHead = new(76f, 72f);
        private static readonly Vector2 LinkOrigin = new(2f, 8f);
        private static readonly Vector2 TailOrigin = new(24f, 4f);
        private static readonly Vector2 NearUpHook = new(28f, 0f), NearLowHook = new(-9f, 28f);
        private static readonly Vector2 FarUpHook = new(12f, -16f), FarLowHook = new(-24f, 12f);
        // Голова нарисована взглядом сюда
        private static readonly float DrawnAngle = MathF.Atan2(-8f, -10f);

        internal static readonly Color EmberColor = new(251, 122, 18);
        private static readonly Color LavaLight = new(255, 120, 40);
        private static readonly Color Ash = new(98, 86, 92);

        private static Asset<Texture2D> _ringSheet, _ringGlow, _headSheet, _headGlow, _tailSheet, _feelerSheet;

        public override void Load()
        {
            if (Main.dedServ)
                return;
            _ringSheet = ModContent.Request<Texture2D>(Texture + "_Rings");
            _ringGlow = ModContent.Request<Texture2D>(Texture + "_Rings_Glow");
            _headSheet = ModContent.Request<Texture2D>(Texture + "_Head");
            _headGlow = ModContent.Request<Texture2D>(Texture + "_Head_Glow");
            _tailSheet = ModContent.Request<Texture2D>(Texture + "_Tail");
            _feelerSheet = ModContent.Request<Texture2D>(Texture + "_Feeler");
        }

        public override void Unload()
            => _ringSheet = _ringGlow = _headSheet = _headGlow = _tailSheet = _feelerSheet = null;

        // ---------- усики ----------

        private const int Feelers = 3, FeelerPoints = 10;
        private const float MaxLinkBend = 0.46f;

        // Форма усиков при голове, от шеи; в засаде вместо неё — веер вверх (FanRoot, FanLean)
        private static readonly Vector2[][] FeelerRest =
        [
            Even([new(8, -10), new(20, -22), new(22, -36), new(13, -47)]),
            Even([new(-10, 10), new(-18, 24), new(-15, 38), new(-24, 48)]),
            Even([new(12, -6), new(27, -14), new(36, -27), new(34, -42)]),
        ];
        private static readonly float[] FanRoot = [-10f, -24f, 14f], FanLean = [-1f, -22f, 20f];

        private Vector2[,] _feelers, _feelerSpeed;
        private int _feelerSide;
        private float _lurkShare;       // 1 — усики стоят над лавой, 0 — висят при голове
        private int _drawnTicks;

        private static Vector2[] Even(Vector2[] shape)
        {
            Vector2[] path = Smooth(shape, 12);
            var points = new Vector2[FeelerPoints];
            for (int i = 0; i < FeelerPoints; i++)
                points[i] = path[i * (path.Length - 1) / (FeelerPoints - 1)] * 2f;
            return points;
        }

        private void UpdateFeelers()
        {
            float turn = MathHelper.ToRadians(_pose.Angle) - DrawnAngle;
            bool lurking = State is EState.Lurk or EState.Feel;
            _lurkShare = MathHelper.Clamp(_lurkShare + (lurking ? 1f : -0.08f), 0f, 1f);
            float alarm = State == EState.Feel ? SoAEasing.SmoothStep(MathHelper.Clamp((Timer - FeelTicks * 0.55f) / 16f, 0f, 1f)) : 0f;
            float time = _drawnTicks;

            bool fresh = _feelers == null || _feelerSide != _side;
            _feelers ??= new Vector2[Feelers, FeelerPoints];
            _feelerSpeed ??= new Vector2[Feelers, FeelerPoints];
            _feelerSide = _side;

            Span<float> links = stackalloc float[FeelerPoints];
            for (int k = 0; k < Feelers; k++)
            {
                Vector2 previousGoal = default;
                for (int i = 0; i < FeelerPoints; i++)
                {
                    float u = i / (FeelerPoints - 1f);
                    Vector2 hanging = _pose.Head + FeelerRest[k][i].RotatedBy(turn)
                        + new Vector2(MathF.Sin(time * 0.0875f + k * 1.7f - u * 2.2f) * 5f, MathF.Cos(time * 0.071f + k - u * 2f) * 4f) * u;
                    // Засада: веер вверх; почуял — весь клонится к игроку и дрожит
                    float sway = MathF.Sin(time * 0.08f + k * 2.1f - u * 2.6f) * 9f * u + alarm * MathF.Sin(time * 0.75f + k) * 2.4f * u;
                    Vector2 standing = _pose.Head + new Vector2(FanRoot[k] * (1f - u * 0.2f) + FanLean[k] * u + sway - alarm * 34f * u * u,
                        -12f - u * (116f - 14f * k) + alarm * 16f * u * u);
                    Vector2 goal = Vector2.Lerp(hanging, standing, _lurkShare);
                    links[i] = i == 0 ? 0f : Vector2.Distance(goal, previousGoal);
                    previousGoal = goal;

                    if (fresh || i == 0)
                    {
                        _feelers[k, i] = goal;
                        _feelerSpeed[k, i] = Vector2.Zero;
                        continue;
                    }
                    _feelerSpeed[k, i] = (_feelerSpeed[k, i] + (goal - _feelers[k, i]) * (0.13f - 0.08f * u)) * (0.74f + 0.07f * u);
                    _feelers[k, i] += _feelerSpeed[k, i];
                }
                StraightenFeeler(k, links);
            }
        }

        // Длина звеньев постоянна, а сустав не гнётся круче MaxLinkBend
        private void StraightenFeeler(int k, Span<float> links)
        {
            float heading = 0f;
            for (int i = 1; i < FeelerPoints; i++)
            {
                float wanted = (_feelers[k, i] - _feelers[k, i - 1]).ToRotation();
                heading = i == 1 ? wanted : heading + MathHelper.Clamp(MathHelper.WrapAngle(wanted - heading), -MaxLinkBend, MaxLinkBend);
                _feelers[k, i] = _feelers[k, i - 1] + heading.ToRotationVector2() * links[i];
            }
        }

        // ---------- эффекты и звук ----------

        private void UpdateVisuals(Player target)
        {
            _drawnTicks++;
            UpdateFeelers();
            GlowOnWorld();

            switch (State)
            {
                case EState.Feel:
                    if (Passed(2f) && FeelTicks == FirstFeelTicks)
                        Play(SoundID.DD2_EtherianPortalOpen with { Pitch = -0.9f, Volume = 0.5f }, _base);
                    if (Timer > FeelTicks - BoilTicks - 6)
                        Boil(_base, 3);
                    else if (Main.rand.NextBool(9))
                        Boil(_base, 1);
                    if (Passed(FeelTicks - BoilTicks))
                        Play(SoundID.DD2_OgreGroundPound with { Pitch = -0.6f, Volume = 0.5f }, _base);
                    break;
                case EState.Burst:
                    if (Passed(2f))
                    {
                        Splash(_base, 1f);
                        Play(SoundID.DD2_BetsyScream with { Pitch = -0.35f, Volume = 0.8f }, _base);
                    }
                    Drip(Timer < 40f ? 0.10f : 0.03f);
                    break;
                case EState.Wind:
                    if (Passed(4f))
                        Play(SoundID.DD2_BetsyWindAttack with { Pitch = -0.2f, Volume = 0.8f }, NPC.Center);
                    SuckSparks();
                    Drip(0.03f);
                    break;
                case EState.Lunge:
                    if (Passed(1f))
                        Play(SoundID.DD2_BetsyWindAttack with { Pitch = 0.4f, Volume = 0.9f }, NPC.Center);
                    break;
                case EState.Hold: HoldEffects(); break;
                case EState.Stuck:
                    if (Passed(1f))
                        GroundHit();
                    if (Param == 0f && MathF.Sin(Timer * 0.175f) > 0.6f && Main.rand.NextBool(3))
                        KickAsh(GripPoint, 1);
                    break;
                case EState.Spit:
                    if (Passed(6f))
                        Play(SoundID.DD2_BetsyFireballShot with { Pitch = -0.8f, Volume = 0.6f }, NPC.Center);
                    if (Timer is > 8f and < 54f)
                        SuckSparks();
                    foreach (int shot in SpitShots)
                        if (Passed(shot))
                            SpitFlash();
                    Drip(0.03f);
                    break;
                case EState.Leap: LeapEffects(); break;
                case EState.Crack: CrackEffects(); break;
                case EState.Sink:
                    if (Param > 0f && Passed(1f))
                        KickAsh(GripPoint, 14);
                    if (Passed((Param > 0f ? PullOutTicks : 0) + SinkTicks - 6))
                        Splash(_base, 0.7f);
                    break;
                default:
                    if (Main.rand.NextBool(14))
                        Boil(_base, 1);
                    break;
            }
        }

        private static void Play(SoundStyle sound, Vector2 at) => SoundEngine.PlaySound(sound with { MaxInstances = 3 }, at);

        private void GlowOnWorld()
        {
            for (int i = 0; i < _rings; i += 3)
                if (Exposed(i))
                    Lighting.AddLight(ToWorld(_ringAt[i]), LavaLight.ToVector3() * (_bare ? 0.9f : 0.55f));
            if (!Hidden)
                Lighting.AddLight(ToWorld(_pose.Head), LavaLight.ToVector3() * (Hot ? 1.1f : 0.6f));
        }

        private bool Hot => State is EState.Wind || State == EState.Burst && Timer < 24f || State == EState.Lunge && Timer < LungeTicks
            || State == EState.Spit && Timer is > 10f and < 106f || State == EState.Leap && Timer < 70f || State == EState.Crack || _bare;

        private static void Boil(Vector2 at, int count)
        {
            for (int i = 0; i < count; i++)
            {
                Vector2 spot = at + new Vector2(Main.rand.NextFloat(-28f, 28f), 2f);
                if (Main.rand.NextBool(3))
                    SoAParticles.SpawnMolten(spot, new Vector2(Main.rand.NextFloat(-1f, 1f), Main.rand.NextFloat(-3.4f, -1.4f)), 2f * Main.rand.Next(1, 3), 50);
                else
                    Dust.NewDustPerfect(spot, DustID.Lava, new Vector2(0f, Main.rand.NextFloat(-2.2f, -0.6f)), 0, default, Main.rand.NextFloat(1.1f, 1.8f));
            }
        }

        private static void Splash(Vector2 at, float power)
        {
            for (int i = 0; i < (int)(46 * power); i++)
            {
                var velocity = new Vector2(Main.rand.NextFloat(-3.4f, 3.4f), Main.rand.NextFloat(-8.5f, -2.5f)) * (0.6f + 0.4f * power);
                SoAParticles.SpawnMolten(at + new Vector2(Main.rand.NextFloat(-34f, 34f), -2f), velocity, 2f * Main.rand.Next(1, 4), 90);
            }
            for (int i = 0; i < 8; i++)
                SoAParticles.SpawnEmber(at + new Vector2(Main.rand.NextFloat(-30f, 30f), -6f), new Vector2(Main.rand.NextFloat(-2f, 2f), Main.rand.NextFloat(-5f, -2f)), EmberColor, 2f, 60);
            SoAParticles.AddLight(at, LavaLight, 2f * power, 18);
            ScreenShake.Punch(at, -Vector2.UnitY, 7f * power, 6f, 18, 900f);
            Play(SoundID.DD2_ExplosiveTrapExplode with { Pitch = -0.5f, Volume = 0.7f * power }, at);
            Play(SoundID.SplashWeak with { Pitch = -0.6f, Volume = power }, at);
        }

        // Лава стекает с тела
        private void Drip(float chance)
        {
            for (int i = 0; i < _rings; i++)
                if (Exposed(i) && Main.rand.NextFloat() < chance)
                    SoAParticles.SpawnMolten(ToWorld(_ringAt[i]) + new Vector2(Main.rand.NextFloat(-22f, 22f), 6f), new Vector2(0f, Main.rand.NextFloat(1f)), 2f, 60);
        }

        private void SuckSparks()
        {
            Vector2 mouth = ToWorld(_pose.Head + Facing(_pose.Angle) * 24f);
            for (int i = 0; i < 2; i++)
            {
                Vector2 from = (Facing(_pose.Angle) * new Vector2(_side, 1f)).RotatedByRandom(0.8f) * Main.rand.NextFloat(44f, 76f);
                SoAParticles.SpawnEmber(mouth + from, -from / 13f, EmberColor, 2f, 14);
            }
        }

        private void HoldEffects()
        {
            if (Passed(1f))
            {
                for (int i = 0; i < 18; i++)
                    SoAParticles.SpawnEmber(GripPoint, Main.rand.NextVector2Circular(6f, 6f), EmberColor, 2f, 26);
                ScreenShake.Punch(GripPoint, Facing(_pose.Angle), 8f, 8f, 14, 900f);
                Play(SoundID.NPCHit41 with { Pitch = -0.6f }, GripPoint);
            }
            if (Passed(40f) || Passed(84f))
                Play(SoundID.DD2_BetsyWindAttack with { Pitch = -0.5f, Volume = 0.6f }, NPC.Center);
            if (Passed(DunkTick))
                Splash(_base + new Vector2(-20f * _side, 0f), 0.9f);
            Drip(0.02f);
        }

        private void GroundHit()
        {
            Vector2 at = GripPoint;
            KickAsh(at, Param > 0f ? 8 : 18);
            ScreenShake.Punch(at, Vector2.UnitY, 6f, 8f, 14, 900f);
            Play(SoundID.DD2_MonkStaffGroundImpact with { Pitch = -0.4f }, at);
            Point tile = at.ToTileCoordinates();
            for (int x = -2; x <= 2; x++)
                for (int y = 0; y < 5; y++)
                    if (WorldGen.SolidTile(tile.X + x, tile.Y + y))
                    {
                        SoAParticles.SpawnTileCrack(tile.X + x, tile.Y + y, 3 - Math.Abs(x), 160, 60);
                        break;
                    }
        }

        private static void KickAsh(Vector2 at, int count)
        {
            for (int i = 0; i < count; i++)
                SoAParticles.SpawnClod(at + new Vector2(Main.rand.NextFloat(-30f, 30f), 14f),
                    new Vector2(Main.rand.NextFloat(-2.4f, 2.4f), Main.rand.NextFloat(-4f, -1f)), Ash, Main.rand.NextBool() ? 4f : 6f, 60);
        }

        private void SpitFlash()
        {
            Vector2 way = Facing(_pose.Angle) * new Vector2(_side, 1f);
            for (int i = 0; i < 12; i++)
                SoAParticles.SpawnMolten(GripPoint, way.RotatedByRandom(0.5f) * Main.rand.NextFloat(2f, 5f), 2f, 34);
            SoAParticles.AddLight(GripPoint, LavaLight, 1.6f, 12);
            Play(SoundID.DD2_BetsyFireballShot with { Pitch = -0.3f }, GripPoint);
        }

        private int _divedAt;

        private void LeapEffects()
        {
            if (Passed(1f))
                _divedAt = 0;
            if (Passed(18f))
            {
                Splash(_base, 1f);
                Play(SoundID.DD2_BetsyScream with { Pitch = -0.2f, Volume = 0.8f }, _base);
            }
            Vector2 land = ToWorld(new Vector2(LandAt, 0f));
            bool diving = _pose.Head.X < LandAt * 0.8f && _pose.Head.Y > -20f;
            if (diving && _divedAt++ == 0)
                Splash(land, 1f);
            else if (diving && AnyRingOut())
                Boil(land, 2);
            Drip(0.035f);
        }

        private void CrackEffects()
        {
            if (Passed(4f))
                Play(SoundID.DD2_BetsyScream with { Pitch = -0.6f }, NPC.Center);
            if (Passed(100f))
            {
                Play(SoundID.DD2_BetsyScream with { Pitch = 0.1f }, NPC.Center);
                ScreenShake.Punch(NPC.Center, Vector2.UnitY, 9f, 7f, 24, 1100f);
            }
            for (int i = 0; i < _rings; i++)
            {
                if (!Passed(ShedTick(i)) || !Exposed(i))
                    continue;
                Vector2 at = ToWorld(_ringAt[i]);
                ShedStone(at, 3);
                for (int k = 0; k < 6; k++)
                    SoAParticles.SpawnMolten(at, Main.rand.NextVector2Circular(3.4f, 3.4f), 2f, 40);
                if (i % 3 == 0)
                    Play(SoundID.Item70 with { Pitch = -0.2f + i * 0.02f, Volume = 0.6f }, at);
            }
            if (Timer > 100f)
                for (int i = 0; i < 2; i++)
                    SoAParticles.SpawnEmber(GripPoint, (Facing(_pose.Angle) * new Vector2(_side, 1f)).RotatedByRandom(0.7f) * Main.rand.NextFloat(3f, 7f), EmberColor, 2f, 30);
        }

        private const int StonePieces = 6;

        private void ShedStone(Vector2 at, int count)
        {
            for (int i = 0; i < count; i++)
                Gore.NewGorePerfect(NPC.GetSource_FromAI(), at + Main.rand.NextVector2Circular(22f, 8f),
                    new Vector2(Main.rand.NextFloat(-4f, 4f), Main.rand.NextFloat(-4.5f, -1f)),
                    Mod.Find<ModGore>("LavaWormStone" + Main.rand.Next(1, StonePieces + 1)).Type);
        }

        // Снизу вверх по телу бегут трещины, потом от головы вниз слетает камень
        private static float CrackTick(int ring) => (20 - ring) * 1.7f;
        private static float ShedTick(int ring) => 43f + ring * 2.2f;

        public override void HitEffect(NPC.HitInfo hit)
        {
            if (Main.netMode == NetmodeID.Server)
                return;
            for (int i = 0; i < 3; i++)
                SoAParticles.SpawnMolten(NPC.Center + Main.rand.NextVector2Circular(20f, 20f), new Vector2(hit.HitDirection * 2f, -2f) + Main.rand.NextVector2Circular(2f, 2f), 2f, 40);
            if (NPC.life > 0)
                return;
            for (int i = 0; i < _rings; i++)
            {
                if (!Exposed(i))
                    continue;
                Vector2 at = ToWorld(_ringAt[i]);
                ShedStone(at, _bare ? 1 : 2);
                for (int k = 0; k < 9; k++)
                    SoAParticles.SpawnMolten(at, Main.rand.NextVector2Circular(5f, 5f) - Vector2.UnitY * 2f, 2f * Main.rand.Next(1, 4), 80);
            }
            string mirrored = _side > 0 ? "" : "L";
            foreach (string hook in (string[])["HookUp", "HookLow"])
                Gore.NewGorePerfect(NPC.GetSource_Death(), NPC.Center, new Vector2(Main.rand.NextFloat(-3f, 3f), -5f), Mod.Find<ModGore>("LavaWorm" + hook + mirrored).Type);
            SoAParticles.AddLight(NPC.Center, LavaLight, 2.5f, 26);
            ScreenShake.Punch(NPC.Center, Vector2.UnitY, 10f, 7f, 26, 1100f);
            Play(SoundID.DD2_ExplosiveTrapExplode with { Pitch = -0.3f }, NPC.Center);
        }

        // ---------- рисунок ----------

        private int RowOf(int ring)
        {
            if (State == EState.Crack)
                return Timer >= ShedTick(ring) ? RowBare : Timer >= CrackTick(ring) ? RowCracked : RowStone;
            if (_bare)
                return RowBare;
            if (State == EState.Leap)
                return RowTapered;
            return State == EState.Spit && ring < SwollenColumns ? Swelling(ring) : RowStone;
        }

        // Раздутие бежит к горлу, потом горло толкает сгусток за сгустком
        private int Swelling(int ring)
        {
            if (Timer < 48f)
            {
                float at = Math.Max(1.2f, 14f - Timer * 0.27f);
                return (int)MathF.Round(3f * MathF.Exp(-(ring - at) * (ring - at) / 4f));
            }
            foreach (int shot in SpitShots)
                if (Timer < shot)
                    return Math.Max(0, 3 - ring);
                else if (Timer < shot + 8f)
                    return ring < 3 ? 1 : 0;
            return 0;
        }

        public override bool PreDraw(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            if (NPC.IsABestiaryIconDummy)
                return true;
            if (_ringAt == null || _feelers == null)
                return false;

            SoAVfx.BeginPixelDeferred(spriteBatch);
            Vector2 shift = NPC.netOffset - screenPos;
            if (State == EState.Leap && _rings == LeapRings)
            {
                Vector2 last = _ringAt[_rings - 1];
                float turn = _ringTurn[_rings - 1];
                Put(spriteBatch, _tailSheet.Value, null, _tailSheet.Value.Bounds, TailOrigin, last + new Vector2(0f, 10f).RotatedBy(turn), turn, shift);
            }
            for (int i = _rings - 1; i >= 0; i--)
                Put(spriteBatch, _ringSheet.Value, _ringGlow.Value, new Rectangle(i * RingWidth, RowOf(i) * RingHeight, RingWidth, RingHeight),
                    new Vector2(RingWidth, RingHeight) / 2f, _ringAt[i], _ringTurn[i], shift);

            float tilt = MathHelper.ToRadians(_pose.Angle) - DrawnAngle;
            DrawFeeler(spriteBatch, 0, shift);
            DrawFeeler(spriteBatch, 1, shift);
            PutHook(spriteBatch, FrameFarUp, FarUpHook, tilt, _pose.Open * 0.8f, shift);
            PutHook(spriteBatch, FrameFarLow, FarLowHook, tilt, -_pose.Open * 0.8f, shift);
            Put(spriteBatch, _headSheet.Value, _headGlow.Value, HeadFrame(Hot ? FrameHot : FrameHead), NeckInHead, _pose.Head, tilt, shift);
            DrawFeeler(spriteBatch, 2, shift);
            PutHook(spriteBatch, FrameNearUp, NearUpHook, tilt, _pose.Open, shift);
            PutHook(spriteBatch, FrameNearLow, NearLowHook, tilt, -_pose.Open, shift);
            SoAVfx.EndPixelBatch(spriteBatch);
            return false;
        }

        private static Rectangle HeadFrame(int frame) => new(frame * HeadWidth, 0, HeadWidth, HeadHeight);

        private void PutHook(SpriteBatch sb, int frame, Vector2 hinge, float tilt, float open, Vector2 shift)
            => Put(sb, _headSheet.Value, _headGlow.Value, HeadFrame(frame), NeckInHead + hinge, _pose.Head + hinge.RotatedBy(tilt), tilt + open, shift);

        // Кусок в своих координатах; смотрит вправо — зеркалится вместе с опорой
        private void Put(SpriteBatch sb, Texture2D sheet, Texture2D glow, Rectangle frame, Vector2 origin, Vector2 local, float turn, Vector2 shift)
        {
            Vector2 world = ToWorld(local);
            Color light = Color.Lerp(Lighting.GetColor(world.ToTileCoordinates()), Color.White, 0.25f);
            SpriteEffects flip = SpriteEffects.None;
            if (_side < 0)
            {
                flip = SpriteEffects.FlipHorizontally;
                origin.X = frame.Width - origin.X;
                turn = -turn;
            }
            sb.Draw(sheet, world + shift, frame, light, turn, origin, 1f, flip, 0f);
            if (glow != null)
                sb.Draw(glow, world + shift, frame, Color.White, turn, origin, 1f, flip, 0f);
        }

        private void DrawFeeler(SpriteBatch sb, int k, Vector2 shift)
        {
            for (int row = 0; row < 2; row++)
            {
                for (int i = 0; i < FeelerPoints - 1; i++)
                    Put(sb, _feelerSheet.Value, null, new Rectangle(i * LinkWidth, row * LinkHeight, LinkWidth, LinkHeight), LinkOrigin,
                        _feelers[k, i], (_feelers[k, i + 1] - _feelers[k, i]).ToRotation(), shift);
                Put(sb, _feelerSheet.Value, row == 1 ? _feelerSheet.Value : null,
                    new Rectangle((FeelerPoints - 1) * LinkWidth, row * LinkHeight, LinkWidth, LinkHeight), new Vector2(LinkWidth, LinkHeight) / 2f,
                    _feelers[k, FeelerPoints - 1], 0f, shift);
            }
        }
    }
}
