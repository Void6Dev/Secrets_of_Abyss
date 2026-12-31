using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using SoADev.Common.Config;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Graphics.Screen;
using SoADev.Common.Utils;

namespace SoADev.Common.Players
{
    // Что глубина делает с телом. Под давлением (TidePressurePlayer.Strain) его раздувает: дрожит, идёт кровь,
    // стучит в висках — так же стучит и у того, кто захлёбывается. Потом взрыв: рисунок героя вместе с бронёй рвётся на куски (Areas), они разлетаются, тонут и
    // лежат на дне, вокруг мясо из атласа и облако крови. Причина смерти ходит по сети сама, по ней взрыв
    // узнают все клиенты. Кровь и мясо гаснут вместе с ванильной настройкой
    public class PressureBurstPlayer : ModPlayer
    {
        private const string ReasonKey = "Mods.SoADev.Misc.PressureDeath";

        // ---------- Раздувает ----------
        private const float SwellWidth = 0.42f, SwellHeight = 0.12f;
        private const float SwellTremble = 0.05f;
        private const float BleedFrom = 0.35f;
        private const float MaxShake = 4f;
        private static readonly Vector3 SwellLight = new(0.6f, 0.42f, 0.4f);
        private const int SlowBeat = 34, FastBeat = 13;     // тиков между ударами сердца

        // ---------- Взрыв ----------
        private const int LieTicks = 170, FadeTicks = 70;
        private const float BlastSpeed = 8.5f;
        private const float WaterDrag = 0.9f, WaterSink = 0.05f, AirGravity = 0.3f;
        private const float SpinDrag = 0.965f;
        private const int FleshPieces = 11;
        private const float ShardHalf = 5f;

        private static readonly Color Blood = new(142, 16, 26);
        private static readonly Color DarkBlood = new(82, 8, 22);
        private static readonly Color Foam = new(190, 215, 225);
        private static readonly Color BlastCore = new(255, 214, 200), BlastRim = new(176, 34, 44);

        private static readonly SoundStyle Heart = new("SoADev/Assets/Sounds/Tide/HeartbeatFast") { MaxInstances = 3 };

        // Куда попадает точка рисунка 40×56 (герой смотрит вправо): область и номер куска. Швы рваные нарочно
        private static readonly (Rectangle Area, int Shard)[] Areas =
        [
            (Span(-60, 100, -60, 24), 0), (Span(14, 26, 24, 28), 0),
            (Span(-60, 14, 24, 28), 1), (Span(-60, 16, 28, 34), 1), (Span(-60, 20, 34, 38), 1), (Span(-60, 14, 38, 42), 1),
            (Span(26, 100, 24, 28), 2), (Span(16, 100, 28, 34), 2), (Span(20, 100, 34, 38), 2), (Span(28, 100, 38, 42), 2),
            (Span(14, 28, 38, 42), 3), (Span(12, 26, 42, 46), 3),
            (Span(-60, 12, 42, 46), 4), (Span(-60, 20, 46, 120), 4),
            (Span(26, 100, 42, 46), 5), (Span(20, 100, 46, 120), 5),
        ];

        // Середина куска и место, откуда из него торчит мясо
        private static readonly (Vector2 Center, Vector2 Wound)[] Shape =
        [
            (new(20f, 15f), new(20f, 27f)), (new(12f, 32f), new(18f, 33f)), (new(26f, 32f), new(18f, 34f)),
            (new(20f, 42f), new(20f, 40f)), (new(14f, 50f), new(17f, 44f)), (new(27f, 50f), new(24f, 44f)),
        ];

        private static readonly Vector2 FrameSize = new(40f, 56f);
        private static readonly Vector2 BodyMiddle = new(20f, 33f);

        private struct Shard
        {
            public Vector2 Center;      // мир
            public Vector2 Velocity;
            public float Rotation, Spin;
        }

        private readonly Shard[] _shards = new Shard[Shape.Length];
        private readonly DrawData[] _parts = new DrawData[512];
        private int _age = -1;          // −1 — не разорван
        private int _side = 1;          // куда смотрел
        private int _beat;

        private static Rectangle Span(int left, int right, int top, int bottom) => new(left, top, right - left, bottom - top);

        private float Strain => Player.GetModPlayer<TidePressurePlayer>().Strain;

        public static void Burst(Player player)
        {
            player.statLife = 0;
            player.KillMe(PlayerDeathReason.ByCustomReason(NetworkText.FromKey(ReasonKey, player.name)), player.statLifeMax2, 0);
        }

        private bool IsBurst(PlayerDeathReason reason)
            => reason.CustomReason is { } text && text.ToString() == NetworkText.FromKey(ReasonKey, Player.name).ToString();

        #region Раздувает

