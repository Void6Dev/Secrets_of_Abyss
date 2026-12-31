using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.Localization;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Atmosphere;
using SoADev.Common.Systems;
using SoADev.Content.NPCs.Bosses.KingCrab;

namespace SoADev.Content.NPCs.Bosses
{
    // Приговор.
    //   Slain — тянется к своей звезде, пока гаснут остальные; она остаётся одна (на земле или в руках у того, кто её взял)
    //   и гаснет последней. Тогда небо рвётся там, где он ходил: разлом в нём навсегда (WandererHole).
    //   Spared — звезда вернулась на место, по нему пробегает свет. Встаёт, снимает шляпу перед тем, кто помог, оставляет
    //   мешок и уходит пешком на небо. Второй раз он оттуда не сойдёт, но в телескоп его видно.
    // Мешок с добычей раскрывается в обоих случаях. Счёт — Timer, он же тики частей Slain и Spared.
    public partial class VoidWanderer
    {
        private const int SlainFade = 56, SlainAlone = 196, SlainLast = 312, SlainTear = 366, SlainOpen = 560, SlainDone = 584;
        private const int SparedMeet = 40, SparedRise = 112, SparedBow = 152, SparedWalk = 240, SparedHome = 520, SparedGaze = 572, SparedOpen = 590, SparedDone = 614;
        internal const int SlainMusic = 1200, SparedMusic = 1200;       // дальше в этих частях тишина

        // Всё показано: можно гаснуть и отдавать добычу. Клиент мог отстать на пару тиков
        private bool Settled => State == EState.Slain && Timer >= (Server ? SlainDone : SlainOpen) || State == EState.Spared && Timer >= (Server ? SparedDone : SparedOpen);

        private float OpensAt => State == EState.Slain ? SlainOpen : State == EState.Spared ? SparedOpen : float.MaxValue;

        // Его самого на земле уже нет
        private bool Gone => State == EState.Slain && Timer > SlainAlone + 16 || State == EState.Spared && Timer >= SparedWalk;

        private void Slain()
        {
            StandAt(Timer > SlainLast + 40 ? _sackAt - new Vector2(0f, 70f) : KneelAt(_crawled));       // добыча выпадет из мешка
            NPC.direction = Timer < 34f ? _stung : ToStar;
            Settle(SlainDone);
        }

        private void Spared(Player target)
        {
            StandAt(Timer >= SparedWalk ? _sackAt - new Vector2(0f, 70f) : KneelAt(_crawled));
            Player friend = Carrier is { active: true } giver ? giver : target;        // дополз сам — кланяется тому, кто не добил
            NPC.direction = Carrier == null && Timer < SparedMeet + 24 ? ToStar : SideOf(friend.Center.X - KneelAt(_crawled).X);
            Settle(SparedDone);
        }

        private void Settle(int done)
        {
            if (Timer < done)
                return;
            NPC.velocity = Vector2.Zero;
            NPC.dontTakeDamage = false;
            if (Server)
                NPC.StrikeInstantKill();
        }

        public override void OnKill()
        {
            NPC.SetEventFlagCleared(ref DownedBossSystem.downedVoidWanderer, -1);
            if (State != EState.Spared)
                NPC.SetEventFlagCleared(ref DownedBossSystem.slainVoidWanderer, -1);
        }

        // Пощадили — «побеждён» про него не скажут
        public override bool ModifyDeathMessage(ref NetworkText customText, ref Color color) => State == EState.Spared;

        // ---------- ПОЗЫ ----------

        private int SlainAct => Timer < 34f ? PlantFirst : Timer < 48f ? BraceFirst + 1 : LaunchFrame;     // посмотрел — и снова тянется

        private int SparedAct
        {
            get
            {
                if (Timer < SparedMeet + 24)
                    return BraceFirst;
                if (Timer < SparedRise)
                    return PlantFirst;
                if (Timer < SparedBow)
                    return Timer < SparedRise + 12 ? BraceFirst : 0;
                float t = Timer - SparedBow;
                return t < 10f || t is > 66f and < 78f ? SkidFirst + 1 : t < 66f ? BowFirst : 0;       // взялся за шляпу, поклон
            }
        }

        // ---------- ДОБИЛИ ----------

        // Последняя звезда бьётся трижды, каждый раз слабее
        private static readonly int[] SlainBeats = { SlainAlone + 14, SlainAlone + 48, SlainAlone + 88 };

