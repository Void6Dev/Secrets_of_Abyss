using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;
using SoADev.Content.Buffs;

namespace SoADev.Common.Players
{
    // Пиявочная настойка (LeechTincture): StealFraction нанесённого урона возвращается здоровьем,
    // но не больше MaxPerSecond в секунду, чтобы быстрое и позднее оружие не делало игрока бессмертным.
    // Правила ванильного вампиризма: не лечит с манекенов, призванных статуями и под Лунным укусом,
    // тратит общий запас Player.lifeSteal. Удар считает только клиент того, кто бил
    public class LeechTincturePlayer : ModPlayer
    {
        public const float StealFraction = 0.05f;
        public const int MaxPerSecond = 4;

        private const int FlushTicks = 30;          // раз в полсекунды: одно число вместо россыпи единиц
        private const int CritterLife = 5;
        private const int DrainDrops = 4;
        private const int DropGap = 3;              // капли вылетают друг за другом
        private const float DropSpeed = 14f;
        private static readonly SoundStyle DrainGulp = new("SoADev/Assets/Sounds/Swamp/LeechGulp", 1, 2) { Volume = 0.18f, Pitch = 0.35f, PitchVariance = 0.15f, MaxInstances = 1 };
        private static readonly Color Blood = new(240, 28, 76);
        private static readonly Color BloodDark = new(168, 14, 60);

        // Капля крови на пути от раны к герою. Возраст меньше нуля — ещё не вылетела
        private struct Drop
        {
            public Vector2 From, Bend;
            public int Age, Life;
            public bool First;
        }

        private readonly List<Drop> _drops = new();

        private float _stolen;                      // выпито, но ещё не вылечено
        private float _room = MaxPerSecond;         // сколько ещё можно выпить сейчас
        private int _flushTimer;
        private Vector2 _lastWound;

        public override void PostUpdateBuffs()
        {
            if (Player.whoAmI != Main.myPlayer)
                return;

            if (!Player.HasBuff<LeechTinctureBuff>())
            {
                _stolen = 0f;
                return;
            }

            _room = Math.Min(MaxPerSecond, _room + MaxPerSecond / 60f);
            if (++_flushTimer < FlushTicks)
                return;
            _flushTimer = 0;

            int heal = (int)_stolen;
            if (heal <= 0)
                return;
            _stolen -= heal;
            Player.Heal(heal);
            DrainFx();
        }

        public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone)
        {
            if (Player.whoAmI != Main.myPlayer || !Player.HasBuff<LeechTinctureBuff>() || !CanDrain(target))
                return;
            // На полном здоровье впрок не копим
            if (Player.statLife >= Player.statLifeMax2 || Player.moonLeech || Player.lifeSteal <= 0f)
                return;

            float drained = Math.Min(damageDone * StealFraction, _room);
            _room -= drained;
            _stolen += drained;
            Player.lifeSteal -= drained;
            _lastWound = target.Center;
        }

        private static bool CanDrain(NPC npc) =>
            npc.canGhostHeal && !npc.immortal && !npc.friendly && npc.lifeMax > CritterLife;

        // Капли крови дугами летят от раны к герою
        private void DrainFx()
        {
            if (Main.dedServ)
                return;

            Vector2 path = Player.Center - _lastWound;
            Vector2 side = path.SafeNormalize(Vector2.UnitX).RotatedBy(MathHelper.PiOver2);
            int life = Math.Clamp((int)(path.Length() / DropSpeed), 14, 40);
            for (int i = 0; i < DrainDrops; i++)
            {
                float bend = (i % 2 == 0 ? 1f : -1f) * Main.rand.NextFloat(24f, 60f);
                _drops.Add(new Drop { From = _lastWound, Bend = side * bend, Age = -i * DropGap, Life = life, First = i == 0 });
            }
            SoAParticles.SpawnGlow(_lastWound, Vector2.Zero, Blood, 90f, 24f, 14);
        }

        public override void PostUpdate()
        {
            for (int i = _drops.Count - 1; i >= 0; i--)
            {
                Drop drop = _drops[i];
                if (++drop.Age >= drop.Life || Player.dead)
                {
                    _drops.RemoveAt(i);
                    if (drop.First && !Player.dead)
                        SoundEngine.PlaySound(DrainGulp, Player.Center);
                    SoAParticles.SpawnGlow(Player.Center, Player.velocity, Blood * 0.8f, 40f, 120f, 16);
                    continue;
                }
                _drops[i] = drop;
                if (drop.Age < 0)
                    continue;

                // Цель берём живую: герой бежит, капля догоняет. Разгоняется к концу пути
                float t = drop.Age / (float)drop.Life;
                t *= t;
                Vector2 at = Vector2.Lerp(drop.From, Player.Center, t) + drop.Bend * MathF.Sin(t * MathHelper.Pi);
                SoAParticles.SpawnGlow(at, Vector2.Zero, Blood * 0.7f, 36f, 10f, 9);
                SoAParticles.SpawnBloodDrop(at, Vector2.Zero, Blood, 4f, 7, 0f);
                SoAParticles.SpawnBloodDrop(at + Main.rand.NextVector2Circular(3f, 3f), Main.rand.NextVector2Circular(0.4f, 0.4f), BloodDark, 2f, 16, 0.06f);
            }
        }

        // Убит снарядом — PostUpdate уже не позовут: капли долетали бы через полмира после возрождения
        public override void UpdateDead() => _drops.Clear();
    }
}
