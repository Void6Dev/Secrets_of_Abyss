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
using SoADev.Common.Systems.CloakArena;
using SoADev.Common.Systems.PocketRoom;

namespace SoADev.Content.NPCs.Bosses
{
    // Облик скитальца — три слоя. Мешок (VoidWanderer.png) идёт через CloakPass из PocketSpace.fx: подкладка
    // открывается в тот же космос, что и Карманная пустота. Сам он — туманность: _Body в мешке и _Bare без
    // него, через GasPass, газ течёт и мерцает. Созвездие поверх рисует код: звёзды загораются по одной,
    // разлетаются и собираются. Спрайт не вращается и стоит на сетке
    // арт-пикселя: наклон и разворот даёт поза, а не поворот.
    public partial class VoidWanderer
    {
        // ---------- ЛИСТ ----------
        // Кадры сеткой, по строкам; листы в арт-пикселях, вдвое их увеличивает DrawSheet. Первые 18 — шаг и
        // мешок (NextFrame), остальные — позы атак (.Acts.cs)
        private const int SheetColumns = 8, SheetRows = 9;
        private const int ArtWidth = 150, ArtHeight = 132;
        private const int FrameW = ArtWidth * 2, FrameH = ArtHeight * 2;
        private static readonly Vector2 Anchor = new(80f, 68f);     // арт-точка кадра в середине хитбокса

        // Хитбокс: тело и ближняя половина мешка; без мешка — только тело
        private const int CloakedWidth = 130, BareWidth = 80, BodyHeight = 190;

        private const int WalkFrames = 8;
        private const int OpenFirst = 8, OpenTurn = 10, OpenLast = 11;      // раскрывает мешок
        private const int WideFirst = 12, WideLast = 17;                    // мешок раскрыт
        private const int RunFirst = 20, RunFrames = 4;                     // бег; 18 и 19 — наклон в него из шага

        private const int LeaveTicks = 84;

        private static readonly Vector2 CloakMouth = new(78f, 84f);         // середина подкладки, кадр WideFirst
        private static readonly Vector2 HandsMouth = new(78f, 58f);         // без мешка — между поднятых рук

        internal static readonly Color LineColor = new(184, 230, 255);
        internal static readonly Color RayColor = new(159, 226, 255);
        internal static readonly Color RayTip = new(79, 154, 240);
        private static readonly Color WarmRay = new(255, 224, 154);
        private static readonly Color WarmTip = new(240, 154, 74);
        private static readonly Color NightEdge = new(8, 5, 32);
        private static readonly Color[] IrisColors = { new(118, 61, 242), new(64, 178, 255), new(242, 107, 219), new(77, 87, 255) };

        private static Asset<Texture2D> _bodySheet, _bareSheet, _maskSheet;

        private enum EPose { Walk, Open }

        private int _frame;
        private int _frameTicks;
        private int _facing;                // куда смотрит спрайт; NPC.direction — куда должен

        private int _scatterFrame, _scatterFacing;      // поза, из которой рассыпался
        private EState _shown;                          // состояние прошлого тика

        // Уходит: из какой атаки, на каком её тике и насколько был телом. Крупное из неё тает, а не гаснет за кадр
        private EState _leftFrom;
        private float _leftAt, _fleshWas = 1f;

        private EState Drawn => State == EState.Leave && _leftFrom is EState.Three or EState.Cannons or EState.Pole or EState.Ladder ? _leftFrom : State;
        private float Moment => State == EState.Leave ? _leftAt : Timer;            // счёт атаки: стоит, раз он уходит
        private float Running => State == EState.Leave ? _leftAt + Timer : Timer;   // он же, но идёт дальше
        private float Melt(float from, float to) => State == EState.Leave ? 1f - Ramp(Timer, from, to) : 1f;

        private void LoadSheets()
        {
            if (Main.dedServ)
                return;
            _bodySheet = ModContent.Request<Texture2D>(Texture + "_Body");
            _bareSheet = ModContent.Request<Texture2D>(Texture + "_Bare");
            _maskSheet = ModContent.Request<Texture2D>(Texture + "_Mask");
            LoadAscent();
        }

        // ---------- СОСТОЯНИЕ ----------

        private static float Ramp(float t, float from, float to) => MathHelper.Clamp((t - from) / (to - from), 0f, 1f);
        private static float Ease(float t) => t * t * (3f - 2f * t);

        // Насколько собрано тело: 0 — одни звёзды
        private float Flesh => State switch
        {
            EState.Arrive => Ramp(Timer, 70f, 112f),
            EState.Leave => _fleshWas * (1f - Ramp(Timer, 0f, 44f)),
            >= EState.End => EndFlesh,
            EState.Pole => PoleFlesh,
            EState.Three => Dissolving ? 1f - Ramp(Timer, 0f, 12f) : Ramp(Timer, 48f, 63f),
            _ => 1f,
        };

