using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ID;
using Terraria.Map;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Systems.PocketRoom;
using SoADev.Content.NPCs.Bosses;
using SoADev.Content.Projectiles.VoidWandererFight;

namespace SoADev.Common.Systems.CloakArena
{
    // Картинка арены скитальца, у каждого клиента своя:
    //   пустота, которой плащ накрывает экран, — та же волна клеток, что у Карманной пустоты
    //     (CoverPass), только на весь экран. Под ней прячутся тайлы, вода и дождь; игрок и босс
    //     остаются видны и висят в космосе. Ход задаёт босс каждый тик (Cover): нет вызова — пустота
    //     сходит сама, экран не застрянет;
    //   изнанка мешка за стенами и мебелью арены (ArenaPass) вместо неба;
    //   тот же бархат поверх чужого мира вокруг арены: острова и птицы рядом не видны;
    //   ровный сиреневый свет вместо дневного — в мешке нет ни дня, ни ночи.
    // Клетки карты под ареной запоминаются и возвращаются: после боя на карте нет следа.
    public class CloakArenaView : ModSystem
    {
        private const float FrontWidth = 0.32f;             // ширина фронта волны в долях пути
        private const float HemPx = 44f;                    // край волны идёт складками, как подол
        private const float CalmRadius = 250f;              // вокруг босса и игрока туманность тает: их должно быть видно
        private const int LostTicks = 3;                    // столько тиков без вызова — босс пропал
        private const float LostFade = 1f / 26f;
        private static readonly Color InnerLight = new(142, 132, 196);
        private static readonly Color SunLight = new(255, 206, 150);    // пока за ареной украденное солнце

        private static Texture2D _arenaMask;
        private static Texture2D _coverMask;
        private static Color[] _coverCells = [];

        private static Vector2 _seed;
        private static Vector4 _calm;                       // xy — середина между боссом и игроком, z — радиус, w — есть
        private static float _closed, _opened;
        private static bool _inward;
        private static Vector4 _pulse;
        private static int _since;

        private static MapTile[] _mapBackup;

        // --- Ход пустоты ---

        // closed 0..1 — накрывает, opened 0..1 — сходит. inward — от краёв экрана к seed, а не от него.
        // pulse — кольцо по закрытой пустоте (xy — центр в мире, z — радиус, w — сила)
        internal static void Cover(Vector2 seed, float closed, float opened, bool inward, Vector4 pulse)
        {
            _seed = seed;
            Vector2 me = Main.LocalPlayer.Center;
            _calm = new Vector4((seed + me) / 2f, CalmRadius + Vector2.Distance(seed, me) / 2f, 1f);
            _closed = MathHelper.Clamp(closed, 0f, 1f);
            _opened = MathHelper.Clamp(opened, 0f, 1f);
            _inward = inward;
            _pulse = pulse;
            _since = 0;
        }

        private static bool Covering => _closed > 0f && _opened < 1f;

        // Экран закрыт настолько, что дождю и воде под пустотой делать нечего
        internal static bool MostlyCovered => _closed >= 0.5f && _opened <= 0.5f;

        // Камера внутри мешка (погибший игрок тоже: его камера остаётся на месте)
        internal static bool Watching => !Main.gameMenu && CloakArenaSystem.InRect(Main.LocalPlayer.Center);

        public override void PostUpdateEverything()
        {
            if (Main.dedServ || ++_since <= LostTicks || !Covering)
                return;
            _pulse = Vector4.Zero;
            _opened = MathF.Min(1f, _opened + LostFade);
            if (_opened >= 1f)
                _closed = 0f;
        }

        // Вышли посреди боя: карта сохранится раньше, чем уберут арену
        public override void PreSaveAndQuit()
        {
            if (CloakArenaSystem.Standing)
                AreaChanged(CloakArenaSystem.Area, Rectangle.Empty);
        }

        public override void ClearWorld()
        {
            _closed = _opened = 0f;
            _mapBackup = null;
            PocketSpace.WorldShift = Vector2.Zero;
        }

        // --- Загрузка ---

        public override void Load()
        {
            if (Main.dedServ)
                return;
            On_Main.DoDraw_WallsAndBlacks += DrawLining;
            On_Main.DrawRain += HideRain;
            On_Main.DrawInfernoRings += CoverWater;
        }

