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
using SoADev.Common.Graphics.Screen;
using SoADev.Common.Systems;
using SoADev.Common.UI;
using SoADev.Common.Utils;
using SoADev.Content.Buffs;
using SoADev.Content.NPCs.Bosses.KingCrab;
using SoADev.Content.NPCs.Enemies;

namespace SoADev.Content.NPCs.Bosses
{
    // Рисунок старосты. Лист — тело без передней руки, лицом вправо; рука и свая — отдельные текстуры:
    // рука поворачивается вокруг плеча, свая — вокруг хвата в кисти. Углы в градусах для взгляда вправо,
    // без заворота через 360: от «волочит» к «занёс» свая идёт за спиной и над головой, а не сквозь землю.
    // Пока кидает невод, свая воткнута рядом (_plant). Всё в пикселях арта (×2 в мире).
    // Исходники — Docs/art_sources/DrownedElder*.aseprite
    public partial class DrownedElder
    {
        private const int FrameCount = 12;
        private const int FrameWalkFirst = 1;
        private const int WalkFrames = 6;
        private const int FrameAir = 7;
        private const int FrameWindup = 8;
        private const int FrameSlam = 9;
        private const int FrameKneel = 10;
        private const int FrameCall = 11;
        private const float WalkPixelsPerFrame = 11f;

        private const float BodyX = 35f;      // ось тела и подошвы в кадре
        private const float FootY = 68f;
        private const float ArmLength = 16.5f;
        private static readonly Vector2 ArmOrigin = new(7f, 9f);
        private static readonly Vector2 PostGrip = new(9f, 7f);
        private static readonly Vector2 PlantPoint = new(8f, 59f);    // хват воткнутой сваи: за спиной, чтобы её было видно
        private static readonly Vector2 EyePoint = new(54f, 29f);
        private static readonly Vector2 ShardPoint = new(40f, 39f);   // осколок в груди

        // Плечо в каждом кадре
        private static readonly Vector2[] Shoulders =
        [
            new(31, 35), new(31, 36), new(31, 35), new(31, 35), new(31, 36), new(31, 35), new(31, 35),
            new(33, 35), new(27, 37), new(37, 39), new(37, 43), new(27, 36)
        ];

        // Позы: рука, свая
        private static readonly Vector2 PoseDrag = new(112f, 160f);
        private static readonly Vector2 PoseRaised = new(242f, 212f);
        private static readonly Vector2 PoseDown = new(398f, 385f);
        private static readonly Vector2 PoseCast = new(285f, 270f);
        private static readonly Vector2 PoseReel = new(374f, 270f);
        private static readonly Vector2 PoseCall = new(290f, 270f);
        private static readonly Vector2 PoseKneel = new(435f, 369f);

        private const int TrailLength = 6;
        private static readonly Color TrailColor = new(255, 96, 74);
        private static readonly Vector3 EyeLight = new(0.5f, 0.08f, 0.06f);
        private static readonly Vector3 ShardLight = new(0.42f, 0.26f, 0.1f);
        private static readonly Color MudDust = new(96, 74, 62);
        private static readonly Color MudShade = new(52, 38, 44);

        private static readonly SoundStyle Bell = new("SoADev/Assets/Sounds/Tide/DrownedBell") { Volume = 0.8f, MaxInstances = 2 };

        private static Asset<Texture2D> _glow, _arm, _post, _net;

        private Vector2 _pose = PoseDrag;      // X — рука, Y — свая
        private float _plant;
        private float _flash;                  // вспышка глаз и оголовка перед ударом
        private float _walked;
        private const int PostRestTicks = 14;
        private int _postRest;                 // тиков свая ещё лежит после удара с прыжка
        private const int SinkTicks = 4;       // столько ещё виден, уходя под воду, и столько же до выхода
        private const float SinkStep = 14f;
        private readonly float[] _trail = new float[TrailLength];
        private readonly Vector2[] _trailGrip = new Vector2[TrailLength];

