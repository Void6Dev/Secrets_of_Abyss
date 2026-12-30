using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Systems.Tide;
using SoADev.Common.UI;

namespace SoADev.Common.Systems.Fishing
{
    // Схватка в мире: рыба под поплавком, волны и брызги вокруг него, хищник с плавником над
    // водой, сундучок на леске, прыжок и рыба, которая едет к рыбаку. Только картинка, у каждого
    // клиента своя: всё берётся из синхронизированных данных FishingFight и его событий
    public class FishingScene
    {
        private const float Depth = 26f;
        private const float DiveDepth = 62f;
        private const float TiredDepth = 12f;
        private const float LeadAhead = 26f;

        private const float PredatorFrom = 300f;
        private const float PredatorDepth = 44f;
        private const float ChestDepth = 84f;
        private const float ChestLift = 20f;
        private const float ChestTow = 40f;
        private const int ChestSinkTicks = 40;
        private const int ChestHaulTicks = 14;
        private const int FishLeaveTicks = 34;
        private const int LineTicks = 16;
        private const int LineDrops = 9;

        private static readonly Color Gold = new(255, 220, 90);
        private static readonly Color DeepLine = new(214, 226, 236, 150);

        public readonly FishingFight Fight;
        public bool Finished { get; private set; }

        // Рывок бежит волной по леске от удочки к рыбе
        public float LinePulse => _lineTicks > 0 ? 1f - _lineTicks / (float)LineTicks : -1f;
        public bool GoldenPulse { get; private set; }

        private readonly Projectile _bobber;
        private readonly int _identity;
        private readonly WaterSurface _surface = new();
        private readonly HookedFish _fish = new();
        private WaterPalette _palette;
        private Vector2 _anchor;
        private bool _begun;
        private bool _landed;
        private byte _seenEvents;
        private byte _seenJerks;
        private FishMove _lastMove;
        private Vector2 _lastWanted;
        private int _ticks;
        private int _lineTicks;
        private Vector2 _predator;
        private float _predatorBeat;
        private int _predatorGone;
        private bool _predatorWasNear;
        private int _fishGone;
        private int _fishAway;
        private float _chestX;
        private float _chestDepth;
        private int _chestSinks;
        private bool _chestHauled;   // вытащен вместе с рыбой: уходит вверх, а не на дно
        private Vector2 _lastBobber;

        public FishingScene(Projectile bobber, FishingFight fight)
        {
            _bobber = bobber;
            _identity = bobber.identity;
            Fight = fight;
            _anchor = bobber.Center;
            _lastBobber = bobber.Center;
        }

        private bool Alive => _bobber.active && _bobber.identity == _identity && _bobber.bobber;
        private int Away => _anchor.X >= Main.player[_bobber.owner].Center.X ? 1 : -1;
        private int FishLength => FishingArt.FishFrame(Fight.Tier, false, false).Width;

        public void Update()
        {
            _ticks++;
            bool alive = Alive;
            if (alive && !_landed)
                _anchor = Fight.Fighting && _bobber.owner == Main.myPlayer ? Fight.PullAnchor : new Vector2(_bobber.Center.X, _anchor.Y);

            // Пустой поплавок уже летит над берегом, а рыба ещё уплывает: цвета остаются от её воды
            if (_fishGone == 0)
                _palette = WaterPalette.At(_anchor + new Vector2(0f, 6f));
            _surface.Follow(_anchor);
            if (_lineTicks > 0)
                _lineTicks--;

            if (alive && Fight.Fighting)
            {
                if (!_begun)
                    Begin();
                ReadEvents();
                FollowMove();
                SwimFish();
                SwimPredator();
            }
            else if (alive && Fight.Biting)
                Nibble();
            else if (_begun && !_landed)
                Finish(alive);

            MoveChest(alive);
            RetreatPredator(alive);
            RetreatFish();
            if (_landed && alive)
                Drip();
            _surface.Update();
            _lastBobber = _bobber.Center;
            Finished = _surface.Calm && _predatorGone == 0 && _fishGone == 0 && _chestSinks == 0 && (!alive || (!Fight.Fighting && !Fight.Biting && !_landed));
        }

        // Поклёвка: поплавок клюёт — от него расходятся круги
        private void Nibble()
        {
            if (Fight.BiteTicks % 16 == 1)
                _surface.Push(_anchor.X, Fight.BiteTicks == 1 ? -3.4f : -1.8f, 7f, 0.5f);
        }