        public override void Unload()
        {
            Texture2D a = _arenaMask, b = _coverMask;
            Main.QueueMainThreadAction(() =>
            {
                a?.Dispose();
                b?.Dispose();
            });
            _arenaMask = _coverMask = null;
        }

        // --- Карта ---

        internal static void AreaChanged(Rectangle before, Rectangle after)
        {
            if (Main.Map == null)
                return;
            if (after.Width > 0)
            {
                _mapBackup = new MapTile[after.Width * after.Height];
                for (int x = 0; x < after.Width; x++)
                    for (int y = 0; y < after.Height; y++)
                        _mapBackup[x * after.Height + y] = Main.Map[after.X + x, after.Y + y];
            }
            else if (_mapBackup != null && _mapBackup.Length == before.Width * before.Height)
            {
                for (int x = 0; x < before.Width; x++)
                    for (int y = 0; y < before.Height; y++)
                        Main.Map.SetTile(before.X + x, before.Y + y, ref _mapBackup[x * before.Height + y]);
                _mapBackup = null;
                Main.refreshMap = true;
            }
        }

        // --- Свет ---

        public override void ModifySunLightColor(ref Color tileColor, ref Color backgroundColor)
        {
            if (Watching)
                tileColor = Color.Lerp(InnerLight, SunLight, VoidWanderer.BackdropWarmth);
        }

        private static void HideRain(On_Main.orig_DrawRain orig, Main self)
        {
            if (!Watching && !MostlyCovered)
                orig(self);
        }

        // --- Рисунок ---

        // Видимая часть мира с учётом приближения, px
        private static Rectangle View
        {
            get
            {
                Vector2 size = new Vector2(Main.screenWidth, Main.screenHeight) / Main.GameViewMatrix.Zoom;
                Vector2 corner = Main.screenPosition + (new Vector2(Main.screenWidth, Main.screenHeight) - size) / 2f;
                int x = (int)MathF.Floor(corner.X / 16f) * 16 - 16, y = (int)MathF.Floor(corner.Y / 16f) * 16 - 16;
                return new Rectangle(x, y, (int)MathF.Ceiling(size.X / 16f) * 16 + 48, (int)MathF.Ceiling(size.Y / 16f) * 16 + 48);
            }
        }

        private static Texture2D ArenaMask
        {
            get
            {
                int w = CloakArenaSystem.Data.Width, h = CloakArenaSystem.Data.Height;
                if (_arenaMask == null || _arenaMask.IsDisposed || _arenaMask.Width != w || _arenaMask.Height != h)
                {
                    _arenaMask?.Dispose();
                    var cells = new Color[w * h];
                    for (int x = 0; x < w; x++)
                        for (int y = 0; y < h; y++)
                            cells[y * w + x] = CloakArenaSystem.IsOutside(x, y) ? new Color(255, 0, 0, 255) : new Color(0, 0, 0, 255);
                    _arenaMask = new Texture2D(Main.graphics.GraphicsDevice, w, h);
                    _arenaMask.SetData(cells);
                }
                return _arenaMask;
            }
        }

        // Маска «внутри или снаружи стенок» другому шейдеру, слот 1; name — параметр: xy — угол арены в мире (px), zw — её размер (клетки)
        internal static void BindMask(EffectParameterCollection p, string name)
        {
            PocketSpace.SetMask(ArenaMask);
            Rectangle area = CloakArenaSystem.Area;
            p[name]?.SetValue(new Vector4(area.X * 16f, area.Y * 16f, area.Width, area.Height));
        }

