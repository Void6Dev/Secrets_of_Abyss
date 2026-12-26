using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Common.Graphics;
using SoA.Common.Graphics.Particles;
using SoA.Content.Items.Consumables.Keys;

namespace SoA.Content.NPCs.Bosses.KingCrab
{
    // СМЕРТЬ: король выплёвывает Ключ Врат. Всё по часам сцены (раскладка — King_crab.Cinematics.cs):
    //   давится дважды (DeathChokeTick, DeathChoke2Tick) — в сжатой пасти разгорается холодный свет;
    //   плевок (DeathSpitTick) — ключ летит высокой дугой над клешнями (на фоне неба его видно),
    //   бьётся о грунт не долетев, отскакивает вперёд, подскакивает на месте и ложится; лежит
    //   тусклым, пока на него не упадёт луч
    //   (DeathSunbeamTick), — тогда разгорается до свечения предмета.
    //
    // Точку, где ключ ляжет, решает сервер, когда король начинает давиться (ChooseKeyLand из
    // AIDying: игрок к этому времени мог отойти), и шлёт в SendExtraAI:
    // там же DropPerPlayerRule кладёт настоящий ключ (KeyLandPoint), без подскока. Лежащий ключ
    // сцены рисуется ровно как предмет на земле, со свечением предмета (GateKey.DrawRadiance) и в той
    // же фазе (GateKey.GlowSeed), — в конце сцены его подменяет настоящий, и подмены не видно.
    public partial class King_crab
    {
        // Король лёжа с раскинутыми клешнями занимает ~205 px в каждую сторону: ключ ложится дальше
        private const float KeySpitDistance = 290f;
        private const float KeyPlayerNear = 200f;       // игрок ближе этого к королю — ключ и так ляжет за ним
        private const float KeyPlayerClear = 90f;       // ключ не ложится игроку под ноги: перелетает его на столько
        private static readonly float[] KeySpitFallbacks = { 0f, -50f, -90f }; // стена или обрыв — ближе; затем то же с другой стороны
        private const float KeyGroundReach = 112f;      // годится грунт не выше и не ниже этого от ног короля
        private const int KeyFlightTicks = 28;          // пасть → первое касание
        private const float KeyFlightArc = 110f;
        private const int KeySkipTicks = 14;            // отскок вперёд до места
        private const float KeySkipArc = 30f;
        private const float KeySkipBack = 72f;          // первое касание — не долетев до места на столько
        private const int KeyHopTicks = 8;              // подскок на месте
        private const float KeyHopArc = 9f;
        private const int KeyWobbleTicks = 20;          // качнулся и лёг
        private const float KeyFlightSpins = 2.25f;     // оборотов за весь путь; к последнему касанию — ровно лёжа
        private const float KeyDimGlow = 0.2f;          // лежит тусклым, пока не пришёл луч
        private const int KeyGlowRiseTicks = 70;        // луч пришёл — разгорается до свечения предмета
        private const int KeyHalfHeight = GateKey.SpriteHalfHeight; // лежит: центр настолько выше грунта
        private const int KeyHalfWidth = 20;            // первое касание — на боку (3/4 оборота): центр ниже
        private const int KeyMoteInterval = 16;         // как у предмета (GateKey.PostUpdate)

        private Vector2 _keyLand;   // сервер → клиенты: грунт под ключом (низ спрайта), Zero — ещё не выбран
        private Vector2 _keyFrom;   // косметика клиента: пасть в миг плевка; Zero — ещё не плюнул
        private Vector2 _keySkip;   // центр ключа в первом касании

        // Для DropPerPlayerRule: куда положить настоящий ключ (низ предмета)
        internal Vector2 KeyLandPoint => _keyLand != Vector2.Zero ? _keyLand : ComputeKeyLand();

        private Vector2 KeyRestCenter => KeyLandPoint - new Vector2(0f, KeyHalfHeight);

        // Тиков с плевка; отрицательное — ещё не плюнул
        private float KeyAge => State == CrabState.Dying ? DeathElapsed - DeathSpitTick : -1f;

        private const int KeyTouch2 = KeyFlightTicks + KeySkipTicks;
        private const int KeyTouch3 = KeyTouch2 + KeyHopTicks;
        private bool KeyResting => KeyAge >= KeyTouch3;

