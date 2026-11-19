using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using ReLogic.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using Terraria.UI;
using Terraria.UI.Chat;
using SoA.Common.Graphics;
using SoA.Common.Graphics.Particles;
using SoA.Content.Tiles.Shrines;

namespace SoA.Content.NPCs.Bosses.KingCrab
{
    // Всё, что призыв показывает и звучит. Клиент: читает общее состояние CrabSummonSystem и рисует
    // по нему, поэтому одна и та же сцена получается у всех без своего расписания и своих пакетов.
    //   • Алтарь: свет разгорается, пузыри, дрожь и нарастающий гул.
    //   • Перенос: волна накрывает экран со стороны моря, за ней чернота, потом берег.
    //   • Жемчужина: приехала с игроками и лежит на песке, король заберёт её сам.
    //   • Подписи и кинематографичные полосы во время выхода короля.
    public class CrabSummonFx : ModSystem
    {
        private const float SceneRange = 2600f;

        // ---------- ВОЛНА ----------
        // Рисует шейдер CrabTransit.fx: здесь только где кромка и хвост
        private const float WipeOverhangShare = 0.22f; // верх волны опережает низ на долю ширины экрана
        private const float WipeMarginPx = 140f;       // рваная кромка уходит за край экрана целиком
        private const float ArriveHoldShare = 0.4f;    // пока волна стоит, у клиента догружается мир
        private const float DeepWaterPx = 1300f;       // глубина за кромкой, где вода уже почти чёрная

        // ---------- ПОЛОСЫ ----------
        private const float LetterboxShare = 0.065f;
        private const float LetterboxEase = 0.08f;

        // ---------- ПОДПИСИ ----------
        private const int CaptionFadeTicks = 18;
        private const float CaptionY = 0.74f;
        private static readonly Color CaptionColor = new(186, 226, 255);

        private const int BeachPearlLifeTicks = 1800;

        private static SummonPhase _seen;
        private static float _wipeTrail;
        private static float _wipeLead;
        private static int _wipeDir = 1;
        private static float _letterbox;
        private static float _letterboxRequest;

        private static string _caption;
        private static int _captionTick;
        private static int _captionLife;
        private static int _countdownShown = -1;

        private static Vector2 _beachPearl;
        private static int _beachPearlAge;
        private static Asset<Texture2D> _pearlTex;
        private static Asset<Effect> _transit;

        private static bool InScene(Vector2 at) => Main.LocalPlayer.active && Main.LocalPlayer.DistanceSQ(at) < SceneRange * SceneRange;

        private static bool Participant => CrabSummonSystem.Carried.Contains(Main.myPlayer);

        private static Vector2 AltarBowl => CrabRoyalAltar_tile.BowlWorld(CrabSummonSystem.Altar);

        private static bool WipeShown => _wipeLead > _wipeTrail;

        public override void ClearWorld()
        {
            _seen = SummonPhase.Idle;
            _wipeTrail = _wipeLead = 0f;
            _letterbox = _letterboxRequest = 0f;
            _caption = null;
            _countdownShown = -1;
            _beachPearl = Vector2.Zero;
        }

        // Король зовёт каждый тик, пока сцена «кино»
        internal static void RequestLetterbox() => _letterboxRequest = 1f;

        internal static bool TryTakeBeachPearl(Vector2 world)
        {
            if (_beachPearl == Vector2.Zero || Vector2.DistanceSquared(_beachPearl, world) > 32f * 32f)
                return false;
            _beachPearl = Vector2.Zero;
            return true;
        }

        public override void PostUpdateEverything()
        {
            if (Main.dedServ || Main.gameMenu)
                return;

            SummonPhase phase = CrabSummonSystem.CurrentPhase;
            if (phase != _seen)
            {
                EnterPhase(phase);
                _seen = phase;
            }

            TickPhase(phase);
            TickWipe(phase);

            _letterbox = MathHelper.Lerp(_letterbox, _letterboxRequest, LetterboxEase);
            _letterboxRequest = 0f;
            if (_captionLife > 0 && ++_captionTick >= _captionLife)
                _captionLife = 0;
            if (_beachPearl != Vector2.Zero && ++_beachPearlAge > BeachPearlLifeTicks)
                _beachPearl = Vector2.Zero;
        }

        #region Фазы

