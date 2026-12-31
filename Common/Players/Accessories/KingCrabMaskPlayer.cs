using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;
using SoADev.Content.Items.Armor;
using SoADev.Content.Items.Weapons;
using SoADev.Content.NPCs.Bosses.KingCrab;

namespace SoADev.Common.Players
{
    // Маска Короля-краба (видна на голове — из слота брони или косметики): любой рывок игрока
    // выглядит как рывок короля клешнёй (King_crab.ClawSweep): срыв с места со вспышкой и валом
    // пыли позади, бурун песка перед ногами и веер назад, белые штрихи скорости, шлейф силуэтов.
    // В воздухе вместо песка — пена. Только косметика, на силу рывка не влияет.
    //
    // Какие рывки ловим:
    //   - ванильные (щит Ктулху, таби, ниндзя, солнечная броня...) — dashDelay < 0 весь рывок;
    //   - свои: лавовые когти (LavaClawsPlayer.isDashing), регалия (RoyalRegaliaPlayer.Dashing);
    //   - чужие моды и чужие игроки в сетевой игре — по резкому скачку скорости.
    // Скорость считаем по сдвигу позиции за тик, а не по velocity: регалия двигает игрока позицией.
    public class KingCrabMaskPlayer : ModPlayer
    {
        private const float BurstSpeed = 11f;      // px/тик: быстрее не бегает никто, кроме рывка
        private const float BurstJump = 5f;        // насколько скорость выросла за один тик
        private const float TeleportSpeed = 120f;  // сдвиг больше — телепорт, не рывок
        private const float KeepSpeed = 5.5f;      // ниже — рывок кончился
        private const int MaxDashTicks = 40;
        private const int HurtGraceTicks = 3;      // отброс от удара — не рывок
        private const float StepMaxY = 17f;        // шаг на блок вверх или вниз — скачок позиции до 16 px по вертикали

        // Штрихи скорости у игрока — в масштабе его роста (у короля 380 x 150)
        private const float SmearLength = 96f;
        private const float SmearHeight = 34f;
        private const float SmearTuck = 10f;
        private const float TrailStep = 14f;       // шаг частиц вдоль пути за тик: на 50 px/тик — не кучки, а полоса
        private const float ShadowMaxSpeed = 20f;  // быстрее ванильные силуэты рассыпаются на отдельные копии

        private static readonly Color SmearTail = new(150, 214, 255);

        private Vector2 _lastPos;
        private float _lastSpeed;
        private bool _hasLast;
        private int _dashTicks = -1;   // -1 — не в рывке
        private int _dir;
        private int _sinceHurt = 100;
        private float _speed;      // сдвиг за последний тик рывка — для шлейфа силуэтов
        private bool _modDashWas;
        private bool _vanillaDashWas;
        private bool _grappling;   // ваниль обнуляет grapCount перед PostUpdate — берём раньше

        public bool Active => _dashTicks >= 0;

        private bool WearsMask()
        {
            int slot = EquipLoader.GetEquipSlot(Mod, nameof(KingCrabMask), EquipType.Head);
            return slot > 0 && Player.head == slot;
        }

        public override void OnHurt(Player.HurtInfo info) => _sinceHurt = 0;

        public override void PreUpdateMovement() => _grappling = Player.grapCount > 0;

        public override void OnRespawn() => Reset();

        public override void PostUpdate()
        {
            if (Main.dedServ)
                return;
            if (_sinceHurt < 100)
                _sinceHurt++;

            Vector2 delta = Player.position - _lastPos;
            bool hadLast = _hasLast;
            _lastPos = Player.position;
            _hasLast = true;
            float speed = delta.Length();
            float lastSpeed = _lastSpeed;
            _lastSpeed = speed;

            // dashDelay у чужих игроков не синхронизируется — у них только скачок скорости
            bool vanillaDash = Player.whoAmI == Main.myPlayer && Player.dashDelay < 0;
            bool vanillaStarted = vanillaDash && !_vanillaDashWas;
            _vanillaDashWas = vanillaDash;
            bool modDash = ModDashActive();
            bool modDashStarted = modDash && !_modDashWas;
            _modDashWas = modDash;

            if (!hadLast || speed > TeleportSpeed || Player.dead || !WearsMask())
            {
                _dashTicks = -1;
                return;
            }

            if (!Active)
            {
                bool burst = speed >= BurstSpeed && speed - lastSpeed >= BurstJump && _sinceHurt > HurtGraceTicks
                    && !_grappling && !Player.mount.Active && !Player.pulley && !SteppedOnBlock(delta);
                if (vanillaStarted || modDashStarted || burst)
                {
                    StartDash(delta);
                    DashTrail(delta, speed); // первый тик уже пройден — путь за него тоже в следе
                }
                return;
            }

            _dashTicks++;
            if (Math.Abs(delta.X) > 0.5f)
                _dir = Math.Sign(delta.X);
            bool forced = modDash || vanillaDash;
            if ((!forced && speed < KeepSpeed) || _dashTicks > MaxDashTicks)
            {
                _dashTicks = -1;
                EndDash();
                return;
            }
            DashTrail(delta, speed);
        }

