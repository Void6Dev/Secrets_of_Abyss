using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.Graphics.Shaders;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Players;
using SoADev.Content.Items.Weapons;
using SoADev.Content.NPCs.Bosses.KingCrab;

namespace SoADev.Content.Projectiles
{
    // Эффекты посоха краба-мага в одном месте: светящаяся сфера навершия, вспышка залпа,
    // дуга воды из навершия в лужу, сама лужа заряда (SoADev:StaffPool) и всплески попаданий.
    // Цвета — вода столба мага (тот же uColor) и пена прилива, как у короля и Регалии.
    // ModSystem — только ради выгрузки маски сферы
    public class CrabStaffFx : ModSystem
    {
        public static readonly Color Water = new(120, 200, 255);

        // ---------- СФЕРА НАВЕРШИЯ ----------
        // Сфера ищется в спрайте по цвету: голубые пиксели. Перерисуют спрайт — свечение и
        // точка вылета пузырей поедут за сферой сами. Так же ищется хвост древка (крайний
        // правый столбец): за него посох держат. Пока спрайт не прочитан (сервер) —
        // точки нынешнего спрайта
        private static readonly Vector2 DefaultSize = new(42f, 20f);
        private static readonly Vector2 DefaultOrb = new(5.9f, 9.7f);
        private static readonly Vector2 DefaultTail = new(42f, 14f);
        private static Texture2D _maskSource;
        private static Texture2D _orbMask;
        private static Vector2 _orbCenter = DefaultOrb;
        private static Vector2 _tail = DefaultTail;

        private static bool IsOrbPixel(Color c) => c.A > 40 && c.B > 140 && c.B > c.R + 50;

        private static Texture2D StaffTexture => TextureAssets.Item[ModContent.ItemType<CrabMageStaff>()].Value;

        // Сфера без света мира: только её пиксели в родных цветах, остальное прозрачно.
        // Рисуется поверх спрайта с той же раскладкой — посох светится и в тёмной пещере
        public static Texture2D OrbMask
        {
            get
            {
                EnsureOrb();
                return _orbMask;
            }
        }

        // Центр сферы в пикселях спрайта (как он лежит в файле, без отражения)
        public static Vector2 OrbInSprite
        {
            get
            {
                EnsureOrb();
                return _orbCenter;
            }
        }

        // Конец древка в пикселях спрайта: правый край, середина толщины последних столбцов
        public static Vector2 TailInSprite
        {
            get
            {
                EnsureOrb();
                return _tail;
            }
        }

        private static void EnsureOrb()
        {
            if (Main.dedServ)
                return;
            Texture2D source = StaffTexture;
            if (source == _maskSource && _orbMask != null && !_orbMask.IsDisposed)
                return;

            int w = source.Width;
            var pixels = new Color[w * source.Height];
            source.GetData(pixels);

            int maxX = -1;
            for (int i = 0; i < pixels.Length; i++)
                if (pixels[i].A > 0)
                    maxX = Math.Max(maxX, i % w);
            float tailY = 0f;
            int tailCount = 0;

            Vector2 sum = Vector2.Zero;
            int count = 0;
            for (int i = 0; i < pixels.Length; i++)
            {
                int x = i % w;
                if (pixels[i].A > 0 && x >= maxX - 1)
                {
                    tailY += i / w + 0.5f;
                    tailCount++;
                }
                if (IsOrbPixel(pixels[i]))
                {
                    sum += new Vector2(x + 0.5f, i / w + 0.5f);
                    count++;
                }
                else
                {
                    pixels[i] = Color.Transparent;
                }
            }
            _orbCenter = count > 0 ? sum / count : DefaultOrb;
            _tail = tailCount > 0 ? new Vector2(maxX + 1, tailY / tailCount) : DefaultTail;
            _orbMask?.Dispose();
            _orbMask = new Texture2D(source.GraphicsDevice, w, source.Height);
            _orbMask.SetData(pixels);
            _maskSource = source;
        }

        public override void PostSetupContent()
        {
            if (!Main.dedServ)
                CrabStaffSounds.Preload();
        }

