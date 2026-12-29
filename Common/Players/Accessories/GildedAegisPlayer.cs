using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Common.Players
{
    // «Золочёная эгида» на струе: золотая обводка вокруг персонажа ровно на время неуязвимости —
    // пока бьёт струя и ещё ShellfishCrownPlayer.IFrameTail тиков после неё, гаснет вместе с ней.
    // У одной Крабьей короны обводки нет: это знак апгрейда.
    //
    // Обводка — ванильный приём обводки головы на карте (LegacyPlayerRenderer.CreateOutlines):
    // все слои персонажа (тело, броня, крылья, оружие в руке) ещё раз со сдвигом на арт-пиксель
    // в четыре стороны, шейдером «только цвет», под оригиналом. Сверху светлое золото, по бокам
    // среднее, снизу тёмное — как металл на спрайте эгиды.
    //
    // Состояние струи знает только владелец, поэтому обводку зажигает снаряд-эффект
    // ShellfishCrownDashFx (MarkJet): он приходит по сети, и обводку видят все игроки
    public class GildedAegisPlayer : ModPlayer
    {
        private const float Step = 2f; // один арт-пиксель
        private static readonly Color Light = new(255, 224, 153);
        private static readonly Color Mid = new(255, 194, 55);
        private static readonly Color Dark = new(200, 109, 4);
        private static readonly (Vector2 Offset, Color Color)[] Ring =
        {
            (new Vector2(0f, Step), Dark),
            (new Vector2(-Step, 0f), Mid),
            (new Vector2(Step, 0f), Mid),
            (new Vector2(0f, -Step), Light),
        };

        private readonly List<DrawData> _copy = new();
        private float _glow;   // 1 — струя бьёт, к концу хвоста неуязвимости 0
        private bool _marked;

        // Снаряд-эффект струи: эгида надета и струя бьёт в этом тике
        public void MarkJet()
        {
            _glow = 1f;
            _marked = true;
            if (!Main.dedServ && Main.rand.NextBool(2))
            {
                // Золотые искры с края — отлетают назад и гаснут
                Dust d = Dust.NewDustDirect(Player.position - new Vector2(4f), Player.width + 8, Player.height + 8, DustID.Enchanted_Gold);
                d.velocity = -Player.velocity * 0.15f + Main.rand.NextVector2Circular(0.8f, 0.8f);
                d.noGravity = true;
                d.scale = Main.rand.NextFloat(0.6f, 0.95f);
            }
        }

        public override void PostUpdate()
        {
            if (!_marked)
                _glow = Math.Max(0f, _glow - 1f / ShellfishCrownPlayer.IFrameTail);
            _marked = false;
        }

        public override void TransformDrawData(ref PlayerDrawSet drawInfo)
        {
            if (_glow <= 0f || drawInfo.shadow != 0f || drawInfo.headOnlyRender || Player.invis || Player.dead)
                return;

            // Хвост гаснет плавно (квадрат), под конец ещё и мигает — неуязвимость кончается
            float a = _glow * _glow;
            if (_glow < 0.5f && (int)(Main.GlobalTimeWrappedHourly * 30f) % 2 == 0)
                a *= 0.5f;
            float shimmer = 0.9f + 0.1f * MathF.Sin(Main.GlobalTimeWrappedHourly * 18f);

            List<DrawData> cache = drawInfo.DrawDataCache;
            _copy.Clear();
            _copy.AddRange(cache);
            cache.Clear();
            int colorOnly = ContentSamples.CommonlyUsedContentSamples.ColorOnlyShaderIndex;
            foreach ((Vector2 offset, Color color) in Ring)
            {
                Color c = color * (a * shimmer);
                foreach (DrawData data in _copy)
                {
                    DrawData outline = data;
                    outline.position += offset;
                    outline.shader = colorOnly;
                    outline.color = c * (data.color.A / 255f);
                    cache.Add(outline);
                }
            }
            cache.AddRange(_copy);
        }
    }
}