        // Первая половина распада: босс уже на новом месте, а тело рассыпается на старом
        private bool Dissolving => State == EState.Three && Timer < 20f;

        // Тела нет — бить нечего
        private bool Scattered => State == EState.Three && Timer > 5f && Timer < 54f || Unseen;

        // Его самого сейчас не видно: он между росчерками кометы
        private bool Unseen => State == EState.Comet && CometGone || Gone;

        // Бежит сквозь игрока: касание ранит, за телом тянется шлейф
        private bool Charging => State switch
        {
            EState.Dash => Timer > DashWindup && Timer <= DashWindup + DashRun + 2,
            EState.Three => ThreeLunging,
            EState.Ladder => SlamDiving,
            _ => false,
        };

        // 1 — мешок на плечах, 0 — мешок вокруг (арена)
        private float Cloak
        {
            get
            {
                if (State == EState.Swallow && InCloak)
                    return 1f - Ramp(Timer, SwallowSwap + 2f, SwallowSwap + HoldTicks + 16f);
                if (Breaching && !InCloak)
                    return Ramp(Timer, BreachSwap + 2f, BreachSwap + HoldTicks + 16f);
                if (Finale)
                    return State == EState.End ? 1f - Ramp(Timer, EndOff + 4, EndOff + 14) : 0f;       // мешок остаётся игроку
                return InCloak ? 0f : 1f;
            }
        }

        private EPose Pose => State switch
        {
            EState.Swallow when Timer >= SwallowOpen && Timer < SwallowSwap + HoldTicks + 18f => EPose.Open,
            EState.Sack when Timer < SackEnd - 12 => EPose.Open,
            EState.Patches when Timer < PatchEnd - 16 => EPose.Open,
            EState.Stars when Timer > FigureLock && Timer < FigureStrike => EPose.Open,
            EState.Flip when Timer < FlipWarn + FlipTicks => EPose.Open,
            EState.Cannons when Timer < CannonEnd - 20 => EPose.Open,
            EState.Pole => EPose.Open,
            _ => EPose.Walk,
        };

        // ---------- КАДРЫ ----------

        private bool _acting;

        private void Animate()
        {
            if (_facing == 0)
                _facing = NPC.direction == 0 ? 1 : NPC.direction;
            int act = ActFrame();
            if (act >= 0)
            {
                if (act != _frame || !_acting || Finale || Slamming)
                    _facing = NPC.direction == 0 ? _facing : NPC.direction;     // смена позы прячет разворот
                _acting = true;
                _frame = act;
                _frameTicks = 0;
                return;
            }
            if (_acting)
            {
                // атака отпустила тело: дальше ведёт обычный ход кадров, с ближайшей к позе точки
                _acting = false;
                _frameTicks = 0;
                _frame = Pose == EPose.Open ? WideFirst : _frame >= BraceFirst ? 0 : OpenLast;
                return;
            }
            if (State == EState.Dazed && _frame == 0 || ++_frameTicks < FrameWait())
                return;         // оглушён — стоит столбом
            _frameTicks = 0;
            _frame = NextFrame();
            if (_frame is 2 or 6 && State == EState.Walk && !Main.dedServ)
                StepDust(_frame == 2 ? Star.FootNear : Star.FootFar);
        }

        private int FrameWait()
        {
            bool turn = _facing != NPC.direction;
            if (_frame < WalkFrames)
                return Pose == EPose.Open || turn ? 2 : (int)MathHelper.Clamp(10f - NPC.velocity.Length() * 0.8f, 5f, 9f);
            if (_frame <= OpenLast)
                return Pose == EPose.Open ? 5 : 3;
            return 7;
        }

        // Переходы начинаются с кадра 0, до него шаг докручивается. Разворот — через полураскрытый
        // мешок: в кадре OpenTurn фигура стоит лицом к нам, и зеркальная подмена не видна
        private int NextFrame()
        {
            EPose want = Pose;
            bool turn = _facing != NPC.direction;
            if (_frame < WalkFrames)
            {
                if (want == EPose.Walk && !turn || _frame != 0)
                    return (_frame + 1) % WalkFrames;
                return OpenFirst;
            }
            if (_frame <= OpenLast)
            {
                if (turn && _frame >= OpenTurn)
                {
                    _facing = NPC.direction;
                    turn = false;
                }
                if (want == EPose.Open || turn)
                    return _frame == OpenLast ? WideFirst : _frame + 1;
                return _frame == OpenFirst ? 0 : _frame - 1;
            }
            _facing = NPC.direction;
            return want != EPose.Open ? OpenLast : _frame == WideLast ? WideFirst : _frame + 1;
        }

