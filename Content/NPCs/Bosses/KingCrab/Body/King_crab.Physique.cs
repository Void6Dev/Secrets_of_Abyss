using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Animation;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // ==========================================================================================
    //  ЕДИНОЕ ТЕЛО. Клипы задают намерение (поза, момент удара), а здесь живёт всё, что
    //  делает из набора спрайтов одно существо с массой:
    //    • инерция туши: тело отстаёт от хитбокса на разгоне и догоняет его на торможении;
    //    • крен от переноса веса: опорная лапа давит, попадание толкает в сторону удара;
    //    • разворот корпуса: боевое направление мгновенное, туша догоняет его поворотом;
    //    • инерция клешней: затухающий остаток поверх клипа, поэтому момент удара не сдвигается;
    //    • панцирь полосами: рябь от попадания, сдвиг верха за низом, вздутие на вдохе;
    //    • челюсть: нижняя пластина вырезается из спрайта тела по цвету и открывает пасть;
    //    • усики, плети водорослей, росчерк клешни.
    //  Чистая косметика: тикается в TickVisuals раз в игровой тик (от частоты кадров не зависит),
    //  по сети ничего не шлёт и боевую логику не трогает.
    // ==========================================================================================
    public partial class King_crab
    {
        private Spring2 _chassis;
        private Spring1 _roll;
        private Spring1 _yaw;
        private bool _yawReady;
        private Vector2 _prevRootVelocity;
        private Vector2 _rootAccel;

        private readonly Spring2[] _clawInertia = new Spring2[2];
        private readonly Spring1[] _clawPitchInertia = new Spring1[2];
        private readonly Spring1[] _pincerInertia = new Spring1[2];
        private readonly Vector2[] _wristPrev = new Vector2[2];
        private readonly Vector2[] _wristPrevVel = new Vector2[2];
        private readonly float[] _pitchPrev = new float[2];
        private readonly float[] _pitchPrevVel = new float[2];
        private readonly float[] _openPrev = new float[2];
        private readonly float[] _openPrevVel = new float[2];

        private Spring1 _shellWobble;
        private float _shellPhase;
        private float _shellHitV = 0.45f;   // откуда идёт рябь: 0 — верх панциря, 1 — низ

        private Spring1 _jaw;               // 0..1
        private Color _throatGlow;          // чем светится пасть

        // ---------- РАЗВОРОТ ----------

        // -1..1: знак — куда смотрит туша, величина — насколько она развёрнута к нам анфасом.
        // До первого тика (бестиарий) — просто направление
        private float YawRaw => _yawReady ? MathHelper.Clamp(_yaw.Value, -1f, 1f) : FacingSign;
        private float FacingSign => NPC.spriteDirection == 0 ? -1f : NPC.spriteDirection * ClawDirFix; // 0 у манекена бестиария
        private float VisualDir => YawRaw >= 0f ? 1f : -1f;
        private float YawWidth => MathHelper.Lerp(YawMinWidth, 1f, Math.Abs(YawRaw));
        private SpriteEffects BodyFlip => VisualDir > 0f ? SpriteEffects.FlipHorizontally : SpriteEffects.None;

        // ---------- ТИК ----------

        private void UpdatePhysique()
        {
            if (!_yawReady)
            {
                _yaw.Value = FacingSign;
                _yawReady = true;
            }
            _yaw.Step(FacingSign, YawStiffness, YawDamping);

            // Под землёй туши не видно, а разгон там огромный: на выходе она дёрнулась бы от него
            Vector2 accel = BurrowBuried ? Vector2.Zero : NPC.velocity - _prevRootVelocity;
            _prevRootVelocity = NPC.velocity;
            accel.X = MathHelper.Clamp(accel.X, -RootAccelClamp, RootAccelClamp);
            accel.Y = MathHelper.Clamp(accel.Y, -RootAccelClamp, RootAccelClamp);
            if (Math.Abs(accel.Y) < 1f)
                accel.Y = 0f; // гравитация в опоре: иначе туша мелко вибрировала бы стоя
            _rootAccel = accel;

            // В покое туша медленно переносит вес с лап на лапы, а не стоит столбом
            float swayX = (float)Math.Sin(Main.GameUpdateCount * IdleSwayRate) * IdleSwayPx * _calmness;
            float swayRoll = (float)Math.Sin(Main.GameUpdateCount * IdleSwayRate * 0.8f + 1.3f) * IdleSwayRoll * _calmness;

            _chassis.Velocity -= new Vector2(accel.X * ChassisInertiaX, accel.Y * ChassisInertiaY);
            _chassis.Step(new Vector2(swayX, 0f), ChassisStiffness, ChassisDamping);
            _chassis.Limit(new Vector2(ChassisMaxX, ChassisMaxY));

            _roll.Velocity -= accel.X * RollPerAccel;
            _roll.Step(swayRoll, RollStiffness, RollDamping);
            _roll.Limit(RollMax);

            _shellWobble.Step(0f, ShellWobbleStiffness, ShellWobbleDamping);
            _shellWobble.Limit(ShellWobbleMax);
            _shellPhase += ShellWaveRate;
            if (_shellPhase > MathHelper.TwoPi * 8f)
                _shellPhase -= MathHelper.TwoPi * 8f;

            float jawTarget = MathHelper.Clamp(AnimPose(LayerJaw).Aux + _rageHeat * JawRageAjar * (0.6f + 0.4f * _breathBody), 0f, 1f);
            _jaw.Step(jawTarget, 0.3f, 0.42f);
            _jaw.Value = MathHelper.Clamp(_jaw.Value, 0f, 1.15f);

            UpdateThroat();
        }

        // Пасть светится тем, что король сейчас копит: ярость — жаром, вода — синим, приказ — золотом
        private void UpdateThroat()
        {
            Color goal = State switch
            {
                CrabState.OceanRage => new Color(255, 70, 20),
                CrabState.BubbleVolley or CrabState.TideCall or CrabState.TsunamiClap => new Color(90, 180, 255),
                CrabState.RoyalRoar or CrabState.RoyalAscent => new Color(255, 190, 90),
                _ => new Color(150, 40, 30),
            };
            // Смерть: давится ключом — в пасти его холодный свет
            if (KeyThroat() > 0f)
                goal = Items.Consumables.Keys.GateKey.GlowColor;
            _throatGlow = Color.Lerp(_throatGlow, goal, KeyThroat() > 0f ? 0.4f : 0.12f);
        }

        // ---------- ИМПУЛЬСЫ ----------

        // Попадание толкает тушу ПО НАПРАВЛЕНИЮ УДАРА, а не всегда «назад от морды»
        private void ApplyHitImpulse(Vector2 direction, float power)
        {
            _chassis.Velocity += direction * power * 2.6f;
            _roll.Velocity += direction.X * power * 0.016f;
            _shellWobble.Velocity += power * 1.6f;
            _crownSpringVel += direction.X * VisualDir * power * 0.03f;

            // Ближняя к удару клешня дёргается сильнее
            int nearSide = direction.X * VisualDir < 0f ? 0 : 1;
            for (int i = 0; i < 2; i++)
                _clawInertia[i].Velocity += new Vector2(direction.X * VisualDir, direction.Y) * power * (i == nearSide ? 3f : 1.5f);
        }

        private static float HitPower(int damage) => MathHelper.Clamp((float)Math.Sqrt(Math.Max(1, damage)) / 5f, 0.25f, 3f);

        // По какой высоте панциря пришёл удар: от неё расходится рябь
        private void NoteHitPoint(Vector2 world)
        {
            float top = AnimatedBodyCenter().Y - 73f * NPC.scale;
            _shellHitV = MathHelper.Clamp((world.Y - top) / (147f * NPC.scale), 0f, 1f);
        }

        // Постановка опорной лапы: вес уходит на её сторону
        private void ApplyFootPlant(int legIndex, int side, Vector2 foot, float speedT)
        {
            float weight = 0.45f + 0.75f * speedT;
            _roll.Velocity += side * RollPerStep * weight;
            _chassis.Velocity.Y += 0.35f * weight;
            _chassis.Velocity.X += side * 0.12f * weight;
            _shellWobble.Velocity += 0.12f * weight;
        }

        // Удар любой силы: панцирь звенит, туша сдаёт по направлению импульса
        private void ShockBody(Vector2 impulse, float shell)
        {
            _chassis.Velocity += impulse;
            _roll.Velocity += impulse.X * 0.01f;
            _shellWobble.Velocity += shell;
        }

        // ---------- ЧЕЛЮСТЬ: РАЗДЕЛЕНИЕ СПРАЙТА ----------

        private static Texture2D _jawTex;
        private static Texture2D _shellCutTex;
        private static Texture2D _jawSourceTex;
        private static bool _jawFailed;

        // Нижняя пластина — связная область оранжево-бурых пикселей снизу по центру спрайта.
        // Клыки и панцирь красные и в неё не попадают. Перерисованный спрайт разделится заново
        // сам; если такой области нет (другая палитра) — челюсть просто не открывается
        private bool EnsureJaw()
        {
            Texture2D source = TextureAssets.Npc[Type].Value;
            if (source == null)
                return false;
            if (_jawSourceTex == source && _jawTex is { IsDisposed: false } && _shellCutTex is { IsDisposed: false })
                return true;
            if (_jawSourceTex == source && _jawFailed)
                return false;
            if (!EnsureBodyPixels())
                return false;

            _jawSourceTex = source;
            _jawFailed = false;

            int w = source.Width;
            int h = source.Height / Math.Max(1, Main.npcFrameCount[Type]);
            bool[] mask = new bool[w * h];
            int seedY = h - 1;
            while (seedY > 0 && !IsJawColor(_bodyPixels[seedY * w + w / 2]))
                seedY--;

            int filled = 0;
            int[] stack = new int[w * h];
            int top = 0;
            stack[top++] = seedY * w + w / 2;
            mask[seedY * w + w / 2] = true;
            while (top > 0)
            {
                int p = stack[--top];
                filled++;
                int x = p % w;
                int y = p / w;
                for (int d = 0; d < 4; d++)
                {
                    int nx = x + (d == 0 ? 1 : d == 1 ? -1 : 0);
                    int ny = y + (d == 2 ? 1 : d == 3 ? -1 : 0);
                    if (nx < 0 || nx >= w || ny < 0 || ny >= h)
                        continue;
                    int n = ny * w + nx;
                    if (!mask[n] && IsJawColor(_bodyPixels[n]))
                    {
                        mask[n] = true;
                        stack[top++] = n;
                    }
                }
            }

            if (filled < w * h / 40)
            {
                _jawFailed = true;
                return false;
            }

            // Тёмный контур под пластиной — её часть
            for (int x = 0; x < w; x++)
            {
                int low = -1;
                for (int y = 0; y < h; y++)
                {
                    if (mask[y * w + x])
                        low = y;
                }
                if (low < 0)
                    continue;
                for (int y = low; y < h; y++)
                    mask[y * w + x] = _bodyPixels[y * w + x].A > 40 || mask[y * w + x];
            }

            Color[] jaw = new Color[w * h];
            Color[] shell = new Color[w * h];
            for (int i = 0; i < w * h; i++)
            {
                if (mask[i])
                    jaw[i] = _bodyPixels[i];
                else
                    shell[i] = _bodyPixels[i];
            }

            CacheJawMask(mask); // износ режет свои текстуры по тому же разделению (King_crab.Wear.cs)
            _jawTex?.Dispose();
            _shellCutTex?.Dispose();
            _jawTex = new Texture2D(Main.graphics.GraphicsDevice, w, h);
            _jawTex.SetData(jaw);
            _shellCutTex = new Texture2D(Main.graphics.GraphicsDevice, w, h);
            _shellCutTex.SetData(shell);
            return true;
        }

        private static bool IsJawColor(Color c) => c.A > 40 && c.R > 50 && c.G >= c.R * 0.24f && c.B < c.G * 0.75f;

        public override void Unload()
        {
            _jawTex = null;
            _shellCutTex = null;
            _jawSourceTex = null;
            UnloadWear();
            UnloadParts();
        }

        // ---------- ОТРИСОВКА ПАНЦИРЯ ----------

        private bool _bodyOverlayPass; // второй проход (ярость, вспышка): пасть не затемняем

        // Панцирь вместе с пастью: тёмная глотка, смещённая пластина, панцирь поверх
        private void DrawShellAndJaw(Vector2 center, float rotation, Vector2 scale, Color color, Vector2 screenPos, float topCut)
        {
            if (topCut <= 0f && !_dissolveActive && EnsureParts())
            {
                DrawBodyParts(center, rotation, scale, color, screenPos);
                return;
            }

            float open = _jaw.Value;
            bool jaw = open > 0.02f && topCut <= 0f && !_dissolveActive && EnsureJaw();
            if (!jaw)
            {
                DrawBodySprite(center, rotation, scale, color, screenPos, topCut, deform: true);
                return;
            }

            // Износ (King_crab.Wear.cs): та же пасть и панцирь, но с трещинами
            Texture2D jawTex = _jawTex, shellTex = _shellCutTex;
            if (WornJawTextures(out Texture2D wornJaw, out Texture2D wornShell))
            {
                jawTex = wornJaw;
                shellTex = wornShell;
            }

            int frameHeight = jawTex.Height;
            Vector2 origin = new(jawTex.Width / 2f, frameHeight / 2f);
            Vector2 widthScale = new(scale.X, scale.Y);

            if (!_bodyOverlayPass)
            {
                // Глотка: тёмная копия пластины на месте покоя — видна там, откуда пластина ушла
                Color throat = new Color(34, 8, 10);
                throat = throat.MultiplyRGB(color);
                Main.EntitySpriteDraw(jawTex, center - screenPos, null, throat, rotation, origin, widthScale, BodyFlip, 0);

                if (_throatGlow.R + _throatGlow.G + _throatGlow.B > 0 && open > 0.1f)
                {
                    Color glow = _throatGlow * (0.55f * MathHelper.Clamp(open, 0f, 1f));
                    glow.A = 0;
                    Main.EntitySpriteDraw(jawTex, center - screenPos, null, glow, rotation, origin, widthScale, BodyFlip, 0);
                }
            }

            Vector2 jawOffset = new Vector2(0f, open * JawMaxPx * scale.Y).RotatedBy(rotation);
            Main.EntitySpriteDraw(jawTex, center + jawOffset - screenPos, null, color, rotation, origin, widthScale, BodyFlip, 0);

            DrawBodySprite(center, rotation, scale, color, screenPos, 0f, deform: true, texture: shellTex);
        }

        // Панцирь горизонтальными полосами: каждая сдвигается по-своему. Так одна картинка
        // получает рябь от попадания, отставание верха за низом и вздутие на вдохе
        private void DrawShellStrips(Texture2D tex, Vector2 worldCenter, float rotation, Vector2 scale, Color color, Vector2 screenPos)
        {
            int width = tex.Width;
            int height = tex.Height / Math.Max(1, Main.npcFrameCount[Type]);
            bool opaque = !_bodyOverlayPass;

            Vector2 origin = new(width / 2f, 0f);
            for (int y = 0; y < height; y += ShellStripPx)
            {
                float v = (y + ShellStripPx * 0.5f) / height;
                ShellRow(v, out float dx, out float bulge);

                // Перекрытие в 1 px закрывает щели при повороте; в аддитивном проходе оно дало бы полосы
                int rows = Math.Min(ShellStripPx + (opaque ? 1 : 0), height - y);
                Rectangle src = new(0, NPC.frame.Y + y, width, rows);
                Vector2 local = new(dx, (y - height / 2f) * scale.Y);
                Main.EntitySpriteDraw(tex, worldCenter + local.RotatedBy(rotation) - screenPos, src, color, rotation, origin,
                    new Vector2(scale.X * bulge, scale.Y), BodyFlip, 0);
            }
        }

        // Куда дрожь и инерция уводят строку панциря на высоте v (0 — макушка, 1 — низ)
        private void ShellRow(float v, out float dx, out float bulge)
        {
            float shear = -_chassis.Value.X * ShellShearPerLag;
            float breath = _breathBody * 0.012f + _rageHeat * 0.016f * _breathBody;
            float reach = 1f - Math.Min(1f, Math.Abs(v - _shellHitV) * 1.5f);
            float wave = (float)Math.Sin(v * ShellWaveFreq - _shellPhase) * _shellWobble.Value * (0.35f + 0.65f * reach);
            dx = (0.5f - v) * shear + wave;
            bulge = 1f + breath * (float)Math.Sin(v * MathHelper.Pi);
        }

        // ---------- УСИКИ И ВОДОРОСЛИ ----------

        private readonly VerletChain[] _feelers = { new(FeelerNodes, FeelerSegment), new(FeelerNodes, FeelerSegment) };
        private readonly VerletChain[] _kelp = { new(KelpNodes, KelpSegment), new(KelpNodes, KelpSegment), new(KelpNodes, KelpSegment) };
        private bool _appendagesReady;

        private static readonly Color FeelerDark = new(70, 12, 14);
        private static readonly Color FeelerLight = new(214, 58, 44);
        private static readonly Color KelpDark = new(16, 60, 22);
        private static readonly Color KelpLight = new(84, 160, 52);

        private void UpdateAppendages()
        {
            float bodyRot = AnimatedBodyRotation();
            if (!_appendagesReady)
            {
                for (int s = 0; s < 2; s++)
                    _feelers[s].Reset(FeelerAnchor(s), new Vector2(s == 0 ? -0.4f : 0.4f, -1f));
                for (int k = 0; k < _kelp.Length; k++)
                    _kelp[k].Reset(BodyAnchorToWorld(KelpRoot(k)), Vector2.UnitY);
                _appendagesReady = true;
            }

            // Усики тянутся к цели: «принюхивается», а в ярости их треплет
            Player target = Main.player[NPC.target];
            Vector2 toTarget = target is { active: true } ? (target.Center - NPC.Center).SafeNormalize(-Vector2.UnitY) : -Vector2.UnitY;
            float agitation = 0.3f + 0.7f * _rageHeat;

            for (int s = 0; s < 2; s++)
            {
                int outward = s == 0 ? -1 : 1;
                float flick = (float)Math.Sin(Main.GameUpdateCount * (0.07f + s * 0.013f) + s * 2.1f) * 0.22f
                    + (float)Math.Sin(Main.GameUpdateCount * 0.31f + s) * 0.09f * agitation;
                Vector2 rest = new Vector2(outward * 0.42f, -1f).RotatedBy(bodyRot + flick).SafeNormalize(-Vector2.UnitY);
                rest = Vector2.Lerp(rest, toTarget, 0.28f).SafeNormalize(-Vector2.UnitY);
                _feelers[s].Step(FeelerAnchor(s), rest, outward * 0.09f, 0.3f, new Vector2(0f, 0.04f), 0.9f);
            }

            for (int k = 0; k < _kelp.Length; k++)
                _kelp[k].Step(BodyAnchorToWorld(KelpRoot(k)), Vector2.UnitY, 0f, 0.05f, new Vector2(0f, 0.28f), 0.94f);
        }

        private Vector2 FeelerAnchor(int side) => BodyAnchorToWorld(new Vector2((side == 0 ? -1f : 1f) * FeelerRoot.X, FeelerRoot.Y));

        // Позади панциря: корни спрятаны под кромкой
        private void DrawAppendages(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            if (!_appendagesReady)
                return;
            foreach (VerletChain feeler in _feelers)
                DrawPixelChain(spriteBatch, feeler, 4f, 2f, FeelerDark.MultiplyRGB(drawColor), FeelerLight.MultiplyRGB(drawColor), screenPos);
            if (EnsureParts())
                return; // листья — поверх панциря (DrawKelpParts)
            foreach (VerletChain kelp in _kelp)
                DrawPixelChain(spriteBatch, kelp, 4f, 2f, KelpDark.MultiplyRGB(drawColor), KelpLight.MultiplyRGB(drawColor), screenPos);
        }

        // Цепочка пикселями 2×2 на мировой сетке, с тёмной обводкой — как арт вокруг
        private static void DrawPixelChain(SpriteBatch spriteBatch, VerletChain chain, float rootPx, float tipPx, Color dark, Color light, Vector2 screenPos)
        {
            Texture2D quad = SoAVfx.Quad;
            Vector2 screen = screenPos.Floor();
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < chain.Count - 1; i++)
                {
                    Vector2 a = chain[i];
                    Vector2 b = chain[i + 1];
                    int steps = Math.Max(1, (int)(Vector2.Distance(a, b) / 2f));
                    for (int s = 0; s < steps; s++)
                    {
                        float along = (i + s / (float)steps) / (chain.Count - 1);
                        float size = 2f * (float)Math.Round(MathHelper.Lerp(rootPx, tipPx, along) / 2f);
                        if (pass == 0)
                            size += 2f;
                        Vector2 p = Vector2.Lerp(a, b, s / (float)steps);
                        Vector2 cell = new((float)Math.Floor(p.X / 2f) * 2f - size / 2f + 1f, (float)Math.Floor(p.Y / 2f) * 2f - size / 2f + 1f);
                        spriteBatch.Draw(quad, cell - screen, null, pass == 0 ? dark : light, 0f, Vector2.Zero,
                            size / quad.Width, SpriteEffects.None, 0f);
                    }
                }
            }
        }

        // ---------- РОСЧЕРК КЛЕШНИ ----------

        // Полоса воды, которую остриё клешни вырезает на взмахе. Скорость — относительно туши:
        // на рывке клешня не машет, там след оставляет сама туша (DrawWake).
        // В ярости — раскалённая. Затормозила — полоса рвётся на пряди и пропадает, а не втягивается
        private const int ClawTrailPoints = 9;
        private const float ClawTrailMinSpeed = 9f;   // медленные движения следа не оставляют
        private const float ClawTrailMaxStep = 170f;  // дальше за тик — это телепорт позы, а не взмах
        private const float ClawTrailDepth = 0.62f;   // какую долю клешни от острия к запястью занимает полоса
        private const int ClawTrailFadeTicks = 9;

        private readonly Vector2[,] _clawTrailLead = new Vector2[2, ClawTrailPoints];
        private readonly Vector2[,] _clawTrailRear = new Vector2[2, ClawTrailPoints];
        private readonly int[] _clawTrailCount = new int[2];
        private readonly float[] _clawTrailFade = new float[2];
        private readonly float[] _clawTrailSeed = new float[2];
        private readonly Vector2[] _clawTrailAt = new Vector2[2];

        private void UpdateClawTrails()
        {
            for (int i = 0; i < 2; i++)
            {
                Vector2 tip = _clawFrame[i].Spike;
                Vector2 local = tip - AnimatedBodyCenter();
                float speed = Vector2.Distance(local, _clawTrailAt[i]);
                _clawTrailAt[i] = local;

                // В волне его кувыркает целиком — это не взмах клешни
                bool tossed = State == CrabState.CrownTaken || TideDeath;
                if (speed >= ClawTrailMinSpeed && speed < ClawTrailMaxStep && !BurrowBuried && !tossed)
                {
                    if (_clawTrailFade[i] > 0.4f || _clawTrailCount[i] == 0)
                    {
                        _clawTrailCount[i] = 0; // новый взмах — новая полоса, не продолжение старой
                        _clawTrailSeed[i] = Main.rand.NextFloat(10f);
                    }
                    _clawTrailFade[i] = 0f;
                    int count = Math.Min(_clawTrailCount[i] + 1, ClawTrailPoints);
                    for (int p = count - 1; p > 0; p--)
                    {
                        _clawTrailLead[i, p] = _clawTrailLead[i, p - 1];
                        _clawTrailRear[i, p] = _clawTrailRear[i, p - 1];
                    }
                    _clawTrailLead[i, 0] = tip;
                    _clawTrailRear[i, 0] = Vector2.Lerp(tip, _clawFrame[i].Wrist, ClawTrailDepth);
                    _clawTrailCount[i] = count;
                }
                else if (_clawTrailCount[i] > 0)
                {
                    _clawTrailFade[i] += 1f / ClawTrailFadeTicks;
                    if (_clawTrailFade[i] >= 1f || BurrowBuried)
                        _clawTrailCount[i] = 0;
                }
            }
        }

        private void DrawClawTrail(int i)
        {
            int count = _clawTrailCount[i];
            if (count < 3)
                return;
            Span<Vector2> lead = stackalloc Vector2[ClawTrailPoints];
            Span<Vector2> rear = stackalloc Vector2[ClawTrailPoints];
            for (int p = 0; p < count; p++)
            {
                lead[p] = _clawTrailLead[i, p];
                rear[p] = _clawTrailRear[i, p];
            }
            SoASurge.Ramp ramp = _rageHeat > 0.3f ? SoASurge.Ramp.From(RageCore, RageRim) : SoASurge.Ramp.Tide;
            SoASurge.DrawRibbon(lead[..count], rear[..count], ramp, Vector3.One, _clawTrailSeed[i], _clawTrailFade[i], 0.55f);
        }
    }
}