        public override void Load()
        {
            _glow = ModContent.Request<Texture2D>(Texture + "_Glow");
            _arm = ModContent.Request<Texture2D>(Texture + "_Arm");
            _post = ModContent.Request<Texture2D>(Texture + "_Post");
            _net = ModContent.Request<Texture2D>("SoADev/Content/Projectiles/DrownedElder/ElderNet");
            _swell = ModContent.Request<Texture2D>(Texture + "_Swell");
            _swellGlow = ModContent.Request<Texture2D>(Texture + "_Swell_Glow");
        }

        public override void Unload() => _glow = _arm = _post = _net = _swell = _swellGlow = null;

        private int CurrentFrame => Math.Clamp(NPC.frame.Y / Math.Max(1, NPC.frame.Height), 0, FrameCount - 1);

        // Точка арта кадра в мире
        private Vector2 ArtPoint(Vector2 art)
            => new(NPC.Center.X + (art.X - BodyX) * 2f * NPC.direction, NPC.Bottom.Y + NPC.gfxOffY + (art.Y - FootY) * 2f);

        // Кисть, из которой идёт сеть. Без позы: нужна и серверу
        public Vector2 LineHand => ArtPoint(State == EState.Cast ? new Vector2(35f, 20f) : new Vector2(48f, 40f));

        // Куда цепляется швартов тягуна: пояс, живот, горб
        internal Vector2 LinePoint(int holder) => ArtPoint((holder % 3) switch
        {
            0 => new Vector2(28f, 48f),
            1 => new Vector2(42f, 44f),
            _ => new Vector2(30f, 34f)
        });

        // ---------- поза ----------

        private void UpdatePose()
        {
            Lighting.AddLight(ArtPoint(EyePoint), EyeLight * (1f + _flash * 2f) * NPC.Opacity);
            Lighting.AddLight(ArtPoint(ShardPoint), ShardLight * NPC.Opacity);
            _flash *= 0.9f;

            Vector2 goal = PoseDrag;
            float rate = 0.12f;
            bool planted = false;
            float t = Timer;
            if (_postRest > 0)
                _postRest--;
            switch (State)
            {
                // Под водой свая опущена: поднятая торчала бы над поверхностью
                case EState.Rise when t > RiseBoilTicks:
                    goal = PoseRaised;
                    break;
                case EState.Leap:
                case EState.Dive when t > DiveHopTicks + DiveTicks:
                    goal = PoseRaised + new Vector2(8f, 10f);
                    if (State == EState.Leap && t > LeapCrouch + LeapTicks - 8
                        || State == EState.Dive && t > DiveHopTicks + DiveTicks + RiseHopTicks - 8)
                    {
                        goal = PoseDown;
                        rate = 0.4f;
                        _postRest = PostRestTicks;
                    }
                    break;
                case EState.Stalk when _postRest > 0:
                    goal = PoseDown;
                    rate = 0.4f;
                    break;
                case EState.Slam:
                    SlamPose(t - WindupTicks, ref goal, ref rate);
                    break;
                case EState.Moored:
                    float beat = MooredBeat - (MooredWaveEvery - 1 - SlamSwing);
                    goal = PoseDown;
                    if (Timer >= MooredWaveEvery - SlamWindup && beat > -SlamWindup)
                        SlamPose(beat, ref goal, ref rate);
                    break;
                case EState.Cast:
                    goal = t < CastWindup ? PoseCast + new Vector2((float)Math.Sin(t * 0.35f) * 12f, 0f) : PoseReel;
                    rate = t < CastWindup ? 0.15f : 0.35f;
                    planted = true;
                    break;
                case EState.Reel:
                    goal = PoseReel + new Vector2(t % 14f < 7f ? 0f : 14f, 0f);
                    rate = 0.25f;
                    planted = true;
                    break;
                case EState.Call:
                    goal = PoseCall + new Vector2(Timer % TollEvery > TollEvery - 10 ? -22f : 0f, 0f);
                    rate = Timer % TollEvery < 4 ? 0.7f : 0.2f;
                    break;
                case EState.Roar when t < RoarTicks:
                    goal = PoseRaised;
                    break;
                case EState.Stagger:
                    goal = PoseKneel;
                    rate = 0.2f;
                    break;
                case EState.Swell:
                    planted = t > PostPlantTick;
                    goal = planted ? PoseKneel with { Y = PoseCast.Y } : PoseKneel;
                    rate = 0.2f;
                    SwellDust();
                    break;
            }
            _pose = Vector2.Lerp(_pose, goal, rate);
            _plant = MathHelper.Lerp(_plant, planted ? 1f : 0f, 0.22f);

            for (int i = TrailLength - 1; i > 0; i--)
            {
                _trail[i] = _trail[i - 1];
                _trailGrip[i] = _trailGrip[i - 1];
            }
            _trail[0] = _pose.Y;
            _trailGrip[0] = GripPoint();

            StateDust();
            IntroCard();
        }