        public override void FindFrame(int frameHeight) => NPC.frame = FrameRect(_frame);

        private static Rectangle FrameRect(int frame)
            => new(frame % SheetColumns * ArtWidth, frame / SheetColumns * ArtHeight, ArtWidth, ArtHeight);

        private static Vector4 FrameUv(int frame)
            => new(frame % SheetColumns / (float)SheetColumns, frame / SheetColumns / (float)SheetRows, 1f / SheetColumns, 1f / SheetRows);

        private void Resize()
        {
            int width = InCloak ? BareWidth : CloakedWidth;
            if (NPC.width == width)
                return;
            Vector2 center = NPC.Center;
            NPC.width = width;
            NPC.Center = center;
        }

        // ---------- ТОЧКИ ----------

        // Угол кадра в мире, на сетке арт-пикселя
        private Vector2 CornerAt(Vector2 center, int facing)
        {
            float x = facing < 0 ? ArtWidth - Anchor.X : Anchor.X;
            Vector2 corner = center - new Vector2(x, Anchor.Y) * 2f;
            return new Vector2(MathF.Floor(corner.X / 2f), MathF.Floor(corner.Y / 2f)) * 2f;
        }

        private static Vector2 PointIn(Vector2 corner, int facing, Vector2 art)
            => corner + new Vector2(facing < 0 ? ArtWidth - 1 - art.X : art.X, art.Y) * 2f;

        private Vector2 StarWorld(Star star) => PointIn(CornerAt(NPC.Center, _facing), _facing, StarAt(_frame, (int)star)) + Vector2.One;

        // Откуда расходится пустота
        private Vector2 Mouth => PointIn(CornerAt(NPC.Center, _facing), _facing, Vector2.Lerp(HandsMouth, CloakMouth, Cloak));

        // Кольцо, бегущее по закрытой пустоте в миг подмены
        private Vector4 Ring(float t, bool inward)
        {
            const float ringTicks = 28f, reach = 1000f;
            if (t < 0f || t > ringTicks)
                return Vector4.Zero;
            float p = t / ringTicks;
            return new Vector4(Mouth, (inward ? 1f - p : p) * reach, MathF.Sin(p * MathHelper.Pi) * 1.3f);
        }

        internal static Color IrisColor(float t)
        {
            float s = (t - MathF.Floor(t)) * IrisColors.Length;
            int i = (int)s % IrisColors.Length;
            return Color.Lerp(IrisColors[i], IrisColors[(i + 1) % IrisColors.Length], s - MathF.Floor(s));
        }

        internal static Dust Spark(Vector2 at, Vector2 velocity, float scale = 0.9f)
        {
            Dust dust = Dust.NewDustPerfect(at, Main.rand.NextBool(3) ? DustID.PurpleCrystalShard : DustID.ShimmerSpark,
                velocity, 0, IrisColor(Main.rand.NextFloat()), scale);
            dust.noGravity = true;
            return dust;
        }

        // ---------- КАЖДЫЙ ТИК ----------

        // Мешок начинает глотать — музыка уже его; рвётся — уже вознесение. О смене она узнаёт заранее (.Turn.cs)
        private void Conduct()
        {
            if (Main.dedServ && State == EState.Arrive && Timer <= 1f)
                WandererMusic.Forget();
            bool inside = State == EState.Swallow || InCloak;
            if (Finale)
                WandererMusic.Play(State switch
                {
                    EState.Slain => WandererScore.Cue.Slain,
                    EState.Spared => WandererScore.Cue.Spared,
                    _ => WandererScore.Cue.Farewell,
                }, State == EState.Plea ? EndCall + Timer : Timer);
            else if (State == EState.Ladder && _slip >= SlipShut - TurnCall)
                WandererMusic.Play(WandererScore.Cue.Road, _slip - SlipShut);       // врата захлопнулись — и сразу тема
            else if (_turnCalled && State != EState.Ladder)
                WandererMusic.Play(State == EState.Pole ? WandererScore.Cue.Farewell : Stage switch
                {
                    EStage.Road => WandererScore.Cue.Sack,
                    _ => WandererScore.Cue.Ascent,
                }, -_turnIn);
            else if (State == EState.Ladder)
                WandererMusic.Play(WandererScore.Cue.Ascent, Timer);
            else if (inside)
                WandererMusic.Play(WandererScore.Cue.Sack, State == EState.Swallow ? Timer : SwallowEnd + Timer);
            else
                WandererMusic.Play(WandererScore.Cue.Road, Timer);
            if (!Main.dedServ)
                Music = WandererMusic.Slot;
        }

