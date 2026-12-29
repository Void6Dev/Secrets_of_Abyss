using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.Graphics.Shaders;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Content.Projectiles;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // Воздушный купол для игрока: укрытие, над которым проходит большая волна. Сейчас его никто не ставит,
    // оставлен про запас.
    //   PlayerDome dome = PlayerDome.Raise(ground);  // точка на песке: KingCrabTidalWall.GroundBelow
    //   волне отдать ai[0] = ground.X                // LaunchGreatWave(..., domeX) — обойдёт купол и не тронет игрока в нём
    //   dome.Strike();                               // в купол врезалось что-то тяжёлое
    //   dome.Pop();                                  // лопнул и пропал
    // Только картинка и звук: зовётся на каждом клиенте, на сервере Raise вернёт null.
    // Безопасное место внутри волны считает сама волна (KingCrabTidalWall.InDome) по тому же радиусу.
    internal sealed class PlayerDome
    {
        public const float Radius = KingCrabTidalWall.DomeRadius;
        private const int GrowTicks = 40;           // поднимается из песка, а не возникает
        private const int PopTicks = 26;
        private const float FlowSpeed = 2.4f;
        private const float FloodedFlow = 2.2f;     // под волной вода по куполу бежит быстрее
        private const float Swell = 0.2f;           // край почти не дышит: оболочка = край безопасного места
        private const float BeaconWidth = 92f;
        private const float BeaconHeight = 640f;

        private static readonly List<PlayerDome> _active = new();

        public readonly Vector2 Ground;
        private int _age;
        private int _popAge = -1;                   // < 0 — цел
        private int _floodAge = -1;                 // тиков под волной
        private int _struckAge = 999;
        private float _flow;
        private float _beacon;
        private readonly Vector4[] _hits = { -Vector4.UnitW, -Vector4.UnitW, -Vector4.UnitW, -Vector4.UnitW };

        private PlayerDome(Vector2 ground) => Ground = ground;

        public bool Covers(Player player) => _popAge < 0 && Vector2.Distance(player.Center, Ground) <= Radius;

        // Поднимается из песка: столб пузырей, звон, песок разлетается
        public static PlayerDome Raise(Vector2 ground)
        {
            if (Main.dedServ)
                return null;
            SoundEngine.PlaySound(SoundID.Item29 with { Pitch = -0.4f, Volume = 0.8f }, ground);
            SoundEngine.PlaySound(SoundID.Item85 with { Pitch = -0.6f }, ground);
            int sand = King_crab.GroundDustType(ground + new Vector2(0f, 6f));
            for (int i = 0; i < 24; i++)
            {
                Dust d = Dust.NewDustDirect(ground - new Vector2(Radius, 6f), (int)(Radius * 2f), 12, sand);
                d.velocity = new Vector2(Main.rand.NextFloatDirection() * 4f, -Main.rand.NextFloat(3f, 8f));
                d.scale = Main.rand.NextFloat(1.2f, 2f);
            }
            for (int i = 0; i < 30; i++)
            {
                Dust b = Dust.NewDustPerfect(ground + new Vector2(Main.rand.NextFloatDirection() * 60f, -4f), DustID.BreatheBubble,
                    new Vector2(Main.rand.NextFloatDirection() * 1.5f, -Main.rand.NextFloat(2f, 7f)));
                b.noGravity = true;
                b.scale = Main.rand.NextFloat(1f, 1.6f);
            }
            var dome = new PlayerDome(ground);
            _active.Add(dome);
            return dome;
        }

        // Тяжёлый удар сверху: звон, рябь, купол пружинит, по оболочке пробегают пузыри
        public void Strike()
        {
            _struckAge = 0;
            SoundEngine.PlaySound(SoundID.Item29 with { Pitch = -0.5f, Volume = 0.9f }, Ground);
            SpawnOnShell(24, DustID.BreatheBubble, 1f, 3f, true);
        }

        public void Pop()
        {
            if (_popAge >= 0)
                return;
            _popAge = 0;
            SoundEngine.PlaySound(CrabSounds.BubblePop with { Pitch = -0.6f, Volume = 1f }, Ground);
            SpawnOnShell(40, DustID.Water, 2f, 6f, false);
        }

        private void SpawnOnShell(int count, int type, float minSpeed, float maxSpeed, bool floats)
        {
            for (int i = 0; i < count; i++)
            {
                Vector2 dir = Main.rand.NextVector2Unit(MathHelper.Pi, MathHelper.Pi);
                Dust d = Dust.NewDustPerfect(Ground + dir * Radius, type, dir * Main.rand.NextFloat(minSpeed, maxSpeed));
                d.noGravity = floats;
                d.scale = Main.rand.NextFloat(1.1f, 1.6f);
            }
        }

        private void Update()
        {
            _age++;
            _struckAge++;
            if (_popAge >= 0)
                _popAge++;

            Projectile wave = WaveOver();
            _floodAge = wave != null ? _floodAge + 1 : -1;
            _flow += FlowSpeed * (wave != null ? FloodedFlow : 1f) / 60f;
            // Маяк гаснет, когда купол уже под волной: бежать поздно
            _beacon = MathHelper.Clamp(_beacon + (wave != null || _popAge >= 0 ? -0.08f : 0.05f), 0f, 1f);

            // Рябь: волна бьёт в купол со стороны моря и, пока он под водой, снова и снова
            static float Seconds(int ticks) => ticks >= 0 && ticks / 60f < WaterDome.HitSeconds ? ticks / 60f : -1f;
            int sea = wave == null ? 0 : wave.ai[1] >= 0f ? -1 : 1;
            _hits[0] = WaterDome.PointOn(new Vector2(0f, -0.8f), Seconds(_struckAge));
            _hits[1] = WaterDome.PointOn(new Vector2(sea * 0.7f, -0.45f), Seconds(_floodAge));
            _hits[2] = WaterDome.PointOn(new Vector2(sea * 0.3f, -0.8f), _floodAge >= 14 ? Seconds((_floodAge - 14) % 40) : -1f);

            if (wave != null && Covers(Main.LocalPlayer))
                UpdateInsideWave();
        }

        // Волна, что сейчас стоит над этим куполом
        private Projectile WaveOver()
        {
            int type = ModContent.ProjectileType<KingCrabTidalWall>();
            foreach (Projectile p in Main.ActiveProjectiles)
                if (p.type == type && Math.Abs(p.ai[0] - Ground.X) < 1f && KingCrabTidalWall.DomeSubmerged(p))
                    return p;
            return null;
        }

        // Игрок в куполе, а над ним толща волны: мир за стенкой пузыря колышется, гул воды
        private void UpdateInsideWave()
        {
            FinaleScreenFx.Submerge(Ground, Radius);
            if (_floodAge % 20 == 0)
                SoundEngine.PlaySound(CrabSounds.KingWaveRush with { Pitch = -0.4f, Volume = 0.9f }, Main.LocalPlayer.Center);
            if (_floodAge % 3 != 0)
                return;
            // Пузыри частиц лопаются вне настоящей воды — здесь вода нарисованная, поэтому пыль
            Vector2 at = Ground + Main.rand.NextVector2Unit(MathHelper.Pi, MathHelper.Pi) * (Radius + Main.rand.NextFloat(4f, 40f));
            Dust b = Dust.NewDustPerfect(at, DustID.BreatheBubble, new Vector2(Main.rand.NextFloatDirection() * 0.5f, -Main.rand.NextFloat(1f, 2.5f)));
            b.noGravity = true;
            b.scale = Main.rand.NextFloat(1f, 1.5f);
        }

        private float Grow => MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp(_age / (float)GrowTicks, 0f, 1f));

        // После удара приплюснут сверху и раздаётся вширь, затухает в несколько качков
        private float Squash => _struckAge > 45 ? 0f : 0.16f * MathF.Exp(-_struckAge / 9f) * MathF.Cos(_struckAge * 0.7f);

        private void Draw(bool front)
        {
            if (!front && _beacon > 0f)
                DrawBeacon();
            float squash = Squash;
            new WaterDome
            {
                Center = Ground,
                Axes = new Vector2(Radius * (1f + squash * 0.5f), Radius * (1f - squash)),
                Quad = new Vector2(Radius * 2f + 80f),
                Ground = Ground.Y,
                Flow = _flow,
                Grow = Grow,
                Burst = _popAge >= 0 ? (_popAge + 1f) / PopTicks : 0f,
                Swell = Swell,
                Front = front,
                Light = 0.85f, // укрытие читается и ночью
                Break = WaterDome.PointOn(new Vector2(0f, -0.7f)),
                Hits = _hits,
            }.Draw();
        }

        // Маяк над куполом: столб пузырей — его видно с края экрана
        private void DrawBeacon()
        {
            Vector2 size = new(BeaconWidth, BeaconHeight);
            MiscShaderData shader = GameShaders.Misc["SoADev:CrabBeacon"];
            shader.UseOpacity(_beacon * Grow);
            shader.Shader.Parameters["uSizePx"]?.SetValue(size);
            WaterDome.DrawQuad(shader, Ground - new Vector2(size.X / 2f, Radius * Grow + size.Y - 4f), size);
        }

        private sealed class Domes : ModSystem
        {
            public override void Load()
            {
                if (Main.dedServ)
                    return;
                On_Main.DrawNPCs += DrawUnderNpcs;
                On_Main.DrawDust += DrawOverPlayers;
            }

            public override void Unload() => _active.Clear();

            public override void OnWorldUnload() => _active.Clear();

            public override void PostUpdateEverything()
            {
                for (int i = _active.Count - 1; i >= 0; i--)
                {
                    _active[i].Update();
                    if (_active[i]._popAge > PopTicks)
                        _active.RemoveAt(i);
                }
            }

            // Поверх волны (она в слое за NPC), но под королём
            private static void DrawUnderNpcs(On_Main.orig_DrawNPCs orig, Main self, bool behindTiles)
            {
                if (!behindTiles && _active.Count > 0)
                {
                    SoAVfx.BeginPixelImmediate(Main.spriteBatch);
                    DrawAll(front: false);
                    SoAVfx.EndPixelBatch(Main.spriteBatch);
                }
                orig(self, behindTiles);
            }

            // Тонкий слой воды поверх игроков: игрок внутри купола, а не перед ним. Батч здесь закрыт
            private static void DrawOverPlayers(On_Main.orig_DrawDust orig, Main self)
            {
                if (_active.Count > 0)
                {
                    Main.spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp,
                        DepthStencilState.None, Main.Rasterizer, null, SoAVfx.WorldTransform);
                    DrawAll(front: true);
                    Main.spriteBatch.End();
                }
                orig(self);
            }

            private static void DrawAll(bool front)
            {
                foreach (PlayerDome dome in _active)
                    dome.Draw(front);
            }
        }
    }
}