        // Сервер: вперёд, к игроку, которого король видел последним
        private void ChooseKeyLand()
        {
            _keyLand = ComputeKeyLand();
            NPC.netUpdate = true;
        }

        private Vector2 ComputeKeyLand()
        {
            Player target = Main.player[NPC.target];
            int dir = target.active ? Math.Sign(target.Center.X - NPC.Center.X) : NPC.direction;
            if (dir == 0)
                dir = NPC.direction == 0 ? 1 : NPC.direction;

            // Игрок стоит там, куда лёг бы ключ, — ключ перелетает через него: под ногами у игрока
            // уже лежит корона, и ключ там не разглядеть
            float distance = KeySpitDistance;
            float toPlayer = target.active && !target.dead ? Math.Abs(target.Center.X - NPC.Center.X) : float.MaxValue;
            if (toPlayer > KeyPlayerNear && toPlayer < distance + KeyPlayerClear)
                distance = toPlayer + KeyPlayerClear;

            for (int side = 1; side >= -1; side -= 2)
            {
                foreach (float shorter in KeySpitFallbacks)
                {
                    float x = NPC.Center.X + dir * side * (distance + shorter);
                    float y = FindKeyGround(x, NPC.Bottom.Y - KeyGroundReach, float.NaN);
                    if (!float.IsNaN(y) && Math.Abs(y - NPC.Bottom.Y) <= KeyGroundReach)
                        return new Vector2(x, y);
                }
            }
            return new Vector2(NPC.Center.X + dir * distance, NPC.Bottom.Y);
        }

        // Первый переход «воздух → грунт» в столбце сверху вниз. Платформы тоже держат.
        // Ничего не нашли — fallbackY
        private static float FindKeyGround(float x, float fromY, float fallbackY)
        {
            int tx = (int)(x / 16f);
            int ty0 = (int)(fromY / 16f);
            bool air = false;
            for (int ty = ty0; ty < ty0 + 40; ty++)
            {
                if (!WorldGen.InWorld(tx, ty, 2))
                    continue;
                Tile t = Main.tile[tx, ty];
                bool solid = t.HasUnactuatedTile && (Main.tileSolid[t.TileType] || Main.tileSolidTop[t.TileType]);
                if (!solid)
                    air = true;
                else if (air)
                    return ty * 16f;
            }
            return fallbackY;
        }

        private void ResetKeySpit() => _keyFrom = Vector2.Zero;

        // 0..1: насколько горит холодный свет в пасти. Два толчка, второй сильнее, держится до плевка
        private float KeyThroat()
        {
            if (State != CrabState.Dying)
                return 0f;
            float e = DeathElapsed;
            if (e < DeathChokeTick || e >= DeathSpitTick + 4)
                return 0f;
            float first = 0.5f * MathHelper.Clamp(1f - (e - DeathChokeTick) / 14f, 0.35f, 1f);
            if (e < DeathChoke2Tick)
                return first;
            float second = MathHelper.Clamp(1f - (e - DeathChoke2Tick) / 16f, 0.55f, 1f);
            float windup = MathHelper.Clamp((e - DeathSpitWindupTick) / (DeathSpitTick - DeathSpitWindupTick), 0f, 1f);
            return Math.Max(second * 0.8f, windup);
        }

