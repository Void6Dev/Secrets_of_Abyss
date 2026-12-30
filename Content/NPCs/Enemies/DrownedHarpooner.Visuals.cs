using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Animation;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Utils;
using SoADev.Content.Buffs;
using SoADev.Content.Projectiles.Harpooner;

namespace SoADev.Content.NPCs.Enemies
{
    // Показ утонувшего гарпунщика. Всё здесь — косметика клиента, на бой не влияет.
    //   • Иллюминатор светится сам: маска — зелёные пиксели стекла прямо из листа (RuntimeGlowMask),
    //     перерисованный лист сам даёт новую маску. Свет «дышит», к прицелу разгорается, на замере
    //     вспыхивает, оглушённым мигает, как лампа с отходящим контактом. Светит и на мир вокруг.
    //   • Обрезанный воздушный шланг на клапане шлема — верлет (Animation.VerletChain): болтается на ходу, в воде всплывает,
    //     из обрубка под водой выходят пузыри (он всё ещё «дышит»), на суше с него капает.
    //   • Тяжёлые сапоги: на каждом шаге пыль того блока, на котором стоит; под водой — муть и пузырь.
    //     Приземление — удар, отдача выстрела — сапоги скребут.
    //   • Из мокрого костюма течёт из шва шлема, с баллона и сапог: сразу после выхода из воды ручьями.
    //   • Гарпун въезжает в ружьё со щелчком, когда возвращается; послеобразы на верёвке и в выпаде.
    //   • Смерть: куски, вырезанные из кадра 0 (Assets/Gores), разлетаются с того места, где были на
    //     теле; шлем катится, свет в нём гаснет (DrownedHarpoonerGores.cs), из костюма вытекает вода.
    // Точки тела — мировые px от левого верхнего угла кадра 0, лицом вправо (сняты с кадра 0 из Aseprite)
    internal partial class DrownedHarpooner
    {
        private const int AfterimageCount = 6;

        private static readonly Vector2 PortholeCenter = new(39f, 13f);
        private static readonly Vector2 HoseValve = new(15f, 14f);
        private static readonly Vector2 NeckSeam = new(30f, 24f);
        private static readonly Vector2 TankBottom = new(13f, 41f);
        private const float FootForward = 8f;   // носок шагнувшей ноги от середины, px

        // Свет иллюминатора на мир и вспышка поверх стекла
        internal static readonly Vector3 PortholeLight = new(0.10f, 0.27f, 0.20f);
        private static readonly Color PortholeFlash = new(200, 255, 220);
        private static readonly Color PortholeHalo = new(90, 220, 160);

        // Шланг: резина в рубчик, на обрубке латунная муфта — цвета из палитры костюма
        private const int HosePoints = 9;
        private const float HoseLink = 4f;
        private static readonly Color HoseOutline = new(24, 20, 20);
        private static readonly Color HoseRubber = new(68, 82, 78);
        private static readonly Color HoseRib = new(46, 54, 56);
        private static readonly Color HoseFerrule = new(176, 130, 72);
        private static readonly Color HoseFerruleShade = new(130, 92, 54);

        private const int RearmTicks = 7;
        private const float RearmSlide = 14f;    // гарпун начинает въезжать с такого выноса за дуло, px
        private const int FlashTicks = 10;

        // Куски при смерти: имя гора, x, y, w, h — мировые px от левого верхнего угла кадра 0 (где кусок лежал на теле)
        private static readonly (string Name, int X, int Y, int W, int H, bool Upper)[] Pieces =
        [
            ("Helmet", 12, 0, 34, 24, true),
            ("Tank", 6, 16, 14, 26, true),
            ("Torso", 20, 24, 20, 18, true),
            ("LegBack", 16, 42, 14, 22, false),
            ("LegFront", 30, 42, 12, 22, false),
        ];

        private VerletChain _hose;
        private bool _hoseReady;
        private bool _shownSpear = true;
        private int _rearmTicks;
        private int _flash;
        private int _exhale;
        private int _breathTimer = 60;
        private int _dryTicks = 1000;
        private bool _wasWet;
        private bool _wasGrounded = true;
        private float _fallSpeed;
        private Vector2 _tremble;   // дрожь замера: новая на тик, а не на кадр рисования