        public override void Unload()
        {
            Texture2D mask = _orbMask;
            _orbMask = null;
            _maskSource = null;
            if (mask != null)
                Main.QueueMainThreadAction(mask.Dispose);
        }

        // ---------- ПОСОХ В РУКЕ ----------
        // Посох рисует и водит CrabStaffHoldout; он же каждый тик пишет, где сфера.
        // Держателя нет (сервер, первый тик) — сфера впереди кисти по прицелу
        public static Vector2 OrbWorld(Player player)
        {
            var staff = player.GetModPlayer<CrabMageStaffPlayer>();
            if (staff.HoldoutActive)
                return staff.OrbPosition;
            Vector2 aim = player.itemRotation.ToRotationVector2() * player.direction;
            return player.MountedCenter + aim * 30f;
        }

        // ---------- КРУГ РУН ----------
        // SigilPass в TideSpear.fx. center — центр круга, angle — ось, вдоль которой круг
        // сплющен (ось посоха — круг вокруг навершия; π/2 — круг лежит на грунте), squash —
        // сплющивание, spin — обороты, charge 0..1 — сколько рун горит, appear 0..1 —
        // прочерченная доля, flare 0..1 — вспышка и распад, half: 0 весь, 1 дальняя половина,
        // 2 ближняя. Вызывать внутри BeginPixelImmediate/EndPixelBatch
        public static void DrawSigil(Vector2 center, float angle, float radius, float squash, float spin, float charge,
            float appear, float flare, int half, bool star, float opacity)
        {
            if (appear <= 0f || flare >= 1f || opacity <= 0f)
                return;
            MiscShaderData shader = GameShaders.Misc["SoADev:StaffSigil"];
            shader.Shader.Parameters["uA"]?.SetValue(new Vector4(radius, squash, spin, charge));
            shader.Shader.Parameters["uB"]?.SetValue(new Vector4(appear, flare, half, star ? 1f : 0f));
            shader.Shader.Parameters["uC"]?.SetValue(new Vector4(opacity, 0f, 0f, 0f));
            float extent = radius * 1.5f + 8f;
            TideSpearFx.DrawRegion(shader, center - new Vector2(extent), new Vector2(extent * 2f), center, angle, spin * 0.37f % 1f);
        }

        // Посох, лежащий в мире: сфера светится и без руки
        public static void DrawDroppedOrb(SpriteBatch sb, Item item, float rotation, float scale)
        {
            Texture2D tex = StaffTexture;
            Vector2 center = item.Bottom - new Vector2(0f, tex.Height / 2f) - Main.screenPosition;
            sb.Draw(OrbMask, center, null, Color.White * 0.85f, rotation, tex.Size() / 2f, scale, SpriteEffects.None, 0f);
            float pulse = 0.5f + 0.5f * MathF.Sin(Main.GlobalTimeWrappedHourly * 3f + item.whoAmI);
            Vector2 orb = (OrbInSprite - tex.Size() / 2f).RotatedBy(rotation) * scale;
            Texture2D soft = SoAVfx.SoftGlow;
            sb.Draw(soft, center + orb, null, SoAVfx.Additive(Water) * (0.2f + 0.1f * pulse), 0f, soft.Size() / 2f,
                (20f + 4f * pulse) / soft.Width, SpriteEffects.None, 0f);
        }

        // ---------- ЗАЛП ----------
        // Навершие выплёвывает пузыри: пенная вспышка, брызги веером по ходу, блик
        public static void VolleyFx(Vector2 orb, Vector2 dir)
        {
            if (Main.dedServ)
                return;
            SoAImpactFx.Burst(orb, 30f, King_crab.FoamCore, King_crab.FoamRim, 6);
            TideSpearFx.SpraySplash(orb, dir, 4, 3, 5.5f, 0.45f);
            SoAParticles.SpawnGlint(orb, TideSpearFx.Foam, 16f, 8);
            SoAParticles.AddLight(orb, Water, 0.9f, 8);
        }