        private static EffectPass BeginArena(SpriteBatch sb, bool veil = false)
        {
            EffectPass pass = PocketSpace.Begin(sb, "ArenaPass");
            Texture2D mask = ArenaMask;
            PocketSpace.SetMask(mask);
            EffectParameterCollection p = PocketSpace.Parameters;
            Vector2 corner = CloakArenaSystem.Area.TopLeft() * 16f - PocketSpace.WorldShift;
            Vector2 neck = CloakArenaSystem.Neck - PocketSpace.WorldShift;
            p["uCells"]?.SetValue(new Vector2(mask.Width, mask.Height));
            p["uArena"]?.SetValue(new Vector4(corner, neck.X, neck.Y));
            p["uSeed"]?.SetValue(3.7f);
            p["uVeil"]?.SetValue(veil ? 1f : 0f);
            StolenSun.Mood star = VoidWanderer.BackdropMood;     // звезда на дальнем плане светит на подкладку, гасит её и тянет на себя
            p["uStar"]?.SetValue(new Vector4(star.At - PocketSpace.WorldShift, star.Reach, star.Swirl));
            p["uStarLight"]?.SetValue(new Vector4(star.Light, star.Shade));
            p["uStarPull"]?.SetValue(star.Pull);
            return pass;
        }

        private static void DrawPart(SpriteBatch sb, EffectPass pass, Rectangle world)
        {
            if (world.Width <= 0 || world.Height <= 0)
                return;
            PocketSpace.SetArea(world);
            pass.Apply();
            PocketSpace.DrawQuad(sb, world);
        }

        // Небо, облака и задники закрывает изнанка мешка — до стен и блоков
        private static void DrawLining(On_Main.orig_DoDraw_WallsAndBlacks orig, Main self)
        {
            if (Watching && PocketSpace.Ready && CloakArenaSystem.Data != null)
            {
                SpriteBatch sb = Main.spriteBatch;
                sb.End();
                DrawPart(sb, BeginArena(sb), View);
                sb.End();
                BeginWorld(sb);
                if (VoidWanderer.DrawBackdrop(sb))      // дальний план: украденное солнце и скиталец с ним
                {
                    // светило больше мешка: что вылезло за стенки, закрывает их бархат
                    sb.End();
                    DrawPart(sb, BeginArena(sb, veil: true), View);
                    sb.End();
                    BeginWorld(sb);
                }
            }
            orig(self);
        }

        private static void BeginWorld(SpriteBatch sb)
            => sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState, DepthStencilState.None,
                Main.Rasterizer, null, Main.Transform);

        public override void PostDrawTiles()
        {
            if (!PocketSpace.Ready)
                return;
            SpriteBatch sb = Main.spriteBatch;
            if (Watching && CloakArenaSystem.Data != null)
                DrawAround(sb);
            if (!Covering)
                return;
            DrawCover(sb, onlyWater: false);
            BeginWorld(sb);
            DrawBoss();
            sb.End();
        }

        // Всё, что снаружи прямоугольника арены, — бархат поверх чужих тайлов и зверей
        private static void DrawAround(SpriteBatch sb)
        {
            Rectangle view = View, area = PocketSpace.WorldRect(CloakArenaSystem.Area);
            if (area.Contains(view))
                return;
            EffectPass pass = BeginArena(sb);
            int top = Math.Max(view.Top, area.Top), bottom = Math.Min(view.Bottom, area.Bottom);
            DrawPart(sb, pass, new Rectangle(view.X, view.Y, view.Width, area.Top - view.Top));
            DrawPart(sb, pass, new Rectangle(view.X, area.Bottom, view.Width, view.Bottom - area.Bottom));
            DrawPart(sb, pass, new Rectangle(view.X, top, area.Left - view.Left, bottom - top));
            DrawPart(sb, pass, new Rectangle(area.Right, top, view.Right - area.Right, bottom - top));
            sb.End();
        }

        // Босс поверх пустоты: сам себя он на это время прячет (NPC.hide), чтобы не рисоваться дважды
        private static void DrawBoss()
        {
            foreach (NPC npc in Main.ActiveNPCs)
            {
                if (npc.ModNPC is VoidWanderer && npc.hide)
                    Main.instance.DrawNPC(npc.whoAmI, false);
            }
        }

        private static float Front(float progress, float key)
            => MathHelper.Clamp((progress * (1f + FrontWidth) - key) / FrontWidth, 0f, 1f);

        // Рисунок воды на пару пикселей заходит и в соседние клетки
        private static bool NearLiquid(int i, int j)
            => WorldGen.InWorld(i, j, 1) && (Main.tile[i, j].LiquidAmount > 0 || Main.tile[i, j - 1].LiquidAmount > 0
                || Main.tile[i, j + 1].LiquidAmount > 0 || Main.tile[i - 1, j].LiquidAmount > 0 || Main.tile[i + 1, j].LiquidAmount > 0);