        // Шлейф силуэтов — ванильный, как у щита Ктулху. На сверхбыстрых рывках (когти, регалия)
        // три копии встают в 50 px друг от друга и читаются как три игрока — там без него
        public override void FrameEffects()
        {
            if (Active && _speed <= ShadowMaxSpeed)
                Player.armorEffectDrawShadow = true;
        }

        // Шаг на блок вверх или вниз: ваниль переставляет игрока на 16 px за тик и сглаживает это
        // смещением отрисовки (gfxOffY). По сдвигу позиции это скачок скорости, как у рывка, —
        // и маска на каждой ступеньке «взрывалась». У чужих игроков gfxOffY может не считаться,
        // поэтому ещё и по форме сдвига: почти вертикальный, не больше блока, бег по горизонтали
        private bool SteppedOnBlock(Vector2 delta)
            => Player.gfxOffY != 0f
            || (Math.Abs(delta.Y) <= StepMaxY && Math.Abs(delta.Y) >= 6f && Math.Abs(delta.X) < BurstSpeed);

        private bool ModDashActive()
            => Player.GetModPlayer<LavaClawsPlayer>().isDashing || Player.GetModPlayer<RoyalRegaliaPlayer>().Dashing;

        private void Reset()
        {
            _dashTicks = -1;
            _hasLast = false;
        }

        private static bool GroundUnder(Vector2 feet)
        {
            Point below = (feet + new Vector2(0f, 6f)).ToTileCoordinates();
            if (!WorldGen.InWorld(below.X, below.Y, 1))
                return false;
            Tile t = Main.tile[below.X, below.Y];
            return t.HasUnactuatedTile && (Main.tileSolid[t.TileType] || Main.tileSolidTop[t.TileType]);
        }

        // Срыв с места: искра там, где рывок НАЧАЛСЯ (за первый тик быстрый рывок уже унёс игрока
        // на полэкрана), звук взмаха клешни (выше и тише — существо меньше), позади — вал пыли
        // с грунта или всплеск пены в воздухе
        private void StartDash(Vector2 delta)
        {
            _dashTicks = 0;
            _dir = Math.Abs(delta.X) > 0.5f ? Math.Sign(delta.X) : Player.direction;
            Vector2 forward = delta.SafeNormalize(new Vector2(_dir, 0f));
            Vector2 startCenter = Player.Center - delta;
            Vector2 startFeet = Player.Bottom - delta;

            SoundEngine.PlaySound(CrabSounds.KingClawSwing with { Volume = 0.35f, Pitch = 0.35f, MaxInstances = 3 }, startCenter);
            SoAImpactFx.Burst(startCenter + forward * 14f, 70f, King_crab.ChitinCore, King_crab.FoamRim, 8);

            if (GroundUnder(startFeet))
            {
                Vector2 feet = startFeet - new Vector2(_dir * 10f, 0f);
                Color dust = King_crab.DustTone(feet + new Vector2(0f, 8f));
                Color pale = Color.Lerp(dust, Color.White, 0.3f);
                SoAParticles.SpawnPuff(feet - new Vector2(0f, 6f), new Vector2(-_dir * 1.4f, -0.4f), dust, 2, 0.85f, 30, drag: 0.94f);
                SoAParticles.SpawnPuff(feet - new Vector2(_dir * 10f, 8f), new Vector2(-_dir * 0.8f, -0.6f), dust, 2, 0.7f, 36, drag: 0.94f);
                for (int i = 0; i < 8; i++)
                {
                    Vector2 v = new(-_dir * Main.rand.NextFloat(1f, 4f), -Main.rand.NextFloat(1.5f, 5f));
                    SoAParticles.SpawnGrain(feet + new Vector2(Main.rand.NextFloatDirection() * 6f, -2f), v, pale, Main.rand.Next(20, 34));
                }
            }
            else
                Foam(startCenter - forward * 12f, -_dir, 8);
        }