        private void UpdateVisuals()
        {
            if (Main.dedServ)
            {
                Animate();      // серверу нужна поза: от руки и посоха он бросает и держит полюс
                Conduct();      // и место в песне: по нему меняются части боя
                return;
            }
            if (State == EState.Three && _shown != EState.Three)
            {
                _scatterFrame = _frame;
                _scatterFacing = _facing;
            }
            _shown = State;
            if (State != EState.Leave)
            {
                _leftFrom = State;
                _leftAt = Timer;
                _fleshWas = Flesh;
            }
            if (State == EState.Three && Timer <= 1f)
                _facing = NPC.direction;        // собирается уже лицом к игроку
            Animate();
            NPC.spriteDirection = _facing;
            Sounds();
            Conduct();

            ShowNight();
            float flesh = Flesh;
            Lighting.AddLight(NPC.Center, 0.30f * flesh, 0.30f * flesh, 0.62f * flesh);
            // Звёздный свет вокруг тех, с кем он дерётся: бой идёт в полночь, а героя должно быть видно
            foreach (Player player in Main.ActivePlayers)
            {
                if (player.dead || CloakArenaSystem.InRect(player.Center) || NPC.DistanceSQ(player.Center) > 1800f * 1800f)
                    continue;
                float bright = State == EState.Ladder ? 1f : 0.62f;
                Lighting.AddLight(player.Center, 0.62f * bright, 0.70f * bright, 0.92f * bright);
            }
            if (State != EState.Arrive || StarLit((int)Star.StaffTop) > 0f)
                Lighting.AddLight(StarWorld(Star.StaffTop), 0.35f, 0.42f, 0.5f);

            UpdateRuns();
            IntroCard();

            // Из мешка на ходу сыплются искры
            if (State == EState.Walk && !InCloak && Main.rand.NextBool(9))
                Spark(PointIn(CornerAt(NPC.Center, _facing), _facing, new Vector2(Main.rand.NextFloat(62f, 118f), 110f)), new Vector2(0f, 0.8f), 0.8f);

            if (State == EState.Swallow && Timer > SwallowOpen + 8 && Timer < SwallowSwap - 14)
                SuckDust();
            if (State == EState.Three && Timer == 6f)
                Burst(_scatterFrame, _scatterFacing, CornerAt(_scatterFrom, _scatterFacing), 2, 2.6f);
            UpdateAttackVisuals();
        }

        private void StepDust(Star foot)
        {
            WandererSteps.Step(StarWorld(foot) + new Vector2(0f, 4f));
            for (int i = 0; i < 3; i++)
                Spark(StarWorld(foot) + new Vector2(Main.rand.NextFloat(-10f, 10f), 4f), new Vector2(Main.rand.NextFloat(-0.8f, 0.8f), 0.2f), 0.7f);
        }

        // Всё вокруг тянет в раскрытый мешок, по спирали
        private void SuckDust()
        {
            Vector2 mouth = Mouth;
            float grip = Ramp(Timer, SwallowOpen, SwallowOpen + 40f) * (State == EState.Sack ? 0.6f : 1f);
            for (int i = 0; i < 4; i++)
            {
                if (Main.rand.NextFloat() > grip)
                    continue;
                float angle = Main.rand.NextFloat(MathHelper.TwoPi);
                float distance = Main.rand.NextFloat(120f, 620f);
                Vector2 from = angle.ToRotationVector2();
                if (Collision.SolidCollision(mouth + from * distance, 2, 2))
                    continue;       // искра светится: под землёй она зажигала бы пятна в темноте
                Vector2 way = -from * distance / 26f + new Vector2(-from.Y, from.X) * distance / 70f * _facing;
                Spark(mouth + from * distance, way, Main.rand.NextFloat(0.8f, 1.3f));
            }
        }

        // Созвездие рассыпается: искры из каждой звезды
        private static void Burst(int frame, int facing, Vector2 corner, int perStar, float speed)
        {
            for (int i = 0; i < StarCount; i++)
            {
                Vector2 at = PointIn(corner, facing, StarAt(frame, i));
                for (int k = 0; k < perStar; k++)
                    Spark(at, Main.rand.NextVector2Circular(speed, speed), 1.1f);
            }
        }

