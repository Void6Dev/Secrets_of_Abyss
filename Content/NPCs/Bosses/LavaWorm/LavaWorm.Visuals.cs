using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Utils;

namespace SoADev.Content.NPCs.Bosses
{
    // Рисунок червя. Листы собирает ~/.cache/soa-art/lava_beast/export.py, пиксель арта — 2x2:
    //   _Rings  — 26 колец по столбцам; строки: камень, раздутое 1–3, треснувшее, голая лава, ряд к хвосту, он же треснувший и голый;
    //   _Head   — голова, голова накалённая, крючья: дальние верхний и нижний, ближние верхний и нижний;
    //   _Feeler — девять звеньев усика и уголёк; верхняя строка — контур, нижняя — заливка;
    //   _Glow   — только лавовые пиксели тех же листов: по ним шейдер греет и студит лаву (LavaWormFx.Piece)
    // Огонь вокруг тела — .Fire.cs, смерть — .Death.cs
    public partial class LavaWorm
    {
        private const int RingWidth = 132, RingHeight = 40;
        private const int RowStone = 0, RowCracked = 4, RowBare = 5, RowTapered = 6, RowTaperedCracked = 7, RowTaperedBare = 8;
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

        internal static Color EmberColor => Color.Lerp(new Color(251, 122, 18), new Color(224, 110, 50), LavaWormFx.Lake);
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
            UpdateFire();
            GlowOnWorld();

            switch (State)
            {
                case EState.Feel:
                    if (Passed(2f) && FeelTicks == FirstFeelTicks)
                        Play(LavaWormSounds.Rumble, _base);
                    if (Timer > FeelTicks - BoilTicks - 6)
                        Boil(_base, 3);
                    else if (Main.rand.NextBool(9))
                        Boil(_base, 1);
                    if (Passed(FeelTicks - BoilTicks))
                    {
                        Play(LavaWormSounds.Boil, _base);
                        if ((EAttack)Param != EAttack.Leap)     // гул идёт ещё под лавой и раскрывается вместе с пастью
                            Play(LavaWormSounds.Roar, _base);
                    }
                    break;
                case EState.Burst:
                    if (Passed(2f))
                        Splash(_base, 1f);
                    Drip(Timer < 40f ? 0.10f : 0.03f);
                    break;
                case EState.Wind:
                    if (Passed(4f))
                        Play(LavaWormSounds.Inhale, NPC.Center);
                    SuckSparks();
                    Drip(0.03f);
                    break;
                case EState.Lunge:
                    if (Passed(1f))
                        Play(LavaWormSounds.Lunge, NPC.Center);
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
                        Play(LavaWormSounds.Inhale with { Pitch = -0.4f }, NPC.Center);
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
                    {
                        Play(LavaWormSounds.GroundHit with { Volume = 0.45f, Pitch = 0.35f }, GripPoint);
                        KickAsh(GripPoint, 14);
                    }
                    if (Passed((Param > 0f ? PullOutTicks : 0) + SinkTicks - 6))
                        Splash(_base, 0.7f);
                    break;
                default:
                    if (Main.rand.NextBool(14))
                        Boil(_base, 1);
                    break;
            }
        }

        private static void Play(SoundStyle sound, Vector2 at) => SoundEngine.PlaySound(sound, at);

