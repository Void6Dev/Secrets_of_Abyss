using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using System.Threading;
using Terraria;
using Terraria.DataStructures;
using Terraria.IO;

namespace SoADev.Dev.RoomDoors
{
    // Второй мир в памяти. Игра обращается к тайлам через TileData<T>.ptr — обычный указатель, поэтому мир
    // можно подменить целиком: рядом лежит такой же по размеру пустой набор, и Exchange меняет их местами вместе
    // со всем, что привязано к координатам (сундуки, таблички, сущности блоков, существа, снаряды, вещи,
    // жидкости, таймеры проводов). Ничего не копируется и не грузится — отсюда мгновенный вход.
    //
    // Размер тот же, поэтому карта, секции, глубины и проверки границ остаются верными. Память второго
    // набора система отдаёт только под те страницы, до которых дотронулись, — под комнату, а не под весь мир.
    //
    // Пока идёт запись мира, подменять его нельзя: сохранение читает тайлы из своего потока. Обмен берёт
    // тот же замок, что и WorldFile.SaveWorld
    internal static class SecondWorld
    {
        private const BindingFlags Any = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly List<Slot> _slots = [];
        private static object _saveLock;
        private static volatile bool _active;

        // Сейчас вместо настоящего мира подставлен второй
        public static bool Active => _active;

        // Мир как раз записывается на диск: лучше подождать тик-другой, чем вставать на замке
        public static bool Busy
        {
            get
            {
                if (!Monitor.TryEnter(SaveLock))
                    return true;
                Monitor.Exit(SaveLock);
                return false;
            }
        }

        public static void Enter()
        {
            lock (SaveLock)
            {
                if (!_active)
                    Exchange();
            }
        }

        public static void Leave()
        {
            lock (SaveLock)
            {
                if (_active)
                    Exchange();
            }
        }

        // Мир закрыт: второй набор больше не нужен, у следующего мира размер может быть другим
        public static void Release()
        {
            Leave();
            foreach (Slot slot in _slots)
                slot.Free();
            _slots.Clear();
        }

        private static object SaveLock => _saveLock ??= Field(typeof(WorldFile), "IOLock").GetValue(null);

        private static void Exchange()
        {
            if (_slots.Count == 0)
                _slots.AddRange(Allocate());    // всё, что может не найтись, падает здесь, до первой подмены
            foreach (Slot slot in _slots)
                slot.Swap();
            _active = !_active;
        }

        private static List<Slot> Allocate()
        {
            var slots = new List<Slot>
            {
                new FieldSlot(typeof(Main), nameof(Main.chest), new Chest[Main.chest.Length]),
                new FieldSlot(typeof(Main), nameof(Main.sign), new Sign[Main.sign.Length]),
                new FieldSlot(typeof(Main), nameof(Main.npc), Filled(Main.npc.Length, i => new NPC { whoAmI = i })),
                new FieldSlot(typeof(Main), nameof(Main.item), Filled(Main.item.Length, i => new Item { whoAmI = i })),
                new FieldSlot(typeof(Main), nameof(Main.projectile), Filled(Main.projectile.Length, i => new Projectile { whoAmI = i })),
                new FieldSlot(typeof(Main), nameof(Main.projectileIdentity), NoIdentities()),
                new FieldSlot(typeof(Main), nameof(Main.liquid), Filled(Main.liquid.Length, _ => new Liquid())),
                new FieldSlot(typeof(Main), nameof(Main.liquidBuffer), Filled(Main.liquidBuffer.Length, _ => new LiquidBuffer())),
                new FieldSlot(typeof(Liquid), nameof(Liquid.numLiquid), 0),
                new FieldSlot(typeof(LiquidBuffer), nameof(LiquidBuffer.numLiquidBuffer), 0),
                new FieldSlot(typeof(TileEntity), nameof(TileEntity.ByID), new Dictionary<int, TileEntity>()),
                new FieldSlot(typeof(TileEntity), nameof(TileEntity.ByPosition), new Dictionary<Point16, TileEntity>()),
            };

            foreach (string timers in new[] { "_mechX", "_mechY", "_mechTime" })
                slots.Add(new FieldSlot(typeof(Wiring), timers, new int[((int[])Field(typeof(Wiring), timers).GetValue(null)).Length]));
            slots.Add(new FieldSlot(typeof(Wiring), "_numMechs", 0));

            // Слои тайлов, в том числе заведённые другими модами: каждый подписан на смену размера карты
            var resize = (Action<uint>)Field(typeof(Main).Assembly.GetType("Terraria.TileData", true), "OnSetLength").GetValue(null);
            foreach (Delegate layer in resize.GetInvocationList())
            {
                Type data = layer.Method.DeclaringType.GetGenericArguments().Single();
                slots.Add((Slot)Activator.CreateInstance(typeof(TileSlot<>).MakeGenericType(data)));
            }
            return slots;
        }