        // Тикается из UpdateDeathScene
        private void UpdateKeySpit()
        {
            if (DeathBeat(DeathChokeTick))
                OnKeyChoke(0.7f);
            if (DeathBeat(DeathChoke2Tick))
                OnKeyChoke(1f);
            if (DeathBeat(DeathSpitWindupTick))
                SoundEngine.PlaySound(CrabSounds.KingInhale with { Pitch = 0.25f, Volume = 0.6f }, NPC.Center);

            float throat = KeyThroat();
            if (throat > 0f)
                Lighting.AddLight(MouthWorld(), GateKey.LightRgb * (1.4f * throat));

            float age = KeyAge;
            if (age < 0f)
                return;
            if (_keyFrom == Vector2.Zero)
                OnSpitKey(); // такт плевка; клиент, опоздавший к нему, начинает полёт от пасти как есть

            if (DeathBeat(DeathSpitTick + KeyFlightTicks))
                OnKeyTouch(0, _keySkip + new Vector2(0f, KeyHalfWidth));
            if (DeathBeat(DeathSpitTick + KeyTouch2))
                OnKeyTouch(1, KeyLandPoint);
            if (DeathBeat(DeathSpitTick + KeyTouch3))
                OnKeyTouch(2, KeyLandPoint);

            if (!KeyResting)
            {
                // В полёте: холодный след
                Vector2 at = KeyPosition(age, out _);
                Vector2 before = KeyPosition(Math.Max(0f, age - 1f), out _);
                Lighting.AddLight(at, GateKey.LightRgb * 1.2f);
                SoAParticles.SpawnStreak(at, (before - at) * 0.12f, GateKey.GlowColor, 3f, gravity: 0f, life: 12, lengthPerSpeed: 6f);
                {
                    Dust d = Dust.NewDustPerfect(at + Main.rand.NextVector2Circular(5f, 5f), DustID.BlueTorch, (before - at) * 0.05f);
                    d.noGravity = true;
                    d.scale = Main.rand.NextFloat(0.8f, 1.2f);
                }
                return;
            }

            // Лежит: свет и редкие искры, как у предмета на земле, — в меру того, как разгорелся
            float glow = KeyGlow();
            Lighting.AddLight(KeyRestCenter, GateKey.LightRgb * glow);
            if (Main.rand.NextBool(KeyMoteInterval) && Main.rand.NextFloat() < glow)
            {
                Dust d = Dust.NewDustPerfect(KeyRestCenter + GateKey.MoteOffset(),
                    DustID.BlueTorch, new Vector2(Main.rand.NextFloat(-0.2f, 0.2f), Main.rand.NextFloat(-0.9f, -0.4f)));
                d.noGravity = true;
                d.scale = Main.rand.NextFloat(0.7f, 1.1f);
            }
        }

        // Давится: тушу дёргает назад, из сжатой пасти бьёт холодный свет и летят брызги
        private void OnKeyChoke(float power)
        {
            Vector2 mouth = MouthWorld();
            int back = -NPC.spriteDirection;
            ShockBody(new Vector2(back * 3.5f * power, -1.5f), 2f * power);
            ScreenPunch(2.4f * power, 8, new Vector2(back, 0f));
            ImpactLight(mouth, GateKey.GlowColor, 1.5f * power, 14);
            SpawnFlash(mouth, 150f * power, GateKey.GlowColor, 3);
            SoundEngine.PlaySound(SoundID.Item2 with { Pitch = -0.9f + 0.15f * power, Volume = 0.6f + 0.3f * power }, mouth);
            for (int i = 0; i < (int)(10 * power); i++)
            {
                Dust d = Dust.NewDustPerfect(mouth + new Vector2(Main.rand.NextFloat(-12f, 12f), 4f), DustID.BlueTorch,
                    new Vector2(Main.rand.NextFloatDirection() * 2.4f, Main.rand.NextFloat(-1f, 2f)));
                d.noGravity = true;
                d.scale = Main.rand.NextFloat(0.9f, 1.4f);
            }
        }

        // Плевок: вспышка в пасти, конус брызг вперёд, отдача
        private void OnSpitKey()
        {
            _keyFrom = MouthWorld();
            Vector2 rest = KeyRestCenter;
            int dir = Math.Sign(rest.X - _keyFrom.X);
            if (dir == 0)
                dir = NPC.spriteDirection;

            // Первое касание — не долетев; если грунт там другой высоты или пасть уже дальше, скачет на месте
            float skipX = rest.X - dir * KeySkipBack;
            float skipGround = FindKeyGround(skipX, KeyLandPoint.Y - 64f, float.NaN);
            bool skips = !float.IsNaN(skipGround) && Math.Abs(skipGround - KeyLandPoint.Y) <= 32f
                && Math.Sign(skipX - _keyFrom.X) == dir;
            _keySkip = (skips ? new Vector2(skipX, skipGround) : KeyLandPoint) - new Vector2(0f, KeyHalfWidth);

            SoundEngine.PlaySound(CrabSounds.KingBark with { Pitch = 0.3f, Volume = 0.9f }, _keyFrom);
            SoundEngine.PlaySound(SoundID.Item1 with { Pitch = -0.4f, Volume = 0.7f }, _keyFrom);
            SoundEngine.PlaySound(SoundID.SplashWeak with { Pitch = 0.2f, Volume = 0.6f }, _keyFrom);
            ScreenPunch(4f, 12, new Vector2(dir, 0f));
            if (LocalPlayerInFight())
                CameraFocusFx.ZoomPunch(0.04f);
            ShockBody(new Vector2(-dir * 4f, 1f), 3f);
            SpawnFlash(_keyFrom, 260f, GateKey.GlowColor, 4);
            ImpactLight(_keyFrom, GateKey.GlowColor, 2.2f, 18);
            // Брызги — конусом туда же, куда летит ключ: вперёд и вверх
            for (int i = 0; i < 22; i++)
            {
                Vector2 velocity = new(dir * Main.rand.NextFloat(2f, 8f), -Main.rand.NextFloat(1f, 9f));
                SoAParticles.SpawnDroplet(_keyFrom, velocity, WaterSprayColor * Main.rand.NextFloat(0.6f, 1f), Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(20, 36));
            }
            for (int i = 0; i < 10; i++)
            {
                Dust d = Dust.NewDustPerfect(_keyFrom, DustID.BlueTorch,
                    new Vector2(dir * Main.rand.NextFloat(2f, 7f), -Main.rand.NextFloat(1f, 7f)));
                d.noGravity = true;
                d.scale = Main.rand.NextFloat(0.9f, 1.4f);
            }
        }