        // ---------- ДУГА ВОДЫ ----------
        // Капля летит из навершия по дуге и падает в лужу. Частицы двигает SoAParticles
        // (тяжесть 0.28 и сопротивление 0.99 за тик), поэтому скорость считаем под эту механику:
        // v_k = D·v_{k-1} + D·g, путь за n тиков = v0·S + g·D/(1-D)·(n - S), S = Σ D^k.
        // Цель — чуть под поверхностью: долетев, капля упирается в грунт и гаснет сама
        private const float DropGravity = 0.28f;
        private const float DropDrag = 0.99f;

        public static void ArcDroplet(Vector2 from, Vector2 to, float power)
        {
            if (Main.dedServ)
                return;
            to += new Vector2(Main.rand.NextFloatDirection() * (6f + 10f * power), 4f);
            float distance = Vector2.Distance(from, to);
            int ticks = (int)MathHelper.Clamp(distance / (7f + 4f * power), 12f, 44f);
            float sum = DropDrag * (1f - MathF.Pow(DropDrag, ticks)) / (1f - DropDrag);
            float fall = DropGravity * DropDrag / (1f - DropDrag) * (ticks - sum);
            Vector2 velocity = new((to.X - from.X) / sum, (to.Y - from.Y - fall) / sum);
            Color color = Main.rand.NextBool(3) ? TideSpearFx.Foam : Color.Lerp(Water, TideSpearFx.Crest, Main.rand.NextFloat());
            SoAParticles.SpawnDroplet(from + Main.rand.NextVector2Circular(3f, 3f), velocity, color,
                Main.rand.NextBool(4) ? 4f : 2f, (int)(ticks * 1.6f));
        }

        // ---------- ЛУЖА ЗАРЯДА ----------
        // Горб кипящей воды на грунте (PoolPass в CrabGeyser.fx). columnHalfWidth — полуширина
        // будущего столба: горб чуть шире, по сторонам место под рябь. power 0..1 — заряд,
        // drain 0..1 — слив. Вызывать внутри BeginAlphaImmediate/EndAdditive
        private const float MoundFrac = 0.27f;     // как в шейдере
        private const float PoolHeightPx = 44f;

        public static void DrawPool(Vector2 ground, float columnHalfWidth, float power, float drain, float opacity = 1f)
        {
            if (opacity <= 0f || drain >= 1f)
                return;
            float width = MathF.Round(columnHalfWidth * 1.15f / MoundFrac / 2f) * 2f;
            Vector2 size = new(width, PoolHeightPx);
            MiscShaderData shader = GameShaders.Misc["SoADev:StaffPool"];
            shader.UseOpacity(opacity);
            shader.UseColor(Water);
            shader.Shader.Parameters["uRise"]?.SetValue(MathHelper.Clamp(power, 0f, 1f));
            shader.Shader.Parameters["uFall"]?.SetValue(MathHelper.Clamp(drain, 0f, 1f));
            shader.Shader.Parameters["uSizePx"]?.SetValue(size);
            shader.Shader.Parameters["uWorldX"]?.SetValue(ground.X);
            shader.Apply();
            Texture2D tex = SoAVfx.Quad;
            Vector2 topLeft = ground - new Vector2(size.X / 2f, size.Y);
            topLeft = new Vector2(MathF.Floor(topLeft.X / 2f) * 2f, MathF.Floor(topLeft.Y / 2f) * 2f);
            Main.EntitySpriteDraw(tex, topLeft - Main.screenPosition, null, Color.White, 0f, Vector2.Zero,
                size / tex.Size(), SpriteEffects.None, 0);
        }

        // ---------- ПОПАДАНИЯ ----------
        // Всплеск по ходу удара: пузырь лопнул о врага, столб подбросил врага
        public static void HitSplash(Vector2 at, Vector2 dir, float size, bool heavy)
        {
            if (Main.dedServ)
                return;
            TideSpearFx.Impact(at, dir.ToRotation(), size, heavy, heavy ? 16 : 12);
            TideSpearFx.SpraySplash(at, dir, heavy ? 5 : 3, heavy ? 4 : 2, heavy ? 7f : 5f, 0.6f);
        }
    }
}