        // Маска пустоты по клеткам экрана: R — сколько закрыто, B — не рисовать. onlyWater — лишь клетки с
        // жидкостью: вода рисуется позже всего мира и иначе осталась бы лежать поверх пустоты. Остальные
        // клетки в маске есть, иначе шейдер обвёл бы воду каймой. false — рисовать нечего
        private static bool FillCover(Rectangle view, int cols, int rows, bool onlyWater)
        {
            if (_coverCells.Length != cols * rows)
                _coverCells = new Color[cols * rows];

            float reach = 1f;
            ReadOnlySpan<Vector2> corners = [view.TopLeft(), view.TopRight(), view.BottomLeft(), view.BottomRight()];
            foreach (Vector2 corner in corners)
                reach = MathF.Max(reach, Vector2.Distance(corner, _seed) + HemPx * 3f);

            bool any = false;
            for (int y = 0; y < rows; y++)
            {
                for (int x = 0; x < cols; x++)
                {
                    int i = view.X / 16 + x, j = view.Y / 16 + y;
                    Vector2 d = new Vector2(i * 16 + 8, j * 16 + 8) - _seed;
                    float far = d.Length(), angle = MathF.Atan2(d.Y, d.X);
                    float hem = MathF.Sin(angle * 5f + far / 130f) + 0.5f * MathF.Sin(angle * 3f - far / 90f + 1.7f) + 1.5f;
                    float key = (far + hem * HemPx * MathF.Min(1f, far / 200f)) / reach;
                    if (_inward && _opened <= 0f)
                        key = 1f - key;
                    float cover = _opened > 0f ? 1f - Front(_opened, key) : Front(_closed, key);
                    bool draw = !onlyWater || cover > 0f && NearLiquid(i, j);
                    any |= draw && cover > 0f;
                    _coverCells[y * cols + x] = new Color((byte)(cover * 255f), (byte)0, draw ? (byte)0 : (byte)255, (byte)255);
                }
            }
            return any;
        }

        // Батч закрыт до вызова и закрыт после
        private static bool DrawCover(SpriteBatch sb, bool onlyWater)
        {
            Rectangle view = View;
            int cols = view.Width / 16, rows = view.Height / 16;
            if (!FillCover(view, cols, rows, onlyWater))
                return false;

            if (_coverMask == null || _coverMask.IsDisposed || _coverMask.Width != cols || _coverMask.Height != rows)
            {
                _coverMask?.Dispose();
                _coverMask = new Texture2D(Main.graphics.GraphicsDevice, cols, rows);
            }
            EffectPass pass = PocketSpace.Begin(sb, "CoverPass");
            Main.graphics.GraphicsDevice.Textures[1] = null;
            _coverMask.SetData(_coverCells);
            PocketSpace.SetMask(_coverMask);
            EffectParameterCollection p = PocketSpace.Parameters;
            p["uCells"]?.SetValue(new Vector2(cols, rows));
            p["uSeed"]?.SetValue(3.7f);
            PocketSpace.SetPulse(_pulse);
            PocketSpace.SetCalm(_calm);
            DrawPart(sb, pass, view);
            PocketSpace.SetCalm(Vector4.Zero);
            sb.End();
            return true;
        }

        // Вода легла поверх пустоты, босса и игроков: закрываем её клетки и рисуем их заново
        private static void CoverWater(On_Main.orig_DrawInfernoRings orig, Main self)
        {
            if (Covering && PocketSpace.Ready)
            {
                SpriteBatch sb = Main.spriteBatch;
                sb.End();
                if (DrawCover(sb, onlyWater: true))
                {
                    BeginWorld(sb);
                    DrawBoss();
                    sb.End();
                    var players = new List<Player>();
                    foreach (Player player in Main.ActivePlayers)
                    {
                        if (!player.dead && !player.ghost)
                            players.Add(player);
                    }
                    Main.PlayerRenderer.DrawPlayers(Main.Camera, players);
                }
                BeginWorld(sb);
            }
            orig(self);
        }
    }
}
