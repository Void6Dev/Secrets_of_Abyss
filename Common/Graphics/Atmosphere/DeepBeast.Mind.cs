using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;

namespace SoADev.Common.Graphics.Atmosphere
{
    public sealed partial class DeepBeast
    {
        private enum Mood
        {
            Seek,
            Listen,
            Wary,
            Relax,
            Recheck,
            Lured,
        }

        private const int LastPass = 2, ReturnPass = 3;

        private const int TaughtPass = 1;
        private const int ListenDelayMin = 12, ListenDelayMax = 36;
        private const float ListenChance = 0.5f;
        private const int ListenMinTicks = 96, ListenMaxTicks = 120, ListenGraceTicks = 36;
        private const float ListenSpeed = 1.2f, SinkSpeed = 5.1f;
        private const float ListenMaxExposure = 0.1f, ListenMaxDepth = 800f;
        private const int OweTries = 2;
        private const float ListenDrift = 0.2f, ListenHeadTurn = 0.002f, ListenEase = 0.12f, ListenJawEase = 0.14f;
        private const float LightGain = 0.05f, FlareGain = 0.10f, KindleGain = 0.014f;
        private const float EmberGain = 0.08f, EmberFade = 0.05f;
        private const float EmberHeadGlow = 0.45f, EmberBreath = 0.22f, EmberBreathRate = 0.055f;
        private const float EmberHaloPx = 120f, EmberHaloGain = 0.30f, EmberCorePx = 30f, EmberCoreGain = 0.95f;
        private static readonly Vector3 EmberColor = new(0.95f, 0.62f, 0.24f);

        private const int WaryTicks = 80, WaryMinTicks = 20, WaryPeerTicks = 30;
        private const float WaryTurn = 0.04f, WaryHeadTurn = 0.028f, WaryJaw = 0.34f;

        private const int RelaxTicks = 105, RelaxDarkTicks = 14, RelaxSpots = 2;
        private const float RelaxTurn = 0.06f, RelaxHeadTurn = 0.018f, RelaxJaw = 0.12f, RelaxSuspectPx = 620f;

        private const float RecheckExposure = 0.35f, RecheckTurn = 0.024f, RecheckAimed = 0.05f;
        private const int RecheckLostTicks = 8, RecheckForgetTicks = 45, RecheckPauseTicks = 44;
        private const int RecheckHoldTicks = 64, RecheckMaxTicks = 220, RecheckCooldown = 600;
        private const float SquintHalf = 0.13f, SquintEase = 0.14f;

        private const int LureTrust = 2, LureSpots = 1;
        private const int LureFreshTicks = 180, LureSettleTicks = 30, LureDeafTicks = 100;
        private const int LureStareMinTicks = 120, LureStareMaxTicks = 160;
        private const float LureDriftPx = 90f, LureClearPx = 160f, LureHurry = 1.35f, LureDepth = 620f, LureTurn = 0.032f, LureJaw = 0.26f;
        private const int LureSpotTries = 30;
        private const float LureSpotNear = 260f, LureSpotFar = 520f, LureSpotRise = 260f, LureSpotRandom = 0.4f;
        private const float LureSpotBlocked = 3f, LureSpotBlind = 1.2f, LureSpotTouch = 3f, LurePathPx = 320f, LureSpotWayPx = 1500f;
        private const float LureMissAngle = 0.65f, LureMissWeight = 5f, LureAside = 0.09f;
        private const float SpotSidePx = 160f, SpotTopPx = 120f, SpotFloorPx = 200f;

        private const int GlanceTicks = 30, DoubtCooldown = 480;
        private const float GlanceTurn = 0.06f;

        private const float ReturnChance = 0.5f;
        private const int LullMinTicks = 240, LullMaxTicks = 360, ReturnGrowlLead = 55;
        private const float LullHeart = 0.22f;
        private const int ReturnPeerMinTicks = 60, ReturnPeerMaxTicks = 85;

        private const float LookPx = 400f, LookEase = 0.09f, JawEase = 0.07f;