        private void Begin()
        {
            _begun = true;
            _landed = false;
            _seenEvents = Fight.EventCount;
            _seenJerks = Fight.JerkCount;
            _lastMove = Fight.Move;
            _chestDepth = ChestDepth;
            _chestHauled = false;
            _fishGone = 0;
            _fish.Place(_anchor + new Vector2(0f, Depth), Away);
            _surface.Push(_anchor.X, 4f, 12f, 0.8f);
            Splash(_anchor, 5, 3.4f, 0.7f, 0f);
        }

        private void Finish(bool alive)
        {
            // Рывок, поймавший прыжок, кончает схватку в тот же тик: ReadEvents его уже не увидит
            if (Fight.LastEvent == FightEvent.LeapCaught && _seenEvents != Fight.EventCount)
                Glints(_bobber.Center, 10, 22f);
            _begun = false;
            _landed = alive && _bobber.ai[1] > 0f;
            // Сорвалась в воде — уплывает, а не пропадает; сундучок без лески тонет
            if (!_landed && (Fight.Move != FishMove.Leap || Fight.MoveTicks <= FishingFight.LeapDipTicks))
            {
                _fishGone = FishLeaveTicks;
                _fishAway = Away;
                if (_chestSinks == 0 && (Fight.Move == FishMove.Snag || Fight.SnagJerks >= FishingFight.SnagJerksNeeded))
                    _chestSinks = ChestSinkTicks;
            }
            else if (_landed && Fight.SnagJerks >= FishingFight.SnagJerksNeeded)
            {
                _chestHauled = true;
                _chestSinks = ChestHaulTicks;
            }
            _surface.Push(_anchor.X, 5f, 12f, 1f);
            Splash(_anchor, 7, 4f, 0.8f, 0f);
        }

        private void ReadEvents()
        {
            if (_seenJerks != Fight.JerkCount)
            {
                _seenJerks = Fight.JerkCount;
                ShakeLine(golden: false);
            }
            if (_seenEvents == Fight.EventCount)
                return;

            _seenEvents = Fight.EventCount;
            // Ход уже мог смениться, поэтому сторона рывка — та, что просили тиком раньше
            Vector2 way = _lastWanted == Vector2.Zero ? -Vector2.UnitY : _lastWanted;
            switch (Fight.LastEvent)
            {
                case FightEvent.Sharp:
                    Hit(way, 9f, 7);
                    GoldenPulse = true;
                    break;
                case FightEvent.Late:
                    Hit(way, 5f, 0);
                    break;
                case FightEvent.Wrong:
                    _surface.Push(_anchor.X, -2.4f, 10f, 0.4f);
                    break;
                case FightEvent.Missed:
                    _fish.Kick(new Vector2(-way.X * 8f, way.Y == 0f ? 1f : 7f), flash: false);
                    _surface.Push(_anchor.X, 4f, 14f, 0.9f);
                    Splash(_anchor, 6, 4f, 0.6f, -way.X * 0.6f);
                    break;
                case FightEvent.LeapCaught:
                    Glints(_bobber.Center, 10, 22f);
                    break;
                case FightEvent.LeapMissed:
                    _fish.Place(_anchor + new Vector2(0f, Depth), Away);
                    _fish.Kick(new Vector2(0f, 6f), flash: false);
                    Crash(9, 5.6f);
                    break;
                case FightEvent.Saved:
                    Hit(way, 7f, 9);
                    _predatorGone = 40;
                    Crash(8, 5f);
                    break;
                case FightEvent.Swallowed:
                    _fish.Place(_anchor + new Vector2(0f, PredatorDepth), -Away);
                    Crash(13, 7f);
                    ScreenShake.Punch(_anchor, Vector2.UnitY, 5f, 6f, 14, 1200f);
                    break;
                case FightEvent.SnagHit:
                    Hit(way, 3f, 3);
                    break;
                case FightEvent.SnagLifted:
                    Hit(way, 5f, 10);
                    Crash(7, 4.4f);
                    break;
                case FightEvent.SnagLost:
                    _chestSinks = ChestSinkTicks;
                    break;
            }
        }

        private void Hit(Vector2 way, float force, int glints)
        {
            _fish.Kick(way * force, flash: true);
            _surface.Push(_anchor.X + way.X * 10f, 2f + force * 0.4f, 11f, 1f);
            Splash(_anchor, 4 + (int)(force * 0.4f), 2.6f + force * 0.22f, 0.45f, way.X * 0.9f);
            Glints(_anchor, glints, 16f);
        }