        // На ходу. Всё раскладывается вдоль пути, пройденного за тик, шагом TrailStep: на 5 px/тик
        // это одна точка, как раньше, на 50 px/тик — сплошная полоса, а не кучки через полблока.
        // На грунте — бурун и веер назад, в воздухе — пена; позади — штрихи скорости по ходу
        private void DashTrail(Vector2 delta, float speed)
        {
            _speed = speed;
            Vector2 forward = delta.SafeNormalize(new Vector2(_dir, 0f));
            int points = Math.Max(1, (int)Math.Ceiling(speed / TrailStep));
            float share = 1f / points; // плотность частиц на тик та же, сколько бы точек ни было

            for (int k = 0; k < points; k++)
            {
                Vector2 back = delta * (1f - (k + 1f) / points); // от начала тика к текущей позиции
                Vector2 feet = Player.Bottom - back;
                Vector2 center = Player.Center - back;
                if (GroundUnder(feet))
                {
                    Vector2 bow = feet + new Vector2(_dir * 12f, -2f);
                    Vector2 rear = feet - new Vector2(_dir * 10f, 2f);
                    Color dust = King_crab.DustTone(bow + new Vector2(0f, 8f));
                    Color pale = Color.Lerp(dust, Color.White, 0.3f);
                    if (Main.rand.NextFloat() < 2f * share || k == points - 1)
                    {
                        float push = Math.Min(Math.Abs(delta.X), 12f) * _dir;
                        SoAParticles.SpawnGrain(bow, new Vector2(push * Main.rand.NextFloat(0.3f, 0.7f) + Main.rand.NextFloatDirection(),
                            -Main.rand.NextFloat(1.5f, 5f)), pale, Main.rand.Next(16, 28));
                    }
                    if (Main.rand.NextFloat() < 1.5f * share)
                    {
                        float lift = Main.rand.NextFloat(0.25f, 1f);
                        float s = Math.Min(speed, 14f);
                        SoAParticles.SpawnGrain(rear, new Vector2(-_dir * s * (0.2f + 0.3f * lift), -lift * (2.5f + s * 0.3f)),
                            pale, Main.rand.Next(20, 32));
                    }
                    if (Main.rand.NextFloat() < 0.35f * share)
                        SoAParticles.SpawnPuff(rear - new Vector2(0f, 8f), new Vector2(-_dir * 1.2f, -0.4f), dust, 2, 0.6f, 30, drag: 0.95f);
                }
                else if (Main.rand.NextFloat() < 0.6f * share)
                    Foam(center - forward * 10f, -_dir, 1);
            }

            if (speed <= 4f)
                return;
            bool horizontal = Math.Abs(delta.X) >= Math.Abs(delta.Y) * 2f;
            if (horizontal)
            {
                // Медленный рывок — короткий штрих раз в 3 тика, как у короля; быстрый — каждый тик
                // и на всю длину шага, иначе между штрихами дыры
                bool fast = speed > SmearLength / 3f;
                if (fast || _dashTicks % 3 == 0)
                {
                    float length = Math.Max(SmearLength, speed * 1.6f);
                    Vector2 at = Player.Center + new Vector2(-_dir * (length * 0.5f + SmearTuck), Main.rand.NextFloat(-6f, 6f));
                    SoAImpactFx.Smear(at, length, SmearHeight, _dir, Color.White, SmearTail, 9, delta * 0.3f);
                }
            }
            else
            {
                // Наискосок и вертикально горизонтальный штрих смотрелся бы поперёк пути — тонкие
                // струи по ходу движения
                for (int k = 0; k < points; k++)
                {
                    Vector2 at = Player.Center - delta * (k / (float)points) + Main.rand.NextVector2Circular(8f, 8f);
                    SoAParticles.SpawnStreak(at, -forward * Main.rand.NextFloat(2f, 5f), Color.Lerp(Color.White, SmearTail, Main.rand.NextFloat()),
                        2f, gravity: 0f, life: Main.rand.Next(10, 16), lengthPerSpeed: 3f);
                }
            }
        }

        // Остановка: на грунте ноги тормозят о песок, как король в конце рывка
        private void EndDash()
        {
            _speed = 0f;
            if (!GroundUnder(Player.Bottom))
                return;
            Vector2 feet = Player.Bottom + new Vector2(_dir * 6f, -2f);
            Color dust = King_crab.DustTone(feet + new Vector2(0f, 8f));
            SoundEngine.PlaySound(SoundID.Dig with { Volume = 0.4f, Pitch = 0.2f }, feet);
            SoAParticles.SpawnPuff(feet - new Vector2(0f, 6f), new Vector2(_dir * 0.8f, -0.3f), dust, 2, 0.6f, 26, drag: 0.93f);
            for (int i = 0; i < 4; i++)
                SoAParticles.SpawnGrain(feet, new Vector2(_dir * Main.rand.NextFloat(0.5f, 2.5f), -Main.rand.NextFloat(1f, 3f)),
                    Color.Lerp(dust, Color.White, 0.3f), Main.rand.Next(16, 26));
        }

        private static void Foam(Vector2 at, int dir, int count)
        {
            for (int i = 0; i < count; i++)
            {
                Dust d = Dust.NewDustPerfect(at + Main.rand.NextVector2Circular(6f, 10f), DustID.Water,
                    new Vector2(dir * Main.rand.NextFloat(1f, 3.5f), Main.rand.NextFloat(-2f, 1f)));
                d.scale = Main.rand.NextFloat(0.9f, 1.3f);
            }
        }
    }
}
