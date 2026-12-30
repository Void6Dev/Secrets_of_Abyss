using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using SoADev.Common.Utils;

namespace SoADev.Content.Projectiles
{
    // Нота Подозрительно выглядящей флейты: звучит как обычная, но всплывает амогусом и перебирает ногами.
    // Цвет задаёт высота ноты, поэтому у всех он один и тот же. Лист: столбцы — шаг, строки — цвет.
    // ai[2] — номер ноты песни + 1: пока нота длится, она отстукивает под себя бит (SuspiciousSong), а шагают
    // все амогусы по восьмым песни, в ногу. 0 — песни нет (куплет у алтаря)
    public class SuspiciousNote : FluteNote
    {
        private const int Steps = 2;
        private const int Colors = 6;
        private const int StepTicks = 12;   // без песни

        // Они крупнее нот: поднимаются быстрее и расходятся веером, иначе слипаются в столб
        private const float Rise = -0.75f;
        private static readonly float[] Fan = { 0.3f, -0.3f, 0.75f, -0.75f };

        private bool InSong => Projectile.ai[2] >= 1f && Projectile.ai[2] <= SuspiciousSong.Notes.Length;
        private SuspiciousSong.Note Note => SuspiciousSong.Notes[(int)Projectile.ai[2] - 1];
        protected override string Tune => InSong ? "SoADev/SuspiciousSong" : null;   // иначе на разгоне выходит каша
        private float Drift => Fan[Projectile.identity % Fan.Length];

        public override string Texture => "SoADev/Content/Projectiles/SuspiciousNote";

        public override void AI()
        {
            base.AI();
            if (InSong && Age < Note.Ticks)
                SuspiciousSong.Beat(Note.Start + Age, Projectile.Center);
            Projectile.position += new Vector2(Drift, Rise);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            Texture2D tex = TextureAssets.Projectile[Type].Value;
            int color = (Semitone % Colors + Colors) % Colors;
            int step = InSong ? SuspiciousSong.StepAt(Note.Start + Age) : Age / StepTicks;
            Rectangle frame = tex.Frame(Steps, Colors, step % Steps, color);
            SpriteEffects facing = Drift > 0f ? SpriteEffects.None : SpriteEffects.FlipHorizontally;
            Main.EntitySpriteDraw(tex, ScreenSpot, frame, Color.White * Fade, 0f, frame.Size() / 2f, 1f, facing);
            return false;
        }
    }
}
