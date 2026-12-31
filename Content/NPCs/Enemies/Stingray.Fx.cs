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
using SoADev.Content.Buffs;
using SoADev.Content.Projectiles;

namespace SoADev.Content.NPCs.Enemies
{
    // Показ ската, на бой не влияет. Звуки и вспышки — от смены состояния и кадра, а не от «таймер равен X»:
    // в сети таймер приходит пакетом, и такие разовые события терялись бы или двоились.
    // Все эффекты замаха привязаны к хвосту: смаз — в самом захлёсте, ток бежит от корня к жалу толчками
    // и каждым толчком раздувает заряд, пузыри срываются с острия
    internal partial class Stingray
    {
        private static readonly Vector2 WingTip = new(121f, 127f);

        private static readonly Color BubbleColor = new(170, 215, 255);
        private static readonly Color AfterimageColor = new(70, 137, 218);
        private static readonly Color EyespotLight = new(120, 185, 255);
        private static readonly Color VenomColor = new(168, 173, 253);
        private static readonly Color VenomLight = new(249, 204, 207);
        private static readonly Color DimGold = new(219, 178, 122);
        private const int SelfLight = 125;        // темнее этого тело не бывает: синее на чёрной воде пропало бы
        private const int Afterimages = 4;

        // Строки листа смаза
        private const int SmearFrameCount = 8;
        private const int SmearHoldTicks = 3;     // свежий смаз стоит столько, потом рвётся на струи

        // Толчки тока: на каком такте замаха толчок выходит из корня хвоста. Приходят вместе со сменой позы
        private static readonly int[] PulseStarts = [20, 28, 36];
        private const int PulseTicks = 7;
        private const float PulseLength = 0.42f;  // доля хвоста
        private const int ChargeFrameCount = 7;
        private const int ChargeFlickTicks = 3;
        private const int SqueezeTicks = 4;       // перед выстрелом заряд сжимается

        private static Asset<Texture2D> _glowMask;
        private static Asset<Texture2D> _smear;
        private static Asset<Texture2D> _chargeSheet;

        private RayState _shownState;
        private Beat[] _recoverClip;              // чем кончилась атака; null — просто дрейфует
        private int _shownTicks;
        private int _shownFrame = -1;
        private int _held;                        // сколько тиков стоит текущий кадр клипа
        private int _shownCharge;
        private bool _shownFlap;
        private float _glow = 0.6f;

        public override void Unload()
        {
            _glowMask = null;
            _smear = null;
            _chargeSheet = null;
        }

        private Beat[] Clip => State switch
        {
            RayState.ShotWindup => ShotWindupClip,
            RayState.StingWindup => StingWindupClip,
            RayState.Sting => StingClip,
            RayState.Recover => _recoverClip,
            _ => null
        };

        public override void FindFrame(int frameHeight)
        {
            if (NPC.IsABestiaryIconDummy)
                _swimPhase = (_swimPhase + 0.13f) % SwimFrames;

            int frame = Clip is { } clip ? FrameAt(clip, State == RayState.Recover ? _shownTicks : Elapsed, out _held) : -1;
            if (frame != _shownFrame && !Main.dedServ && !NPC.IsABestiaryIconDummy)
                OnFrameShown(frame);
            _shownFrame = frame;
            NPC.frame.Y = (frame < 0 ? (int)_swimPhase : frame) * frameHeight;
        }

        public override void PostAI()
        {
            if (Main.dedServ)
                return;

            _shownTicks++;
            if (State != _shownState)
            {
                OnStateShown(_shownState, State);
                _shownState = State;
            }

            float goal = State switch
            {
                RayState.Recover => 0.12f,
                RayState.Sting => 1f,
                RayState.Glide => 0.6f + 0.15f * MathF.Sin(Main.GameUpdateCount * 0.05f + NPC.whoAmI),
                RayState.StingWindup => 0.9f,
                _ => 0.3f + 0.25f * _shownCharge
            };
            _glow = MathHelper.Lerp(_glow, goal, 0.15f);
            Lighting.AddLight(NPC.Center, EyespotLight.ToVector3() * (0.5f * _glow));

            if (State == RayState.ShotWindup)
                UpdateCharge();
            else if (NPC.wet)
                SwimFx();
        }