        private static SoundStyle HeardGrowl => DistantRoar with { Volume = 0.75f, Pitch = -0.4f };
        private static SoundStyle RecheckGrunt => DistantRoar with { Volume = 0.35f, Pitch = -0.9f };
        private static SoundStyle LureGrunt => DistantRoar with { Volume = 0.5f, Pitch = -0.2f };
        private static SoundStyle DoubtSnort => HuntRoar with { Volume = 0.3f, Pitch = -0.6f };
        private static SoundStyle ReturnGrowl => DistantRoar with { Volume = 0.85f, Pitch = -0.75f };

        private static Mood _mood;
        private static int _moodAge;
        private static float _ember;
        private static bool _listened;
        private static int _listenLeft, _listenFor, _owedTries;
        private static float _awaySide;
        private static float _glimpse;
        private static Vector2 _lastSeen;
        private static int _unlit, _aimed, _recheckIn;
        private static float _squint;
        private static Vector2 _lureAt, _lurePicked;
        private static int _lureStick, _lureIdentity, _lureTill, _lureAge, _lureStare, _luresTaken;
        private static bool _lurePending;
        private static int _glance, _doubtIn;
        private static bool _missed;
        private static int _lull;

        public static float Hush { get; private set; }

        private static bool Hidden => _stage is Stage.Omen or Stage.Away or Stage.Lull;

        private static bool Lulling => _active && _stage == Stage.Lull && _stageAge < _lull;

        private static bool Dimmed => _mood == Mood.Listen || _mood == Mood.Relax && _moodAge < RelaxDarkTicks;

        private static bool Stares => _mood switch
        {
            Mood.Seek => _peer > 0,
            Mood.Lured => _lureStare > 0,
            _ => true,
        };

        private static float LightKindle => _mood switch
        {
            Mood.Wary => FlareGain,
            Mood.Relax => KindleGain,
            _ => LightGain,
        };

        private static void ResetMind()
        {
            Hush = 0f;
            _lurePending = false;
            _luresTaken = 0;
            _recheckIn = 0;
            _doubtIn = 0;
            _missed = false;
            _lull = 0;
            ResetMood();
        }

        private static void ResetMood()
        {
            SetMood(Mood.Seek);
            _listened = false;
            _listenLeft = 0;
            _owedTries = 0;
            _glimpse = 0f;
            _unlit = 0;
            _glance = 0;
            _ember = 0f;
            _squint = 0f;
        }

        private static void SetMood(Mood mood)
        {
            _mood = mood;
            _moodAge = 0;
            _aimed = 0;
            _lureStare = 0;
        }

        private static bool Ponder(Player player)
        {
            _moodAge++;
            if (_recheckIn > 0)
                _recheckIn--;
            if (_doubtIn > 0)
                _doubtIn--;
            if (_glance > 0)
                _glance--;
            WatchLure(player);
            if (_mood == Mood.Seek && Slipped(player))
                StartRecheck();

            switch (_mood)
            {
                case Mood.Listen: Listen(player); break;
                case Mood.Wary: TurnToNoise(player); break;
                case Mood.Relax: LookAway(player); break;
                case Mood.Recheck: Recheck(player); break;
                case Mood.Lured: FollowLure(player); break;
            }
            return _mood != Mood.Seek;
        }

        private static float SwimSpeed(Player player)
        {
            Vector2 velocity = player.velocity;
            if (velocity.Y > 0f && velocity.Y < SinkSpeed && !player.controlDown)
                velocity.Y = 0f;
            return velocity.Length();
        }

        private static bool Hears(Vector2 at)
            => at.Y > _surfaceY && !InRefuge(at) && Vector2.DistanceSquared(_eye, at) < HearPx * HearPx;

        private static bool Hears(Player player)
            => player.Center.Y > _surfaceY && !Sheltered(player) && Vector2.DistanceSquared(_eye, player.Center) < HearPx * HearPx;

        private static bool HearsLoud(Player player) => _noise >= HeardNoise && Hears(player);

        private static void Look(Vector2 target, float speed, float turn, float ease, float depth = 0f)
        {
            Vector2 at = Apparent(_head);
            Vector2 look = (target - at).SafeNormalize(new Vector2(_dir, 0f));
            float y = ClampHeight(at.Y + look.Y * LookPx, at.X, at.X + look.X * LookPx);
            Steer(Place(new Vector2(at.X + look.X * LookPx, y), KeepsBack(at.X) ? PassDepth[0] : Math.Max(PassDepth[_pass], depth)), speed, turn, ease);
        }