        // Касание грунта: звон (каждый раз выше и тише), пыль, холодные искры; на первом — трещина тайла
        private void OnKeyTouch(int index, Vector2 ground)
        {
            float power = 1f - index * 0.3f;
            Vector2 center = ground - new Vector2(0f, KeyHalfHeight);
            SoundEngine.PlaySound(SoundID.Tink with { Pitch = -0.3f + 0.3f * index, Volume = power }, ground);
            int dust = GroundDustType(ground + new Vector2(0f, 8f));
            for (int i = 0; i < 10 - index * 3; i++)
            {
                Dust d = Dust.NewDustPerfect(ground + new Vector2(Main.rand.NextFloat(-12f, 12f), -2f), dust,
                    new Vector2(Main.rand.NextFloat(-2.2f, 2.2f), Main.rand.NextFloat(-2.4f, -0.6f)) * power);
                d.scale = Main.rand.NextFloat(0.9f, 1.3f);
            }
            for (int i = 0; i < 5 - index; i++)
            {
                SoAParticles.SpawnStreak(center, new Vector2(Main.rand.NextFloatDirection() * 4f, -Main.rand.NextFloat(1f, 4.5f)) * power,
                    GateKey.GlowColor, 2f, gravity: 0.25f, life: Main.rand.Next(10, 18), lengthPerSpeed: 2f);
            }
            SpawnFlash(center, 120f * power, GateKey.GlowColor, 3);
            ImpactLight(center, GateKey.GlowColor, 1.3f * power, 16);
            if (index == 0)
            {
                SoundEngine.PlaySound(SoundID.Item52 with { Pitch = -0.6f, Volume = 0.5f }, ground);
                ScreenPunch(1.5f, 6, Vector2.UnitY);
                CrackSurface(ground, 0, 150);
            }
        }

        // 0 — не светит, 1 — в полную силу (как предмет на земле)
        private float KeyGlow()
        {
            if (!KeyResting)
                return 0f;
            float t = MathHelper.Clamp((DeathElapsed - DeathSunbeamTick) / KeyGlowRiseTicks, 0f, 1f);
            return MathHelper.Lerp(KeyDimGlow, 1f, t * t * (3f - 2f * t));
        }

        // Центр ключа и его поворот через age тиков после плевка: дуга до первого касания, отскок
        // вперёд, подскок на месте, покачивание. Вращение замедляется и приходит ровно в 0
        private Vector2 KeyPosition(float age, out float rotation)
        {
            Vector2 rest = KeyRestCenter;
            int dir = Math.Sign(rest.X - _keyFrom.X);
            if (dir == 0)
                dir = 1;
            float turns;
            Vector2 at;
            if (age < KeyFlightTicks)
            {
                float t = age / KeyFlightTicks;
                at = Vector2.Lerp(_keyFrom, _keySkip, t) - Vector2.UnitY * (4f * KeyFlightArc * t * (1f - t));
                turns = KeyFlightSpins - 1.5f * t;
            }
            else if (age < KeyTouch2)
            {
                float t = (age - KeyFlightTicks) / KeySkipTicks;
                at = Vector2.Lerp(_keySkip, rest, t) - Vector2.UnitY * (4f * KeySkipArc * t * (1f - t));
                turns = (KeyFlightSpins - 1.5f) * (1f - t) * (1f - t);
            }
            else if (age < KeyTouch3)
            {
                float t = (age - KeyTouch2) / KeyHopTicks;
                at = rest - Vector2.UnitY * (4f * KeyHopArc * t * (1f - t));
                turns = 0.04f * (float)Math.Sin(MathHelper.Pi * t);
            }
            else
            {
                float t = age - KeyTouch3;
                at = rest;
                turns = t < KeyWobbleTicks ? -0.05f * (float)Math.Sin(t * 0.7f) * (1f - t / KeyWobbleTicks) : 0f;
            }
            rotation = -dir * turns * MathHelper.TwoPi;
            return at;
        }