        public override void PostUpdate()
        {
            if (Main.dedServ)
                return;
            float strain = Strain;
            if (strain > 0f)
                Swell(strain);
            if (Player.whoAmI == Main.myPlayer)
                Agony(Math.Max(strain, Choke));
        }

        // Захлёбывается: от половины до полной силы, пока утекает жизнь
        private float Choke => Player.GetModPlayer<TidePressurePlayer>().Suffocating ? 1f - 0.5f * Player.statLife / Math.Max(1, Player.statLifeMax2) : 0f;

        private void Swell(float strain)
        {
            Lighting.AddLight(Player.Center, SwellLight * strain);      // в лесу темно, а раздутое тело должно быть видно
            if (Main.rand.NextFloat() < 0.1f + 0.4f * strain)
                SoAParticles.SpawnBubble(Player.Center + Main.rand.NextVector2Circular(12f, 22f), new Vector2(Main.rand.NextFloatDirection(), -Main.rand.NextFloat(0.5f, 1.6f)),
                    Main.rand.NextFloat(3f, 6f), Foam, 70);
            // Кровь носом
            if (strain > BleedFrom && ChildSafety.Disabled && Main.rand.NextFloat() < strain * 0.6f)
                SoAParticles.SpawnCloud(Player.Top + new Vector2(Player.direction * 6f, 14f), Player.velocity * 0.3f + Main.rand.NextVector2Circular(0.7f, 0.7f),
                    Blood, 1, 0.8f, Main.rand.Next(30, 55), 0.95f, -0.004f);
        }

        // Что видит и слышит сам герой
        private void Agony(float strength)
        {
            if (strength <= 0f)
            {
                _beat = 0;
                return;
            }

            BreathVignette.Request(0.25f + 0.6f * strength);
            if (--_beat > 0)
                return;
            _beat = (int)MathHelper.Lerp(SlowBeat, FastBeat, strength);
            SoundEngine.PlaySound(Heart with { Volume = 0.45f + 0.5f * strength, Pitch = -0.2f + 0.4f * strength });
            if (Strain > BleedFrom)
                SoundEngine.PlaySound(SoundID.NPCHit18 with { Volume = 0.25f + 0.4f * strength, Pitch = -0.7f + 0.4f * strength }, Player.Center);
        }

        public override void ModifyScreenPosition()
        {
            float strain = Strain;
            if (Player.whoAmI == Main.myPlayer && strain > 0f && !Player.dead && !Main.gamePaused && SoAClientConfig.Instance.ScreenShake)
                Main.screenPosition += Main.rand.NextVector2Circular(1f, 1f) * MaxShake * strain * strain;
        }

        private void DrawSwollen(ref PlayerDrawSet drawInfo, float strain)
        {
            float tremble = SwellTremble * strain * MathF.Sin(Main.GameUpdateCount * (0.5f + strain));
            Vector2 stretch = new(1f + (SwellWidth + tremble) * strain * strain + tremble, 1f + SwellHeight * strain * strain - tremble);
            Vector2 anchor = drawInfo.Position + Player.Size * 0.5f - Main.screenPosition;
            var flush = new Color(1f, 1f - 0.4f * strain, 1f - 0.42f * strain);
            for (int i = 0; i < drawInfo.DrawDataCache.Count; i++)
            {
                DrawData part = drawInfo.DrawDataCache[i];
                part.position = anchor + (part.position - anchor) * stretch;
                // Повёрнутый на четверть оборота спрайт тянется по своим осям
                bool sideways = Math.Abs(Math.Sin(part.rotation)) > 0.7f;
                part.scale *= sideways ? new Vector2(stretch.Y, stretch.X) : stretch;
                part.color = part.color.MultiplyRGB(flush);
                drawInfo.DrawDataCache[i] = part;
            }
        }

        #endregion

        #region Взрыв

        // Без ванильных криков и брызг: у этой смерти свои
        public override bool PreKill(double damage, int hitDirection, bool pvp, ref bool playSound, ref bool genDust,
            ref PlayerDeathReason damageSource)
        {
            if (IsBurst(damageSource))
                playSound = genDust = false;
            return true;
        }

        public override void Kill(double damage, int hitDirection, bool pvp, PlayerDeathReason damageSource)
        {
            if (!IsBurst(damageSource))
                return;

            _age = 0;
            _side = Player.direction;
            Vector2 drift = Player.velocity * 0.3f;
            Player.velocity = Vector2.Zero;
            HoldTogether();
            if (Main.dedServ)
                return;

            for (int i = 0; i < _shards.Length; i++)
            {
                Vector2 away = (InWorld(Shape[i].Center) - InWorld(BodyMiddle)).SafeNormalize(-Vector2.UnitY);
                _shards[i] = new Shard
                {
                    Center = InWorld(Shape[i].Center),
                    Velocity = drift + away.RotatedByRandom(0.5f) * BlastSpeed * Main.rand.NextFloat(0.7f, 1.25f),
                    Spin = Main.rand.NextFloat(0.12f, 0.3f) * (Main.rand.NextBool() ? 1f : -1f)
                };
            }
            BlastFx();
        }

