using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Utils;
using SoADev.Content.NPCs.Enemies;

namespace SoADev.Content.Projectiles.Harpooner
{
    // Показ гарпуна. Только клиент.
    //   • Верёвка — верлет от дула до кольца на хвосте: при выстреле волной догоняет гарпун,
    //     в полёте и на возврате провисает и вьётся, в воде тонет медленнее. Натягивается со звоном —
    //     дрожит струной и стряхивает воду; пока тянут, с неё капает. Ложится на грунт, а не в него.
    //   • Рисунок витков привязан к гарпунному концу: верёвка видимо бежит — вытравливается из ружья,
    //     уходит в него, когда гарпунщик сматывает её или подтягивается сам.
    //   • В полёте — шлейф из прошлых положений; воткнувшись, гарпун дрожит в стене.
    //   • В игроке — кровь каплями; вырванный рывком — верёвка хлещет
    public partial class HarpoonerHarpoon
    {
        private const int TrailLength = 5;
        private const int QuiverTicks = 30;

        private HarpoonRope _rope;
        private int _shownState = -1;
        private int _stuckTicks = QuiverTicks;

        public override void SetStaticDefaults()
        {
            ProjectileID.Sets.TrailCacheLength[Type] = TrailLength;
            ProjectileID.Sets.TrailingMode[Type] = 2;
        }

        // Воткнулся — дрожит, затухая
        private float DrawnRotation => State == StateStuck && _stuckTicks < QuiverTicks
            ? Projectile.rotation + (float)Math.Sin(_stuckTicks * 1.9f) * 0.16f * (float)Math.Exp(-_stuckTicks / 6f)
            : Projectile.rotation;

        // Натянута, когда за неё тянут (игрок на крючке) или по ней подтягиваются
        private bool Taut(DrownedHarpooner owner) => State == StateHooked
            || State == StateStuck && owner.State == DrownedHarpooner.HState.Reel;

        private void UpdateVisuals(DrownedHarpooner owner, Vector2 hand)
        {
            if (State == StateStuck && _stuckTicks < QuiverTicks)
                _stuckTicks++;

            bool taut = Taut(owner);
            _rope ??= new HarpoonRope();

            // Сколько верёвки вытравлено (в долях от расстояния дуло — хвост) и насколько она тяжела:
            // летящий гарпун тянет её за собой почти прямо, на возврате и в покое она провисает
            float slack = taut ? 0.985f : State switch
            {
                StateFly => 1.02f,
                StateReturn => 1.15f,
                _ => 1.05f
            };
            float weight = taut ? 0.05f : State == StateFly ? 0.1f : 0.3f;
            // После ИИ гарпун ещё сдвинется на скорость: верёвка кончается там, где его нарисуют
            _rope.Update(hand, Tail + Projectile.velocity, slack, weight, taut);

            if (State != _shownState)
            {
                OnStateShown(_shownState, State, owner);
                _shownState = State;
            }

            if (State == StateHooked)
            {
                // Кровь из-под гарпуна; верёвка бежит через руки — с неё каплет
                if (Age % 14 == 0)
                    Dust.NewDust(Projectile.Center - new Vector2(3f), 6, 6, DustID.Blood, 0f, 0.5f);
                if (Main.rand.NextBool(5))
                    DripFromRope();
            }
            else if (taut && Main.rand.NextBool(7))
            {
                DripFromRope();
            }
        }

        private void OnStateShown(int from, int to, DrownedHarpooner owner)
        {
            switch (to)
            {
                case StateStuck:
                    _stuckTicks = 0;
                    if (Taut(owner))
                        Twang(3.2f);
                    break;
                case StateHooked:
                    Twang(3.5f);
                    break;
                case StateReturn when from == StateHooked:
                    // Вырвали рывком или сбили гарпунщика: верёвка хлещет, гарпун выходит с кровью
                    Twang(6f);
                    for (int i = 0; i < 6; i++)
                        Dust.NewDust(Projectile.Center - new Vector2(4f), 8, 8, DustID.Blood,
                            Main.rand.NextFloat(-2f, 2f), Main.rand.NextFloat(-3f, -1f));
                    break;
            }
        }

        private void Twang(float strength) => _rope.Twang(strength);

        private void DripFromRope() => _rope.Drip();

        public override bool PreDraw(ref Color lightColor)
        {
            DrownedHarpooner owner = Owner;
            if (owner != null && _rope != null)
                _rope.Draw();

            Texture2D tex = TextureAssets.Projectile[Type].Value;
            float rotation = DrawnRotation;
            SpriteEffects fx = Math.Cos(rotation) < 0 ? SpriteEffects.FlipVertically : SpriteEffects.None;

            // Шлейф: только в полёте — гарпун режет воздух/воду
            if (State == StateFly)
            {
                for (int i = TrailLength - 1; i >= 1; i--)
                {
                    Vector2 old = Projectile.oldPos[i] + Projectile.Size / 2f;
                    if (Projectile.oldPos[i] == Vector2.Zero)
                        continue;
                    float fade = (1f - i / (float)TrailLength) * 0.45f;
                    Color c = Lighting.GetColor(old.ToTileCoordinates()) * fade;
                    Main.EntitySpriteDraw(tex, (old - Main.screenPosition).Floor(), null, c, Projectile.oldRot[i],
                        tex.Size() / 2f, 1f, fx, 0);
                }
            }

            Main.EntitySpriteDraw(tex, (Projectile.Center - Main.screenPosition).Floor(), null, lightColor, rotation,
                tex.Size() / 2f, 1f, fx, 0);
            return false;
        }
    }
}