        private void OnStateShown(RayState from, RayState to)
        {
            _shownTicks = 0;
            _shownCharge = 0;
            switch (to)
            {
                case RayState.ShotWindup:
                case RayState.StingWindup:
                    // Сжался: вода выходит из-под крыльев
                    Bubbles(NPC.Center + new Vector2(0f, 14f), new Vector2(NPC.direction * 0.5f, 0.4f), 5);
                    break;
                case RayState.Sting:
                    LungeFx();
                    break;
                case RayState.Recover:
                    // Оглушение срывает замах, и тогда выстрела не было: его Recover длиннее
                    bool shot = from == RayState.ShotWindup && Timer <= ShotRecoverTicks;
                    _recoverClip = shot ? AfterShotClip : from == RayState.Glide ? null : AfterStingClip;
                    if (shot)
                        ShotFx();
                    break;
            }
        }

        // --- Замах ---

        private void OnFrameShown(int frame)
        {
            switch (frame)
            {
                case WhipLowFrame:
                case WhipHighFrame:
                    WhipFx(frame, 2);
                    break;
                case OverFrame:
                    // Щелчок кнута: хвост перелетел, жало остановилось
                    SoundEngine.PlaySound(SoundID.Item153 with { Volume = 0.45f, Pitch = -0.35f, PitchVariance = 0.1f }, NPC.Center);
                    WhipFx(frame, 5);
                    _glow = 1.3f;
                    break;
                case CockFrame when State == RayState.StingWindup && _shownFrame != CockShakeFrame:
                    VenomFx();
                    break;
            }
        }

        // Пузыри летят туда же, куда шло жало: разница его мест на двух соседних позах
        private void WhipFx(int frame, int count)
        {
            Vector2 tip = FramePoint(TailPoint(frame, 1f));
            Vector2 swing = tip - FramePoint(TailPoint(frame - 1, 1f));
            Bubbles(tip, swing * 0.03f, count);
            for (int i = 0; i < count; i++)
            {
                SoAParticles.SpawnStreak(tip - swing * Main.rand.NextFloat(0.4f), swing.RotatedByRandom(0.35f) * Main.rand.NextFloat(0.03f, 0.07f),
                    i % 2 == 0 ? StingrayBolt.SparkColor : BubbleColor, 2f, 0.02f, Main.rand.Next(9, 15), 2.5f);
            }
        }

        // Перед ударом на жале выступает яд: по нему и видно, что будет не выстрел
        private void VenomFx()
        {
            Vector2 tip = FramePoint(TailPoint(CockFrame, 1f));
            SoundEngine.PlaySound(SoundID.Item17 with { Volume = 0.6f, Pitch = -0.6f }, tip);
            SoAParticles.SpawnGlint(tip, StingrayBolt.CoreColor, 18f, 12, StingTip);
            for (int i = 0; i < 5; i++)
            {
                SoAParticles.SpawnDroplet(tip + Main.rand.NextVector2Circular(4f, 4f), new Vector2(-NPC.direction * Main.rand.NextFloat(0.8f), Main.rand.NextFloat(-0.6f, 0.4f)),
                    i % 2 == 0 ? VenomColor : VenomLight, i == 0 ? 4f : 2f, Main.rand.Next(26, 42), 0.06f, 0.96f);
            }
        }

        // Сколько толчков уже дошло до жала
        private int Charge
        {
            get
            {
                int level = 0;
                foreach (int start in PulseStarts)
                    level += Elapsed >= start + PulseTicks ? 1 : 0;
                return level;
            }
        }