        private void BlastFx()
        {
            Vector2 center = Player.Center;
            SoundEngine.PlaySound(SoundID.NPCDeath1 with { Pitch = -0.35f, Volume = 1f }, center);
            SoundEngine.PlaySound(SoundID.NPCDeath13 with { Pitch = -0.5f, Volume = 0.9f }, center);
            SoundEngine.PlaySound(SoundID.Item14 with { Pitch = -0.55f, Volume = 0.6f }, center);
            if (Player.whoAmI == Main.myPlayer)
                ScreenShake.Punch(center, Main.rand.NextVector2Unit(), 13f, 9f, 24);

            bool gory = ChildSafety.Disabled;
            SoAImpactFx.Shock(center, 210f, gory ? BlastCore : Foam, gory ? BlastRim : Foam, 16);
            // В тёмном лесу иначе ничего не видно: вспышка и долгое слабое зарево
            SoAParticles.AddLight(center, gory ? new Color(255, 150, 140) : Foam, 1.1f, 36);
            SoAParticles.AddLight(center, gory ? new Color(255, 170, 160) : Foam, 0.75f, LieTicks + FadeTicks);
            for (int i = 0; i < 34; i++)
                SoAParticles.SpawnBubble(center + Main.rand.NextVector2Circular(14f, 22f), Main.rand.NextVector2Circular(7f, 7f), Main.rand.NextFloat(3f, 9f), Foam, Main.rand.Next(60, 130));
            if (!gory)
                return;

            for (int i = 0; i < 16; i++)
                SoAParticles.SpawnCloud(center + Main.rand.NextVector2Circular(12f, 20f), Main.rand.NextVector2Circular(5.5f, 5.5f), i % 3 == 0 ? DarkBlood : Blood,
                    2, Main.rand.NextFloat(0.45f, 0.7f), Main.rand.Next(70, 150), 0.9f, -0.002f);
            for (int i = 0; i < 30; i++)
                SoAParticles.SpawnBloodDrop(center + Main.rand.NextVector2Circular(8f, 16f), Main.rand.NextVector2Unit() * Main.rand.NextFloat(4f, 12f),
                    i % 4 == 0 ? DarkBlood : Blood, Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(26, 60), 0.03f, 0.92f);
            string[] flesh = GoreAtlases.Flesh;
            for (int i = 0; i < FleshPieces; i++)
            {
                string name = GoreAtlases.FleshAtlas + flesh[i % flesh.Length] + (Main.rand.NextBool() ? "L" : "");
                Vector2 velocity = Main.rand.NextVector2Unit() * Main.rand.NextFloat(4f, 9f);
                Gore.NewGore(Player.GetSource_Death(), center + Main.rand.NextVector2Circular(8f, 16f), velocity, Mod.Find<ModGore>(name).Type);
            }
        }

        // Ванильные куски тела держим на месте: летят свои
        public override void UpdateDead()
        {
            if (_age < 0)
                return;

            _age++;
            HoldTogether();
            Player.immuneAlpha = (int)(255f * Math.Clamp((_age - LieTicks) / (float)FadeTicks, 0f, 1f));
            if (Main.dedServ)
                return;

            for (int i = 0; i < _shards.Length; i++)
                Move(ref _shards[i]);
        }

        private void Move(ref Shard shard)
        {
            Vector2 corner = shard.Center - new Vector2(ShardHalf);
            const int size = (int)ShardHalf * 2;
            bool wet = Collision.WetCollision(corner, size, size);
            if (wet)
            {
                shard.Velocity *= WaterDrag;
                shard.Velocity.Y += WaterSink;
                shard.Spin *= SpinDrag;
            }
            else
                shard.Velocity.Y += AirGravity;

            Vector2 free = Collision.TileCollision(corner, shard.Velocity, size, size, true, true);
            if (free != shard.Velocity)
            {
                shard.Spin *= 0.5f;
                shard.Velocity = new Vector2(free.X == shard.Velocity.X ? free.X * 0.8f : -free.X * 0.3f, free.Y);
            }
            shard.Center += free;
            shard.Rotation += shard.Spin;
            // Пока летит, тянет за собой кровь
            if (ChildSafety.Disabled && wet && shard.Velocity.LengthSquared() > 1.5f && Main.rand.NextBool(3))
                SoAParticles.SpawnCloud(shard.Center, shard.Velocity * 0.2f, Main.rand.NextBool() ? Blood : DarkBlood, 1, 0.7f, Main.rand.Next(40, 80), 0.94f, -0.002f);
        }

