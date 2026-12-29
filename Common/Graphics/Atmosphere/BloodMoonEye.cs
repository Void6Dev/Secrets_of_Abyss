using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Systems;
using SoADev.Common.Systems.JungleLake;
using SoADev.Common.Utils;
using SoADev.Content.NPCs.Bosses;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Луна-глаз: в ночь BloodTideSystem вместо ванильной луны по её же пути идёт веко. С вечера
    // закрыто, потом по нему проступает щель, после полуночи глаз распахнут. Зрачок следит за
    // своим игроком, а когда рядом встаёт староста — за ним; изредка моргает. Староста убит или
    // ночь кончилась — закрывается, и на место возвращается ванильная луна.
    // В полночь с озера трижды бьёт колокол: звук и значок — с той стороны, где озеро.
    // Спрайты по слоям: ореол, белок, радужка, веки (LidFrames степеней). У век кромка тени
    // полупрозрачная, цвет уже умножен на альфу. Исходники — Docs/art_sources/BloodMoon*.aseprite
    public class BloodMoonEye : ModSystem
    {
        private const int LidFrames = 8;
        private const double PeekFrom = 2700.0;         // первая щель — через 45 игровых минут
        private const float HalfOpen = 0.55f;           // к полуночи
        private const float OpenRate = 0.02f;           // за тик, доля пути до цели
        private const float CloseRate = 0.05f;
        private const float FadeRate = 0.02f;
        private const int BlinkTicks = 14;
        private const int BlinkEvery = 420;
        private const float HangY = 84f;                // ваниль к полуночи уводит луну за верх экрана
        private const float LookX = 12f;                // ход радужки, px
        private const float LookY = 5f;
        private const float LookReach = 700f;           // до цели дальше — смотрит до упора
        private const int Tolls = 3;
        private const int TollEvery = 80;
        private const float PingReach = 300f;

        private static readonly SoundStyle Bell = new("SoADev/Assets/Sounds/Tide/DrownedBell") { Volume = 0.7f, Pitch = -0.25f, MaxInstances = 3 };

        private static Asset<Texture2D> _ball, _iris, _lids, _halo;

        private static float _show;       // 0 — ванильная луна, 1 — наша
        private static float _open;
        private static Vector2 _look;
        private static int _blink, _toBlink;
        private static int _tollTimer;    // 0 — ещё не бил
        private static Vector2 _at;
        private static float _cloud;

        public override void Load()
        {
            if (Main.dedServ)
                return;
            _ball = ModContent.Request<Texture2D>("SoADev/Assets/Textures/Ambience/BloodMoonBall");
            _iris = ModContent.Request<Texture2D>("SoADev/Assets/Textures/Ambience/BloodMoonIris");
            _lids = ModContent.Request<Texture2D>("SoADev/Assets/Textures/Ambience/BloodMoonLids");
            _halo = ModContent.Request<Texture2D>("SoADev/Assets/Textures/Ambience/BloodMoonHalo");
            On_Main.DrawSunAndMoon += DrawInstead;
        }

        public override void Unload() => _ball = _iris = _lids = _halo = null;

        public override void ClearWorld()
        {
            _show = _open = 0f;
            _tollTimer = 0;
        }

        public override void PostUpdateEverything()
        {
            if (Main.dedServ)
                return;
            bool active = BloodTideSystem.Active;
            float goal = !active ? 0f : Main.time >= BloodTideSystem.ElderFrom ? 1f
                : HalfOpen * MathHelper.Clamp((float)((Main.time - PeekFrom) / (BloodTideSystem.ElderFrom - PeekFrom)), 0f, 1f);
            _open = MathHelper.Lerp(_open, goal, active ? OpenRate : CloseRate);
            // Сначала закрывается, потом уступает место ванильной
            _show = MathHelper.Clamp(_show + (active || _open > 0.06f ? FadeRate : -FadeRate), 0f, 1f);
            if (_show <= 0f)
                return;

            Vector2 to = LookTarget() - (Main.screenPosition + _at);
            float reach = Math.Min(to.Length() / LookReach, 1f);
            to = to.SafeNormalize(Vector2.Zero) * reach;
            _look = Vector2.Lerp(_look, new Vector2(to.X * LookX, to.Y * LookY), 0.06f);

            if (_blink > 0)
                _blink--;
            else if (--_toBlink <= 0)
            {
                _blink = BlinkTicks;
                _toBlink = BlinkEvery / 2 + Main.rand.Next(BlinkEvery);
            }
            UpdateTolls(active);
        }

        private static Vector2 LookTarget()
        {
            int elder = NPC.FindFirstNPC(ModContent.NPCType<DrownedElder>());
            return elder >= 0 && Main.npc[elder].Distance(Main.LocalPlayer.Center) < Main.screenWidth
                ? Main.npc[elder].Center : Main.LocalPlayer.Center;
        }

        private static void UpdateTolls(bool active)
        {
            Player player = Main.LocalPlayer;
            if (!active || Main.time < BloodTideSystem.ElderFrom)
            {
                _tollTimer = 0;
                return;
            }
            if (_tollTimer > Tolls * TollEvery)
                return;
            bool toll = _tollTimer++ % TollEvery == 0 && _tollTimer < Tolls * TollEvery;
            if (!toll || !JungleLakeWorldData.Exists || player.Center.Y / 16f > Main.worldSurface)
                return;
            var lake = new Vector2(JungleLakeWorldData.CenterX, JungleLakeWorldData.WaterTopY) * 16f;
            Vector2 to = lake - player.Center;
            Vector2 side = to.SafeNormalize(Vector2.Zero) * Math.Min(to.Length(), PingReach);
            SoundEngine.PlaySound(Bell, player.Center + side);
            if (!JungleLakeWorldData.IsNear((int)(player.Center.X / 16f), (int)(player.Center.Y / 16f)))
                WorldIconPing.ShowBossHead(player.Center + side, ModContent.NPCType<DrownedElder>(), shake: true, new Color(255, 70, 50));
        }

        // Ванильный метод всё равно отрабатывает (в нём же ход луны), но свою луну рисует прозрачной
        private static void DrawInstead(On_Main.orig_DrawSunAndMoon orig, Main self, Main.SceneArea area, Color moonColor, Color sunColor, float mushroom)
        {
            bool ours = !Main.gameMenu && !Main.dayTime && _show > 0f;
            if (ours)
            {
                _at = MoonPosition(area);
                _cloud = Math.Max(0f, 1f - Main.cloudAlpha * 0.8f * Main.atmo);
            }
            orig(self, area, ours ? moonColor * (1f - _show) : moonColor, sunColor, mushroom);
            if (ours)
                Draw(Main.spriteBatch, _show * _cloud);
        }

        // Формула Main.DrawSunAndMoon, но открытый глаз не поднимается выше HangY
        private static Vector2 MoonPosition(Main.SceneArea area)
        {
            const float width = 50f;
            float way = (float)(Main.time / Main.nightLength);
            float dip = (1f - way * 2f) * (1f - way * 2f);
            float y = area.bgTopY + dip * 250f + 180f + Main.moonModY;
            y = MathHelper.Lerp(y, Math.Max(y, HangY), MathHelper.SmoothStep(0f, 1f, Math.Min(_open / HalfOpen, 1f)));
            return new Vector2((int)(way * (area.totalWidth + width * 2f) - width), (int)y) + area.SceneLocalScreenPositionOffset;
        }

        // Насколько глаз сменил луну — в телескопе тоже
        internal static float Share => Main.dayTime ? 0f : _show;

        internal static void DrawInTelescope(SpriteBatch sb, Vector2 at, float scale, float alpha) => Draw(sb, at, scale, alpha);

        private static void Draw(SpriteBatch sb, float alpha) => Draw(sb, _at, 1f, alpha);

        private static void Draw(SpriteBatch sb, Vector2 place, float scale, float alpha)
        {
            if (alpha <= 0f || !_ball.IsLoaded || !_iris.IsLoaded || !_lids.IsLoaded || !_halo.IsLoaded)
                return;
            // Чётные координаты: арт-пиксель — 2 экранных
            Vector2 at = Snap(place);
            Color color = Color.White * alpha;
            float pulse = 0.55f + 0.12f * MathF.Sin(Main.GlobalTimeWrappedHourly * 1.7f) + 0.25f * _open;
            sb.Draw(_halo.Value, at, null, color * pulse, 0f, _halo.Size() / 2f, scale, SpriteEffects.None, 0f);

            float blink = _blink > 0 ? Math.Abs(_blink / (float)BlinkTicks * 2f - 1f) : 1f;
            int lid = (int)MathF.Round(MathHelper.Clamp(_open * 1.04f, 0f, 1f) * blink * (LidFrames - 1));
            Texture2D lids = _lids.Value;
            int size = lids.Height / LidFrames;
            if (lid > 0)
            {
                sb.Draw(_ball.Value, at, null, color, 0f, _ball.Size() / 2f, scale, SpriteEffects.None, 0f);
                sb.Draw(_iris.Value, at + Snap(_look) * scale, null, color, 0f, _iris.Size() / 2f, scale, SpriteEffects.None, 0f);
            }
            sb.Draw(lids, at, new Rectangle(0, size * lid, lids.Width, size), color, 0f, new Vector2(size / 2f), scale, SpriteEffects.None, 0f);
        }

        private static Vector2 Snap(Vector2 v) => new(MathF.Round(v.X / 2f) * 2f, MathF.Round(v.Y / 2f) * 2f);
    }
}