        private static void EnterPhase(SummonPhase phase)
        {
            switch (phase)
            {
                case SummonPhase.Awaken:
                    OnAwaken();
                    break;
                case SummonPhase.Tremor:
                    if (Participant && !CrabSummonSystem.IsShort)
                        ShowCaption(CrabSummonSystem.Transfers ? "AltarTremorCarry" : "AltarTremorLand", 90);
                    Rumble(CrabSummonSystem.Altar.ToWorldCoordinates(), 2f, 18);
                    SoundEngine.PlaySound(CrabSounds.UndergroundGrind with { Volume = 0.7f, Pitch = -0.7f }, AltarBowl);
                    break;
                case SummonPhase.Snatch:
                    CrabAltarClaw.Begin(CrabSummonSystem.Grabbed);
                    break;
                case SummonPhase.Carry:
                    CrabAltarClaw.End();
                    OnCarry();
                    break;
                case SummonPhase.Arrive:
                    OnArrive();
                    break;
                case SummonPhase.AwaitReturn:
                    _countdownShown = -1;
                    break;
                case SummonPhase.ReturnCarry:
                    OnReturnCarry();
                    break;
                case SummonPhase.ReturnArrive:
                    OnArrive(returning: true);
                    break;
                case SummonPhase.Idle:
                    _captionLife = 0;
                    break;
            }
        }

        private static void OnAwaken()
        {
            CrabRoyalAltar_tile.AwakenEffects(CrabSummonSystem.Altar, offerPearl: true); // жемчужина — на каждом призыве
            if (InScene(AltarBowl))
            {
                Rumble(AltarBowl, 1.2f, 16);
                SoundEngine.PlaySound(SoundID.Item29 with { Pitch = -0.8f, Volume = 0.8f }, AltarBowl);
                SoundEngine.PlaySound(CrabSounds.KingInhale with { Pitch = -0.6f, Volume = 0.65f }, AltarBowl);
                if (Participant)
                    ShowCaption("AltarAwakens", CrabSummonSystem.IsShort ? 50 : 100);
            }
        }

        private static void OnCarry()
        {
            _wipeDir = -KingCrabStorm.SeaDirection(Main.LocalPlayer.Center.X); // волна идёт от моря
            if (Participant)
            {
                ShowCaption("AltarCarried", 70);
                SoundEngine.PlaySound(CrabSounds.KingWaveRush with { Volume = 0.9f, Pitch = -0.1f });
                SoundEngine.PlaySound(SoundID.Splash with { Volume = 1f, Pitch = -0.5f });
            }
            CrabRoyalAltar_tile.SweepPearl(CrabSummonSystem.Altar);

            foreach (int who in CrabSummonSystem.Carried)
            {
                Player p = Main.player[who];
                if (!p.active || !InScene(p.Center))
                    continue;
                SpawnWaterBurst(p.Bottom, 26, 9f);
            }
        }

        private static void OnArrive(bool returning = false)
        {
            if (!returning && CrabSummonSystem.Pearl != Vector2.Zero)
            {
                _beachPearl = CrabSummonSystem.Pearl;
                _beachPearlAge = 0;
            }

            if (Participant)
                SoundEngine.PlaySound(SoundID.Splash with { Volume = 0.9f, Pitch = -0.3f });

            foreach (int who in CrabSummonSystem.Carried)
            {
                Player p = Main.player[who];
                if (p.active && InScene(p.Center))
                    SpawnWaterBurst(p.Bottom, 20, 7f);
            }
        }

        private static void OnReturnCarry()
        {
            _wipeDir = KingCrabStorm.SeaDirection(Main.LocalPlayer.Center.X); // на обратном пути — от берега к морю
            if (Participant)
            {
                ShowCaption("TideReturnCarried", 70);
                SoundEngine.PlaySound(CrabSounds.KingWaveRush with { Volume = 0.8f, Pitch = 0.1f });
            }
            foreach (int who in CrabSummonSystem.Carried)
            {
                Player p = Main.player[who];
                if (p.active && InScene(p.Center))
                    SpawnWaterBurst(p.Bottom, 20, 8f);
            }
        }