        // Удочку рванули: по леске бежит волна, с неё летят капли
        private void ShakeLine(bool golden)
        {
            _lineTicks = LineTicks;
            GoldenPulse = golden;
            Vector2 tip = Fight.LineTip;
            if (tip == Vector2.Zero)
                return;
            for (int i = 0; i < LineDrops; i++)
            {
                Vector2 at = Vector2.Lerp(tip, _bobber.Center, Main.rand.NextFloat(0.25f, 0.95f));
                Drop(at, new Vector2(Main.rand.NextFloat(-0.8f, 0.8f), Main.rand.NextFloat(-1.2f, 0.2f)), 2f, 30);
            }
        }

        // Рыба режет воду, ныряет, прыгает
        private void FollowMove()
        {
            bool changed = _lastMove != Fight.Move || Fight.MoveTicks <= 1;
            _lastMove = Fight.Move;
            _lastWanted = Fight.WantedJerk != Vector2.Zero ? Fight.WantedJerk : _lastWanted;
            switch (Fight.Move)
            {
                case FishMove.Pull when Fight.PullSide != 0:
                    if (changed)
                        Splash(_anchor, 5, 3.6f, 0.5f, Fight.PullSide * 0.8f);
                    // Бурун впереди, борозда позади
                    _surface.Push(_anchor.X + Fight.PullSide * 14f, 0.62f, 8f, 0.16f);
                    _surface.Push(_anchor.X - Fight.PullSide * 14f, -0.42f, 9f, 0.05f);
                    if (_ticks % 3 == 0)
                        Drop(_anchor + new Vector2(Fight.PullSide * 8f, -3f),
                            new Vector2(-Fight.PullSide * Main.rand.NextFloat(0.6f, 2.4f), Main.rand.NextFloat(-3.4f, -1.4f)), 2f, 34);
                    break;
                case FishMove.Pull or FishMove.Snag:
                    // Поплавок тянет вниз: вокруг него воронка
                    if (changed)
                        _surface.Push(_anchor.X, -5f, 12f, 0.9f);
                    if (_ticks % 9 == 0)
                        _surface.Push(_anchor.X, -1.5f, 9f, 0.35f);
                    break;
                case FishMove.Tired:
                    if (_ticks % 34 == 0)
                        _surface.Push(_fish.Position.X, 1.1f, 9f, 0.35f);
                    break;
                case FishMove.Leap when Fight.MoveTicks == FishingFight.LeapDipTicks:
                    Crash(12, 6.6f);
                    break;
            }

            if (Fight.Move != FishMove.Leap && !_palette.Molten && Main.rand.NextBool(Fight.Dashing ? 7 : 26))
                SoAParticles.SpawnBubble(_fish.Mouth(FishLength), new Vector2(_fish.Velocity.X * 0.3f, -0.3f),
                    Main.rand.NextFloat(4f, 8f), _palette.Foam, 60);
        }

        private void SwimFish()
        {
            int side = Fight.Move == FishMove.Turn ? Fight.FeintSide : Fight.Move == FishMove.Pull ? Fight.PullSide : 0;
            bool tired = Fight.Move == FishMove.Tired;
            bool dive = Fight.Move == FishMove.Pull && Fight.PullSide == 0;
            float depth = tired ? TiredDepth + 2f * MathF.Sin(_ticks * 0.06f) : dive || Fight.Move == FishMove.Snag ? DiveDepth : Depth;
            depth = MathF.Min(depth, WaterBelow(_fish.Position.X) - 14f);
            var target = new Vector2(_anchor.X + side * LeadAhead + (tired ? 0f : 7f * MathF.Sin(_ticks * 0.05f)), _anchor.Y + MathF.Max(8f, depth));
            float beats = Fight.Dashing ? 0.5f : tired ? 0.05f : 0.17f;
            _fish.Swim(target, side != 0 ? side : Away, Fight.Dashing ? 0.035f : 0.02f, 0.86f, dive ? 0.45f : 0f, beats);
        }