        // ---------- заставка ----------

        private const float IntroRange = 1500f;     // кому показывать
        private bool _introShown;

        private static readonly BossIntroStyle IntroStyle = new()
        {
            NameKey = "Mods.SoADev.NPCs.DrownedElder.DisplayName",
            EpithetKey = "Mods.SoADev.Misc.DrownedElderSubtitle",
            Font = "SoADev/Assets/Textures/UI/BossIntro/Drip",
            Emblem = "SoADev/Assets/Textures/UI/BossIntro/EmblemDrop",
            Accent = new Color(46, 150, 130),
            AccentDark = new Color(14, 66, 72),
            Line = new Color(170, 226, 190),
            Shine = new Color(240, 255, 236),
            Light = new Color(190, 240, 206),
            Mid = new Color(110, 196, 170),
            Dark = new Color(58, 132, 130),
            HitSound = Bell with { Pitch = -0.45f, Volume = 1f },
            ShineSound = CrabSounds.TitleShine,
        };

        // Уже побеждали — только имя, коротко
        private static bool IntroBrief => DownedBossSystem.downedDrownedElder;

        // Вырвался из воды — экран становится кадром, первый рёв ставит имя
        private void IntroCard()
        {
            bool breach = State == EState.Rise && Timer > RiseBoilTicks;
            bool roar = State == EState.Roar && Param > 0f;
            Player me = Main.LocalPlayer;
            if (!breach && !roar || me.dead || me.Distance(NPC.Center) > IntroRange)
                return;

            if (!_introShown && roar && Timer >= RoarAt)
            {
                _introShown = true;
                BossIntro.Slam(IntroStyle, IntroBrief);
            }
            if (!_introShown)
                BossIntro.Prepare(IntroStyle, IntroBrief);
            else if (!BossIntro.Holding)
                return;
            CameraFocusFx.Frame(NPC.Center, 0.6f);
            CameraFocusFx.HoldZoom(_introShown ? 1.28f : 1.12f);
        }

        // since — тиков от конца замаха (меньше нуля — ещё замах)
        private void SlamPose(float since, ref Vector2 goal, ref float rate)
        {
            if (since <= 0f)
            {
                goal = PoseRaised;
                if (since > -8f)
                    goal -= new Vector2(10f, 14f);   // последний отвод перед ударом
                rate = 0.16f;
                return;
            }
            goal = PoseDown;
            rate = 1f;
            if (since < SlamSwing)
                goal = Vector2.Lerp(PoseRaised - new Vector2(10f, 14f), PoseDown, SoAEasing.CubicIn(since / SlamSwing));
            else
                goal.Y -= 10f * Math.Max(0f, 1f - (since - SlamSwing) / 8f);   // отскок от земли
        }

        private Vector2 HandArt()
        {
            float arm = MathHelper.ToRadians(_pose.X);
            return Shoulders[CurrentFrame] + arm.ToRotationVector2() * ArmLength;
        }

