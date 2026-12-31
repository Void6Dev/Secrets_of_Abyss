using System;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.DataStructures;

namespace SoADev.Common.Utils
{
    // Анимация предметов по листу кадров, уложенных сверху вниз.
    //
    // Одна строка в SetStaticDefaults — и ванильная отрисовка листает кадры сама везде:
    // в руке, в инвентаре, на земле, в сундуке и магазине. Состояния у экземпляров нет:
    // анимация общая на тип и обновляется игрой раз в тик, поэтому она не ускоряется
    // от числа копий предмета и не замирает там, где никто не вызвал Update.
    //
    // Своя отрисовка (свечение, другой масштаб) берёт кадр и центр отсюда же —
    // так источник правды о скорости и числе кадров один
    public static class ItemAnimations
    {
        // pingPong — кадры идут 0 → N-1 → 0 вместо прыжка с последнего на первый
        public static void Register(int itemType, int frameCount, int ticksPerFrame, bool pingPong = false)
            => Main.RegisterItemAnimation(itemType, new DrawAnimationVertical(ticksPerFrame, frameCount, pingPong));

        // Неровный ритм: своя длительность у каждого кадра (долгий покой, быстрая вспышка).
        // Сумма тиков должна делиться на число кадров, см. UnevenItemAnimation
        public static void Register(int itemType, int[] frameTicks)
            => Main.RegisterItemAnimation(itemType, new UnevenItemAnimation(frameTicks));

        // Кадр, который игра показывает сейчас. Без регистрации — вся текстура
        public static Rectangle Frame(int itemType, Texture2D texture)
            => Main.itemAnimations[itemType]?.GetFrame(texture) ?? texture.Frame();

        // Кадр предмета, лежащего в мире. С ItemID.Sets.AnimatesAsSoul у каждого лежащего предмета
        // свой счётчик (Main.itemFrameCounter), поэтому фаза отличается от инвентарной
        public static Rectangle WorldFrame(int itemType, Texture2D texture, int whoAmI)
            => Main.itemAnimations[itemType]?.GetFrame(texture, Main.itemFrameCounter[whoAmI]) ?? texture.Frame();

        // Центр кадра лежащего предмета в мире, как в Main.DrawItem: кадр стоит низом на низе хитбокса
        public static Vector2 WorldCenter(Item item, Rectangle frame)
            => item.position + new Vector2(item.width / 2f, item.height - frame.Height / 2f);

        // Центр кадра — origin для Draw, чтобы предмет вращался и масштабировался вокруг середины
        public static Vector2 Origin(int itemType, Texture2D texture)
            => Frame(itemType, texture).Size() / 2f;
    }

    public class UnevenItemAnimation : DrawAnimationVertical
    {
        private readonly int[] frameTicks;
        private readonly int loopTicks;

        // У лежащего предмета игра сама сбрасывает счётчик на TicksPerFrame * FrameCount,
        // поэтому средняя длительность обязана быть целой: иначе круг оборвётся раньше последнего кадра
        public UnevenItemAnimation(int[] frameTicks) : base(frameTicks.Sum() / frameTicks.Length, frameTicks.Length)
        {
            this.frameTicks = frameTicks;
            loopTicks = frameTicks.Sum();
            if (loopTicks % frameTicks.Length != 0)
                throw new ArgumentException("The sum of frame ticks must be divisible by the number of frames", nameof(frameTicks));
        }

        public override void Update()
        {
            if (++FrameCounter < frameTicks[Frame])
                return;
            FrameCounter = 0;
            Frame = (Frame + 1) % FrameCount;
        }

        public override Rectangle GetFrame(Texture2D texture, int frameCounterOverride = -1)
        {
            int shownFrame = frameCounterOverride == -1 ? Frame : FrameAt(frameCounterOverride);
            Rectangle frame = texture.Frame(1, FrameCount, 0, shownFrame);
            frame.Height -= 2; // как у ванильной анимации: нижние 2 px кадра пустые
            return frame;
        }

        private int FrameAt(int tick)
        {
            tick %= loopTicks;
            int frame = 0;
            while (tick >= frameTicks[frame])
                tick -= frameTicks[frame++];
            return frame;
        }
    }
}