        private static readonly List<Point> Cells = new();

        // Стекло иллюминатора — зелёные пиксели: зелень заметно выше красного и синего
        internal static bool IsPortholeGlass(Color c) => c.G - c.R >= 30 && c.G > c.B && c.G >= 110;

        // Гарпун лежит на ружье: не во время выстрела/верёвки и пока возвращающийся гарпун ещё в полёте
        private bool SpearOnGun => Armed && FindHarpoon() == null;

        // ---------- каждый тик (клиент) ----------

        private void UpdateVisuals()
        {
            if (_flash > 0)
                _flash--;
            if (_exhale > 0)
                _exhale--;
            if (_rearmTicks > 0)
                _rearmTicks--;

            bool spear = SpearOnGun;
            if (spear && !_shownSpear)
            {
                // Гарпун вернулся в ружьё: въезжает в ствол и щёлкает
                _rearmTicks = RearmTicks;
                SoundEngine.PlaySound(SoundID.Unlock with { Pitch = 0.35f, Volume = 0.4f }, MuzzleWorld());
            }
            _shownSpear = spear;

            UpdateHose(inWater: NPC.wet);
            Lighting.AddLight(BodyPoint(PortholeCenter), PortholeLight * MathHelper.Clamp(PortholeGlow(), 0f, 1.8f));
            UpdateWetness();
            UpdateLanding();

            // Тянет: каблуки упираются и скребут грунт на каждом перехвате
            if (State == HState.Haul && Timer % 12 == 1)
                TileDust(NPC.Bottom + new Vector2(NPC.direction * FootForward, 0f), 2, 5f, 0.8f);
        }

        // Яркость иллюминатора: 1 — ровный свет, больше 1 — вспышка поверх (белеет и даёт ореол)
        private float PortholeGlow()
        {
            float time = Main.GlobalTimeWrappedHourly;
            float idle = 0.78f + 0.08f * (float)Math.Sin(time * 1.6f + NPC.whoAmI * 1.3f);
            int lockAt = WindupTicks - LockTicks;
            float glow = State switch
            {
                HState.Windup when Timer >= lockAt => 1.35f,
                HState.Windup => MathHelper.Lerp(idle, 1f, Timer / lockAt),
                HState.Throw => MathHelper.Lerp(1.35f, idle, Timer / ThrowPoseTicks),
                HState.Haul => 0.95f,
                HState.Reel => 1f,
                HState.Dazed => LooseContact(),
                _ => idle
            };
            // Выдох под водой — свет чуть вздрагивает вместе с пузырями
            glow += _exhale > 0 ? 0.12f * (float)Math.Sin(_exhale / 20f * MathHelper.Pi) : 0f;
            return glow + _flash * 0.06f;
        }

        // Оглушён — свет мигает, как лампа с отходящим контактом. Без Main.rand: одинаково у всех
        private float LooseContact()
        {
            int step = (int)Timer / 3;
            int hash = (step * 7919 + NPC.whoAmI * 104729) & 1023;
            return hash % 7 > 2 ? 0.55f : 0.06f;
        }

        // Шланг выходит из клапана назад-вверх и под своим весом загибается вниз, за баллон.
        // В воде резина с остатком воздуха всплывает: загиб уходит вверх, и шланг колышется
        private void UpdateHose(Vector2? bottom = null, bool inWater = false)
        {
            _hose ??= new VerletChain(HosePoints, HoseLink);
            Vector2 anchor = BodyPoint(HoseValve, -1, bottom);
            Vector2 outDir = new Vector2(-NPC.direction, inWater ? -0.45f : -0.15f).SafeNormalize(Vector2.UnitY).RotatedBy(BodyTilt);
            if (!_hoseReady || Vector2.DistanceSquared(_hose[0], anchor) > 80f * 80f)
            {
                _hose.Reset(anchor, outDir);
                _hoseReady = true;
            }

            float sway = (float)Math.Sin(Main.GlobalTimeWrappedHourly * 1.3f + NPC.whoAmI) * 0.06f;
            if (inWater)
                _hose.Step(anchor, outDir, NPC.direction * 0.12f + sway, 0.18f, new Vector2(sway * 0.5f, -0.05f), 0.86f);
            else
                _hose.Step(anchor, outDir, -NPC.direction * 0.22f, 0.08f, new Vector2(0f, 0.35f), 0.9f);
        }