        private Vector2 GripPoint() => Vector2.Lerp(ArtPoint(HandArt()), ArtPoint(PlantPoint), _plant);

        // Угол арта в мировой
        private float WorldAngle(float degrees)
        {
            float a = MathHelper.ToRadians(degrees);
            return NPC.direction == 1 ? a : MathHelper.Pi - a;
        }

        private Vector2 PostHead() => GripPoint() + WorldAngle(_pose.Y).ToRotationVector2() * 92f;

        public override void FindFrame(int frameHeight)
        {
            if (NPC.IsABestiaryIconDummy)
            {
                NPC.frameCounter += 0.12;
                NPC.frame.Y = frameHeight * (FrameWalkFirst + (int)NPC.frameCounter % WalkFrames);
                return;
            }

            int frame = State switch
            {
                EState.Rise => FrameAir,
                EState.Leap => Timer <= LeapCrouch ? FrameWindup : FrameAir,
                EState.Dive => FrameAir,
                EState.Slam => Timer <= WindupTicks + 2 ? FrameWindup : FrameSlam,
                EState.Cast => Timer < CastWindup ? FrameWindup : FrameSlam,
                EState.Reel => FrameWindup,
                EState.Call => FrameCall,
                EState.Roar when Timer < RoarTicks => Timer < RoarAt ? FrameWindup : FrameCall,
                EState.Moored => MooredBeat > MooredWaveEvery - SlamWindup - SlamSwing && MooredBeat < MooredWaveEvery - 5 ? FrameWindup : FrameSlam,
                EState.Swell when DyingInAir => FrameAir,
                EState.Stagger or EState.Swell => FrameKneel,
                EState.Leave when Param > 0f => FrameAir,
                _ => WalkFrame()
            };
            NPC.frame.Y = frame * frameHeight;
        }

        private int WalkFrame()
        {
            if (NPC.velocity.Y != 0f && !NPC.collideY)
                return FrameAir;
            float speed = Math.Abs(NPC.velocity.X);
            if (speed < 0.2f)
                return 0;
            float before = _walked;
            _walked = (_walked + speed / WalkPixelsPerFrame) % WalkFrames;
            int frame = (int)_walked;
            if (frame != (int)before && frame % 3 == 0 && Main.netMode != NetmodeID.Server)
                SoundEngine.PlaySound(SoundID.DeerclopsStep with { Volume = 0.5f, Pitch = -0.1f }, NPC.Bottom);
            return FrameWalkFirst + frame;
        }

        // ---------- эффекты ----------

        private void StateDust()
        {
            // Свая скребёт по земле
            if (State == EState.Stalk && Grounded && Math.Abs(NPC.velocity.X) > 0.6f && Main.rand.NextBool(3))
            {
                Vector2 head = PostHead();
                Dust scrape = Dust.NewDustPerfect(new Vector2(head.X, NPC.Bottom.Y - 2f), DustID.Mud,
                    new Vector2(-NPC.direction * Main.rand.NextFloat(0.3f, 1.4f), -Main.rand.NextFloat(0.4f, 1.6f)));
                scrape.scale = Main.rand.NextFloat(0.8f, 1.2f);
            }

            // С горба всё время течёт, на колене — льёт
            if (!Submerged && Main.rand.NextBool(State == EState.Stagger ? 1 : 6))
            {
                Vector2 from = ArtPoint(new Vector2(Main.rand.NextFloat(15f, 38f), Main.rand.NextFloat(18f, 40f)));
                Dust drip = Dust.NewDustPerfect(from, DustID.Water_BloodMoon, new Vector2(0f, Main.rand.NextFloat(0.5f, 2f)));
                drip.scale = Main.rand.NextFloat(0.8f, 1.3f);
            }
        }