        private static void TickPhase(SummonPhase phase)
        {
            float t = CrabSummonSystem.PhaseProgress;
            switch (phase)
            {
                case SummonPhase.Awaken:
                    AltarPulse(t, CrabSummonSystem.IsShort ? 1.4f : 1f);
                    break;
                case SummonPhase.Tremor:
                    AltarPulse(1f, 1.6f);
                    TremorTick(t);
                    break;
                case SummonPhase.Snatch:
                    AltarPulse(1f, 1.6f);
                    CrabAltarClaw.Update();
                    break;
                case SummonPhase.Carry:
                case SummonPhase.ReturnCarry:
                    CarrySwirl(t);
                    break;
                case SummonPhase.AwaitReturn:
                    ReturnCountdown();
                    break;
            }
        }

        // Свет и пузыри у чаши: разгораются с прогрессом
        private static void AltarPulse(float t, float rate)
        {
            if (!InScene(AltarBowl))
                return;
            Vector2 bowl = AltarBowl;
            float strength = 0.4f + 0.6f * t;
            SoAParticles.AddLight(bowl, new Color(120, 200, 255), 1.1f + 1.4f * strength, 2);

            int every = Math.Max(1, (int)(5f / rate - 3f * t));
            if (Main.GameUpdateCount % every != 0)
                return;

            Vector2 from = bowl + new Vector2(Main.rand.NextFloatDirection() * 120f, Main.rand.NextFloat(30f, 130f));
            Vector2 velocity = (bowl - from) * Main.rand.NextFloat(0.02f, 0.04f);
            SoAParticles.SpawnBubble(from, velocity, Main.rand.NextFloat(5f, 12f), new Color(170, 225, 255), Main.rand.Next(30, 60));
            if (Main.rand.NextBool(3))
                SoAParticles.SpawnGlint(bowl + Main.rand.NextVector2Circular(14f, 10f), new Color(255, 225, 160), Main.rand.NextFloat(3f, 6f), 12);
        }

        private static void TremorTick(float t)
        {
            Vector2 center = AltarBowl;
            if (!InScene(center))
                return;

            if (Main.GameUpdateCount % 6 == 0)
                Rumble(center, 1.2f + 4.2f * t, 10);

            // С потолка и корпуса сыплется труха; вода вскипает
            if (Main.rand.NextBool(Math.Max(1, 4 - (int)(3f * t))))
            {
                Vector2 at = Main.LocalPlayer.Center + new Vector2(Main.rand.NextFloatDirection() * 420f, -Main.rand.NextFloat(80f, 320f));
                Dust d = Dust.NewDustPerfect(at, DustID.Stone, new Vector2(Main.rand.NextFloatDirection() * 0.6f, Main.rand.NextFloat(1f, 3f)));
                d.scale = Main.rand.NextFloat(0.9f, 1.3f);
                d.noGravity = false;
            }
            if (Main.rand.NextBool(2))
            {
                Vector2 at = center + new Vector2(Main.rand.NextFloatDirection() * 220f, Main.rand.NextFloat(-120f, 60f));
                SoAParticles.SpawnBubble(at, new Vector2(Main.rand.NextFloatDirection() * 0.6f, -Main.rand.NextFloat(1.5f, 3.5f) * (0.6f + t)),
                    Main.rand.NextFloat(4f, 10f), new Color(190, 230, 255), Main.rand.Next(26, 54));
            }
            if (Main.GameUpdateCount % 26 == 0)
                SoundEngine.PlaySound(CrabSounds.GroundHeave with { Pitch = -0.5f, Volume = 0.3f + 0.5f * t }, center);
        }

        // Течение обвивает тех, кого сейчас унесёт
        private static void CarrySwirl(float t)
        {
            foreach (int who in CrabSummonSystem.Carried)
            {
                Player p = Main.player[who];
                if (!p.active || !InScene(p.Center))
                    continue;
                for (int i = 0; i < 3; i++)
                {
                    float angle = Main.GameUpdateCount * 0.25f + i * MathHelper.TwoPi / 3f;
                    Vector2 at = p.Center + angle.ToRotationVector2() * MathHelper.Lerp(52f, 18f, t);
                    SoAParticles.SpawnDroplet(at, -angle.ToRotationVector2() * 3f + new Vector2(0f, -1.5f), new Color(200, 235, 255));
                }
            }
        }

        private static void ReturnCountdown()
        {
            if (!Participant)
                return;
            int seconds = (int)Math.Ceiling(CrabSummonSystem.PhaseTicksLeft / 60f);
            if (seconds == _countdownShown || seconds <= 0)
                return;
            _countdownShown = seconds;
            ShowCaption(Language.GetText("Mods.SoA.Misc.TideReturnCountdown").Format(seconds), 70, literal: true);
        }