        private Vector2 HoseEnd => _hoseReady ? _hose[_hose.Count - 1] : BodyPoint(HoseValve);

        private void UpdateWetness()
        {
            bool wet = NPC.wet;
            if (wet)
            {
                _dryTicks = 0;
                Breathe();
            }
            else
            {
                if (_wasWet)
                    DrainBurst();
                _dryTicks++;
                Drip();
            }
            _wasWet = wet;
        }

        // Под водой он «дышит» обрубком шланга: раз в пару секунд пузыри, в бою чаще
        private void Breathe()
        {
            if (--_breathTimer > 0)
                return;
            bool strained = State is HState.Windup or HState.Haul or HState.Reel or HState.Strike;
            _breathTimer = Main.rand.Next(90, 160) / (strained ? 2 : 1);
            _exhale = 20;

            Vector2 end = HoseEnd;
            int count = Main.rand.Next(3, 6);
            for (int i = 0; i < count; i++)
            {
                Dust bubble = Dust.NewDustPerfect(end + Main.rand.NextVector2Circular(2f, 2f), DustID.BreatheBubble,
                    new Vector2(Main.rand.NextFloat(-0.3f, 0.3f), -Main.rand.NextFloat(0.6f, 1.6f)));
                bubble.scale = Main.rand.NextFloat(0.6f, 1.05f);
            }
            // И мелкие — из-под шлема
            if (Main.rand.NextBool(2))
            {
                Dust seam = Dust.NewDustPerfect(BodyPoint(NeckSeam), DustID.BreatheBubble, new Vector2(0f, -0.8f));
                seam.scale = 0.55f;
            }
        }

        // Только что вышел из воды: костюм сливает воду ручьями
        private void DrainBurst()
        {
            for (int i = 0; i < 10; i++)
                WaterDrop(DripPoint(i % 4), new Vector2(Main.rand.NextFloat(-1.2f, 1.2f), Main.rand.NextFloat(-1f, 0.5f)), 1.1f);
        }

        // С утопленника всё время течёт: сразу после воды часто, потом реже, но не перестаёт
        private void Drip()
        {
            int chance = _dryTicks < 90 ? 2 : _dryTicks < 400 ? 7 : 14;
            if (!Main.rand.NextBool(chance))
                return;
            WaterDrop(DripPoint(Main.rand.Next(5)), new Vector2(NPC.velocity.X * 0.3f, Main.rand.NextFloat(0.2f, 0.9f)),
                Main.rand.NextFloat(0.7f, 1f));
        }

        private Vector2 DripPoint(int which) => which switch
        {
            0 => BodyPoint(NeckSeam + new Vector2(Main.rand.NextFloat(-6f, 6f), 0f)),
            1 => BodyPoint(TankBottom),
            2 => HoseEnd,
            3 => SpearOnGun ? GunPoint(SpearTip) : MuzzleWorld(),
            _ => NPC.Bottom + new Vector2(Main.rand.NextFloat(-10f, 10f), -4f)
        };

        private static void WaterDrop(Vector2 at, Vector2 velocity, float scale)
        {
            Dust drop = Dust.NewDustPerfect(at, DustID.Water, velocity);
            drop.scale = scale;
        }