        // Замах замер: глаза и железо вспыхивают — сейчас ударит
        private void LockEffects()
        {
            if (Main.netMode == NetmodeID.Server)
                return;
            _flash = 1f;
            SoAParticles.SpawnGlint(PostHead(), new Color(255, 190, 160), 34f, 12);
            SoundEngine.PlaySound(SoundID.Item37 with { Pitch = -0.6f, Volume = 0.5f }, NPC.Center);
        }

        private void SwingEffects()
        {
            if (Main.netMode != NetmodeID.Server)
                SoundEngine.PlaySound(SoundID.DD2_OgreAttack with { Pitch = -0.3f, Volume = 0.8f }, NPC.Center);
        }

        private void ImpactEffects(Vector2 at)
        {
            if (Main.netMode == NetmodeID.Server)
                return;
            SoundEngine.PlaySound(CrabSounds.KingSlam with { Pitch = -0.25f }, at);
            ScreenShake.Punch(at, Vector2.UnitY, 7f, 8f, 18, 1100f, "SoAElderSlam");
            // Тот же всплеск, что у сваи в руках игрока (DeadweightClub), только крупнее
            SoAImpactFx.Crown(at, 280f, 120f, 0f, 32, onGround: false);
            for (int i = 0; i < 36; i++)
            {
                float side = Main.rand.NextFloat(-1f, 1f);
                SoAParticles.SpawnBloodDrop(at + new Vector2(side * 30f, -4f), new Vector2(side * 6f, -Main.rand.NextFloat(2f, 9.5f)),
                    Main.rand.NextBool(3) ? DrownedHauler.BloodFoam : DrownedHauler.BloodWater, Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(32, 52));
            }
            SoAParticles.AddLight(at - new Vector2(0f, 20f), new Color(255, 90, 70), 1f, 16);
        }

        private void JumpEffects()
        {
            if (Main.netMode == NetmodeID.Server)
                return;
            SoundEngine.PlaySound(SoundID.DD2_OgreAttack with { Pitch = -0.6f }, NPC.Center);
            SoAImpactFx.Dust(NPC.Bottom, 130f, 32f, MudDust, MudShade, 36);
        }

        private void TollEffects(Vector2 at, float strength)
        {
            if (Main.netMode == NetmodeID.Server)
                return;
            SoundEngine.PlaySound(Bell with { Pitch = -0.2f, Volume = 0.9f * strength }, at);
            SoundEngine.PlaySound(SoundID.DD2_OgreGroundPound with { Pitch = -0.4f, Volume = 0.7f * strength }, at);
            ScreenShake.Punch(at, Vector2.UnitY, 4f * strength, 6f, 14, 1400f, "SoAElderToll");
            SoAImpactFx.Arc(at, 260f * strength, DrownedHauler.BloodFoam, DrownedHauler.BloodWater, 26, half: true);
        }

        private void RoarEffects()
        {
            if (Main.netMode == NetmodeID.Server)
                return;
            _flash = 1f;
            SoundEngine.PlaySound(SoundID.DD2_OgreRoar with { Pitch = -0.55f }, NPC.Center);
            RoarShockwaveFx.Trigger(NPC, 40f, 0.7f, 1, 4f);
        }

        private void StaggerEffects()
        {
            if (Main.netMode == NetmodeID.Server)
                return;
            SoundEngine.PlaySound(SoundID.DD2_OgreHurt with { Pitch = -0.5f }, NPC.Center);
            ScreenShake.Punch(NPC.Center, Vector2.UnitY, 5f, 6f, 16, 1100f, "SoAElderKneel");
            SoAImpactFx.Dust(NPC.Bottom, 160f, 36f, MudDust, MudShade, 40);
            DrownedHauler.Breach(ArtPoint(new Vector2(28f, 26f)), 1.4f);
        }