        public override void HitEffect(NPC.HitInfo hit)
        {
            if (State == EState.Plea)
                StrikeFx(hit.HitDirection);
            if (Main.dedServ)
                return;
            if (NPC.life > 0)
            {
                for (int i = 0; i < 3; i++)
                    Spark(NPC.Center + Main.rand.NextVector2Circular(34f, 70f), new Vector2(hit.HitDirection * 1.6f, -0.6f));
                DragSparks();
                return;
            }
            if (Settled)
                SackGone();             // его самого уже нет, рассыпается мешок
            else if (!InCloak && !Finale)
                Burst(_frame, _facing, CornerAt(NPC.Center, _facing), 9, 6f);
        }

        // ---------- ЗВУК ----------

        private float _heard;               // до какого тика звуки уже сыграны
        private EState _heardState;

        // Тик at пройден только что, даже если пакет сервера его перескочил
        private bool Heard(float at) => Timer >= at && _heard < at;

        private void Sounds()
        {
            if (_heardState != State || Timer < _heard - 6f)
            {
                _heardState = State;
                _heard = Timer - 1f;
            }
            switch (State)
            {
                case EState.Arrive:
                    for (int i = 0; i < StarCount; i += 2)
                    {
                        if (Timer == LitAt(i))
                            SoundEngine.PlaySound(SoundID.Item25 with { Volume = 0.35f, Pitch = -0.5f + StarOrder[i] * 0.06f, MaxInstances = 4 }, NPC.Center);
                    }
                    if (Timer == 72f)
                        SoundEngine.PlaySound(SoundID.Item29 with { Pitch = -0.45f, Volume = 0.8f }, NPC.Center);
                    break;
                case EState.Dash:
                    DashSounds();
                    break;
                case EState.Three:
                    if (Timer == 2f)
                        SoundEngine.PlaySound(SoundID.Item25 with { Pitch = -0.3f, Volume = 0.8f }, _scatterFrom);
                    else if (Timer == 50f)
                        SoundEngine.PlaySound(SoundID.Item25 with { Pitch = 0.3f, Volume = 0.7f }, NPC.Center);
                    ThreeSounds();
                    break;
                case EState.Swallow:
                    if (Timer == SwallowOpen)
                        SoundEngine.PlaySound(SoundID.DD2_EtherianPortalOpen with { Pitch = -0.35f, Volume = 0.9f }, NPC.Center);
                    else if (Timer == SwallowCover)
                        SoundEngine.PlaySound(SoundID.DD2_BetsyWindAttack with { Pitch = -0.4f, Volume = 0.8f }, NPC.Center);
                    break;
                default:
                    AttackSounds();
                    break;
            }
            _heard = MathF.Max(_heard, Timer);
        }

        // ---------- РИСУНОК ----------

        public override bool PreDraw(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            if (NPC.IsABestiaryIconDummy || Far > 0f)
                return false;               // ушёл на дальний план: его рисует DrawBackdrop, за стенами и блоками
            Vector2 corner = CornerAt(NPC.Center, _facing);
            if (Fullness > 0.55f && Eating)
                corner.X += (int)Timer / 2 % 2 * 2;         // мешок вот-вот лопнет
            if (State == EState.Dash && Timer is > DashWindup - 9 and <= DashWindup)
                corner.X += (int)Timer / 2 % 2 * 2;         // вот-вот сорвётся
            for (int i = 0; i < ThreeCount; i++)
                DrawShades(spriteBatch, i);
            NightRifts.Draw(spriteBatch);
            SoAVfx.BeginPixelDeferred(spriteBatch);
            DrawAttackUnder(spriteBatch);
            SoAVfx.EndPixelBatch(spriteBatch);
            if (Drawn == EState.Three)
                DrawDoubles(spriteBatch, drawColor);
            if (Unseen)
            {
            }
            else if (Dissolving)
                DrawSheets(spriteBatch, CornerAt(_scatterFrom, _scatterFacing), _scatterFrame, _scatterFacing, drawColor);
            else
                DrawSheets(spriteBatch, corner, _frame, _facing, drawColor);

            SoAVfx.BeginPixelDeferred(spriteBatch);
            DrawStreaks(spriteBatch, 0);
            if (!Unseen)
                DrawConstellation(spriteBatch, corner, drawColor);
            DrawAttackOver(spriteBatch);
            SoAVfx.EndPixelBatch(spriteBatch);
            return false;
        }

        private void DrawSheets(SpriteBatch sb, Vector2 corner, int frame, int facing, Color light)
            => DrawSheets(sb, corner, frame, facing, light, Flesh);