        // Тяжёлое приземление: грунт из-под сапог, глухой удар
        private void UpdateLanding()
        {
            bool grounded = Grounded;
            if (!grounded)
                _fallSpeed = Math.Max(_fallSpeed, NPC.velocity.Y);
            else
            {
                if (!_wasGrounded && _fallSpeed > 3.5f)
                {
                    float force = MathHelper.Clamp((_fallSpeed - 3.5f) / 6f, 0f, 1f);
                    TileDust(NPC.Bottom + new Vector2(-8f, 0f), 3 + (int)(force * 4), 6f, 1.2f + force);
                    TileDust(NPC.Bottom + new Vector2(8f, 0f), 3 + (int)(force * 4), 6f, 1.2f + force);
                    SoundEngine.PlaySound(SoundID.Dig with { Pitch = -0.7f, Volume = 0.35f + force * 0.3f }, NPC.Bottom);
                    if (NPC.wet)
                        BootBubbles(3);
                }
                _fallSpeed = 0f;
            }
            _wasGrounded = grounded;
        }

        // Кадры шагов с опорой на выставленную ногу: 1 и 3
        private void OnFrameChanged(int frame)
        {
            if (frame is not (FrameWalkFirst or FrameWalkFirst + 2) || !Grounded)
                return;
            Vector2 foot = NPC.Bottom + new Vector2(NPC.direction * FootForward, 0f);
            TileDust(foot, NPC.wet ? 2 : 1, 5f, 0.7f);
            if (NPC.wet && Main.rand.NextBool(3))
                BootBubbles(1);
        }

        private void BootBubbles(int count)
        {
            for (int i = 0; i < count; i++)
            {
                Dust bubble = Dust.NewDustPerfect(NPC.Bottom + new Vector2(Main.rand.NextFloat(-10f, 10f), -2f),
                    DustID.BreatheBubble, new Vector2(Main.rand.NextFloat(-0.3f, 0.3f), -Main.rand.NextFloat(0.4f, 1f)));
                bubble.scale = Main.rand.NextFloat(0.5f, 0.8f);
            }
        }

        // Пыль того блока, на котором стоит точка: ваниль сама выбирает её по тайлу (камень, песок, дерево)
        private static void TileDust(Vector2 at, int count, float spread, float up)
        {
            Point tile = (at + new Vector2(0f, 4f)).ToTileCoordinates();
            if (!WorldGen.InWorld(tile.X, tile.Y, 2))
                return;
            Tile t = Main.tile[tile.X, tile.Y];
            if (!t.HasTile || !(Main.tileSolid[t.TileType] || Main.tileSolidTop[t.TileType]))
                return;
            for (int i = 0; i < count; i++)
            {
                int index = WorldGen.KillTile_MakeTileDust(tile.X, tile.Y, t);
                if (index < 0 || index >= Main.maxDust)
                    continue;
                Dust d = Main.dust[index];
                d.position = at + new Vector2(Main.rand.NextFloat(-spread, spread) - 4f, -4f);
                d.velocity = new Vector2(Main.rand.NextFloat(-1f, 1f), -Main.rand.NextFloat(0.2f, up));
                d.scale *= 0.8f;
            }
        }

        // ---------- события боя ----------

        // Прицел замер: блик на наконечнике, иллюминатор вспыхивает
        private void LockEffects()
        {
            Vector2 tip = GunPoint(SpearTip, FrameWindup);
            SoAParticles.SpawnGlint(tip, new Color(235, 248, 255), 14f, 14);
            for (int i = 0; i < 3; i++)
            {
                Dust glint = Dust.NewDustPerfect(tip, DustID.SilverCoin, Main.rand.NextVector2Circular(1.2f, 1.2f));
                glint.noGravity = true;
                glint.scale = 0.7f;
            }
            SoundEngine.PlaySound(SoundID.Tink with { Pitch = 0.6f, Volume = 0.45f }, tip);
            _flash = FlashTicks;
        }