        private void SlainFx()
        {
            WandererDusk.Hold();
            WandererMusic.Linger(SlainMusic - (int)Timer);
            Vector2 at = Carrier is { active: true, dead: false } carrier ? HeldStar(carrier) : StarRest;
            float power = 1f;
            for (int i = 0; i < SlainBeats.Length; i++)
                power -= 0.2f * Ramp(Timer, SlainBeats[i], SlainBeats[i] + 20);
            if (Timer < SlainLast)
                ShowStar(at, power);
            else
                _starPower = 0f;
            if (Timer >= SlainTear)
                WandererHole.Tear(Ramp(Timer, SlainTear, SlainTear + 110));

            if (Timer > SlainFade && Timer < SlainAlone && Main.rand.NextBool(3))
                Spark(NPC.Center + Main.rand.NextVector2Circular(36f, 70f), new Vector2(Main.rand.NextFloat(-0.4f, 0.4f), -1.2f), 0.9f);      // тело уходит дымом
            if (!Watching)
                return;
            if (Timer < SlainOpen - 30)
                CrabSummonFx.RequestLetterbox();
            // Сперва он, потом одна звезда, потом взгляд вверх
            if (Timer < SlainAlone)
                CameraFocusFx.Frame((NPC.Center + _starSeen) / 2f, 0.6f, 0.3f);
            else if (Timer < SlainLast + 14)
                CameraFocusFx.Frame(_starSeen, 0.8f, 0.3f);
            else if (Timer < SlainOpen - 40)
                LookUp(Ease(Ramp(Timer, SlainLast + 14, SlainTear)));
        }

        private void SlainSounds()
        {
            for (int i = 0; i < StarCount; i++)
            {
                if (i == (int)Star.Face || DarkAt(i) <= 0f || !Heard(DarkAt(i)))
                    continue;
                Chime(StarWorld((Star)i), -0.35f - 0.08f * (DarkOrder[i] - DarkAfter[2]), 0.4f);
                for (int k = 0; k < 6; k++)
                    Spark(StarWorld((Star)i), Main.rand.NextVector2Circular(1.6f, 1.6f) + new Vector2(0f, 0.6f), 0.9f);
            }
            if (Heard(SlainLast))
            {
                Chime(_starSeen, -0.95f, 0.6f);
                for (int k = 0; k < 16; k++)
                    Spark(_starSeen, Main.rand.NextVector2Circular(1.8f, 1.8f) + new Vector2(0f, 0.7f), 1.2f);
            }
            if (Heard(SlainTear))
            {
                SoundEngine.PlaySound(SoundID.DD2_BetsyWindAttack with { Pitch = -0.9f, Volume = 0.8f });
                SoundEngine.PlaySound(SoundID.Item14 with { Pitch = -0.95f, Volume = 0.6f });
                Shake(Main.LocalPlayer.Center, 8f);
            }
            SackFx();
        }

        // ---------- ПОЩАДИЛИ ----------

        private Vector2 _starFrom;              // откуда звезда пошла к нему
        private EState _starFor;

        private float RelitAt(int star) => SparedMeet + 8 + (StarCount - 1 - DarkOrder[star]) * 3.4f;       // свет бежит от ладони к посоху

        private void SparedFx()
        {
            WandererDusk.Hold();
            WandererMusic.Linger(SparedMusic - (int)Timer);
            if (_starFor != EState.Spared)
            {
                _starFor = EState.Spared;
                _starFrom = _starSeen == Vector2.Zero ? StarRest : _starSeen;
            }
            if (Timer < SparedWalk)
                _away = SideOf(KneelAt(_crawled).X - Main.LocalPlayer.Center.X);
            Vector2 face = StarWorld(Star.Face);
            if (Timer < SparedMeet)
            {
                float t = Ease(Ramp(Timer, 0f, SparedMeet));
                _starSeen = Vector2.Lerp(_starFrom, face, t) - new Vector2(0f, 40f * MathF.Sin(t * MathHelper.Pi));
                _starPower = 1f;
                Lighting.AddLight(_starSeen, 0.8f, 0.9f, 1.2f);
                Spark(_starSeen, Main.rand.NextVector2Circular(0.6f, 0.6f), 1f);
            }
            else
                _starPower = 0f;
            if (Timer is >= SparedMeet and < SparedWalk)
                Lighting.AddLight(NPC.Center, 0.6f, 0.7f, 1f);

            if (!Watching)
                return;
            if (Timer < SparedGaze)
                CrabSummonFx.RequestLetterbox();
            if (Timer < SparedWalk + 30)
                CameraFocusFx.Frame(KneelAt(_crawled), 0.6f, 0.3f);
            else if (Timer < SparedGaze)
                LookUp(Ease(Ramp(Timer, SparedWalk + 30, SparedWalk + 130)));
        }

        private float _lookRise;                // на сколько кадра поднимается камера: у каждого клиента своё, по рельефу над ним