        private static float AngleFromEye(Vector2 at) => (at - _eye).ToRotation();

        private static bool MindGaze(Player player, float course, ref float want, ref float turn)
        {
            switch (_mood)
            {
                case Mood.Listen:
                    want = _gaze;
                    turn = 0f;
                    return true;
                case Mood.Wary:
                    want = AngleFromEye(_lookAt);
                    turn = WaryTurn;
                    return true;
                case Mood.Relax:
                    want = course + _awaySide * GazeReach;
                    turn = RelaxTurn;
                    return true;
                case Mood.Recheck:
                    bool paused = _moodAge <= RecheckPauseTicks;
                    want = paused ? _gaze : AngleFromEye(_lastSeen);
                    turn = paused ? 0f : RecheckTurn;
                    return true;
                case Mood.Lured:
                    want = AngleFromEye(_lureAt);
                    float off = MathHelper.WrapAngle(want - AngleFromEye(player.Center));
                    if (Math.Abs(off) < LureMissAngle)
                        want += off >= 0f ? LureAside : -LureAside;
                    turn = LureTurn;
                    return true;
            }
            if (_glance <= 0)
                return false;
            want = AngleFromEye(_lureAt);
            turn = GlanceTurn;
            return true;
        }

        private static void PlanListen()
        {
            _listenLeft = 0;
            if (_listened || _pass == ReturnPass || _siege && _spotsLeft > 1)
                return;
            if (_pass == TaughtPass || !_hurry && Main.rand.NextFloat() < ListenChance)
                _listenLeft = _peer - Main.rand.Next(ListenDelayMin, ListenDelayMax);
        }

        private static bool TimeToListen()
            => _listenLeft > 0 && _peer <= _listenLeft && !_listened && _calm == 0 && !_lurePending
            && _exposure <= ListenMaxExposure && _noise < HeardNoise && LampVisible;

        private static bool LampVisible => _light > KillLight && _head.Z < ListenMaxDepth;

        private static bool OwesListen() => _pass == TaughtPass && !_listened && _spotsLeft <= 1 && _calm == 0;

        private static void StartListen()
        {
            SetMood(Mood.Listen);
            _listened = true;
            _listenLeft = 0;
            _listenFor = Main.rand.Next(ListenMinTicks, ListenMaxTicks + 1);
        }

        private static void Listen(Player player)
        {
            Look(Apparent(_head + _heading * LookPx), ListenDrift, ListenHeadTurn, ListenEase);
            _jaw = MathHelper.Lerp(_jaw, 0f, ListenJawEase);

            bool stirs = player.itemAnimation > 0 || SwimSpeed(player) > ListenSpeed;
            if (_moodAge > ListenGraceTicks && stirs && !BaitedNow && Hears(player.Center))
            {
                SetMood(Mood.Wary);
                _exposure = 0f;
                _glimpse = 0f;
                _noise = 0f;
                _suspect = _lookAt = player.Center;
                SoundEngine.PlaySound(HeardGrowl, Vector2.Lerp(player.Center, _eye, 0.5f));
                return;
            }
            if (_moodAge < _listenFor)
                return;
            SetMood(Mood.Relax);
            _awaySide = MathHelper.WrapAngle(AngleFromEye(player.Center) - HeadingAngle) >= 0f ? -1f : 1f;
        }

        private static void TurnToNoise(Player player)
        {
            Look(_lookAt, PeerSpeed, WaryHeadTurn, LookEase);
            _jaw = MathHelper.Lerp(_jaw, WaryJaw, JawEase);
            bool loud = _moodAge > WaryMinTicks && HearsLoud(player);
            if (_moodAge < WaryTicks && !loud)
                return;
            SetMood(Mood.Seek);
            _lookIn = 0;
            if (loud)
                _peer = Math.Max(_peer, WaryPeerTicks);
            else
                EndPeer(player);
        }

        private static void LookAway(Player player)
        {
            Vector2 away = (HeadingAngle + _awaySide * GazeReach).ToRotationVector2();
            Look(_eye + away * LookPx, PeerSpeed, RelaxHeadTurn, LookEase);
            _jaw = MathHelper.Lerp(_jaw, RelaxJaw, JawEase);
            if (HearsLoud(player))
            {
                SetMood(Mood.Seek);
                return;
            }
            if (_moodAge < RelaxTicks)
                return;
            SetMood(Mood.Seek);
            _suspect = _eye + away * RelaxSuspectPx;
            SkipSpots(RelaxSpots);
            EndPeer(player);
        }