        private void CastWindupEffects()
        {
            if (Main.netMode == NetmodeID.Server)
                return;
            if (Timer % 16 == 4)
                SoundEngine.PlaySound(SoundID.Item7 with { Pitch = -0.6f + Timer * 0.008f, Volume = 0.7f }, NPC.Center);
            if (Main.rand.NextBool(2))
            {
                Vector2 around = Main.rand.NextVector2CircularEdge(40f, 14f);
                Dust.NewDustPerfect(NetPoint() + around, DustID.Water_BloodMoon, new Vector2(around.Y, -around.X) * 0.06f);
            }
        }

        private Vector2 NetPoint() => ArtPoint(HandArt()) - new Vector2(0f, 12f);

        public override void HitEffect(NPC.HitInfo hit)
        {
            if (Main.netMode == NetmodeID.Server)
                return;

            // Держат швартовы — удар уходит в них: сухая искра вместо крови
            if (Anchored && NPC.life > 0)
            {
                for (int i = 0; i < 3; i++)
                    Dust.NewDust(NPC.position, NPC.width, NPC.height, DustID.Rope, hit.HitDirection, -1f);
                return;
            }

            // Смертельный удар по живому его только валит (CheckDead), настоящая смерть — взрыв
            bool dead = NPC.life <= 0 && Bursting;
            for (int i = 0; i < (dead ? 50 : 6); i++)
                Dust.NewDust(NPC.position, NPC.width, NPC.height, DustID.Water_BloodMoon, hit.HitDirection * 2f, -2f, 0, default, 1.4f);
            if (!dead)
                return;

            BurstEffects();
        }

        private void Piece(string name, Vector2 art, Vector2 velocity)
        {
            velocity.X *= NPC.direction;
            Gore.NewGore(NPC.GetSource_Death(), ArtPoint(art), velocity, Mod.Find<ModGore>(name).Type);
        }

        // ---------- рисунок ----------

        public override bool PreDraw(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            if (!NPC.IsABestiaryIconDummy)
                DrawLandingZone(spriteBatch);
            float sunk = Submerged && !NPC.IsABestiaryIconDummy ? SunkTicks : 0f;
            if (sunk > SinkTicks)
                return false;
            screenPos.Y -= sunk * SinkStep;
            float opacity = NPC.Opacity * (1f - sunk / (SinkTicks + 1f));

            // Середина тела бывает в блоках (прыжок сквозь мостки) — свет берём у головы
            Color light = NPC.IsABestiaryIconDummy ? drawColor     // в бестиарии белый, в Boss Checklist бывает чёрный силуэт
                : Lighting.GetColor(ArtPoint(new Vector2(36f, 28f)).ToTileCoordinates());
            light = NPC.GetNPCColorTintedByBuffs(light) * opacity;

            if (_plant > 0.5f)
                DrawPost(spriteBatch, screenPos, GripPoint(), _pose.Y, light);

            if (SwellPose is int swell and >= 0)
            {
                DrawSwell(spriteBatch, screenPos, light, swell);
                return false;
            }

            Texture2D body = TextureAssets.Npc[Type].Value;
            SpriteEffects flip = NPC.direction == 1 ? SpriteEffects.None : SpriteEffects.FlipHorizontally;
            Vector2 origin = new(NPC.direction == 1 ? BodyX * 2f : body.Width - BodyX * 2f, FootY * 2f);
            Vector2 feet = ArtPoint(new Vector2(BodyX, FootY)) - screenPos;
            BuffedBody.Draw(spriteBatch, NPC, body, feet, NPC.frame, light, 0f, origin, new Vector2(NPC.scale), flip);
            spriteBatch.Draw(_glow.Value, feet, NPC.frame, (NPC.IsABestiaryIconDummy ? drawColor : Color.White) * opacity, 0f, origin, NPC.scale, flip, 0f);

            if (_plant <= 0.5f)
            {
                DrawTrail(spriteBatch, screenPos);
                DrawPost(spriteBatch, screenPos, GripPoint(), _pose.Y, light);
            }
            DrawPart(spriteBatch, _arm.Value, ArtPoint(Shoulders[CurrentFrame]) - screenPos, WorldAngle(_pose.X), ArmOrigin * 2f, light);

            if (State == EState.Cast && Timer < CastWindup && Timer > 8)
                DrawNet(spriteBatch, screenPos, light);
            return false;
        }