        private void UpdateCharge()
        {
            Vector2 tip = StingTip();
            if (Elapsed >= PulseStarts[0])
                Lighting.AddLight(tip, StingrayBolt.GlowColor.ToVector3() * (0.35f + 0.3f * Charge));
            if (Charge <= _shownCharge)
                return;

            _shownCharge = Charge;
            _glow = 0.7f + 0.25f * _shownCharge;
            SoundEngine.PlaySound(SoundID.DD2_LightningBugZap with { Volume = 0.35f + 0.15f * _shownCharge, Pitch = -0.4f + 0.25f * _shownCharge }, tip);
            // Вода втягивается в заряд
            for (int i = 0; i < 2 + _shownCharge; i++)
            {
                Vector2 away = Main.rand.NextVector2CircularEdge(26f, 26f) * Main.rand.NextFloat(0.8f, 1.2f);
                SoAParticles.SpawnStreak(tip + away, -away * 0.11f, i % 3 == 0 ? StingrayBolt.SparkColor : StingrayBolt.EdgeColor, 2f, 0f, Main.rand.Next(6, 10), 2f);
            }
        }

        private void ShotFx()
        {
            Vector2 tip = FramePoint(StrikeTip);
            Vector2 forward = -NPC.velocity.SafeNormalize(new Vector2(-NPC.direction, 0f));
            SoundEngine.PlaySound(SoundID.Item94 with { Volume = 0.6f, Pitch = 0.3f }, tip);
            // Серп давления бежит перед разрядом
            SoAImpactFx.Horn(tip, 120f, forward, 0.75f, StingrayBolt.EdgeColor, AfterimageColor, 14);
            SoAParticles.AddLight(tip, StingrayBolt.GlowColor, 1.5f, 14);
            for (int i = 0; i < 12; i++)
            {
                // Две трети — узким снопом вперёд, остальное отбивает назад к скату
                bool back = i % 3 == 0;
                Vector2 way = back ? -forward.RotatedByRandom(1.1f) * Main.rand.NextFloat(1.5f, 3.5f) : forward.RotatedByRandom(0.45f) * Main.rand.NextFloat(4f, 8f);
                SoAParticles.SpawnStreak(tip, way, back ? DimGold : i % 3 == 1 ? StingrayBolt.EdgeColor : StingrayBolt.SparkColor, 2f, 0.04f, Main.rand.Next(10, 19), 2.5f);
            }
            Bubbles(tip, forward * 1.2f, 7);
        }

        // --- Удар ---

        private void LungeFx()
        {
            SoundEngine.PlaySound(SoundID.Item1 with { Volume = 0.9f, Pitch = -0.2f }, NPC.Center);
            Vector2 forward = NPC.velocity.SafeNormalize(new Vector2(NPC.direction, 0f));
            Vector2 tip = FramePoint(StrikeTip);
            SoAParticles.SpawnGlint(tip, StingrayBolt.SparkColor, 16f, 9, () => FramePoint(StrikeTip));
            // Струи вдоль броска, по обе стороны тела
            for (int i = 0; i < 9; i++)
            {
                Vector2 side = forward.RotatedBy(MathHelper.PiOver2) * Main.rand.NextFloat(-26f, 26f);
                SoAParticles.SpawnStreak(NPC.Center + side - forward * Main.rand.NextFloat(10f, 34f), forward * Main.rand.NextFloat(3f, 7f),
                    i % 3 == 0 ? StingrayBolt.SparkColor : AfterimageColor, 2f, 0f, Main.rand.Next(9, 16), 3.5f);
            }
            Bubbles(NPC.Center, -NPC.velocity * 0.12f, 9);
        }

        private void StingHitFx(Vector2 victim)
        {
            Vector2 at = Vector2.Lerp(StingBox.Center.ToVector2(), victim, 0.5f);
            SoAImpactFx.Burst(at, 40f, StingrayBolt.CoreColor, VenomLight, 6);
            for (int i = 0; i < 10; i++)
            {
                Vector2 way = new Vector2(NPC.direction, 0f).RotatedByRandom(1.2f) * Main.rand.NextFloat(1.5f, 4.5f);
                SoAParticles.SpawnDroplet(at, way, i % 3 == 0 ? VenomLight : VenomColor, i % 4 == 0 ? 4f : 2f, Main.rand.Next(20, 36), 0.08f, 0.95f);
            }
        }

        // Каждый взмах вниз срывает с крыла пузыри
        private void SwimFx()
        {
            bool down = _swimPhase >= SwimFrames / 2f;
            if (_shownFlap && !down && State == RayState.Glide && NPC.velocity.Length() > 3f)
                Bubbles(FramePoint(WingTip), new Vector2(-NPC.direction * 0.4f, 0.5f), 3);
            _shownFlap = down;
            // Жало рвёт воду: за остриём тянется дорожка пузырей
            if (StingOut)
                Bubbles(StingBox.Center.ToVector2(), -NPC.velocity * 0.04f, 1);
        }