        // shade — отставшая тень: целиком одного цвета, без своего света
        private void DrawSheets(SpriteBatch sb, Vector2 corner, int frame, int facing, Color light, float flesh, bool shade = false)
        {
            float cloak = Cloak;
            if (flesh <= 0f || _bareSheet == null)
                return;
            // Ночное небо светит и само: в темноте ткань не гаснет целиком
            if (!shade)
                light = Color.Lerp(light, Color.White, 0.45f);

            if (!PocketSpace.Ready || !_maskSheet.IsLoaded || !_bareSheet.IsLoaded || !_bodySheet.IsLoaded)
            {
                if (cloak > 0.5f)
                    DrawSheet(sb, TextureAssets.Npc[Type].Value, corner, frame, facing, light * flesh);
                DrawSheet(sb, cloak > 0.5f ? _bodySheet.Value : _bareSheet.Value, corner, frame, facing, light * flesh);
                return;
            }

            sb.End();
            EffectPass cloth = PocketSpace.Begin(sb, "CloakPass"), gas = PocketSpace.Pass("GasPass");
            PocketSpace.SetMask(_maskSheet.Value);
            PocketSpace.SetArea(new Rectangle((int)corner.X, (int)corner.Y, FrameW, FrameH));
            EffectParameterCollection p = PocketSpace.Parameters;
            p["uFrameUv"]?.SetValue(FrameUv(frame));
            p["uSeed"]?.SetValue(0.17f);

            // Газ светит сам, от света мира почти не зависит
            Color glow = Color.Lerp(light, Color.White, shade ? 0.15f : 0.6f);
            if (cloak < 1f)
                Layer(gas, _bareSheet.Value, true, flesh, glow);
            if (cloak > 0f)
            {
                Layer(cloth, TextureAssets.Npc[Type].Value, false, flesh * cloak, light);
                Layer(gas, _bodySheet.Value, false, flesh * cloak, glow);
            }

            void Layer(EffectPass pass, Texture2D sheet, bool bare, float gathered, Color color)
            {
                p["uCloak"]?.SetValue(new Vector4(facing < 0 ? 1f : 0f, bare ? 1f : 0f, 0f, gathered));
                pass.Apply();
                DrawSheet(sb, sheet, corner, frame, facing, color);
            }
            sb.End();
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState, DepthStencilState.None,
                Main.Rasterizer, null, Main.Transform);
        }

        private static void DrawSheet(SpriteBatch sb, Texture2D sheet, Vector2 corner, int frame, int facing, Color color)
            => sb.Draw(sheet, corner - Eye, FrameRect(frame), color, 0f, Vector2.Zero, 2f,
                facing < 0 ? SpriteEffects.FlipHorizontally : SpriteEffects.None, 0f);

        // ---------- СОЗВЕЗДИЕ ----------

        // Появляясь, звезда падает с неба FallTicks тиков и загорается на своём месте
        private const int FallTicks = 14;

        private static float LitAt(int star) => FallTicks + MathF.Floor(StarOrder[star] * 2.5f);

        // Горит ли звезда при появлении: 0 — ещё нет, дальше — сколько тиков уже горит
        private float StarLit(int star) => State == EState.Arrive ? MathF.Max(0f, Timer - LitAt(star)) : 999f;

        private const int FlightTail = 16;

        private static float Hash(int i) => MathF.Abs(MathF.Sin(i * 12.9898f) * 43758.547f) % 1f;

        // Путь звезды при распаде: 0 — на старом месте, 1 — на новом
        private float Flight(int star) => State == EState.Three ? Ease(Ramp(Timer, 6f + Hash(star) * 12f, 40f + Hash(star) * 12f)) : 1f;

        private Vector2 FlightPoint(int star, float t, Vector2 to)
        {
            Vector2 from = PointIn(CornerAt(_scatterFrom, _scatterFacing), _scatterFacing, StarAt(_scatterFrame, star));
            Vector2 way = to - from;
            Vector2 side = new(-way.Y, way.X);
            Vector2 bend = (from + to) / 2f + side * (Hash(star + 31) - 0.5f) * 0.9f + new Vector2(0f, -90f * Hash(star + 7));
            return Vector2.Lerp(Vector2.Lerp(from, bend, t), Vector2.Lerp(bend, to, t), t);
        }