        // Уходит от берега в глубину; дальше воды и ниже дна не заплывает
        private void RetreatFish()
        {
            if (_fishGone == 0)
                return;
            _fishGone--;
            bool open = WaterBelow(_fish.Position.X + _fishAway * (FishLength * 0.5f + 24f)) > 0f;
            float bottom = _anchor.Y + MathF.Max(8f, WaterBelow(_fish.Position.X) - 14f);
            var ahead = new Vector2(open ? _fishAway * 50f : 0f, MathHelper.Clamp(bottom - _fish.Position.Y, -20f, 20f));
            _fish.Swim(_fish.Position + ahead, _fishAway, 0.02f, 0.86f, 0.3f, 0.3f);
        }

        // Хищник уплывает и тогда, когда схватка уже кончилась или рыбу дотянули раньше него
        private void RetreatPredator(bool alive)
        {
            bool near = alive && Fight.Fighting && Fight.PredatorNear;
            if (_predatorWasNear && !near && _predatorGone == 0 && Fight.LastEvent != FightEvent.Swallowed)
                _predatorGone = 40;
            _predatorWasNear = near;
            if (_predatorGone == 0)
                return;
            _predatorGone--;
            _predatorBeat += 0.2f;
            _predator += new Vector2(Away * 5f, 1.6f);
        }

        private void SwimPredator()
        {
            if (_predatorGone > 0 || !Fight.PredatorNear)
                return;
            _predatorBeat += Fight.PredatorBiting ? 0.42f : 0.2f;

            float closing = Fight.PredatorApproach;
            float x = MathHelper.Lerp(PredatorFrom, FishLength * 0.5f + 62f, closing * closing);
            float lunge = Fight.PredatorBiting ? -12f * (1f - Fight.TimeLeft) + 2f * MathF.Sin(_ticks * 0.9f) : 0f;
            float depth = MathHelper.Lerp(PredatorDepth, TiredDepth + 16f, Fight.PredatorBiting ? 1f : closing * closing);
            _predator = _anchor + new Vector2(Away * (x + lunge), depth);
            _surface.Push(_predator.X - Away * 26f, 0.16f + 0.16f * closing, 14f, 0.12f);
            if (Fight.PredatorBiting && _ticks % 5 == 0)
                Drop(new Vector2(_predator.X, _anchor.Y - 4f), new Vector2(Main.rand.NextFloat(-2f, 2f), Main.rand.NextFloat(-3f, -1.5f)), 2f, 30);
        }

        // Сундучок движется по тикам, а не при отрисовке: иначе на быстром экране он тонул рывком, а на паузе не замирал
        private void MoveChest(bool alive)
        {
            if (_chestSinks > 0)
            {
                _chestSinks--;
                if (_chestHauled)
                {
                    _chestDepth -= 2f;
                    return;
                }
                // На мелководье ложится на дно, а не тонет сквозь камень
                if (!Collision.SolidCollision(new Vector2(_chestX - 4f, _anchor.Y + _chestDepth + 10f), 8, 4))
                    _chestDepth += 1.4f;
                return;
            }

            bool towed = Fight.SnagJerks >= FishingFight.SnagJerksNeeded;
            if (alive && Fight.Fighting)
                _chestX = _anchor.X + (towed ? -Away * 14f : 0f);
            if (!alive || !Fight.Fighting || (Fight.Move != FishMove.Snag && !towed))
                return;

            float wanted = towed ? ChestTow : ChestDepth - ChestLift * Fight.SnagJerks;
            _chestDepth += (MathF.Min(wanted, WaterBelow(_anchor.X) - 10f) - _chestDepth) * 0.14f;
        }

        // Улов едет к рыбаку на крючке, с него капает
        private void Drip()
        {
            if (_ticks % 2 == 0)
                Drop(_bobber.Center + Main.rand.NextVector2Circular(9f, 9f), _bobber.velocity * 0.25f, 2f, 26);
        }

        // Большой всплеск: рыба вышла из воды или рухнула обратно
        private void Crash(int strands, float speed)
        {
            _surface.Push(_anchor.X, speed * 1.5f, 13f, 1.2f);
            _surface.Push(_anchor.X, -speed * 0.5f, 34f);
            Splash(_anchor, strands, speed, 0.75f, 0f);
        }

        // Струи: в каждой капли идут одна за другой с убывающей скоростью и держат форму, как вода
        private void Splash(Vector2 at, int strands, float speed, float spread, float lean)
        {
            for (int k = 0; k < strands; k++)
            {
                float side = strands == 1 ? 0f : k / (strands - 1f) * 2f - 1f;
                float angle = -MathHelper.PiOver2 + (side + Main.rand.NextFloat(-0.12f, 0.12f)) * spread + lean * 0.7f;
                float power = speed * (1f - 0.35f * MathF.Abs(side)) * Main.rand.NextFloat(0.8f, 1.12f);
                var from = new Vector2(at.X + side * 9f, at.Y - 2f);
                int drops = 4 + (int)(speed * 0.5f);
                for (int i = 0; i < drops; i++)
                    Drop(from, angle.ToRotationVector2() * (power * (1f - i * 0.1f)), i < drops / 2 ? 4f : 2f, 46 - i * 2, i);
            }
        }