        private static void SpawnWaterBurst(Vector2 bottom, int count, float power)
        {
            for (int i = 0; i < count; i++)
            {
                float spread = Main.rand.NextFloatDirection();
                SoAParticles.SpawnDroplet(bottom - new Vector2(0f, 8f),
                    new Vector2(spread * power, -Main.rand.NextFloat(0.5f, 1f) * power), new Color(195, 235, 255), Main.rand.NextFloat(1.5f, 3f));
            }
            for (int i = 0; i < count / 3; i++)
            {
                Dust d = Dust.NewDustPerfect(bottom + new Vector2(Main.rand.NextFloatDirection() * 30f, -4f), DustID.Water,
                    new Vector2(Main.rand.NextFloatDirection() * 3f, -Main.rand.NextFloat(2f, 5f)));
                d.scale = Main.rand.NextFloat(1f, 1.5f);
            }
        }

        private static void Rumble(Vector2 at, float strength, int frames)
            => ScreenShake.Punch(at, Main.rand.NextVector2Unit(), strength, 8f, frames, 2400f, "SoA_CrabSummon");

        #endregion

        #region Волна

        // Лидирующий и хвостовой края волны в долях экрана
        private static void TickWipe(SummonPhase phase)
        {
            float t = CrabSummonSystem.PhaseProgress;
            switch (phase)
            {
                case SummonPhase.Carry:
                case SummonPhase.ReturnCarry:
                    if (Participant)
                    {
                        _wipeTrail = 0f;
                        _wipeLead = SmoothIn(t);
                        return;
                    }
                    break;
                case SummonPhase.Arrive:
                case SummonPhase.ReturnArrive:
                    if (Participant)
                    {
                        _wipeLead = 1f;
                        _wipeTrail = t < ArriveHoldShare ? 0f : SmoothIn((t - ArriveHoldShare) / (1f - ArriveHoldShare));
                        return;
                    }
                    break;
            }
            _wipeTrail = _wipeLead = 0f;
        }

        private static float SmoothIn(float t) => t * t * (3f - 2f * t);

        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            if (WipeShown)
            {
                layers.Add(new LegacyGameInterfaceLayer("SoA: Crab Summon Wipe",
                    () => { DrawWipe(Main.spriteBatch); return true; }, InterfaceScaleType.None));
            }

            // Полосы — под всем интерфейсом: здоровье, карта и хотбар рисуются поверх них
            if (_letterbox > 0.01f)
            {
                int under = layers.FindIndex(layer => layer.Name is "Vanilla: Map / Minimap" or "Vanilla: Resource Bars");
                layers.Insert(under >= 0 ? under : 0, new LegacyGameInterfaceLayer("SoA: Crab Letterbox",
                    () => { DrawLetterbox(Main.spriteBatch); return true; }, InterfaceScaleType.None));
            }

            int index = layers.FindIndex(layer => layer.Name == "Vanilla: Inventory");
            if (index < 0)
                index = 0;
            if (_captionLife > 0)
                layers.Insert(index, new LegacyGameInterfaceLayer("SoA: Crab Caption",
                    () => { DrawCaption(Main.spriteBatch); return true; }, InterfaceScaleType.UI));
        }

