using System;
using System.Reflection;
using Terraria;
using Terraria.ModLoader;

namespace SoADev.Common.Systems
{
    // Совместимость с модами Фаргоса (Mutant Mod 3.4, Souls 2.0). Ссылок на них нет, всё через отражение:
    // без Фаргоса или после смены его кода система молчит, остальной мод работает как обычно.
    //   Инста-бомбы стирают клетки сами и замки мода не спрашивают: сквозь запертый дом, корабль
    //   и арену Скитальца проходила бы шахта. Бомбы «снести всё» (Galactic Reformer, Universal Collapse)
    //   не трогаем: они сносят и храм с данжем, это их смысл.
    //   Eternity Mode отменяет кровавую луну, пока в мире не убит ни один босс. Первая ночь открытого
    //   глаза приходит как раз тогда и сгорала бы в ту же секунду.
    // Порядок загрузки (мы после Фаргоса) задан sortAfter в build.txt: на нём держатся
    // пустое глубокое море, камень портала вместо червоточин и пропуск возрождения
    public class FargoCompat : ModSystem
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private delegate bool OrigOkayToDestroy(int x, int y, bool bypassVanillaCanPlace);
        private delegate bool HookOkayToDestroy(OrigOkayToDestroy orig, int x, int y, bool bypassVanillaCanPlace);
        private delegate void OrigClear(int x, int y, bool sendData, bool keepWires);
        private delegate void HookClear(OrigClear orig, int x, int y, bool sendData, bool keepWires);
        private delegate void OrigUpdateWorld(ModSystem self);
        private delegate void HookUpdateWorld(OrigUpdateWorld orig, ModSystem self);

        private static GlobalTile[] _tileLocks = [];
        private static GlobalWall[] _wallLocks = [];
        private static Func<bool> _getMoonAllowed;
        private static Action<bool> _setMoonAllowed;

        public override void Load()
        {
            if (ModLoader.TryGetMod("Fargowiltas", out Mod mutant))
                GuardLockedPlaces(mutant);
            if (ModLoader.TryGetMod("FargowiltasSouls", out Mod souls))
                KeepOpenEyeNight(souls);
        }

        public override void PostSetupContent()
        {
            _tileLocks = [.. Mod.GetContent<GlobalTile>()];
            _wallLocks = [.. Mod.GetContent<GlobalWall>()];
        }

        public override void Unload()
        {
            _tileLocks = [];
            _wallLocks = [];
            _getMoonAllowed = null;
            _setMoonAllowed = null;
        }

        // ---------- запертые места ----------

        private void GuardLockedPlaces(Mod mutant)
        {
            MethodInfo okay = mutant.Code.GetType("Fargowiltas.Content.Projectiles.FargoGlobalProjectile")
                ?.GetMethod("OkayToDestroyTileAt", Any, [typeof(int), typeof(int), typeof(bool)]);
            MethodInfo clear = mutant.Code.GetType("Fargowiltas.Content.Items.Tiles.FargoGlobalTile")
                ?.GetMethod("ClearEverything", Any, [typeof(int), typeof(int), typeof(bool), typeof(bool)]);
            if (okay == null || clear == null)
            {
                Mod.Logger.Warn("Взрывчатка Fargo's Mutant Mod изменилась: запертые места от неё не защищены");
                return;
            }
            MonoModHooks.Add(okay, (HookOkayToDestroy)OkayToDestroy);
            MonoModHooks.Add(clear, (HookClear)Clear);
        }

        private static bool OkayToDestroy(OrigOkayToDestroy orig, int x, int y, bool bypassVanillaCanPlace)
            => orig(x, y, bypassVanillaCanPlace) && !Locked(x, y);

        // Мосты клетку не проверяют, а сразу стирают
        private static void Clear(OrigClear orig, int x, int y, bool sendData, bool keepWires)
        {
            if (!Locked(x, y))
                orig(x, y, sendData, keepWires);
        }

        // Заперто то, что не берёт обычный взрыв: спрашиваем те же замки, поэтому новые подхватятся сами.
        // Пустые клетки тоже считаются: внутри запертого дома шахта не нужна
        internal static bool Locked(int x, int y)
        {
            if (!WorldGen.InWorld(x, y))
                return false;
            Tile tile = Main.tile[x, y];
            if (tile.HasTile && TileLoader.GetTile(tile.TileType) is { Mod: SoADev } own && !own.CanExplode(x, y))
                return true;
            foreach (GlobalTile guard in _tileLocks)
            {
                if (!guard.CanExplode(x, y, tile.TileType))
                    return true;
            }
            foreach (GlobalWall guard in _wallLocks)
            {
                if (!guard.CanExplode(x, y, tile.WallType))
                    return true;
            }
            return false;
        }

        // ---------- ночь открытого глаза ----------

        private void KeepOpenEyeNight(Mod souls)
        {
            MethodInfo update = souls.Code.GetType("FargowiltasSouls.Core.Systems.WorldUpdatingSystem")
                ?.GetMethod("PostUpdateWorld", Any, Type.EmptyTypes);
            // С этим флагом Souls кровавую луну не отменяет; больше PostUpdateWorld его ни для чего не читает
            PropertyInfo allowed = souls.Code.GetType("FargowiltasSouls.Core.Systems.WorldSavingSystem")
                ?.GetProperty("HaveForcedAbomFromGoblins", Any);
            if (update == null || allowed?.PropertyType != typeof(bool) || allowed.GetMethod == null || allowed.SetMethod == null)
            {
                Mod.Logger.Warn("Fargo's Souls изменился: в Eternity Mode первая ночь открытого глаза может отмениться");
                return;
            }
            _getMoonAllowed = allowed.GetMethod.CreateDelegate<Func<bool>>();
            _setMoonAllowed = allowed.SetMethod.CreateDelegate<Action<bool>>();
            MonoModHooks.Add(update, (HookUpdateWorld)UpdateWorld);
        }

        private static void UpdateWorld(OrigUpdateWorld orig, ModSystem self)
        {
            if (_getMoonAllowed() || !BloodTideSystem.ClaimsNight())
            {
                orig(self);
                return;
            }
            _setMoonAllowed(true);
            try
            {
                orig(self);
            }
            finally
            {
                _setMoonAllowed(false);
            }
        }
    }
}
