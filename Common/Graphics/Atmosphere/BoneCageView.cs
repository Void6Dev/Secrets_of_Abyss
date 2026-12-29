using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Systems;
using SoADev.Common.Utils;
using SoADev.Content.Tiles.Shrines;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Намёк на босса следующей версии: в стене за проклятым черепом тёмный проём под решёткой, в нём лежит гора костей.
    // Гора едва заметно дышит. Подошёл игрок — в черепах по одному загораются глаза, отошёл — гаснут.
    // Сломали череп — глаза вспыхивают все разом, и гора уходит в темноту. За решёткой остаётся пусто.
    //
    // Это фон: рисуется сразу поверх стен, под блоками и существами, ни с чем не сталкивается. Место берётся
    // из SkullRoomSystem.Room, поэтому клетка есть и в мирах, созданных раньше неё. По сети состояния нет:
    // стоит череп или нет, каждый клиент видит сам, а глаза следят за его собственным игроком.
    // Спрайты BoneCage_*.png и BoneMass*.png выгружает bone_mass/export2.py, он же печатает Eyes
    public class BoneCageView : ModSystem
    {
        private const string TexturePath = "SoADev/Content/Tiles/Shrines/";
        private const int ArtPx = 2;
        private const int CellPx = 8;                  // кусок спрайта с одним светом

        // Левые верхние углы слоёв от середины верха помоста (px)
        private static readonly Point CageCorner = new(-136, -224);
        private static readonly Point MassCorner = new(-136, -160);
        private const int CageWidth = 272, CageHeight = 272;
        private const int MassHeight = 208;

        // Тики на кадр дыхания: вдох и выдох задерживаются
        private static readonly int[] BreathTicks = [22, 14, 12, 26, 14, 12];

        // Глаза черепов на листе (арт-px, на все кадры дыхания) в том порядке, в каком загораются
        private static readonly Rectangle[] Eyes =
        [
            new(15, 71, 9, 3), new(113, 72, 9, 3), new(33, 39, 7, 3),
            new(97, 55, 9, 3), new(49, 57, 7, 3), new(65, 18, 9, 3),
        ];
        private const int EyeDelay = 26, EyeFade = 14;
        private const int AwakeMax = EyeDelay * 6 + EyeFade;
        private const int BlinkPeriod = 290, BlinkTicks = 7;

        private const float WakeRange = 13f * 16f;     // от черепа, по горизонтали
        private const float SleepRange = 17f * 16f;
        private const float SeenRange = 90f * 16f;     // дальше сцену ухода никто не увидит

        // Уход: вспышка, гора оседает со стуком, темнеет и тает, последними гаснут глаза
        private const int Settle = 34, DarkFrom = 40, DarkTicks = 60, FadeFrom = 90, FadeTicks = 40;
        private const int EyesOut = 118, LeaveEnd = EyesOut + 6 * 9 + EyeFade;

        private static Asset<Texture2D> _back, _front, _mass, _eyes;
        private static readonly Color[,] _light = new Color[CageWidth / CellPx, CageHeight / CellPx];

        private static bool _hasSkull;
        private static bool _near;
        private static int _awake;
        private static int _leave;                     // тик сцены ухода, 0 — её нет

        public override void Load()
        {
            if (!Main.dedServ)
                On_Main.DoDraw_WallsAndBlacks += DrawAfterWalls;
        }

        public override void Unload() => _back = _front = _mass = _eyes = null;

        public override void ClearWorld()
        {
            _hasSkull = _near = false;
            _awake = _leave = 0;
        }

        // Середина верха помоста
        private static Vector2 Origin(Rectangle room)
        {
            Point floor = SkullRoomPass.SkullFloor(room);
            return new Vector2(floor.X * 16 + 8, floor.Y * 16);
        }

        private static bool SkullStands(Rectangle room)
        {
            Point floor = SkullRoomPass.SkullFloor(room);
            Tile tile = Main.tile[floor.X, floor.Y - 1];
            return tile.HasTile && tile.TileType == ModContent.TileType<CursedSkull_tile>();
        }

        #region Состояние

        public override void PostUpdateEverything()
        {
            Rectangle room = SkullRoomSystem.Room;
            if (Main.dedServ || room == Rectangle.Empty)
                return;

            Vector2 origin = Origin(room);
            Player player = Main.LocalPlayer;
            bool stands = SkullStands(room);
            if (_hasSkull && !stands && player.Distance(origin) < SeenRange)
            {
                _leave = 1;
                Play(SoundID.DD2_SkeletonHurt, origin, -0.8f, 0.7f);
            }
            else if (stands)
                _leave = 0;
            _hasSkull = stands;

            if (_leave > 0)
                UpdateLeave(origin);
            else if (_hasSkull)
                UpdateGaze(room, origin, player);
        }

        private static void UpdateGaze(Rectangle room, Vector2 origin, Player player)
        {
            float range = _near ? SleepRange : WakeRange;
            _near = !player.dead && room.Contains(player.Center.ToTileCoordinates())
                && Math.Abs(player.Center.X - origin.X) < range;

            // Каждый новый взгляд — сухой щелчок
            if (_near && _awake < AwakeMax)
            {
                if (_awake % EyeDelay == 0 && _awake / EyeDelay < Eyes.Length)
                    Play(SoundID.NPCHit2, origin, -0.75f + 0.06f * (_awake / EyeDelay), 0.22f);
                _awake++;
            }
            else if (!_near && _awake > 0)
                _awake = Math.Max(0, _awake - 2);
        }

        private static void UpdateLeave(Vector2 origin)
        {
            _leave++;
            if (_leave == Settle)
            {
                Play(SoundID.NPCDeath2, origin, -0.7f, 0.5f);
                for (int i = 0; i < 16; i++)
                {
                    Vector2 at = origin + new Vector2(Main.rand.Next(-90, 91), -Main.rand.Next(20, 80));
                    Dust.NewDustPerfect(at, DustID.Bone, new Vector2(Main.rand.NextFloat(-0.6f, 0.6f), Main.rand.NextFloat(0f, 1.2f)));
                }
            }
            if (_leave < LeaveEnd)
                return;
            _leave = 0;
            _awake = 0;
        }

        private static void Play(SoundStyle sound, Vector2 at, float pitch, float volume)
            => SoundEngine.PlaySound(sound with { Pitch = pitch, PitchVariance = 0.08f, Volume = volume, MaxInstances = 6 }, at);

        private static float Ramp(int age, int from, int length) => MathHelper.Clamp((age - from) / (float)length, 0f, 1f);

        // Яркость глаз одного черепа ступенями: плавное затухание на пиксельном спрайте выглядит чужим
        private static float EyeLight(int skull)
        {
            float light;
            if (_leave > 0)
                light = 1f - Ramp(_leave, EyesOut + skull * 9, EyeFade);
            else
            {
                uint blink = (Main.GameUpdateCount + (uint)(skull * 83)) % BlinkPeriod;
                light = blink < BlinkTicks ? 0f : Ramp(_awake, skull * EyeDelay, EyeFade);
            }
            return MathF.Ceiling(light * 3f) / 3f;
        }

        private static int BreathFrame()
        {
            int cycle = 0;
            foreach (int ticks in BreathTicks)
                cycle += ticks;
            int tick = (int)(Main.GameUpdateCount % (uint)cycle);
            int frame = 0;
            while (tick >= BreathTicks[frame])
                tick -= BreathTicks[frame++];
            return frame;
        }

        #endregion

        #region Отрисовка

        private static void DrawAfterWalls(On_Main.orig_DoDraw_WallsAndBlacks orig, Main self)
        {
            orig(self);
            Rectangle room = SkullRoomSystem.Room;
            if (Main.gameMenu || room == Rectangle.Empty)
                return;

            Vector2 origin = Origin(room);
            var area = new Rectangle((int)origin.X + CageCorner.X, (int)origin.Y + CageCorner.Y, CageWidth, CageHeight);
            if (area.Intersects(new Rectangle((int)Main.screenPosition.X, (int)Main.screenPosition.Y, Main.screenWidth, Main.screenHeight)))
                Draw(Main.spriteBatch, origin);
        }

        // Батч уже открыт ванилью: им же только что нарисованы стены
        private static void Draw(SpriteBatch sb, Vector2 origin)
        {
            _back ??= Load("BoneCage_Back");
            _front ??= Load("BoneCage_Front");
            _mass ??= Load("BoneMass");
            _eyes ??= Load("BoneMass_Eyes");

            GatherLight(origin);
            bool mass = _hasSkull || _leave > 0;
            float bright = 1f - SoAEasing.SmoothStep(Ramp(_leave, DarkFrom, DarkTicks));
            float opacity = 1f - Ramp(_leave, FadeFrom, FadeTicks);
            int frame = BreathFrame();

            DrawLit(sb, _back.Value, origin, CageCorner, 0, CageHeight, 1f, 1f);
            if (mass && opacity > 0f)
                DrawLit(sb, _mass.Value, origin, MassCorner, frame * MassHeight, MassHeight, bright, opacity);
            DrawLit(sb, _front.Value, origin, CageCorner, 0, CageHeight, 1f, 1f);
            if (mass)
                DrawEyes(sb, origin, frame);
        }

        private static Asset<Texture2D> Load(string name) => ModContent.Request<Texture2D>(TexturePath + name, AssetRequestMode.ImmediateLoad);

        // Один свет на все слои: считать его для каждого заново незачем
        private static void GatherLight(Vector2 origin)
        {
            Vector2 first = origin + CageCorner.ToVector2() + new Vector2(CellPx / 2);
            for (int x = 0; x < _light.GetLength(0); x++)
                for (int y = 0; y < _light.GetLength(1); y++)
                    _light[x, y] = new Color(Lighting.GetSubLight(first + new Vector2(x, y) * CellPx));
        }

        private static void DrawLit(SpriteBatch sb, Texture2D texture, Vector2 origin, Point corner, int top, int height, float bright, float opacity)
        {
            Vector2 screen = (origin + corner.ToVector2() - Main.screenPosition).Floor();
            int cellX = (corner.X - CageCorner.X) / CellPx, cellY = (corner.Y - CageCorner.Y) / CellPx;
            for (int x = 0; x < texture.Width; x += CellPx)
            {
                for (int y = 0; y < height; y += CellPx)
                {
                    int tall = Math.Min(CellPx, height - y);
                    Color light = _light[cellX + x / CellPx, cellY + y / CellPx] * bright;
                    light.A = byte.MaxValue;
                    sb.Draw(texture, screen + new Vector2(x, y), new Rectangle(x, top + y, CellPx, tall), light * opacity);
                }
            }
        }

        private static void DrawEyes(SpriteBatch sb, Vector2 origin, int frame)
        {
            Vector2 screen = (origin + MassCorner.ToVector2() - Main.screenPosition).Floor();
            for (int skull = 0; skull < Eyes.Length; skull++)
            {
                float light = EyeLight(skull);
                if (light <= 0f)
                    continue;
                Rectangle eyes = Eyes[skull];
                var source = new Rectangle(eyes.X * ArtPx, eyes.Y * ArtPx + frame * MassHeight, eyes.Width * ArtPx, eyes.Height * ArtPx);
                sb.Draw(_eyes.Value, screen + new Vector2(eyes.X, eyes.Y) * ArtPx, source, Color.White * light);
            }
        }

        #endregion
    }
}