        // Взгляд на его место среди звёзд: камера вверх, горы задника вниз. Звать каждый тик, share — от нуля
        private void LookUp(float share)
        {
            if (_lookRise <= 0f || share <= 0f)
                _lookRise = SkyGaze.ClearRise(WandererHole.PlaceInWorld);
            SkyGaze.Look(share);
            CameraFocusFx.Frame(Main.LocalPlayer.Center - new Vector2(0f, Main.screenHeight * _lookRise * 1.2f), share, _lookRise);
        }

        private void SparedSounds()
        {
            if (Heard(SparedMeet))
            {
                SoundEngine.PlaySound(SoundID.Item29 with { Pitch = 0.1f, Volume = 1f }, NPC.Center);
                SoundEngine.PlaySound(SoundID.Item4 with { Pitch = 0f, Volume = 0.7f }, NPC.Center);
                for (int i = 0; i < 40; i++)
                    Spark(StarWorld(Star.Face), Main.rand.NextVector2Circular(6f, 6f), Main.rand.NextFloat(1f, 1.7f));
            }
            for (int i = 0; i < StarCount; i++)
            {
                if (i != (int)Star.Face && DarkOrder[i] % 2 == 0 && Heard(RelitAt(i)))
                    Chime(StarWorld((Star)i), 0.6f - 0.06f * DarkOrder[i], 0.4f);
            }
            if (Heard(SparedBow + 10))
                SoundEngine.PlaySound(SoundID.Item1 with { Pitch = -0.6f, Volume = 0.4f }, NPC.Center);
            // Ступени под ногами: искра и звон, всё выше
            for (int i = 0; i < SkySteps; i++)
            {
                if (!Heard(SparedWalk + (i + 1) * SkyStep))
                    continue;
                Vector2 foot = WalkAt(Timer, out float scale, out _) + new Vector2(0f, FeetBelow * scale);
                Chime(Main.LocalPlayer.Center + (foot - Main.LocalPlayer.Center) * 0.4f, -0.3f + 0.075f * i, 0.36f - 0.012f * i);
                for (int k = 0; k < 7; k++)
                    Spark(foot + new Vector2(Main.rand.NextFloat(-22f, 22f) * scale, 0f), new Vector2(0f, Main.rand.NextFloat(0f, 0.6f)), 1.1f * scale);
            }
            SackFx();
        }

        // Уходит в небо
        private const int SkyStep = 20, SkySteps = (SparedHome - SparedWalk) / SkyStep;
        private const float SkyScale = 0.42f, WalkAside = 520f;
        private int _away = 1;                  // в какую сторону уходит: каждый игрок видит его со своего места

        // Середина фигуры в мире и её размер: сперва прочь от игрока, потом всё круче вверх, на своё место среди звёзд.
        // way — куда идёт: на полпути поворачивает
        private Vector2 WalkAt(float timer, out float scale, out int way)
        {
            float t = Ramp(timer, SparedWalk, SparedHome), u = 1f - t;
            Vector2 from = KneelAt(_crawled), to = WandererHole.PlaceInWorld;
            Vector2 aside = from + new Vector2(_away * WalkAside, -80f);
            way = SideOf(u * (aside.X - from.X) + t * (to.X - aside.X));
            scale = MathHelper.Lerp(1f, SkyScale, Ease(t));
            return from * (u * u) + aside * (2f * u * t) + to * (t * t);
        }

        // Батч открыт и открытым остаётся
        private void DrawWalkAway(SpriteBatch sb)
        {
            float t = Ramp(Timer, SparedWalk, SparedHome);
            Vector2 at = WalkAt(Timer, out float scale, out int way) - Main.screenPosition;
            var pose = new SkyPose
            {
                Frame = t < 1f ? (int)((Timer - SparedWalk) / (SkyStep / 4f)) % WalkFrames : 0,
                Alpha = 1f - Ramp(Timer, SparedHome + 24, SparedHome + 58),       // раньше, чем вернутся горы
                Lines = 1f,
                Flesh = 1f - Ease(Ramp(t, 0.3f, 0.8f)),
                Lit = t < 1f ? -99f : (Timer - SparedHome) * 0.7f,
                Bare = true,
            };
            Matrix place = Matrix.CreateTranslation(new Vector3(-SkyAnchor * 2f, 0f)) * Matrix.CreateScale(way * scale, scale, 1f)
                * Matrix.CreateTranslation(new Vector3(at, 0f)) * SoAVfx.WorldTransform;
            sb.End();
            DrawInSky(sb, Vector2.Zero, pose, place);
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, Main.Rasterizer, null, SoAVfx.WorldTransform);
        }
    }
}