        private void Drop(Vector2 at, Vector2 velocity, float size, int life, int shade = 0)
        {
            if (_palette.Molten)
            {
                SoAParticles.SpawnMolten(at, velocity, size, life);
                return;
            }
            Color color = shade == 0 ? _palette.Foam : shade < 3 ? _palette.Light : _palette.Mid;
            SoAParticles.SpawnBloodDrop(at, velocity, color, size, life, 0.24f);
        }

        private static void Glints(Vector2 at, int count, float spread)
        {
            for (int k = 0; k < count; k++)
                SoAParticles.SpawnGlint(at + Main.rand.NextVector2Circular(spread, spread * 0.7f), Gold,
                    Main.rand.NextFloat(5f, 13f), Main.rand.Next(12, 24));
        }

        private float WaterBelow(float worldX)
        {
            int x = (int)(worldX / 16f);
            int y = (int)((TideSwell.Settle(worldX, _anchor.Y) + 4f) / 16f);
            int deep = 0;
            while (deep < 6 && WorldGen.InWorld(x, y + deep, 2) && Main.tile[x, y + deep].LiquidAmount > 0 && !WorldGen.SolidTile(x, y + deep))
                deep++;
            return deep * 16f;
        }

        // Под поплавком и под передней водой
        public void DrawUnder(SpriteBatch sb)
        {
            Vector2 screen = -Main.screenPosition;
            bool leaping = Fight.Airborne;
            // Сундучок остаётся в воде и пока рыба в прыжке
            if (_begun)
                DrawChest(sb, screen);
            if (_begun && !leaping)
            {
                Vector2 mouth = _fish.Mouth(FishLength);
                DrawDeepLine(sb, _bobber.Center + new Vector2(0f, 8f), mouth);
                _fish.Draw(sb, screen, Fight.Tier, Fight.Move == FishMove.Tired, _palette.Molten, Seen(_fish.Position));
            }
            else if (!_begun)
            {
                if (_chestSinks > 0)
                    DrawChest(sb, screen);
                if (_fishGone > 0)
                    _fish.Draw(sb, screen, Fight.Tier, false, _palette.Molten, Seen(_fish.Position) * MathF.Min(1f, _fishGone / 24f));
            }
            if (_begun && Fight.PredatorNear || _predatorGone > 0)
                DrawPredator(sb, screen);
        }

        // Над водой: плавник, рыба в прыжке, волны, улов на крючке
        public void DrawOver(SpriteBatch sb)
        {
            if (_begun && Fight.PredatorNear && !Fight.PredatorBiting)
                DrawFin(sb);
            if (_begun && Fight.Airborne)
                DrawCatch(sb, LeapAngle(), Fight.WantedJerk != Vector2.Zero);
            _surface.Draw(sb, _palette);
            if (_landed && Alive)
                DrawCatch(sb, -MathHelper.PiOver2 + 0.35f * MathF.Sin(_ticks * 0.45f), golden: false);
        }

        private Color Seen(Vector2 at) => _palette.Molten ? Color.White : Color.Lerp(Lighting.GetColor(at.ToTileCoordinates()), Color.White, 0.55f);

        private void DrawPredator(SpriteBatch sb, Vector2 screen)
        {
            int jaw = _predatorGone > 0 ? 0 : Fight.PredatorBiting ? (Fight.TimeLeft < 0.55f ? 2 : 1) : 0;
            float shown = _predatorGone > 0 ? _predatorGone / 40f : MathHelper.Clamp(Fight.PredatorTicks / 14f, 0f, 1f);
            Color color = Seen(_predator) * shown;
            if (_predatorGone == 0 && Fight.PredatorBiting && _ticks / 3 % 2 == 0)
                color = new Color(255, 190, 170);
            FishingArt.DrawFish(sb, FishingArt.Predator, FishingArt.PredatorFrame(jaw), _predator + screen,
                _predatorGone > 0 ? Away : -Away, 0f, _predatorBeat, 7f, color);
        }