        private static void RememberGlimpse(Player player, bool seen)
        {
            if (_mood == Mood.Recheck)
                _glimpse = 0f;
            else if (seen)
            {
                _glimpse = Math.Max(_glimpse, _exposure);
                _lastSeen = player.Center;
                _unlit = 0;
            }
            else if (_glimpse > 0f && ++_unlit > RecheckForgetTicks)
                _glimpse = 0f;

            bool squints = _mood is Mood.Lured or Mood.Wary || _mood == Mood.Recheck && _moodAge > RecheckPauseTicks;
            _squint = MathHelper.Lerp(_squint, squints ? 1f : 0f, SquintEase);
        }

        private static bool Slipped(Player player)
            => _recheckIn == 0 && _calm == 0 && _glimpse >= RecheckExposure && _unlit >= RecheckLostTicks
            && _noise < HeardNoise && Beyond(player) < 0f;

        private static void StartRecheck()
        {
            SetMood(Mood.Recheck);
            _recheckIn = RecheckCooldown;
            _glimpse = 0f;
            _suspect = _lastSeen;
            SoundEngine.PlaySound(RecheckGrunt, _eye);
        }

        private static void Recheck(Player player)
        {
            bool paused = _moodAge <= RecheckPauseTicks;
            Look(paused ? Apparent(_head + _heading * LookPx) : _lastSeen, paused ? ListenDrift : PeerSpeed, PeerTurn, LookEase);
            _jaw = MathHelper.Lerp(_jaw, paused ? 0f : WaryJaw, JawEase);
            if (!paused && Math.Abs(MathHelper.WrapAngle(AngleFromEye(_lastSeen) - _gaze)) < RecheckAimed)
                _aimed++;
            bool loud = HearsLoud(player);
            if (_aimed < RecheckHoldTicks && _moodAge < RecheckMaxTicks && !loud)
                return;
            SetMood(Mood.Seek);
            _lookIn = 0;
            if (!loud && _spotsLeft > 0)
                EndPeer(player);
        }

        internal static void Tempt(Vector2 at, Projectile stick = null)
        {
            if (Asleep && stick == null)
                HearBlast(at);
            if (!_active || Asleep || at.Y < _surfaceY || InRefuge(at))
                return;
            _lurePending = true;
            _lureAt = at;
            _lureStick = stick?.whoAmI ?? -1;
            _lureIdentity = stick?.identity ?? -1;
            _lureTill = _age + LureFreshTicks;
            _lureAge = 0;
        }

        private static bool Trusts => _luresTaken < LureTrust;

        private static bool BaitedNow => _lurePending && Trusts && Hears(_lureAt);

        private static void TrackStick()
        {
            if (_lureStick < 0)
                return;
            Projectile stick = Main.projectile[_lureStick];
            if (!stick.active || stick.identity != _lureIdentity || InRefuge(stick.Center))
                _lureStick = -1;
            else
                _lureAt = stick.Center;
        }

        private static void WatchLure(Player player)
        {
            if (!_lurePending || _mood == Mood.Lured)
            {
                if (_lurePending)
                    _lureTill++;
                return;
            }
            bool thrown = _lureStick >= 0;
            TrackStick();
            _lureAge++;
            if (_age > _lureTill)
            {
                _lurePending = false;
                return;
            }
            if (_calm > 0 || !Hears(_lureAt))
                return;
            if (Trusts)
                _noise = 0f;
            if (thrown && _lureAge < LureSettleTicks && Vector2.DistanceSquared(_lureAt, player.Center) < LureClearPx * LureClearPx)
                return;

            _lurePending = false;
            if (Trusts)
                TakeLure(player);
            else
                Doubt();
        }

        private static void TakeLure(Player player)
        {
            SetMood(Mood.Lured);
            _luresTaken++;
            _noise = 0f;
            _glimpse = 0f;
            _peer = 0;
            _listenLeft = 0;
            _spotsLeft = Math.Max(_spotsLeft, 1);
            _spot = LureSpot(player);
            SoundEngine.PlaySound(LureGrunt, _eye);
        }