        private static FieldInfo Field(Type type, string name)
            => type.GetField(name, Any) ?? throw new MissingFieldException(type.FullName, name);

        private static T[] Filled<T>(int length, Func<int, T> make)
        {
            var array = new T[length];
            for (int i = 0; i < length; i++)
                array[i] = make(i);
            return array;
        }

        private static int[,] NoIdentities()
        {
            var table = new int[Main.projectileIdentity.GetLength(0), Main.projectileIdentity.GetLength(1)];
            for (int owner = 0; owner < table.GetLength(0); owner++)
                for (int id = 0; id < table.GetLength(1); id++)
                    table[owner, id] = -1;
            return table;
        }

        private abstract class Slot
        {
            public abstract void Swap();
            public virtual void Free() { }
        }

        private sealed class FieldSlot(Type owner, string name, object other) : Slot
        {
            private readonly FieldInfo _field = Field(owner, name);
            private object _other = other;

            public override void Swap()
            {
                object current = _field.GetValue(null);
                _field.SetValue(null, _other);
                _other = current;
            }
        }

        // Один слой тайлов (типы, стены, кадры, жидкости…). TileData<T> закрыт, поэтому запись — через его сеттеры
        private sealed class TileSlot<T> : Slot where T : unmanaged, ITileData
        {
            private readonly Action<T[]> _setData;
            private readonly Action<IntPtr> _setPointer;
            private readonly FieldInfo _pin;
            private T[] _data;
            private GCHandle _handle;

            public TileSlot()
            {
                Type store = typeof(Main).Assembly.GetType("Terraria.TileData`1", true).MakeGenericType(typeof(T));
                _pin = Field(store, "handle");
                _setData = store.GetProperty("data", Any).GetSetMethod(true).CreateDelegate<Action<T[]>>();
                _setPointer = PointerSetter(store.GetProperty("ptr", Any).GetSetMethod(true));

                _data = new T[Main.tile.GetData<T>().Length];
                _handle = GCHandle.Alloc(_data, GCHandleType.Pinned);
            }

            // Аргумент сеттера — T*, делегату его не описать без unsafe, а его кнопка «Собрать» в игре не включает
            private static Action<IntPtr> PointerSetter(MethodInfo setter)
            {
                var method = new DynamicMethod("SetTilePointer", null, [typeof(IntPtr)], typeof(Main).Module, true);
                ILGenerator il = method.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Call, setter);
                il.Emit(OpCodes.Ret);
                return method.CreateDelegate<Action<IntPtr>>();
            }

            public override void Swap()
            {
                T[] data = Main.tile.GetData<T>();
                var handle = (GCHandle)_pin.GetValue(null);
                _setData(_data);
                _setPointer(_handle.AddrOfPinnedObject());
                _pin.SetValue(null, _handle);
                _data = data;
                _handle = handle;
            }

            public override void Free()
            {
                _handle.Free();
                _data = null;
            }
        }
    }
}