        private void DrawFin(SpriteBatch sb)
        {
            Texture2D fin = FishingArt.Fin;
            float x = _predator.X + Away * 8f;
            float y = _anchor.Y - _surface.HeightAt(x) - fin.Height + 6f + 2f * MathF.Sin(_ticks * 0.12f);
            var at = new Vector2(PixelMask.Even(x - fin.Width / 2f - Main.screenPosition.X), PixelMask.Even(y - Main.screenPosition.Y));
            sb.Draw(fin, at, null, Seen(new Vector2(x, y)), 0f, Vector2.Zero, 1f,
                Away > 0 ? SpriteEffects.FlipHorizontally : SpriteEffects.None, 0f);
        }

        // Сундучок держится на крючке: от рывков поднимается, поднятый плывёт под рыбой
        private void DrawChest(SpriteBatch sb, Vector2 screen)
        {
            bool towed = Fight.SnagJerks >= FishingFight.SnagJerksNeeded;
            bool sinking = _chestSinks > 0;
            if (Fight.Move != FishMove.Snag && !towed && !sinking)
                return;

            Texture2D chest = FishingArt.Chest;
            var center = new Vector2(_chestX, _anchor.Y + _chestDepth + 2f * MathF.Sin(_ticks * 0.16f));
            if (!sinking && !Fight.Airborne)
                DrawDeepLine(sb, _bobber.Center + new Vector2(0f, 8f), center - new Vector2(0f, chest.Height / 2f));
            var at = new Vector2(PixelMask.Even(center.X + screen.X - chest.Width / 2f), PixelMask.Even(center.Y + screen.Y - chest.Height / 2f));
            sb.Draw(chest, at, Seen(center) * (sinking ? _chestSinks / (float)(_chestHauled ? ChestHaulTicks : ChestSinkTicks) : 1f));
        }

        // Поводок под водой: от поплавка ко рту рыбы
        private void DrawDeepLine(SpriteBatch sb, Vector2 from, Vector2 to)
        {
            float length = Vector2.Distance(from, to);
            int steps = Math.Max(1, (int)(length / 2f));
            for (int i = 0; i <= steps; i++)
            {
                Vector2 at = Vector2.Lerp(from, to, i / (float)steps) - Main.screenPosition;
                SoAHudDraw.Fill(sb, new Rectangle(PixelMask.Even(at.X), PixelMask.Even(at.Y), 2, 2), DeepLine);
            }
        }

        // Рыба летит носом по дуге: вверх, вдоль воды, вниз
        private float LeapAngle()
        {
            Vector2 move = _bobber.Center - _lastBobber;
            float climb = MathHelper.Clamp(-move.Y / 6f, -1f, 1f);
            return -climb * 1.25f + 0.22f * MathF.Sin(_ticks * 0.9f);
        }

        // Сам улов в цвете. Спрайты рыб нарисованы носом вправо-вверх, angle — куда смотрит нос.
        // Пока рыбу можно выдернуть, её обводит золотом
        private void DrawCatch(SpriteBatch sb, float angle, bool golden)
        {
            int type = _landed ? (int)_bobber.ai[1] : Fight.CatchType;
            if (type <= 0 || type >= TextureAssets.Item.Length)
                return;
            Main.instance.LoadItem(type);
            Texture2D texture = TextureAssets.Item[type].Value;
            Rectangle frame = Main.itemAnimations[type]?.GetFrame(texture) ?? texture.Frame();
            Vector2 at = _bobber.Center + new Vector2(0f, 14f) - Main.screenPosition;
            bool left = Away > 0;
            float rotation = left ? -angle - MathHelper.PiOver4 : angle + MathHelper.PiOver4;
            SpriteEffects flip = left ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
            if (golden && !Main.dedServ)
            {
                Texture2D outline = SilhouetteCache.Get(texture);
                Color rim = _ticks / 4 % 2 == 0 ? Gold : Color.White;
                for (int i = 0; i < 4; i++)
                    sb.Draw(outline, at + (i * MathHelper.PiOver2).ToRotationVector2() * 2f, frame, rim, rotation, frame.Size() / 2f, 1f, flip, 0f);
            }
            Color light = Color.Lerp(Lighting.GetColor(_bobber.Center.ToTileCoordinates()), Color.White, 0.35f);
            sb.Draw(texture, at, frame, light, rotation, frame.Size() / 2f, 1f, flip, 0f);
        }
    }
}