        private void DrawConstellation(SpriteBatch sb, Vector2 corner, Color light)
        {
            Span<Vector2> at = stackalloc Vector2[StarCount];
            Span<float> here = stackalloc float[StarCount];     // звезда на своём месте и горит
            float fade = State == EState.Leave ? 1f - Ramp(Timer, 40f, LeaveTicks) : 1f;
            float time = Main.GlobalTimeWrappedHourly;

            for (int i = 0; i < StarCount; i++)
            {
                Vector2 home = PointIn(corner, _facing, StarAt(_frame, i));
                float flight = Flight(i);
                at[i] = flight < 1f ? FlightPoint(i, flight, home) : home;
                if (State == EState.Leave)
                    at[i].Y -= Ramp(Timer, 30f, LeaveTicks) * Ramp(Timer, 30f, LeaveTicks) * (60f + 120f * Hash(i));
                at[i] = Snap(at[i]);
                here[i] = State == EState.Arrive ? Ramp(Timer, LitAt(i), LitAt(i) + 6f) : State == EState.Three ? (flight is <= 0f or >= 1f ? 1f : 0f) : 1f;
                if (flight is > 0f and < 1f)
                    DrawFlightTail(sb, i, flight, home);
                if (State == EState.Arrive && here[i] <= 0f)
                    DrawFall(sb, i, home, Ramp(Timer, LitAt(i) - FallTicks, LitAt(i)));
            }

            // Днём линии ложатся на светлое небо: под них идёт тёмная кромка, ночью она не нужна
            float day = MathHelper.Clamp((light.R + light.G + light.B) / 765f, 0f, 1f) * 0.55f * fade;

            for (int pass = 0; pass < 2; pass++)
            {
                if (pass == 0 && day < 0.12f)
                    continue;
                for (int link = 0; link < Links.Length; link++)
                {
                    if (!LinkIn(_frame, link, out Star a, out Star b))
                        continue;
                    float grown = LinkGrowth((int)a, (int)b) * (here[(int)a] > 0f && here[(int)b] > 0f ? 1f : 0f);
                    if (State == EState.Leave)
                        grown = 1f - Ramp(Timer, 20f, 50f);
                    if (Finale)
                        grown = LinkLeft((int)a, (int)b);
                    if (grown <= 0f)
                        continue;
                    // Поверх газа линии тише и только добавляют света, чтобы не читались скелетом; посох —
                    // одна линия без газа, он яркий всегда
                    float inGas = a == Star.StaffFoot || b == Star.StaffTop ? 0f : Flesh;
                    float tone = 1f - 0.6f * inGas;
                    Color line = LineColor * (0.85f * fade * tone);
                    line.A = (byte)(line.A * (1f - inGas));
                    if (pass == 0)
                        DrawLink(sb, at[(int)a], at[(int)b], grown, NightEdge * (day * tone), 2);
                    else
                        DrawLink(sb, at[(int)a], at[(int)b], grown, line, 0);
                }
            }

            for (int i = 0; i < StarCount; i++)
            {
                float left = StarLeft(i);
                if (State == EState.Arrive && StarLit(i) <= 0f || left <= 0f)
                    continue;
                float twinkle = 0.5f + 0.5f * MathF.Sin(time * (1.8f + i % 5 * 0.55f) + i * 2.4f);
                float flare = State == EState.Arrive ? MathF.Max(0f, 1f - StarLit(i) / 12f) : 0f;
                if (State == EState.Dash)
                    flare = DashFlare(i);
                else if (State == EState.Spared)
                    flare = 1f - Ramp(Timer, i == (int)Star.Face ? SparedMeet : RelitAt(i), (i == (int)Star.Face ? SparedMeet : RelitAt(i)) + 16f) is var glow and < 1f ? glow : 0f;
                else if (i == (int)Star.StaffTop)
                    flare = MathF.Max(flare, AttackFlare);
                int size = StarSize[i] + (Flight(i) is > 0f and < 1f ? 1 : 0);      // в полёте ярче: видно, куда соберётся
                DrawStar(sb, at[i], size, Warm(i), twinkle, flare, fade * left);
            }
            if (Cloak > 0.5f && Flesh >= 1f && !Finale)
                DrawClasp(sb, PointIn(corner, _facing, StarAt(_frame, (int)Star.Clasp)));
        }

        // Линия тянется, когда зажглись обе её звезды
        private float LinkGrowth(int a, int b)
        {
            if (State == EState.Arrive)
                return Ramp(Timer, MathF.Max(LitAt(a), LitAt(b)) + 2f, MathF.Max(LitAt(a), LitAt(b)) + 14f);
            if (State == EState.Three)
                return Timer < 7f ? 1f - Ramp(Timer, 2f, 7f) : Ramp(Timer, 46f, 58f);
            return 1f;
        }

        // Угол экрана. В телескопе (.Sky.cs) рисует сразу в точках экрана, и вычитать нечего
        private static Vector2 Eye => _inSky ? Vector2.Zero : Main.screenPosition;

        internal static Vector2 Snap(Vector2 v) => new Vector2(MathF.Round(v.X / 2f), MathF.Round(v.Y / 2f)) * 2f;