        private void HoldTogether()
        {
            Player.headPosition = Player.bodyPosition = Player.legPosition = Vector2.Zero;
            Player.headVelocity = Player.bodyVelocity = Player.legVelocity = Vector2.Zero;
            Player.headRotation = Player.bodyRotation = Player.legRotation = 0f;
            Player.fullRotation = 0f;
        }

        public override void OnRespawn() => _age = -1;

        #endregion

        #region Отрисовка

        // Левый верх рисунка героя в мире
        private Vector2 FrameCorner => Player.Bottom + new Vector2(-FrameSize.X * 0.5f, 4f - FrameSize.Y);

        private float Mirror(float x) => _side > 0 ? x : FrameSize.X - x;

        private Vector2 InWorld(Vector2 inFrame) => FrameCorner + new Vector2(Mirror(inFrame.X), inFrame.Y);

        public override void TransformDrawData(ref PlayerDrawSet drawInfo)
        {
            if (drawInfo.headOnlyRender || Main.gameMenu)
                return;
            if (_age >= 0 && Player.dead)
                DrawTorn(ref drawInfo);
            else if (!Player.dead && Strain > 0f)
                DrawSwollen(ref drawInfo, Strain);
        }

        private void DrawTorn(ref PlayerDrawSet drawInfo)
        {
            int count = Math.Min(drawInfo.DrawDataCache.Count, _parts.Length);
            drawInfo.DrawDataCache.CopyTo(0, _parts, 0, count);
            drawInfo.DrawDataCache.Clear();
            Vector2 corner = FrameCorner - Main.screenPosition;

            for (int shard = 0; shard < _shards.Length; shard++)
            {
                if (ChildSafety.Disabled)
                    AddWound(ref drawInfo, shard);
                for (int i = 0; i < count; i++)
                {
                    foreach ((Rectangle area, int owner) in Areas)
                    {
                        if (owner == shard && Tear(_parts[i], area, corner, shard, out DrawData piece))
                            drawInfo.DrawDataCache.Add(piece);
                    }
                }
            }
        }

        // Мясо, что торчит из шва: ложится под кусок
        private void AddWound(ref PlayerDrawSet drawInfo, int index)
        {
            Shard shard = _shards[index];
            Vector2 wound = (InWorld(Shape[index].Wound) - InWorld(Shape[index].Center)).RotatedBy(shard.Rotation);
            Texture2D texture = TextureAssets.Gore[Mod.Find<ModGore>(GoreAtlases.FleshAtlas + GoreAtlases.Flesh[index % 3]).Type].Value;
            Color light = Lighting.GetColor(shard.Center.ToTileCoordinates()) * (1f - Player.immuneAlpha / 255f);
            drawInfo.DrawDataCache.Add(new DrawData(texture, shard.Center + wound - Main.screenPosition, null, light, shard.Rotation + index, texture.Size() * 0.5f, 1f, SpriteEffects.None));
        }

        // Часть спрайта, что попала в область куска. Повёрнутый спрайт не режем: он целиком уходит куску,
        // в чью область попала его точка
        private bool Tear(DrawData part, Rectangle area, Vector2 corner, int index, out DrawData piece)
        {
            piece = part;
            if (part.texture == null)
                return false;
            Shard shard = _shards[index];
            Vector2 home = InWorld(Shape[index].Center) - Main.screenPosition;
            Vector2 now = shard.Center - Main.screenPosition;
            if (_side < 0)
                area.X = (int)FrameSize.X - area.Right;

            if (Math.Abs(part.rotation) > 0.01f || part.scale != Vector2.One || part.useDestinationRectangle)
            {
                Vector2 at = part.position - corner;
                if (!area.Contains((int)at.X, (int)at.Y))
                    return false;
                piece.position = now + (part.position - home).RotatedBy(shard.Rotation);
                piece.rotation += shard.Rotation;
                return true;
            }

            Rectangle source = part.sourceRect ?? part.texture.Bounds;
            Vector2 at0 = part.position - part.origin - corner;
            var whole = new Rectangle((int)MathF.Round(at0.X), (int)MathF.Round(at0.Y), source.Width, source.Height);
            Rectangle cut = Rectangle.Intersect(whole, area);
            if (cut.Width <= 0 || cut.Height <= 0)
                return false;

            int left = part.effect.HasFlag(SpriteEffects.FlipHorizontally) ? whole.Right - cut.Right : cut.X - whole.X;
            int top = part.effect.HasFlag(SpriteEffects.FlipVertically) ? whole.Bottom - cut.Bottom : cut.Y - whole.Y;
            piece.sourceRect = new Rectangle(source.X + left, source.Y + top, cut.Width, cut.Height);
            piece.origin = cut.Size() * 0.5f;
            piece.position = now + (corner + cut.Center() - home).RotatedBy(shard.Rotation);
            piece.rotation = shard.Rotation;
            return true;
        }

        #endregion
    }
}