        // Выстрел сжатым воздухом. Под водой — конус пузырей и бульк; на суше — хлопок пара и вода,
        // что стояла в стволе. Сапоги скребут от отдачи
        private void FireEffects()
        {
            Vector2 muzzle = GunPoint(Muzzle, FrameThrow);
            Vector2 dir = Param.ToRotationVector2();
            Vector2 side = dir.RotatedBy(MathHelper.PiOver2);
            SoundEngine.PlaySound(SoundID.Item10 with { Pitch = -0.5f }, muzzle);
            SoundEngine.PlaySound(SoundID.Item5 with { Pitch = -0.6f, Volume = 0.7f }, muzzle);

            if (SoACombat.IsUnderLiquidSurface(muzzle))
            {
                SoundEngine.PlaySound(SoundID.Item85 with { Pitch = -0.4f, Volume = 0.5f }, muzzle);
                for (int i = 0; i < 12; i++)
                {
                    Vector2 velocity = dir * Main.rand.NextFloat(1f, 4.5f) + side * Main.rand.NextFloat(-1.5f, 1.5f);
                    Dust bubble = Dust.NewDustPerfect(muzzle, DustID.BreatheBubble, velocity);
                    bubble.scale = Main.rand.NextFloat(0.6f, 1.2f);
                }
            }
            else
            {
                for (int i = 0; i < 6; i++)
                {
                    Dust smoke = Dust.NewDustPerfect(muzzle, DustID.Smoke,
                        dir.RotatedByRandom(0.5f) * Main.rand.NextFloat(0.5f, 2.5f), 120, default, Main.rand.NextFloat(0.7f, 1.1f));
                    smoke.noGravity = true;
                }
                for (int i = 0; i < 7; i++)
                    WaterDrop(muzzle, dir.RotatedByRandom(0.35f) * Main.rand.NextFloat(2f, 6f), Main.rand.NextFloat(0.8f, 1.2f));
            }

            _flash = Math.Max(_flash, 4);
            TileDust(NPC.Bottom + new Vector2(-NPC.direction * 6f, 0f), 3, 8f, 1f);
        }

        public override void HitEffect(NPC.HitInfo hit)
        {
            if (Main.netMode == NetmodeID.Server)
                return;
            if (NPC.life <= 0)
            {
                DeathEffects(hit);
                return;
            }

            // Пробили костюм: на суше брызжет вода, под водой выходит воздух. Свет в шлеме вздрагивает
            _flash = Math.Max(_flash, 5);
            Vector2 at = NPC.Center + new Vector2(-hit.HitDirection * NPC.width * 0.3f, Main.rand.NextFloat(-14f, 10f));
            for (int i = 0; i < 4; i++)
            {
                if (NPC.wet)
                {
                    Dust bubble = Dust.NewDustPerfect(at, DustID.BreatheBubble,
                        new Vector2(hit.HitDirection * Main.rand.NextFloat(0.5f, 1.5f), -Main.rand.NextFloat(0.5f, 1.5f)));
                    bubble.scale = Main.rand.NextFloat(0.6f, 1f);
                }
                else
                {
                    WaterDrop(at, new Vector2(hit.HitDirection * Main.rand.NextFloat(1f, 3f), -Main.rand.NextFloat(1f, 3f)), 1f);
                }
            }
        }