        internal static void Pixels(SpriteBatch sb, Vector2 world, int width, int height, Color color)
            => sb.Draw(TextureAssets.MagicPixel.Value, new Rectangle((int)(world.X - Eye.X), (int)(world.Y - Eye.Y), width, height), color);

        // Линия в арт-пикселях между звёздами, с просветом у самих звёзд. Пиксели одной строки (или
        // колонки) рисуются одним прямоугольником. edge — кромка вокруг, px
        internal static void DrawLink(SpriteBatch sb, Vector2 a, Vector2 b, float grown, Color color, int edge)
        {
            const float gap = 3.2f;
            Vector2 d = (b - a) / 2f;
            int steps = (int)MathF.Max(MathF.Abs(d.X), MathF.Abs(d.Y));
            float length = d.Length();
            if (steps < 1 || length <= gap * 2f)
                return;

            var pen = new Pen(sb, color, edge);
            for (int i = 0; i <= steps; i++)
            {
                float t = i / (float)steps;
                if (t <= grown && MathF.Min(t, 1f - t) * length >= gap)
                    pen.Put((int)MathF.Round(a.X / 2f + d.X * t), (int)MathF.Round(a.Y / 2f + d.Y * t));
                else
                    pen.Lift();
            }
            pen.Lift();
        }

        internal static void Cross(SpriteBatch sb, Vector2 at, int arm, Color color)
        {
            Pixels(sb, at - new Vector2(arm * 2, 0f), arm * 4 + 2, 2, color);
            Pixels(sb, at - new Vector2(0f, arm * 2), 2, arm * 4 + 2, color);
        }

        // Звезда: белая середина, голубые (или тёплые) лучи с тёмными концами. flare — вспышка 0..1
        internal static void DrawStar(SpriteBatch sb, Vector2 at, int size, bool warm, float twinkle, float flare, float alpha)
        {
            Color ray = warm ? WarmRay : RayColor, tip = warm ? WarmTip : RayTip;
            int arm = size + (int)MathF.Round(flare * 5f) - (twinkle < 0.22f && size > 1 ? 1 : 0);
            if (arm >= 5)
                Cross(sb, at, arm + 1, tip * (0.5f * alpha));
            if (arm > 1)
                Cross(sb, at, arm, tip * alpha);
            if (arm >= 3)
            {
                Color corner = arm >= 4 ? ray : tip * 0.7f;
                Pixels(sb, at - new Vector2(2f), 6, 6, corner * (alpha * (0.6f + 0.4f * twinkle)));
                Cross(sb, at, arm - 1, ray * alpha);
                Cross(sb, at, 1 + (int)(flare * 2f), Color.White * alpha);
            }
            else
                Cross(sb, at, 1, ray * alpha);
            Pixels(sb, at, 2, 2, Color.White * alpha);
        }

        // Блик на пряжке: белая точка с бирюзовыми и розовыми лучами
        private static void DrawClasp(SpriteBatch sb, Vector2 at)
        {
            Color cold = new(112, 224, 255), pink = new(224, 112, 208);
            Pixels(sb, at + new Vector2(2f, 0f), 2, 2, cold);
            Pixels(sb, at - new Vector2(0f, 2f), 2, 2, cold);
            Pixels(sb, at - new Vector2(2f, 0f), 2, 2, pink);
            Pixels(sb, at + new Vector2(0f, 2f), 2, 2, pink);
            Pixels(sb, at, 2, 2, Color.White);
        }

        private void DrawFlightTail(SpriteBatch sb, int star, float flight, Vector2 home)
        {
            for (int k = 1; k <= FlightTail; k++)
            {
                float t = flight - k * 0.014f;
                if (t <= 0f)
                    return;
                Pixels(sb, Snap(FlightPoint(star, t, home)), 2, 2, IrisColor(star * 0.13f + k * 0.03f) * (1f - k / (FlightTail + 1f)));
            }
        }

        // Падающая звезда: t — 0 высоко за краем экрана, 1 — на месте
        private static void DrawFall(SpriteBatch sb, int star, Vector2 home, float t)
        {
            const int tail = 26;
            if (t <= 0f || t >= 1f)
                return;
            Vector2 from = new((Hash(star + 5) - 0.5f) * 300f, -760f);
            for (int k = tail; k >= 0; k--)
            {
                float at = t - k * 0.011f;
                if (at <= 0f)
                    continue;
                float left = 1f - k / (tail + 1f);
                int size = k < 5 ? 4 : 2;
                Pixels(sb, Snap(home + from * (1f - at)), size, size * 3, (k < 3 ? Color.White : IrisColor(star * 0.13f + k * 0.03f)) * left);
            }
        }
    }
}