        private void GlowOnWorld()
        {
            for (int i = 0; i < _rings; i += 3)
                if (Exposed(i))
                    Lighting.AddLight(ToWorld(_ringAt[i]), LavaLight.ToVector3() * (0.5f + 0.5f * _burn));
            if (!Hidden)
                Lighting.AddLight(ToWorld(_pose.Head + Facing(_pose.Angle) * 40f), LavaLight.ToVector3() * (0.55f + 0.4f * _burn));
            if (State == EState.Feel)
                Lighting.AddLight(_base - new Vector2(0f, 20f), LavaLight.ToVector3() * (0.5f + 0.7f * Rise(FeelTicks - BoilTicks, FeelTicks)));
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
                else if (LavaWormFx.Lake < 0.5f)      // ванильная пыль лавы алая
                    Dust.NewDustPerfect(spot, DustID.Lava, new Vector2(0f, Main.rand.NextFloat(-2.2f, -0.6f)), 0, default, Main.rand.NextFloat(1.1f, 1.8f));
            }
        }

        private static void Splash(Vector2 at, float power)
        {
            LavaWormFx.Crown(at, 92f + 34f * power, 60f + 112f * power, 40 + (int)(16f * power));
            // Брызги рвутся с гребня короны, а не из середины
            for (int i = 0; i < (int)(34 * power); i++)
            {
                float side = Main.rand.NextFloatDirection();
                SoAParticles.SpawnMolten(at + new Vector2(side * 70f, -8f), new Vector2(side * 4.6f, -Main.rand.NextFloat(4.5f, 10.5f)) * (0.6f + 0.4f * power),
                    Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(36, 64));
            }
            for (int i = 0; i < 12; i++)
                SoAParticles.SpawnEmber(at + new Vector2(Main.rand.NextFloat(-50f, 50f), -6f), new Vector2(Main.rand.NextFloat(-2.4f, 2.4f), Main.rand.NextFloat(-7f, -2f)), EmberColor,
                    Main.rand.NextBool(3) ? 4f : 2f, 80);
            SoAParticles.AddLight(at, LavaLight, 2.2f * power, 22);
            ScreenShake.Punch(at, -Vector2.UnitY, 7f * power, 6f, 18, 900f);
            Play(power < 0.8f ? LavaWormSounds.Sink : LavaWormSounds.Breach, at);
        }

        // Лава стекает с тела: только по краям, поверх колец капли рябили бы
        private void Drip(float chance)
        {
            for (int i = 0; i < _rings; i++)
                if (Exposed(i) && Main.rand.NextFloat() < chance * 0.5f)
                    SoAParticles.SpawnMolten(ToWorld(_ringAt[i] + new Vector2(Main.rand.NextBool() ? 28f : -28f, 4f).RotatedBy(_ringTurn[i])), new Vector2(0f, Main.rand.NextFloat(1f)), 2f, 60);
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
                LavaWormFx.Burst(GripPoint, 74f, 18);
                for (int i = 0; i < 18; i++)
                    SoAParticles.SpawnEmber(GripPoint, Main.rand.NextVector2Circular(6f, 6f), EmberColor, 2f, 26);
                ScreenShake.Punch(GripPoint, Facing(_pose.Angle), 8f, 8f, 14, 900f);
                Play(LavaWormSounds.Grab, GripPoint);
            }
            if (Passed(40f) || Passed(84f))
                Play(LavaWormSounds.Rumble with { Pitch = 0.2f, Volume = 0.8f }, NPC.Center);
            if (Passed(DunkTick))
                Splash(_base + new Vector2(-20f * _side, 0f), 0.9f);
            Drip(0.02f);
        }

        private void GroundHit()
        {
            Vector2 at = GripPoint;
            KickAsh(at, Param > 0f ? 8 : 18);
            LavaWormFx.Burst(LavaPools.TryFindGround(at - new Vector2(0f, 40f), 90f, out float ground) ? new Vector2(at.X, ground) : at, 104f, 26, ground: true, tall: 0.4f);
            SoAParticles.AddLight(at, LavaLight, 1.6f, 14);
            ScreenShake.Punch(at, Vector2.UnitY, 6f, 8f, 14, 900f);
            Play(LavaWormSounds.GroundHit, at);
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
            LavaWormFx.Burst(GripPoint + way * 10f, 62f, 16);
            for (int i = 0; i < 12; i++)
                SoAParticles.SpawnMolten(GripPoint, way.RotatedByRandom(0.5f) * Main.rand.NextFloat(2f, 5f), 2f, 34);
            SoAParticles.AddLight(GripPoint, LavaLight, 1.6f, 12);
            Play(LavaWormSounds.Spit, GripPoint);
        }

        private int _divedAt;

        private void LeapEffects()
        {
            if (Passed(1f))
            {
                _divedAt = 0;
                Play(LavaWormSounds.Roar with { Pitch = 0.1f }, _base);
            }
            if (Passed(18f))
                Splash(_base, 1f);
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
                Play(LavaWormSounds.Roar with { Pitch = -0.4f }, NPC.Center);
            if (Passed(60f))        // вершина крика — к ударной волне
                Play(LavaWormSounds.Roar with { Pitch = 0.15f }, NPC.Center);
            if (Passed(100f))
            {
                LavaWormFx.Burst(GripPoint, 118f, 24, front: false);      // за головой: рёв должен быть виден
                RoarShockwaveFx.Trigger(GripPoint, 36f, 0.6f);
                ScreenShake.Punch(NPC.Center, Vector2.UnitY, 9f, 7f, 24, 1100f);
            }
            for (int i = 0; i < _rings; i++)
            {
                if (!Passed(ShedTick(i)) || !Exposed(i))
                    continue;
                Vector2 at = ToWorld(_ringAt[i]);
                ShedStone(at, 3);
                if (i % 2 == 0)
                    LavaWormFx.Burst(at, 64f, 18, front: i % 4 == 0);
                for (int k = 0; k < 6; k++)
                    SoAParticles.SpawnMolten(at, Main.rand.NextVector2Circular(3.4f, 3.4f), 2f, 40);
                if (i % 3 == 0)
                    Play(LavaWormSounds.Crack with { Pitch = -0.2f + i * 0.02f, Volume = 0.8f }, at);
            }
            if (Timer > 100f)
                for (int i = 0; i < 2; i++)
                    SoAParticles.SpawnEmber(GripPoint, (Facing(_pose.Angle) * new Vector2(_side, 1f)).RotatedByRandom(0.7f) * Main.rand.NextFloat(3f, 7f), EmberColor, 2f, 30);
        }

        private const int StonePieces = 6;

        // Снизу вверх по телу бегут трещины, потом от головы вниз слетает камень
        private static float CrackTick(int ring) => (20 - ring) * 1.7f;
        private static float ShedTick(int ring) => 43f + ring * 2.2f;

        public override void HitEffect(NPC.HitInfo hit) => Struck(NPC.Center, hit.HitDirection, NPC.life <= 0);

        private bool _burst;

        // Удар по телу игра голове не сообщает, даже последний: его передаёт LavaWormBody
        internal void Struck(Vector2 at, int direction, bool dead)
        {
            if (Main.netMode == NetmodeID.Server)
                return;
            for (int i = 0; i < 5; i++)
                SoAParticles.SpawnMolten(at + Main.rand.NextVector2Circular(20f, 20f), new Vector2(direction * 2.4f, -2f) + Main.rand.NextVector2Circular(2.4f, 2.4f),
                    2f, Main.rand.Next(26, 46));
            if (!dead || _burst || _ringAt == null)
                return;
            _burst = true;
            _corpses.Add(new Corpse(this));
        }

        // ---------- рисунок ----------

        private int RowOf(int ring)
        {
            if (State == EState.Crack)
                return Timer >= ShedTick(ring) ? RowBare : Timer >= CrackTick(ring) ? RowCracked : RowStone;
            if (State == EState.Leap)
                return _bare ? RowTaperedBare : RowTapered;
            if (_bare)
                return RowBare;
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

            if (!LavaWormFx.Open(spriteBatch))
                return false;
            LavaWormFx.WarmUp(spriteBatch);
            Vector2 shift = NPC.netOffset - screenPos;
            DrawFireBehind(spriteBatch);
            if (State == EState.Leap && _rings == LeapRings)
                DrawTail(spriteBatch, ToWorld(_ringAt[_rings - 1]), _ringTurn[_rings - 1], _side, LookNow, shift);
            for (int i = _rings - 1; i >= 0; i--)
                DrawPart(spriteBatch, _ringSheet.Value, _ringGlow.Value, new Rectangle(i * RingWidth, RowOf(i) * RingHeight, RingWidth, RingHeight),
                    new Vector2(RingWidth, RingHeight) / 2f, ToWorld(_ringAt[i]), _ringTurn[i], _side, LookOf(i), shift);

            float tilt = MathHelper.ToRadians(_pose.Angle) - DrawnAngle;
            Vector2 head = ToWorld(_pose.Head);
            DrawFeeler(spriteBatch, 0, LookNow, shift);
            DrawFeeler(spriteBatch, 1, LookNow, shift);
            DrawHeadParts(spriteBatch, head, tilt, _pose.Open, _side, Hot ? FrameHot : FrameHead, LookNow with { Heat = 0.8f * MawPower() }, shift, near: false);
            DrawFeeler(spriteBatch, 2, LookNow, shift);
            DrawMaw(spriteBatch);
            DrawHeadParts(spriteBatch, head, tilt, _pose.Open, _side, FrameHead, LookNow, shift, near: true);
            DrawFoam(spriteBatch);
            DrawSwell(spriteBatch);
            LavaWormFx.Close(spriteBatch);
            return false;
        }

        // Застрял — остыл: лава под коркой темнеет
        private LavaWormFx.Look LookNow => new(0f, _cool, 0f, _base.Y);

        // По телу к голове бегут толчки жара: кольцо светлеет целиком. Чем горячее, тем они ярче и чаще.
        // Кольцо, с которого только что слетел камень, вспыхивает
        private LavaWormFx.Look LookOf(int ring)
        {
            float beat = 0.5f + 0.5f * MathF.Sin(ring * 0.62f + _pulse);
            LavaWormFx.Look look = LookNow with { Heat = -0.55f * (1f - MathHelper.Clamp(_burn * 1.6f, 0f, 1f)) + 0.85f * _burn * beat * beat * beat };
            if (State == EState.Crack && Timer >= ShedTick(ring))
                look = look with { Heat = 0.6f, Flash = 0.45f * (1f - Rise(ShedTick(ring), ShedTick(ring) + 14f)) };
            return look;
        }

        // Жало за последним кольцом
        private static void DrawTail(SpriteBatch sb, Vector2 ring, float turn, int side, in LavaWormFx.Look look, Vector2 shift)
            => DrawPart(sb, _tailSheet.Value, null, _tailSheet.Value.Bounds, TailOrigin, ring + new Vector2(0f, 10f).RotatedBy(turn) * new Vector2(side, 1f), turn, side, look, shift);

        private static Rectangle HeadFrame(int frame) => new(frame * HeadWidth, 0, HeadWidth, HeadHeight);

        // near: false — дальние крючья и сама голова, true — ближние крючья
        private static void DrawHeadParts(SpriteBatch sb, Vector2 head, float tilt, float open, int side, int frame, in LavaWormFx.Look look, Vector2 shift, bool near)
        {
            if (near)
            {
                DrawHook(sb, FrameNearUp, NearUpHook, head, tilt, open, side, look, shift);
                DrawHook(sb, FrameNearLow, NearLowHook, head, tilt, -open, side, look, shift);
                return;
            }
            DrawHook(sb, FrameFarUp, FarUpHook, head, tilt, open * 0.8f, side, look, shift);
            DrawHook(sb, FrameFarLow, FarLowHook, head, tilt, -open * 0.8f, side, look, shift);
            DrawPart(sb, _headSheet.Value, _headGlow.Value, HeadFrame(frame), NeckInHead, head, tilt, side, look, shift);
        }

        private static void DrawHook(SpriteBatch sb, int frame, Vector2 hinge, Vector2 head, float tilt, float open, int side, in LavaWormFx.Look look, Vector2 shift)
            => DrawPart(sb, _headSheet.Value, _headGlow.Value, HeadFrame(frame), NeckInHead + hinge, head + hinge.RotatedBy(tilt) * new Vector2(side, 1f), tilt + open, side, look, shift);

        // Кусок спрайта: turn — в своих координатах; смотрит вправо — зеркалится вместе с опорой
        private static void DrawPart(SpriteBatch sb, Texture2D sheet, Texture2D glow, Rectangle frame, Vector2 origin, Vector2 world, float turn, int side,
            in LavaWormFx.Look look, Vector2 shift)
        {
            Color light = Color.Lerp(Lighting.GetColor(world.ToTileCoordinates()), Color.White, 0.25f);
            if (side < 0)
            {
                origin.X = frame.Width - origin.X;
                turn = -turn;
            }
            LavaWormFx.Piece(sb, sheet, glow, frame, origin, world, turn, side < 0, light, look, shift);
        }

        private void DrawFeeler(SpriteBatch sb, int k, in LavaWormFx.Look look, Vector2 shift)
        {
            Texture2D sheet = _feelerSheet.Value;
            for (int row = 0; row < 2; row++)
            {
                for (int i = 0; i < FeelerPoints - 1; i++)
                    DrawPart(sb, sheet, null, new Rectangle(i * LinkWidth, row * LinkHeight, LinkWidth, LinkHeight), LinkOrigin,
                        ToWorld(_feelers[k, i]), (_feelers[k, i + 1] - _feelers[k, i]).ToRotation(), _side, look, shift);
                DrawPart(sb, sheet, row == 1 ? sheet : null,
                    new Rectangle((FeelerPoints - 1) * LinkWidth, row * LinkHeight, LinkWidth, LinkHeight), new Vector2(LinkWidth, LinkHeight) / 2f,
                    ToWorld(_feelers[k, FeelerPoints - 1]), 0f, _side, look with { Heat = 0f, Cool = 0f }, shift);
            }
        }
    }
}