        // Костюм разваливается: куски с тех мест, где были на теле, ружьё и гарпун отдельно.
        // Вода выливается из горловины; под водой — последний выдох столбом пузырей
        private void DeathEffects(NPC.HitInfo hit)
        {
            IEntitySource source = NPC.GetSource_Death();
            int frame = CurrentFrame;
            bool left = NPC.direction == -1;
            Vector2 topLeft = NPC.Bottom + new Vector2(-FrameW / 2f, -FrameH + NPC.gfxOffY);
            Vector2 middle = topLeft + new Vector2(FrameW / 2f, FrameH / 2f);

            foreach (var piece in Pieces)
            {
                Vector2 shift = piece.Upper ? Shoulders[frame] - Shoulders[0] : Vector2.Zero;
                float x = piece.X + shift.X;
                if (left)
                    x = FrameW - x - piece.W;
                Vector2 at = topLeft + new Vector2(x, piece.Y + shift.Y);
                Vector2 away = (at + new Vector2(piece.W, piece.H) / 2f - middle).SafeNormalize(-Vector2.UnitY);
                Vector2 velocity = NPC.velocity * 0.4f + away * Main.rand.NextFloat(1f, 2f)
                    + new Vector2(hit.HitDirection * Main.rand.NextFloat(0.5f, 1.8f), -Main.rand.NextFloat(1f, 2.5f));
                if (piece.Name == "Helmet")
                    velocity += new Vector2(hit.HitDirection * 1.2f, -1f); // шлем слетает выше и дальше всех — и катится
                if (Mod.TryFind("DrownedHarpooner" + piece.Name + (left ? "L" : ""), out ModGore gore))
                    Gore.NewGorePerfect(source, at, velocity, gore.Type);
            }

            // Ружьё и гарпун, если он был на ружье, — повёрнутыми так, как были в руках
            float angle = GunAngle();
            Vector2 shoulder = ShoulderWorld();
            Vector2 along = angle.ToRotationVector2() * GunPush();
            if (Mod.TryFind("DrownedHarpoonerGunGore", out ModGore gunGore))
            {
                Texture2D gun = ModContent.Request<Texture2D>(GunTexture).Value;
                Vector2 local = new(gun.Width / 2f - GunOrigin.X, gun.Height / 2f - GunOrigin.Y);
                if (left)
                    local.Y = -local.Y;
                Vector2 center = shoulder + along + local.RotatedBy(angle);
                Gore g = Gore.NewGorePerfect(source, center - gun.Size() / 2f,
                    new Vector2(hit.HitDirection * 2f + NPC.velocity.X * 0.4f, -3f), gunGore.Type);
                g.rotation = angle;
            }
            if (SpearOnGun && Mod.TryFind("DrownedHarpoonerSpearGore", out ModGore spearGore))
            {
                Texture2D spear = ModContent.Request<Texture2D>(HarpoonerHarpoon.TexturePath).Value;
                Vector2 center = GunPoint(SpearCenter);
                Gore g = Gore.NewGorePerfect(source, center - spear.Size() / 2f,
                    angle.ToRotationVector2() * 3f + new Vector2(0f, -2f), spearGore.Type);
                g.rotation = angle;
            }

            Vector2 neck = BodyPoint(NeckSeam);
            if (NPC.wet)
            {
                SoundEngine.PlaySound(SoundID.Drown with { Volume = 0.8f }, NPC.Center);
                SoundEngine.PlaySound(SoundID.Item85 with { Pitch = -0.6f, Volume = 0.6f }, NPC.Center);
                for (int i = 0; i < 22; i++)
                {
                    Dust bubble = Dust.NewDustPerfect(neck + Main.rand.NextVector2Circular(10f, 6f), DustID.BreatheBubble,
                        new Vector2(Main.rand.NextFloat(-0.8f, 0.8f), -Main.rand.NextFloat(1f, 3.5f)));
                    bubble.scale = Main.rand.NextFloat(0.7f, 1.4f);
                }
            }
            else
            {
                SoundEngine.PlaySound(SoundID.Splash with { Pitch = -0.3f, Volume = 0.6f }, NPC.Center);
                for (int i = 0; i < 18; i++)
                    WaterDrop(neck + Main.rand.NextVector2Circular(8f, 4f),
                        new Vector2(Main.rand.NextFloat(-2.5f, 2.5f) + hit.HitDirection, -Main.rand.NextFloat(1f, 4f)), 1.2f);
            }
            SoundEngine.PlaySound(SoundID.NPCHit4 with { Pitch = -0.6f, Volume = 0.7f }, NPC.Center);

            // Балянусы со спины разлетаются осколками
            for (int i = 0; i < 6; i++)
                Dust.NewDust(NPC.position, NPC.width, NPC.height / 2, DustID.Pearlsand, hit.HitDirection * 2f, -2f);
        }

        // ---------- отрисовка ----------