        private void Bubbles(Vector2 at, Vector2 velocity, int count)
        {
            if (!NPC.wet)
                return;
            for (int i = 0; i < count; i++)
            {
                SoAParticles.SpawnBubble(at + Main.rand.NextVector2Circular(8f, 6f), velocity + Main.rand.NextVector2Circular(0.6f, 0.6f),
                    Main.rand.NextFloat(2f, 4f), BubbleColor, Main.rand.Next(45, 80));
            }
        }

        private void SpawnHurtFx(NPC.HitInfo hit)
        {
            bool dead = NPC.life <= 0;
            for (int i = 0; i < (dead ? 16 : 4); i++)
                Dust.NewDust(NPC.position, NPC.width, NPC.height, DustID.Blood, hit.HitDirection * 1.5f, -1f);
            Bubbles(NPC.Center, new Vector2(hit.HitDirection * 0.8f, -0.6f), dead ? 14 : 2);
            if (!dead)
                return;
            SoAParticles.AddLight(NPC.Center, StingrayBolt.EdgeColor, 1f, 14);
            for (int i = 0; i < 8; i++)
            {
                SoAParticles.SpawnStreak(NPC.Center, Main.rand.NextVector2Unit() * Main.rand.NextFloat(2f, 5f),
                    StingrayBolt.EdgeColor, 2f, 0.05f, Main.rand.Next(12, 20), 2.5f);
            }
        }

        // --- Отрисовка ---

        // Остриё там, где оно на нынешнем кадре
        private Vector2 StingTip() => FramePoint(TailPoint(Math.Max(_shownFrame, GatherFrame), 1f));

        public override bool PreDraw(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            _glowMask ??= ModContent.Request<Texture2D>(Texture + "_Glow");
            Texture2D texture = TextureAssets.Npc[Type].Value;
            bool mirrored = NPC.spriteDirection == 1;
            SpriteEffects flip = mirrored ? SpriteEffects.FlipHorizontally : SpriteEffects.None;

            // В бестиарии важна середина картинки, а не тела: хвост длинный
            if (NPC.IsABestiaryIconDummy)
            {
                Vector2 middle = mirrored ? new Vector2(FrameWidth - SwimMiddle.X, SwimMiddle.Y) : SwimMiddle;
                spriteBatch.Draw(texture, NPC.Center - screenPos, NPC.frame, drawColor, 0f, middle, NPC.scale, flip, 0f);
                return false;
            }

            Vector2 origin = mirrored ? new Vector2(FrameWidth - BodyOrigin.X, BodyOrigin.Y) : BodyOrigin;
            Vector2 offset = new Vector2(0f, NPC.gfxOffY) - screenPos;

            if (State == RayState.Sting)
            {
                for (int i = Afterimages; i > 0; i--)
                {
                    if (NPC.oldPos[i] == Vector2.Zero)
                        continue;
                    float fade = (1f - i / (Afterimages + 1f)) * 0.45f * Timer / StingTicks;
                    spriteBatch.Draw(texture, NPC.oldPos[i] + NPC.Size / 2f + offset, NPC.frame, SoAVfx.Additive(AfterimageColor * fade),
                        NPC.oldRot[i], origin, NPC.scale, flip, 0f);
                }
            }

            Vector2 at = NPC.Center + offset;
            if (SmearRow() is var row and >= 0)
            {
                _smear ??= ModContent.Request<Texture2D>(Texture + "_Smear");
                spriteBatch.Draw(_smear.Value, at, _smear.Frame(1, SmearFrameCount, 0, row), Color.White, NPC.rotation, origin, NPC.scale, flip, 0f);
            }

            Color lit = new(Math.Max((int)drawColor.R, SelfLight), Math.Max((int)drawColor.G, SelfLight), Math.Max((int)drawColor.B, SelfLight), drawColor.A);
            BuffedBody.Draw(spriteBatch, NPC, texture, at, NPC.frame, NPC.GetAlpha(NPC.GetNPCColorTintedByBuffs(lit)), NPC.rotation,
                origin, new Vector2(NPC.scale), flip);
            spriteBatch.Draw(_glowMask.Value, at, NPC.frame, SoAVfx.Additive(Color.White * Math.Min(_glow, 1f)), NPC.rotation, origin,
                NPC.scale, flip, 0f);

            if (State == RayState.ShotWindup && Elapsed >= PulseStarts[0])
                DrawCharge(spriteBatch, screenPos);
            return false;
        }

