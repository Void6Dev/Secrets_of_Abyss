using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // ==========================================================================================
    //  ИЗНОС ПО ХОДУ БОЯ (план 2.3). Игрок видит прогресс по самому королю, а не по полоске:
    //    • стадия 1 — фаза 2 (60%): трещины по лбу и левой щеке;
    //    • стадия 2 — агония (25%): ещё трещины, откол левого угла панциря, трещина и сколотый
    //      зубец короны; камни короны мерцают, как неисправный свет, из трещин сыплется песок.
    //  Стадия только растёт: хил в бою свиты трещин не заращивает. Новая стадия появляется, когда
    //  король на виду (не под песком): трещина за ~0.5 с ползёт от кромки панциря внутрь, из неё
    //  летят осколки, панцирь вздрагивает.
    //
    //  Спрайты пользователя не трогаем: износ — отдельные маски того же размера
    //  (KingCrabWear.png, KingCrabCrownWear.png; генератор и цвета — Docs/art_refs/king_crab_wear/).
    //  Цвета маски: красный/оранжевый — трещина стадии 1 и её светлая кромка, синий/голубой — то же
    //  для стадии 2, пурпур — откол стадии 2. Тон трещины берётся из пикселя спрайта, поэтому
    //  перекраска арта маску не ломает. Маска читается по сетке 2 px (один пиксель арта).
    // ==========================================================================================
    public partial class King_crab
    {
        private const int WearSteps = 6;        // ступени роста трещины
        private const int WearGrowTicks = 30;   // от первой ступени до полной трещины
        private const int WearStages = 2;

        private int _wearStage;                 // достигнутая стадия (0 — целый)
        private int _wearGrow = WearGrowTicks;  // тики роста текущей стадии
        private bool _wearInit;

        private int WearGoal => Desperate ? 2 : Phase2 ? 1 : 0;
        private int WearStep => Math.Min(WearSteps, _wearGrow * WearSteps / WearGrowTicks);

        // Кэш износа общий для всех королей: зависит только от стадии и ступени
        private sealed class WearSheet
        {
            public int W, H;
            public Color[] Source;
            public byte[] Code;          // код маски на пиксель: 0 нет, 1–2 стадия 1, 3–5 стадия 2
            public float[] Rank;         // 0..1: когда пиксель трещины проявляется при росте
            public int[][] Pixels;       // по стадиям: пиксели трещин, по возрастанию Rank
            public Texture2D[,] Full;    // [стадия-1, ступень]
            public Texture2D[,] Jaw, Shell;
            public Texture2D SourceTex;
        }

        private static WearSheet _bodyWear, _crownWear;
        private static bool _bodyWearFailed, _crownWearFailed;
        private static bool[] _jawMaskCache;     // разделение челюсти (Physique.EnsureJaw)
        private const int GemMinBlue = 64; // темнее — это контур короны, а не камень
        private static Texture2D _crownGemGlow;  // камни короны — для мерцания в агонии

        // ---------- ТИК ----------

        // Из TickVisuals
        private void UpdateWear()
        {
            if (NPC.IsABestiaryIconDummy)
                return;
            int goal = WearGoal;
            if (!_wearInit)
            {
                // Пришли в бой посреди него (сеть, повторный вход) — износ сразу целиком, без сцены
                _wearInit = true;
                _wearStage = goal;
                _wearGrow = WearGrowTicks;
                return;
            }

            // Новая стадия ждёт, пока король на виду: под песком трещина выросла бы незаметно
            if (goal > _wearStage && !BurrowBuried && !SandSubmerged && State != CrabState.Dying)
            {
                _wearStage = goal;
                _wearGrow = 0;
                OnWearCrack();
            }

            if (_wearGrow < WearGrowTicks)
            {
                int before = WearStep;
                _wearGrow++;
                if (WearStep != before)
                    WearShards(before, WearStep);
            }

            if (_wearStage >= 2 && Desperate && State != CrabState.Dying && !BurrowBuried && !Main.dedServ)
                AgonyWearFx();
        }

        // Треск панциря: удар по телу, звук, свет. Осколки летят по ходу роста (WearShards)
        private void OnWearCrack()
        {
            if (Main.dedServ)
                return;
            ShockBody(new Vector2(0f, 1.4f), 3f);
            SoundEngine.PlaySound(CrabSounds.ShellCrack, NPC.Center);
            SoundEngine.PlaySound(SoundID.Dig with { Pitch = -0.3f, Volume = 0.6f }, NPC.Center);
            if (_wearStage >= 2)
            {
                // Зубец короны откололся: звон и золотая крошка
                SoundEngine.PlaySound(SoundID.Tink with { Pitch = -0.4f, Volume = 0.8f }, NPC.Center);
                if (_crownMode == CrownMode.Seated)
                {
                    Vector2 crown = CrownSeatWorld(out _) - new Vector2(0f, 30f * NPC.scale);
                    for (int i = 0; i < 6; i++)
                    {
                        Dust d = Dust.NewDustPerfect(crown + Main.rand.NextVector2Circular(24f, 10f), DustID.GoldCoin,
                            new Vector2(Main.rand.NextFloatDirection() * 2f, -Main.rand.NextFloat(1f, 3f)), 0, default, 0.9f);
                        d.noGravity = false;
                    }
                }
            }
        }

        // Осколки из только что проявившихся пикселей трещины
        private void WearShards(int fromStep, int toStep)
        {
            if (Main.dedServ || !EnsureBodyWear())
                return;
            int[] pixels = _bodyWear.Pixels[_wearStage - 1];
            if (pixels.Length == 0)
                return;
            int a = (int)(pixels.Length * (fromStep / (float)WearSteps));
            int b = Math.Max(a + 1, (int)(pixels.Length * (toStep / (float)WearSteps)));
            b = Math.Min(b, pixels.Length);
            Color shell = new(178, 44, 36);
            for (int k = 0; k < 3; k++)
            {
                int p = pixels[Main.rand.Next(a, b)];
                Vector2 at = WearPixelToWorld(p);
                Vector2 velocity = new Vector2(Main.rand.NextFloatDirection() * 2.5f, -Main.rand.NextFloat(1.5f, 4f));
                SoAParticles.SpawnShard(at, velocity, Color.Lerp(shell, new Color(90, 18, 18), Main.rand.NextFloat()),
                    Main.rand.NextFloat(4f, 8f), Main.rand.Next(36, 60));
                if (k == 0)
                    Dust.NewDustPerfect(at, DustID.Sand, velocity * 0.4f, 0, default, 1f);
            }
        }

        // Агония: из трещин сыплется песок, камни короны изредка вспыхивают искрой
        private void AgonyWearFx()
        {
            if (!EnsureBodyWear())
                return;
            if (Main.GameUpdateCount % 5 == 0)
            {
                // Любая трещина обеих стадий: песок идёт отовсюду, где панцирь треснул
                int[] pool = _bodyWear.Pixels[Main.rand.Next(WearStages)];
                if (pool.Length > 0)
                {
                    Vector2 at = WearPixelToWorld(pool[Main.rand.Next(pool.Length)]);
                    Dust d = Dust.NewDustPerfect(at, DustID.Sand, new Vector2(Main.rand.NextFloatDirection() * 0.3f, 0.6f), 0, default, 0.85f);
                    d.noGravity = false;
                }
            }
            if (CrownFlicker(out bool spark) > 0f && spark && _crownMode == CrownMode.Seated && Main.rand.NextBool(3))
            {
                Vector2 crown = CrownSeatWorld(out _) - new Vector2(Main.rand.NextFloat(-20f, 20f), 22f * NPC.scale);
                Dust d = Dust.NewDustPerfect(crown, DustID.PurpleCrystalShard, Main.rand.NextVector2Circular(1.2f, 1.2f) - Vector2.UnitY, 0, default, 0.8f);
                d.noGravity = true;
            }
        }

        // Мерцание камней: ровное слабое тление, провалы в темноту и короткие вспышки, как у
        // неисправного света. Шаг 3 тика — мерцание ступенчатое, а не плавный синус
        private static float CrownFlicker(out bool spark)
        {
            uint slot = Main.GameUpdateCount / 3;
            uint h = slot * 2654435761u;
            h ^= h >> 15;
            float noise = (h & 1023) / 1023f;
            spark = noise > 0.93f;
            if (noise < 0.14f)
                return 0f;
            if (spark)
                return 1f;
            return 0.3f + 0.15f * (float)Math.Sin(Main.GameUpdateCount * 0.13f);
        }

        // Пиксель спрайта тела → мир (без отражения по ширине разворота; для частиц точности хватает)
        private Vector2 WearPixelToWorld(int p)
        {
            int x = p % _bodyWear.W;
            int y = p / _bodyWear.W;
            float flip = BodyFlip == SpriteEffects.FlipHorizontally ? -1f : 1f;
            return BodyLocalToWorld(new Vector2(flip * (x + 1 - _bodyWear.W / 2f) * YawWidth, y + 1 - _bodyWear.H / 2f));
        }

        // ---------- ТЕКСТУРЫ ДЛЯ ОТРИСОВКИ ----------

        // Панцирь целиком с износом; null — рисовать исходный
        private Texture2D WornBodyTexture()
        {
            if (_wearStage <= 0 || NPC.IsABestiaryIconDummy || !EnsureBodyWear())
                return null;
            return WearTexture(_bodyWear, _bodyWear.Full, null, false);
        }

        // Пасть и панцирь без пасти с износом (челюсть уже разделена EnsureJaw)
        private bool WornJawTextures(out Texture2D jaw, out Texture2D shell)
        {
            jaw = shell = null;
            if (_wearStage <= 0 || NPC.IsABestiaryIconDummy || _jawMaskCache == null || !EnsureBodyWear())
                return false;
            jaw = WearTexture(_bodyWear, _bodyWear.Jaw, _jawMaskCache, true);
            shell = WearTexture(_bodyWear, _bodyWear.Shell, _jawMaskCache, false);
            return jaw != null && shell != null;
        }

        private Texture2D WornCrownTexture(Texture2D crown)
        {
            if (_wearStage < 2 || NPC.IsABestiaryIconDummy || !EnsureCrownWear(crown))
                return crown;
            // У короны только стадия 2: растёт вместе с трещинами панциря
            return WearTexture(_crownWear, _crownWear.Full, null, false) ?? crown;
        }

        // Камни короны в агонии: аддитивная копия поверх короны с мерцающей яркостью
        private void DrawCrownAgonyGlow(SpriteBatch spriteBatch, Vector2 pos, float rot, Vector2 origin, Vector2 scale, SpriteEffects fx)
        {
            if (_wearStage < 2 || !Desperate || State == CrabState.Dying || _crownGemGlow == null || _bodyOverlayPass)
                return;
            float f = CrownFlicker(out _);
            if (f <= 0f)
                return;
            Color c = new Color(225, 150, 255) * f;
            c.A = 0;
            spriteBatch.Draw(_crownGemGlow, pos, null, c, rot, origin, scale, fx, 0f);
        }

        private Texture2D WearTexture(WearSheet sheet, Texture2D[,] cache, bool[] split, bool keepSplit)
        {
            int stage = Math.Clamp(_wearStage, 1, WearStages);
            int step = WearStep;
            ref Texture2D slot = ref cache[stage - 1, step];
            if (slot is { IsDisposed: false })
                return slot;

            Color[] worn = BuildWorn(sheet, stage, step / (float)WearSteps);
            if (split != null)
            {
                for (int i = 0; i < worn.Length; i++)
                {
                    if (split[i] != keepSplit)
                        worn[i] = Color.Transparent;
                }
            }
            slot = new Texture2D(Main.graphics.GraphicsDevice, sheet.W, sheet.H);
            slot.SetData(worn);
            return slot;
        }

        private static Color[] BuildWorn(WearSheet sheet, int stage, float grown)
        {
            int n = sheet.W * sheet.H;
            Color[] worn = (Color[])sheet.Source.Clone();
            bool[] chipped = new bool[n];
            bool anyChip = false;
            for (int i = 0; i < n; i++)
            {
                int code = sheet.Code[i];
                if (code == 0 || sheet.Source[i].A == 0)
                    continue;
                int codeStage = code <= 2 ? 1 : 2;
                if (codeStage > stage || (codeStage == stage && sheet.Rank[i] > grown))
                    continue;
                Color c = sheet.Source[i];
                switch (code)
                {
                    case 1:
                    case 3:
                        worn[i] = WearDark(c);
                        break;
                    case 2:
                    case 4:
                        worn[i] = new Color(c.R + (255 - c.R) * 38 / 100, c.G + (255 - c.G) * 38 / 100, c.B + (255 - c.B) * 38 / 100, c.A);
                        break;
                    case 5:
                        worn[i] = Color.Transparent;
                        chipped[i] = true;
                        anyChip = true;
                        break;
                }
            }
            if (!anyChip)
                return worn;

            // Кромка откола — тёмный контур, как у остального силуэта
            int w = sheet.W;
            for (int i = 0; i < n; i++)
            {
                if (chipped[i] || worn[i].A == 0)
                    continue;
                int x = i % w;
                if ((x > 0 && chipped[i - 1]) || (x < w - 1 && chipped[i + 1])
                    || (i >= w && chipped[i - w]) || (i + w < n && chipped[i + w]))
                    worn[i] = WearDark(sheet.Source[i]);
            }
            return worn;
        }

        private static Color WearDark(Color c) => new(c.R * 22 / 100, c.G * 16 / 100, c.B * 18 / 100, c.A);

        // ---------- ЗАГРУЗКА МАСОК ----------

        private bool EnsureBodyWear()
        {
            Texture2D source = TextureAssets.Npc[Type].Value;
            if (source == null)
                return false;
            if (_bodyWear != null && _bodyWear.SourceTex == source)
                return true;
            if (_bodyWearFailed)
                return false;
            _bodyWear = LoadWear(source, "SoADev/Content/NPCs/Bosses/KingCrab/KingCrabWear");
            _bodyWearFailed = _bodyWear == null;
            return !_bodyWearFailed;
        }

        private static bool EnsureCrownWear(Texture2D crown)
        {
            if (crown == null)
                return false;
            if (_crownWear != null && _crownWear.SourceTex == crown)
                return true;
            if (_crownWearFailed)
                return false;
            _crownWear = LoadWear(crown, "SoADev/Content/NPCs/Bosses/KingCrab/KingCrabCrownWear");
            _crownWearFailed = _crownWear == null;
            if (_crownWear != null)
                BuildGemGlow(_crownWear);
            return !_crownWearFailed;
        }

        private static WearSheet LoadWear(Texture2D source, string maskPath)
        {
            if (!ModContent.HasAsset(maskPath))
                return null;
            Texture2D maskTex = ModContent.Request<Texture2D>(maskPath, AssetRequestMode.ImmediateLoad).Value;
            int w = source.Width, h = source.Height;
            // Маска другого размера (спрайт перерисован) — износа нет, пока маску не обновят
            if (maskTex == null || maskTex.Width != w || maskTex.Height != h)
                return null;

            Color[] src = new Color[w * h];
            Color[] mask = new Color[w * h];
            source.GetData(src);
            maskTex.GetData(mask);

            WearSheet sheet = new()
            {
                W = w, H = h, Source = src, SourceTex = source,
                Code = new byte[w * h], Rank = new float[w * h],
                Full = new Texture2D[WearStages, WearSteps + 1],
                Jaw = new Texture2D[WearStages, WearSteps + 1],
                Shell = new Texture2D[WearStages, WearSteps + 1],
            };

            // Маска читается по сетке арта (2 px): весь блок берёт код своего левого верхнего пикселя
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                    sheet.Code[y * w + x] = MaskCode(mask[(y & ~1) * w + (x & ~1)]);
            }

            ComputeRanks(sheet);
            return sheet;
        }

        private static byte MaskCode(Color m)
        {
            if (m.A < 128)
                return 0;
            bool r = m.R > 127, g = m.G > 80, b = m.B > 127;
            if (r && !g && !b) return 1;
            if (r && g && !b) return 2;
            if (!r && !g && b) return 3;
            if (!r && g && b) return 4;
            if (r && !g && b) return 5;
            return 0;
        }

        // Порядок роста: каждая трещина (связная группа пикселей одной стадии) растёт от той своей
        // точки, что ближе всех к краю силуэта, — трещина «бежит» от кромки панциря внутрь.
        // Считается по клеткам 2 px, чтобы рост не ломал сетку арта
        private static void ComputeRanks(WearSheet s)
        {
            int cw = (s.W + 1) / 2, ch = (s.H + 1) / 2, cn = cw * ch;
            byte[] code = new byte[cn];
            bool[] solid = new bool[cn];
            for (int cy = 0; cy < ch; cy++)
            {
                for (int cx = 0; cx < cw; cx++)
                {
                    int i = cy * 2 * s.W + cx * 2;
                    solid[cy * cw + cx] = s.Source[i].A > 0;
                    code[cy * cw + cx] = solid[cy * cw + cx] ? s.Code[i] : (byte)0;
                }
            }

            // Расстояние до края силуэта
            int[] edge = new int[cn];
            Queue<int> queue = new();
            for (int i = 0; i < cn; i++)
            {
                int x = i % cw, y = i / cw;
                bool border = x == 0 || y == 0 || x == cw - 1 || y == ch - 1;
                if (!solid[i] || border)
                {
                    edge[i] = 0;
                    queue.Enqueue(i);
                }
                else
                    edge[i] = int.MaxValue;
            }
            while (queue.Count > 0)
            {
                int i = queue.Dequeue();
                int x = i % cw, y = i / cw;
                foreach (int nb in Neighbours4(x, y, cw, ch))
                {
                    if (edge[nb] > edge[i] + 1)
                    {
                        edge[nb] = edge[i] + 1;
                        queue.Enqueue(nb);
                    }
                }
            }

            float[] rank = new float[cn];
            int[] seen = new int[cn];
            int mark = 0;
            for (int start = 0; start < cn; start++)
            {
                if (code[start] == 0 || seen[start] != 0)
                    continue;
                int stage = code[start] <= 2 ? 1 : 2;
                mark++;
                // Группа: 8-связные клетки той же стадии
                List<int> group = new();
                Stack<int> stack = new();
                stack.Push(start);
                seen[start] = mark;
                while (stack.Count > 0)
                {
                    int i = stack.Pop();
                    group.Add(i);
                    int x = i % cw, y = i / cw;
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx, ny = y + dy;
                            if (nx < 0 || ny < 0 || nx >= cw || ny >= ch)
                                continue;
                            int nb = ny * cw + nx;
                            if (seen[nb] == 0 && code[nb] != 0 && (code[nb] <= 2 ? 1 : 2) == stage)
                            {
                                seen[nb] = mark;
                                stack.Push(nb);
                            }
                        }
                    }
                }

                int seed = group[0];
                foreach (int i in group)
                {
                    if (edge[i] < edge[seed])
                        seed = i;
                }
                // Ход от затравки внутри группы
                Dictionary<int, int> dist = new() { [seed] = 0 };
                Queue<int> walk = new();
                walk.Enqueue(seed);
                int far = 1;
                while (walk.Count > 0)
                {
                    int i = walk.Dequeue();
                    int x = i % cw, y = i / cw;
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx, ny = y + dy;
                            if (nx < 0 || ny < 0 || nx >= cw || ny >= ch)
                                continue;
                            int nb = ny * cw + nx;
                            if (seen[nb] == mark && !dist.ContainsKey(nb))
                            {
                                dist[nb] = dist[i] + 1;
                                far = Math.Max(far, dist[nb]);
                                walk.Enqueue(nb);
                            }
                        }
                    }
                }
                // Первая ступень роста уже показывает начало трещины
                foreach (int i in group)
                    rank[i] = dist.TryGetValue(i, out int d) ? Math.Max(1f / WearSteps, d / (float)far) : 1f;
            }

            List<int>[] byStage = { new(), new() };
            for (int y = 0; y < s.H; y++)
            {
                for (int x = 0; x < s.W; x++)
                {
                    int i = y * s.W + x;
                    int c = (y / 2) * cw + x / 2;
                    s.Rank[i] = rank[c];
                    // Для частиц — одна точка на клетку арта
                    if (s.Code[i] != 0 && s.Source[i].A > 0 && (x & 1) == 0 && (y & 1) == 0)
                        byStage[s.Code[i] <= 2 ? 0 : 1].Add(i);
                }
            }
            s.Pixels = new int[WearStages][];
            for (int k = 0; k < WearStages; k++)
            {
                byStage[k].Sort((a, b) => s.Rank[a].CompareTo(s.Rank[b]));
                s.Pixels[k] = byStage[k].ToArray();
            }
        }

        private static IEnumerable<int> Neighbours4(int x, int y, int w, int h)
        {
            if (x > 0) yield return y * w + x - 1;
            if (x < w - 1) yield return y * w + x + 1;
            if (y > 0) yield return (y - 1) * w + x;
            if (y < h - 1) yield return (y + 1) * w + x;
        }

        // Камни — фиолетовые пиксели короны; яркость свечения по светлоте камня
        private static void BuildGemGlow(WearSheet crown)
        {
            Color[] glow = new Color[crown.Source.Length];
            for (int i = 0; i < glow.Length; i++)
            {
                Color c = crown.Source[i];
                if (c.A > 0 && c.B > GemMinBlue && c.B > c.G * 1.4f && c.R > c.G)
                {
                    byte v = (byte)Math.Min(255, 90 + (c.R + c.B) / 3);
                    glow[i] = new Color(v, v, v, v);
                }
            }
            _crownGemGlow?.Dispose();
            _crownGemGlow = new Texture2D(Main.graphics.GraphicsDevice, crown.W, crown.H);
            _crownGemGlow.SetData(glow);
        }

        // Из Physique.EnsureJaw: какие пиксели ушли в челюсть
        private static void CacheJawMask(bool[] mask) => _jawMaskCache = mask;

        private static void UnloadWear()
        {
            _bodyWear = null;
            _crownWear = null;
            _bodyWearFailed = _crownWearFailed = false;
            _jawMaskCache = null;
            _crownGemGlow = null;
        }
    }
}