        private static void Doubt()
        {
            if (_doubtIn > 0)
                return;
            _doubtIn = DoubtCooldown;
            _glance = GlanceTicks;
            _jaw = 0f;
            SoundEngine.PlaySound(DoubtSnort, _eye);
        }

        private static void FollowLure(Player player)
        {
            TrackStick();
            if (_moodAge <= LureDeafTicks)
                _noise = 0f;
            else if (HearsLoud(player))
            {
                SetMood(Mood.Seek);
                return;
            }

            if (_lureStare == 0)
            {
                if (Vector2.DistanceSquared(_lureAt, _lurePicked) > LureDriftPx * LureDriftPx)
                    _spot = LureSpot(player);
                Vector2 at = Apparent(_head);
                float left = Vector2.Distance(at, _spot);
                if (left > SpotReachPx && _moodAge < SpotTimeout)
                {
                    SwimToSpot(at, left, LureHurry, LureDepth);
                    return;
                }
                _lureStare = Main.rand.Next(LureStareMinTicks, LureStareMaxTicks);
            }

            Look(_lureAt, PeerSpeed, PeerTurn, LookEase, LureDepth);
            _jaw = MathHelper.Lerp(_jaw, LureJaw, JawEase);
            if (--_lureStare > 0)
                return;
            SetMood(Mood.Seek);
            _suspect = _lureAt;
            SkipSpots(LureSpots);
            EndPeer(player);
        }

        private static void SkipSpots(int count) => _spotsLeft = Math.Max(_spotsLeft - count, Math.Min(_spotsLeft, 1));

        private static Vector2 LureSpot(Player player)
        {
            Vector2 at = Apparent(_head), result = _lureAt;
            _lurePicked = _lureAt;
            float best = float.MinValue, halfHeight = Main.screenHeight / 2f - SpotTopPx;
            for (int i = 0; i < LureSpotTries; i++)
            {
                Vector2 p = _lureAt + new Vector2(Main.rand.NextFloat(LureSpotNear, LureSpotFar) * (Main.rand.NextBool() ? 1f : -1f),
                    Main.rand.NextFloat(-LureSpotRise, LureSpotRise));
                p.X = MathHelper.Clamp(p.X, player.Center.X - HalfView + SpotSidePx, player.Center.X + HalfView - SpotSidePx);
                p.Y = MathHelper.Clamp(p.Y, player.Center.Y - halfHeight, player.Center.Y + halfHeight);
                if (_lair)
                    p.X = ClampToLair(p.X);
                p.Y = ClampHeight(p.Y, p.X - SpotFloorPx, p.X + SpotFloorPx);

                float score = Main.rand.NextFloat(LureSpotRandom) - Vector2.Distance(at, p) / LureSpotWayPx;
                if (Blocked(p.X) || InRefuge(p) || SightVision.BlocksSight((int)(p.X / 16f), (int)(p.Y / 16f)))
                    score -= LureSpotBlocked;
                if (!SeesThrough(p, _lureAt))
                    score -= LureSpotBlind;
                float clear = DistanceToSegment(player.Center, at, p);
                if (clear < LurePathPx)
                    score -= LureSpotTouch * (1f - clear / LurePathPx);
                float off = Math.Abs(MathHelper.WrapAngle((player.Center - p).ToRotation() - (_lureAt - p).ToRotation()));
                if (off < LureMissAngle && Vector2.Distance(p, player.Center) < PeerLength)
                    score -= LureMissWeight * (1f - off / LureMissAngle);
                if (score <= best)
                    continue;
                best = score;
                result = p;
            }
            return result;
        }

        private static bool ComesBack(Player player)
            => _pass == LastPass && !_missed && !player.dead && Main.rand.NextFloat() < ReturnChance;

        private static void StartLull()
        {
            _lull = Main.rand.Next(LullMinTicks, LullMaxTicks + 1);
            Enter(Stage.Lull);
        }

        private static void UpdateLull(Player player)
        {
            if (_stageAge == _lull)
            {
                _pass = ReturnPass;
                if (Blocked(player.Center.X - _dir * HalfView))
                    _dir = -_dir;
                SoundEngine.PlaySound(ReturnGrowl, player.Center + new Vector2(-_dir * HalfView, 0f));
            }
            if (_stageAge >= _lull + ReturnGrowlLead)
                Appear(player);
        }
    }
}