        // Поверх туши и клешней: свет в пасти, затем сам ключ
        private void DrawSpatKey(SpriteBatch spriteBatch, Vector2 screenPos)
        {
            if (State != CrabState.Dying)
                return;

            // Король давится ключом: холодный свет бьёт сквозь сжатую пасть и просвечивает панцирь
            // изнутри (тот же спрайт поверх себя, аддитивом, — как голубая вспышка разряда)
            float throat = KeyThroat();
            if (throat > 0f && DeathWipe() <= 0f)
            {
                Vector2 mouth = MouthWorld();
                float flicker = 0.8f + 0.2f * (float)Math.Sin(Main.GameUpdateCount * 0.9f);
                SoAVfx.BeginAdditive(spriteBatch);
                BodySpriteTransform(out Vector2 center, out float rotation, out Vector2 scale);
                Color tint = GateKey.GlowColor * (0.45f * throat * flicker);
                tint.A = 0;
                DrawBodySprite(center, rotation, scale, tint, screenPos);
                Color halo = GateKey.GlowColor * (0.6f * throat * flicker);
                halo.A = 0;
                SoAVfx.DrawTintedGlow(spriteBatch, mouth, new Vector2(240f, 160f), halo);
                Color core = Color.White * (0.6f * throat * flicker);
                core.A = 0;
                SoAVfx.DrawTintedGlow(spriteBatch, mouth, new Vector2(70f, 44f), core);
                SoAVfx.EndAdditive(spriteBatch);
            }

            float age = KeyAge;
            if (age < 0f || _keyFrom == Vector2.Zero)
                return;
            Main.instance.LoadItem(ModContent.ItemType<GateKey>());
            Texture2D tex = TextureAssets.Item[ModContent.ItemType<GateKey>()].Value;
            Vector2 origin = tex.Size() / 2f;
            Vector2 at = KeyPosition(age, out float rot);

            if (!KeyResting)
            {
                // Шлейф: отставшие силуэты холодным светом; сам ключ в полёте горит ярче, чем лёжа, —
                // маленький серый ключ на фоне туши иначе не разглядеть
                for (int k = 5; k >= 1; k--)
                {
                    Vector2 trail = KeyPosition(Math.Max(0f, age - k * 1.2f), out float rotK);
                    spriteBatch.Draw(tex, trail - screenPos, null, GateKey.GlowColor with { A = 0 } * (0.6f / k),
                        rotK, origin, 1f, SpriteEffects.None, 0f);
                }
                SoAVfx.DrawTintedGlow(spriteBatch, at, new Vector2(90f), SoAVfx.Additive(GateKey.GlowColor * 0.8f));
                SoAVfx.DrawTintedGlow(spriteBatch, at, new Vector2(40f), SoAVfx.Additive(Color.White * 0.7f));
                spriteBatch.Draw(tex, at - screenPos, null, GateKey.Lit(Lighting.GetColor(at.ToTileCoordinates())),
                    rot, origin, 1f, SpriteEffects.None, 0f);
                return;
            }

            // Лёг: покачивание, затем точная поза предмета на земле и его свечение
            float glow = KeyGlow();
            // Освещение — из клетки центра хитбокса 32x32: оттуда его берёт и настоящий предмет
            Color light = Lighting.GetColor((KeyLandPoint - new Vector2(0f, 16f)).ToTileCoordinates());
            GateKey.DrawRadiance(at, glow, NPC.whoAmI);
            spriteBatch.Draw(tex, at - screenPos, null, GateKey.Lit(light),
                rot, origin, 1f, SpriteEffects.None, 0f);
            GateKey.DrawGlint(at, glow, NPC.whoAmI);
        }
    }
}