        public override bool PreDraw(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            Texture2D texture = TextureAssets.Npc[Type].Value;
            SpriteEffects flip = NPC.spriteDirection == -1 ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
            Vector2 origin = new(NPC.frame.Width / 2f, NPC.frame.Height);

            if (NPC.IsABestiaryIconDummy)
            {
                Vector2 bottom = NPC.Center + new Vector2(0f, NPC.frame.Height / 2f);
                UpdateHose(bottom);
                DrawHose(spriteBatch, screenPos, lit: false);
                spriteBatch.Draw(texture, bottom - screenPos, NPC.frame, drawColor, 0f, origin, NPC.scale, flip, 0f);
                DrawPorthole(spriteBatch, screenPos, bottom, 0f, flip, 0.85f);
                DrawGun(spriteBatch, screenPos, drawColor, bottom);
                return false;
            }

            Color color = NPC.GetAlpha(NPC.GetNPCColorTintedByBuffs(drawColor));
            Vector2 at = NPC.Bottom + new Vector2(0f, NPC.gfxOffY);
            float rotation = BodyTilt;
            if (State == HState.Windup && Timer > WindupTicks - LockTicks)
                at += _tremble; // замер перед выстрелом, дрожит

            DrawAfterimages(spriteBatch, screenPos, texture, origin, flip, rotation);
            DrawHose(spriteBatch, screenPos, lit: true);
            BuffedBody.Draw(spriteBatch, NPC, texture, at - screenPos, NPC.frame, color, rotation, origin, new Vector2(NPC.scale), flip);
            DrawPorthole(spriteBatch, screenPos, at, rotation, flip, PortholeGlow());
            DrawGun(spriteBatch, screenPos, NPC.GetAlpha(NPC.GetNPCColorTintedByBuffs(
                Lighting.GetColor(ShoulderWorld().ToTileCoordinates()))), at);
            return false;
        }

        // Летит на верёвке, отброшен рывком, выпад — за ним тянется след из прошлых положений
        private void DrawAfterimages(SpriteBatch spriteBatch, Vector2 screenPos, Texture2D texture, Vector2 origin,
            SpriteEffects flip, float rotation)
        {
            float speed = NPC.velocity.Length();
            if (speed < 4f)
                return;
            float strength = MathHelper.Clamp((speed - 4f) / 5f, 0f, 1f);
            for (int i = AfterimageCount - 1; i >= 1; i--)
            {
                Vector2 old = NPC.oldPos[i] + new Vector2(NPC.width / 2f, NPC.height + NPC.gfxOffY);
                float fade = (1f - i / (float)AfterimageCount) * 0.4f * strength;
                Color c = NPC.GetAlpha(Lighting.GetColor(old.ToTileCoordinates())) * fade;
                spriteBatch.Draw(texture, old - screenPos, NPC.frame, c, rotation, origin, NPC.scale, flip, 0f);
            }
        }

        // Стекло светится само: в темноте тело чёрное, а иллюминатор горит. glow > 1 — белеет и даёт ореол
        private void DrawPorthole(SpriteBatch spriteBatch, Vector2 screenPos, Vector2 at, float rotation,
            SpriteEffects flip, float glow)
        {
            Texture2D mask = RuntimeGlowMask.Get(TextureAssets.Npc[Type].Value, "porthole", IsPortholeGlass, minCluster: 8);
            if (mask == null)
                return;
            Vector2 origin = new(NPC.frame.Width / 2f, NPC.frame.Height);
            float opacity = 1f - NPC.alpha / 255f;
            spriteBatch.Draw(mask, at - screenPos, NPC.frame, Color.White * (Math.Min(glow, 1f) * opacity), rotation,
                origin, NPC.scale, flip, 0f);

            if (glow <= 1f)
                return;
            float over = Math.Min(glow - 1f, 1f) * opacity;
            spriteBatch.Draw(mask, at - screenPos, NPC.frame, SoAVfx.Additive(PortholeFlash * over), rotation, origin,
                NPC.scale, flip, 0f);
            Texture2D soft = SoAVfx.SoftGlow;
            Vector2 center = BodyPoint(PortholeCenter, -1, at);
            spriteBatch.Draw(soft, center - screenPos, null, SoAVfx.Additive(PortholeHalo * (0.45f * over)), 0f,
                soft.Size() / 2f, (24f + 20f * over) / soft.Width, SpriteEffects.None, 0f);
        }