        // Тиков от ухода под воду или до выхода из неё — что ближе
        private float SunkTicks => State switch
        {
            EState.Rise => RiseBoilTicks + 1 - Timer,
            EState.Dive => Math.Min(Timer - DiveHopTicks, DiveHopTicks + DiveTicks + 1 - Timer),
            _ => Timer - DiveHopTicks
        };

        // Часть вокруг своей точки; смотрит назад — отражена, чтобы свет на ней остался сверху
        private void DrawPart(SpriteBatch sb, Texture2D tex, Vector2 at, float angle, Vector2 origin, Color color)
        {
            bool back = Math.Cos(angle) < 0f;
            if (back)
                origin.Y = tex.Height - origin.Y;
            sb.Draw(tex, at, null, color, angle, origin, NPC.scale, back ? SpriteEffects.FlipVertically : SpriteEffects.None, 0f);
        }

        private void DrawPost(SpriteBatch sb, Vector2 screenPos, Vector2 grip, float degrees, Color color)
            => DrawPart(sb, _post.Value, grip - screenPos, WorldAngle(degrees), PostGrip * 2f, color);

        // Смаз сваи, пока она летит вниз
        private void DrawTrail(SpriteBatch sb, Vector2 screenPos)
        {
            if (State is EState.Cast or EState.Call)
                return;   // здесь свая только поднимается
            for (int i = TrailLength - 1; i > 0; i--)
            {
                if (_trail[i - 1] - _trail[i] < 9f)   // угол растёт — идёт вниз
                    continue;
                Color c = SoAVfx.Additive(TrailColor) * (0.42f * (1f - i / (float)TrailLength));
                DrawPost(sb, screenPos, _trailGrip[i], _trail[i], c);
            }
        }

        // Невод раскручивается над головой: растёт из комка
        private void DrawNet(SpriteBatch sb, Vector2 screenPos, Color light)
        {
            float grow = MathHelper.Clamp(Timer / CastWindup, 0f, 1f);
            Texture2D tex = _net.Value;
            int frameH = tex.Height / 3;
            int frame = grow < 0.35f ? 0 : 1 + (int)(Timer / 4f) % 2;
            float spin = (float)Math.Cos(Timer * 0.45f);
            Vector2 scale = frame == 0 ? Vector2.One : new Vector2(MathHelper.Lerp(0.4f, 0.95f, grow) * (0.75f + 0.25f * Math.Abs(spin)), 0.34f);
            sb.Draw(tex, NetPoint() - screenPos, new Rectangle(0, frame * frameH, tex.Width, frameH), light, 0f,
                new Vector2(tex.Width / 2f, frameH / 2f), scale, spin < 0f ? SpriteEffects.FlipHorizontally : SpriteEffects.None, 0f);
        }

        private void DrawLandingZone(SpriteBatch sb)
        {
            if (State == EState.Leap && Timer >= LeapAim)
                SoAVfx.DrawDangerZone(sb, _hop.To, LandZone, (Timer - LeapAim) / (LeapCrouch - LeapAim + LeapTicks));
            else if (State == EState.Dive && Timer > DiveHopTicks + DiveTicks - DiveWarnTicks)
                SoAVfx.DrawDangerZone(sb, _hop.To, LandZone,
                    (Timer - DiveHopTicks - DiveTicks + DiveWarnTicks) / (DiveWarnTicks + RiseHopTicks));
        }

        public override void BossHeadSpriteEffects(ref SpriteEffects spriteEffects)
            => spriteEffects = NPC.direction == 1 ? SpriteEffects.None : SpriteEffects.FlipHorizontally;

        public override void BossHeadSlot(ref int index)
        {
            if (Submerged)
                index = -1;   // под водой метка на карте выдала бы место выхода
        }
    }
}