        private static void DrawWipe(SpriteBatch sb)
        {
            _transit ??= ModContent.Request<Effect>("SoA/Assets/Effects/CrabTransit", AssetRequestMode.ImmediateLoad);
            Effect effect = _transit.Value;
            int w = Main.screenWidth, h = Main.screenHeight;
            float overhang = w * WipeOverhangShare;

            // Кромка проходит экран от «за краем» до «за краем, включая наклон гребня». Пока волна
            // закрыла всё, за кромкой должна остаться глубина — иначе в кадре мелькнёт отстающий мир
            float leadFrom = -overhang - WipeMarginPx;
            float leadTo = w + DeepWaterPx;
            float lead = MathHelper.Lerp(leadFrom, leadTo, _wipeLead);
            float trail = _wipeTrail <= 0f ? -100000f : MathHelper.Lerp(leadFrom, w + WipeMarginPx, _wipeTrail);

            float pixel = 2f * Main.GameViewMatrix.Zoom.X;
            effect.Parameters["uTime"]?.SetValue(Main.GlobalTimeWrappedHourly);
            effect.Parameters["uScreen"]?.SetValue(new Vector2(w, h));
            effect.Parameters["uPixel"]?.SetValue(pixel);
            effect.Parameters["uLead"]?.SetValue(lead);
            effect.Parameters["uTrail"]?.SetValue(trail);
            effect.Parameters["uDir"]?.SetValue((float)_wipeDir);
            effect.Parameters["uOverhang"]?.SetValue(overhang);

            sb.End();
            sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None,
                RasterizerState.CullNone, effect, Matrix.Identity);
            SoAVfx.BindNoise();
            Texture2D quad = SoAVfx.Quad;
            sb.Draw(quad, new Rectangle(0, 0, w, h), Color.White);
            sb.End();
            Main.graphics.GraphicsDevice.Textures[1] = null;
            // Как GameInterfaceLayer открывает батч для InterfaceScaleType.None
            sb.Begin(SpriteSortMode.Deferred, null, null, null, null, null, Matrix.Identity);
        }

        #endregion

        #region Интерфейс

        private static void DrawLetterbox(SpriteBatch sb)
        {
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            int height = (int)(Main.screenHeight * LetterboxShare * _letterbox);
            if (height <= 0)
                return;
            Color black = Color.Black * 0.92f;
            sb.Draw(pixel, new Rectangle(0, 0, Main.screenWidth, height), new Rectangle(0, 0, 1, 1), black);
            sb.Draw(pixel, new Rectangle(0, Main.screenHeight - height, Main.screenWidth, height), new Rectangle(0, 0, 1, 1), black);
        }

        internal static void ShowCaption(string key, int ticks, bool literal = false)
        {
            if (Main.dedServ)
                return;
            _caption = literal ? key : Language.GetTextValue("Mods.SoA.Misc." + key);
            _captionTick = 0;
            _captionLife = Math.Max(ticks, CaptionFadeTicks * 2);
        }

        private static void DrawCaption(SpriteBatch sb)
        {
            if (string.IsNullOrEmpty(_caption))
                return;
            float fadeIn = MathHelper.Clamp(_captionTick / (float)CaptionFadeTicks, 0f, 1f);
            float fadeOut = MathHelper.Clamp((_captionLife - _captionTick) / (float)CaptionFadeTicks, 0f, 1f);
            float alpha = Math.Min(fadeIn, fadeOut);

            DynamicSpriteFont font = FontAssets.MouseText.Value;
            Vector2 size = font.MeasureString(_caption);
            var at = new Vector2(Main.screenWidth / 2f, Main.screenHeight * CaptionY);
            ChatManager.DrawColorCodedStringWithShadow(sb, font, _caption, at, CaptionColor * alpha, 0f, size / 2f, new Vector2(1.15f));
        }

        #endregion

        #region Жемчужина на песке

        // Батч здесь не начат — как в SandFormationSystem
        public override void PostDrawTiles()
        {
            if (Main.dedServ || Main.gameMenu)
                return;
            CrabAltarClaw.Draw(Main.spriteBatch);
            if (_beachPearl == Vector2.Zero)
                return;

            _pearlTex ??= ModContent.Request<Texture2D>("SoA/Content/NPCs/Bosses/KingCrab/KingCrabPearl", AssetRequestMode.ImmediateLoad);
            SpriteBatch sb = Main.spriteBatch;
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone, null, Main.GameViewMatrix.TransformationMatrix);

            Texture2D tex = _pearlTex.Value;
            Vector2 center = _beachPearl - new Vector2(0f, tex.Height / 2f);
            float shimmer = 0.85f + 0.15f * (float)Math.Sin(Main.GlobalTimeWrappedHourly * 2.5f);
            Texture2D glow = SoAVfx.SoftGlow;
            sb.Draw(glow, center - Main.screenPosition, null, SoAVfx.Additive(new Color(170, 200, 255)) * (0.32f * shimmer), 0f, glow.Size() / 2f,
                64f / glow.Width, SpriteEffects.None, 0f);
            sb.Draw(tex, center - Main.screenPosition, null, Color.Lerp(Lighting.GetColor(center.ToTileCoordinates()), Color.White, 0.5f), 0f,
                tex.Size() / 2f, 1f, SpriteEffects.None, 0f);
            sb.End();

            SoAParticles.AddLight(center, new Color(170, 200, 255), 0.7f, 2);
        }

        #endregion
    }
}