        // Смаз от хвоста: свежий держится три тика, потом рвётся на струи и пропадает
        private int SmearRow() => _shownFrame switch
        {
            WhipLowFrame => 0,
            WhipHighFrame => 1,
            OverFrame => _held < SmearHoldTicks ? 2 : 3,
            StrikeFrame => 4,
            HoldFrame when _held < SmearHoldTicks => 5,
            HoldFrame when _held < SmearHoldTicks * 2 => 6,
            ReboundFrame when _held < SmearHoldTicks => 7,
            _ => -1
        };

        // Ток по хвосту и заряд на жале
        private void DrawCharge(SpriteBatch spriteBatch, Vector2 screenPos)
        {
            _chargeSheet ??= ModContent.Request<Texture2D>(Texture + "_Charge");
            int level = Charge;
            Vector2 tip = StingTip();
            int flick = Elapsed / ChargeFlickTicks;
            int seed = NPC.whoAmI * 131 + flick * 17;

            if (level > 0)
            {
                Texture2D halo = SoAVfx.SoftGlow;
                spriteBatch.Draw(halo, tip - screenPos, null, SoAVfx.Additive(StingrayBolt.GlowColor * (0.25f + 0.18f * level)), 0f, halo.Size() / 2f,
                    (26f + 18f * level) / halo.Width, SpriteEffects.None, 0f);
            }

            SoAVfx.BeginPixelDeferred(spriteBatch);
            foreach (int start in PulseStarts)
                DrawPulse(Elapsed - start, seed);

            bool squeezed = Elapsed >= ShotWindupTicks - SqueezeTicks;
            if (level > 0)
            {
                // Короткие дуги бьют с заряда в воду, перед самым выстрелом их втягивает
                for (int i = 0; i < level && !squeezed; i++)
                {
                    Vector2 end = tip + (seed * 0.7f + i * 2.2f).ToRotationVector2() * (10f + 5f * level);
                    PixelLightning.Draw(tip, end, seed + i, StingrayBolt.EdgeColor, DimGold, 6f, 5f, 0f);
                }
                int cell = squeezed ? ChargeFrameCount - 1 : (level - 1) * 2 + flick % 2;
                Rectangle source = _chargeSheet.Frame(1, ChargeFrameCount, 0, cell);
                Vector2 corner = tip - source.Size() / 2f;
                corner = new Vector2(MathF.Round(corner.X / 2f), MathF.Round(corner.Y / 2f)) * 2f;
                spriteBatch.Draw(_chargeSheet.Value, corner - screenPos, source, Color.White);
            }
            SoAVfx.EndPixelBatch(spriteBatch);
        }

        // Толчок ползёт по изгибу хвоста: яркая голова и тусклый хвостик тока
        private void DrawPulse(int age, int seed)
        {
            if (age < 0 || age >= PulseTicks)
                return;
            const int Steps = 5;
            float head = MathHelper.Lerp(0f, 1f, (age + 1f) / PulseTicks);
            for (int i = 0; i < Steps; i++)
            {
                float from = head - PulseLength * (Steps - i) / Steps;
                float to = head - PulseLength * (Steps - i - 1) / Steps;
                if (to <= 0f)
                    continue;
                bool bright = i >= Steps - 2;
                PixelLightning.Draw(FramePoint(TailPoint(_shownFrame, from)), FramePoint(TailPoint(_shownFrame, to)), seed + i,
                    bright ? StingrayBolt.CoreColor : StingrayBolt.EdgeColor, bright ? StingrayBolt.EdgeColor : DimGold, 5f, 4f, 0f);
            }
        }
    }
}