        // Шланг по сетке 2 px: контур 3×3 арт-пикселя под каждой клеткой, сверху сердцевина в рубчик,
        // на обрубке латунная муфта. Рисуется до тела — уходит за баллон и шлем
        private void DrawHose(SpriteBatch spriteBatch, Vector2 screenPos, bool lit)
        {
            if (!_hoseReady)
                return;
            Span<Vector2> points = stackalloc Vector2[_hose.Count];
            for (int i = 0; i < points.Length; i++)
                points[i] = _hose[i];
            RasterizePath(points, Cells);
            if (Cells.Count == 0)
                return;

            Texture2D px = TextureAssets.MagicPixel.Value;
            Rectangle one = new(0, 0, 1, 1);
            float opacity = 1f - NPC.alpha / 255f;
            foreach (Point cell in Cells)
            {
                Color light = lit ? Lighting.GetColor(cell.X / 16, cell.Y / 16) : Color.White;
                spriteBatch.Draw(px, new Vector2(cell.X - 2, cell.Y - 2) - screenPos, one,
                    HoseOutline.MultiplyRGB(light) * opacity, 0f, Vector2.Zero, 6f, SpriteEffects.None, 0f);
            }
            for (int i = 0; i < Cells.Count; i++)
            {
                Point cell = Cells[i];
                int fromEnd = Cells.Count - 1 - i;
                Color fill = fromEnd == 0 ? HoseFerrule : fromEnd == 1 ? HoseFerruleShade : i % 3 == 2 ? HoseRib : HoseRubber;
                Color light = lit ? Lighting.GetColor(cell.X / 16, cell.Y / 16) : Color.White;
                spriteBatch.Draw(px, new Vector2(cell.X, cell.Y) - screenPos, one, fill.MultiplyRGB(light) * opacity, 0f,
                    Vector2.Zero, 2f, SpriteEffects.None, 0f);
            }
        }

        // Ломаная → клетки сетки 2 px подряд, без повторов
        internal static void RasterizePath(ReadOnlySpan<Vector2> points, List<Point> cells)
        {
            cells.Clear();
            Point last = new(int.MinValue, int.MinValue);
            for (int i = 0; i + 1 < points.Length; i++)
            {
                Vector2 a = points[i];
                Vector2 b = points[i + 1];
                int steps = Math.Max(1, (int)(Vector2.Distance(a, b) / 1.5f));
                for (int s = 0; s <= steps; s++)
                {
                    Vector2 p = Vector2.Lerp(a, b, s / (float)steps);
                    Point cell = new((int)Math.Floor(p.X / 2f) * 2, (int)Math.Floor(p.Y / 2f) * 2);
                    if (cell == last)
                        continue;
                    last = cell;
                    cells.Add(cell);
                }
            }
        }

        // Руки с ружьём поворачиваются вокруг плеча. Гарпун под ружьём торчит из дула; вернувшийся
        // въезжает в ствол
        private void DrawGun(SpriteBatch spriteBatch, Vector2 screenPos, Color light, Vector2 bottom)
        {
            Texture2D gun = ModContent.Request<Texture2D>(GunTexture).Value;
            float angle = GunAngle();
            bool left = NPC.direction == -1;
            SpriteEffects fx = left ? SpriteEffects.FlipVertically : SpriteEffects.None;
            Vector2 shoulder = ShoulderWorld(-1, bottom);
            Vector2 along = angle.ToRotationVector2() * GunPush();

            if (NPC.IsABestiaryIconDummy || SpearOnGun)
            {
                Texture2D spear = ModContent.Request<Texture2D>(HarpoonerHarpoon.TexturePath).Value;
                Vector2 local = SpearCenter;
                float slide = _rearmTicks / (float)RearmTicks;
                local.X += RearmSlide * slide * slide;
                if (left)
                    local.Y = -local.Y;
                Vector2 at = shoulder + along + local.RotatedBy(angle);
                spriteBatch.Draw(spear, (at - screenPos).Floor(), null, light, angle, spear.Size() / 2f, 1f, fx, 0f);
            }

            Vector2 origin = left ? new Vector2(GunOrigin.X, gun.Height - GunOrigin.Y) : GunOrigin;
            spriteBatch.Draw(gun, (shoulder + along - screenPos).Floor(), null, light, angle, origin, 1f, fx, 0f);
        }
    }
}
