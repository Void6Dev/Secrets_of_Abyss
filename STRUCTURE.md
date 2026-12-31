# Структура проекта SoA

Мод живёт в двух версиях, и у каждой своя папка в `ModSources`:

| Версия | Папка | Что это |
|---|---|---|
| `SoADev` — для автора | `SoADev` | этот репозиторий. Правки только здесь. В списке модов — «Secrets of Abyss DEV», на значке плашка DEV |
| `SoA` — для людей | `SoA` | готовая копия без `Dev/` и комментариев, её и публикуем. Руками не править: `python3 Dev/Release/release.py` делает её заново |

Имя мода tModLoader берёт из имени папки, и оно же — корневое пространство имён, поэтому в коде везде `SoADev`,
а в `SoA` его превращает скрипт. Обычный значок лежит в `Dev/Release/icon.png`. Вместе версии не работают:
остаётся та, которую собрали или включили последней, вторую выключает `Dev/TwinGuard`. Предметы, миры и настройки у них разные.

## Правило раскладки

1. **Верхний уровень — по типу контента** (как ждёт tML и как устроены пути к ассетам):
   `Content/Items`, `Content/Projectiles`, `Content/NPCs`, `Content/Tiles`, `Content/Buffs`.
2. **Внутри типа — подпапка на владельца**, если файлов больше одного:
   `Content/Projectiles/ScytheOfFireStorm/`, `Common/Players/RoyalRegalia/`.
3. **Пара «код + одноимённый спрайт» — это один файл, а не группа**: `Aquasaw.cs` +
   `Aquasaw.png` лежат плоско в `Content/Items/Weapons`, папку под них не создаём.
4. **Спрайт едет вместе с кодом.** Отсюда единственная ловушка — см. ниже.

## ⚠️ Ловушка: путь к спрайту берётся из пространства имён

tML ищет текстуру по `namespace + имя класса`, **не по расположению файла**. Пространства
имён здесь не совпадают с папками (иначе `namespace ...Projectiles.RoyalRegalia` конфликтовал
бы с классом `RoyalRegalia` — `CS0118`), поэтому у каждого класса, чей спрайт лежит в
подпапке владельца, стоит явный оверрайд:

```csharp
public override string Texture => "SoA/Content/Projectiles/RoyalRegalia/RoyalRegaliaProjectile";
```

У категорий предметов (`Items/Materials/Ores`, `Items/Tools/FishingRods` и т. п.) наоборот:
пространство имён совпадает с папкой, и оверрайд не нужен. Переносишь предмет в другую
категорию — меняй `namespace`.

Забыл оверрайд — компилятор промолчит, а в игре будет «Asset could not be found».
**После любого переноса файлов** запусти `python3 Docs/tools/check_asset_paths.py`: он
обходит все строки `"SoA/..."` и `Assets.Request(...)` и все текстурные классы без
оверрайда и называет каждый спрайт, которого нет там, где его ищет tML. Должно быть 0 ошибок.

Перенос только `.cs` (без спрайта) безопасен и без смены пространства имён. Сохранённые
миры переносы не ломают: tML хранит тайлы и предметы по имени класса, а не по неймспейсу.

## Как вести этот файл

Здесь — карта: где что лежит, одна строка на папку. Как устроена фича (ход боя, атаки,
состояния) — в шапке-комментарии её главного файла, не здесь. Новая папка → новая строка;
новый файл внутри известной папки → обычно ничего.

## Где что лежит

### Content — игровой контент

| Папка | Что внутри |
|---|---|
| `Items/Weapons` | оружие, парами код+спрайт |
| `Items/Accessories` | аксессуары плоско; папка — если есть слои отрисовки и прочее (`BoneToPick`, `MermaidsWreath`, `GamblingGlove`, `Stingaree`); семейства одной папкой: `AnglerTags`, `FightTackle` |
| `Items/Consumables` | `Potions`, `Food`, `Keys` (печати, каюта, дома деревни); плоско — `DepthPearl`, `CinderCrystal`, `OnyxDye`, мешки (`KingCrabBag`, `VoidWandererBag`, основа мини-боссов `MiniBossBag`, `ElderCatch`), приманка Короля-краба |
| `Items/Materials` | `Fishes`, `Ores`, `MonsterDrops`, `FishingDrops` |
| `Items/Tools` | `FishingRods` (основа — `RingRod`); плоско — `HarpoonHook`, `PortalStone`, `PocketVoid`, `KeepersLogbook`, `TreasureDetector` |
| `Items/Placeables` | всё, что ставится: блоки, стены (`TideWalls`), мебель, ящики (`TideCrate`, `AbyssCrate`, общий лут `CrateMetals`), бочки (`Casks`), трофеи, предметы мебельных наборов (`FurnitureItem`: цена и рецепты; иконки — в папке набора `Tidestone`, `RiftSlate`) |
| `Items/Ammo`, `Items/Armor` | по назначению (маски — в `Armor`) |
| `Projectiles` | снаряд из одного класса — плоско; иначе `Projectiles/<Владелец>/` (оружие или босс) |
| `NPCs/Bosses/KingCrab` | Король-краб, `partial class King_crab` по подпапкам с общим неймспейсом: корень — `King_crab.cs` (состояние, AI, сеть), спрайты, `CrabSounds`, `KingCrabStorm`; `Body/` — тело и анимация (Rig, Clips, Legs, Claws…); `Combat/` — механика боя; `Staging/` — интро, кино, смерть, VFX; `Court/` — свита `CrabKnight`, `CrabMage`; `Summon/` — призыв и арена. Хуки сборки разработчика — `King_crab.DevHooks.cs` |
| `NPCs/Bosses/DrownedElder` | мини-босс кровавой луны, `partial`: `.Attacks`, `.Visuals`, `.Swell` |
| `NPCs/Bosses/LavaWorm` | лавовый червь, элитный враг Преисподней (не мини-босс), `partial`: корень — состояния, сеть, добыча (шапка), `.Pose` (позы по состоянию и таймеру), `.Attacks`, `.Visuals`, `.Fire` (грива, жар, огонь Инферно), `.Death` (распад по кольцам); `LavaWormFx` — шейдер `LavaWorm.fx`, всплески и взрывы; `LavaWormBody` — попадания по телу, `LavaWormGripPlayer` — игрок в крючьях, `LavaPools` — где вынырнуть, `LavaWormSounds` — все его звуки |
| `NPCs/Bosses/VoidWanderer` | секретный босс, ~35 файлов `partial class VoidWanderer`; карта файлов — в шапке `VoidWanderer.cs`; свои звуки пушек и лучей — `WandererSounds`, остальные ванильные |
| `NPCs/Town` | жители: `LighthouseKeeper` (системы — `Common/Systems/Keeper*`, `LighthouseKeeperSystem`) |
| `NPCs/Enemies` | враги; `TideBeast` — оболочка чудовища для списков NPC (само — `Graphics/Atmosphere/DeepBeast`) |
| `NPCs/Critters` | зверушки; пойманная зверушка-предмет лежит рядом |
| `Tiles/Nature` | природа биома: грунт, кораллы (основа `CoralTile`), ракушки, пальмы, коряги, находки, водоросли, `Sealstone`, породы зон (`ZoneStones`, `ZoneStoneTile`), постройки Чёрного леса (основа `ForestPropTile`): пузырница, поющий корень, коралл-колоколец; древесина водорослей `Kelpwood_tile` |
| `Tiles/Furniture` | мебель и утварь: факел, костёр, ящик, бочки, колокол, телескоп |
| `Tiles/Furniture/Sets` | мебельные наборы: `FurnitureSet` — список наборов и регистрация, `FurnitureShape` — виды мебели, `FurnitureTile` — общая основа, остальное — поведение (`SeatTile`, `BedTile`, `ContainerTile`, `DoorTile`, `LightTile`, `ClockTile`). Листы — рядом, `Tiles/Furniture/<набор>` |
| `Tiles/Lighthouse` | маяк: лампа (+ TileEntity), цепь и пилон Ничьего берега (+ TileEntity) |
| `Tiles/Shrines` | сюжетные тайлы: алтарь краба, святилище жемчужины, печати и их барьер, поющие раковины и алтарь куплетов |
| `Tiles/Trophies` | реликвии боссов (общее — `BossRelicTile`) и трофей Короля-краба |
| `Tiles` (плоско) | `VoidMasonry`, `WandererVelvet` — узорные блоки Скитальца (`Common/Utils/PatternTile`), `TidestoneBrick` |
| `Walls` | стены биома (основа `TideWall`, узор — `Common/Utils/PatternWall`), `VoidMasonryWall` |
| `Biomes` | биом Ничьего берега; фоны полной карты для всех мест мода — `MapBackgrounds`, картинки в `Map/` |
| `Water` | стили воды: Ничий берег, болото |
| `Buffs`, `Cooldowns`, `Dusts` | плоско |

### Common — механика и инфраструктура

| Папка | Что внутри |
|---|---|
| `Players` | ModPlayer'ы плоско; `Accessories/` — игроки аксессуаров, `Fishing/`, `RoyalRegalia/`, `Tide/` (течения, давление, вода) |
| `Systems` | системы плоско: `SoASystem` (шейдеры), `DownedBossSystem`, `BloodTideSystem`, `SunkenShipSystem`, `VillageLockSystem`, `SightZoneSystem`, `SwampWater`, `Keeper*`/`LighthouseKeeperSystem`, `AmbientSoundscape`, `BossChecklistSystem` (`.Elite` — Шлакоед, элитный враг) |
| `Systems/Fishing` | рыбалка: этапы, схватка с рыбой, удочки (позы, изгиб, статы), подарки за бирки, воды и шансы журнала смотрительницы (`FishingWaters`, `CatchOdds`, биомы других модов — `ModdedWaters`; окно — `UI/LogbookUI`) |
| `Systems/Tide` | Ничий берег: печати, течения, находки на берегу, физика водорослей, возмущения воды, запрет спавна ниже порта (`DeepSeaSpawns`) |
| `Systems/Verses` | куплеты Чёрного леса: `VerseSystem` (раковины, узлы, алтарь — состояние мира и сеть; шапка), `VerseSong` (песня спящих, алтарь, сцены), испытания `SilenceTrial`, `EchoTrial`, `ChaseTrial`, ноты — `VerseMelody`, `RootThreads` (связь корней с раковиной чащи) |
| `Systems/BlackForest` | места Чёрного леса после генерации: `BlackForestSystem` (логово змея срезами, воздух колоколов, лагеря — сохранение и сеть; шапка), `BellBubbles` (пузыри из-под целого колокола), `AirBubbles` (большие пузыри пузырниц: растут, лопаются о игрока) |
| `Systems/Loot` | `BagRounds` (честные мешки), `DropPerPlayerRule`, `TavernkeepGrapes` (виноград у Трактирщика) |
| `Systems/Telescope` | вид в телескоп (затмение, фонарики и метеорит — `TelescopeView.Events`, планеты, Полярная и комета — `.Bodies`, приближение — `.Aim`, подписи — `.Caption`, счёт ночей — `SkyNights`), призыв Скитальца, его запись в Boss Checklist (`WandererEntry`) |
| `Systems/CloakArena` | арена второй фазы Скитальца (`Assets/Structures/CloakArena.str`) |
| `Systems/Cooldowns` | перезарядки, которые не снимают смерть и перезаход: `Cooldown` (основа), `CooldownPlayer` (отсчёт, сохранение), `CooldownRack` (ряд под баффами); сами перезарядки — `Content/Cooldowns` |
| `Systems/PocketRoom` | комнаты Карманной пустоты: раскрытие, снимок места, `PocketVoidFx` |
| `Systems/Worldgen` | генерация: `NobodysShoreWorldgen`, `SunkenShipWorldgen`, `TideOcean/`, `JungleLake/` |
| `Graphics` | плоско — `SoAVfx`, `SoATrail`, `PixelLightning`, `VerletRope`, `SpriteSpine`, `WorldIconPing`, `SightVision`, луч маяка, глоу-маски |
| `Graphics/Atmosphere` | атмосфера биомов: море (вода, задники, рыбы, свечение), болото, кровавая луна, разлом в небе после Скитальца (`WandererHole`), взгляд вверх в сценах (`SkyGaze`), задник лавового озера (`LavaLairBackdrop`), чудовище `DeepBeast*`, великаны на заднике Чёрного леса (`ForestGiants`) |
| `Graphics/Menu` | тема главного меню `AbyssMenu` и её фон `MenuPanorama` (море в разрезе; шапка): слои из `Backgrounds/Ocean` и `Backgrounds/SunkenPort`, своё — `Assets/Textures/Menu` |
| `Graphics/Screen` | экранные эффекты; вся тряска — только через `ScreenShake` |
| `Graphics/Particles`, `Animation`, `Kelp`, `Geyser`, `SandFormation` | частицы и удары; ключевые кадры и риги; подводный лес (`KelpForestRenderer`: `.Backdrop` — слои, `.Scenery` — хребет у горизонта, гряды и стволы, `.Slabs` и `.Rock` — тёмная скала под настилами и её край, `.Lair` — задник логова, `.Giants` — великаны на заднике); гейзер; фигуры из песка |
| `Backgrounds` | `Ocean/` (рисует `OceanBackdrop`, чаек — `OceanGulls`), `SunkenPort/` (в игре `SunkenPortBackdrop`: картинки в `Sea/`, живность — `.Life`; в самой папке — прежние, их держит меню, и общие ореолы), `LavaLair/` (`LavaLairBackdrop`), `ShimmerVault/` (`ShimmerVaultView.Scene`), `WandererNight/` (ночь первого акта Скитальца, рисует `WandererNight` своим шейдером; генератор `~/.cache/soa-art/wanderer_night`), `Swamp/` (рисует `SwampBackdrop`; рисовать в `SwampLayer_*_Color.png`, данные собирает `Docs/art_refs/swamp/build_swamp_layers.sh`). tML регистрирует фоновым слотом всё под `Backgrounds/`. Задники своим кодом обязаны проверять `Main.BackgroundEnabled` |
| `UI` | `SoAHudDraw`, `BossIntro/` — заставка босса (общая рамка; имя, шрифт, цвет — `BossIntroStyle` у босса), полоска схватки с рыбой, прицел копья, `KeeperDialogue*` — окно разговора со Смотрительницей |
| `Utils` | `SoACombat`, `SoAEasing`, `SoAPhysics`, `FluteVoice` (голоса флейт), `WaterShore`, `ChestRemoval` (только через него убирать сундуки), `ChestFill`, `PointTags` (точки в тегах и пакетах), `BodyGores`, `GoreAtlases`, `PatternTile`/`PatternWall`, шум; `Structures/` — формат и размещение построек |
| `Weapons` | общие основы оружия: `WeaponPose` (все руки оружия — через него), `ClubItem`/`ClubProjectile`, `HeldProjectiles`, `SweepStyle` |
| `Config` | `SoAClientConfig` |

### Крупные фичи, разбросанные по папкам

| Фича | Где |
|---|---|
| Чудовище глубины и «Дурной глаз» | `Graphics/Atmosphere/DeepBeast*.cs` (шапка в `DeepBeast.cs`; сон и охота в логове — `DeepBeast.Lair.cs`, вылазки в лес — `DeepBeast.Woods.cs`), `Graphics/Screen/DeepBeastScreenFx`, `NPCs/Enemies/TideBeast`, `Items/Weapons/EvilEye`, `Projectiles/EvilEye/` |
| Перчатка азарта | `Items/Accessories/GamblingGlove/` (шапка в `GamblingGlove.cs`) |
| Карманная пустота | `Items/Tools/PocketVoid`, `Projectiles/PocketVoid/`, `Systems/PocketRoom/`, `Tiles/VoidMasonry`, `Walls/VoidMasonryWall`, шейдер `PocketSpace.fx` |
| Портальный камень | `Items/Tools/PortalStone` (шапка), `Players/PortalStonePlayer` (свой портал, сеть), `Systems/PortalStoneView` (портал в мире и на карте), `Graphics/PortalRiftFx` (разрыв телепорта, шейдер `PortalRift.fx`), `Graphics/PortalStoneCharge` (перезарядка на иконке) |
| Металлоискатель и раскопки | `Items/Tools/TreasureDetector`, `Projectiles/TreasureDetector/` (писк, позы, лопата), `Systems/BuriedFindSystem` (точки в мире, сеть; шапка), `Systems/Loot/BuriedFindLoot` (что лежит), `Players/BuriedFindPlayer` (счёт ям до первого мушкетона), находки — `Items/Accessories/WeddingRing`, `Items/Weapons/PirateBlunderbuss` |
| Пустотный скиталец | `NPCs/Bosses/VoidWanderer/`, `Projectiles/VoidWanderer/`, `Systems/Telescope/`, `Systems/CloakArena/`, `Assets/Music/WandererTheme.ogg` |
| Музыка боссов | `Common/Audio/PartedSong` (песня из частей: петли, обрыв с эхом), `Common/Audio/SongTrack` (она же как трек игры, пауза); что и когда играть — `WandererScore`/`WandererMusic` и `KingCrabScore`/`KingCrabMusic` + `King_crab.Song.cs`; ноты и стенды — `Docs/art_sources/*Music` |
| Затонувший корабль и ключи | `Systems/SunkenShipSystem`, `Worldgen/SunkenShipWorldgen`, `Items/Consumables/Keys`, `NPCs/Enemies/KeyThiefCrab`, `Systems/SightZoneSystem` |
| Камера с мерцанием и эфириевый грот | `Systems/ShimmerVaultSystem` (шапка), `Systems/AetherGateOpening` + `Atmosphere/AetherGateView` (врата открываются), `Worldgen/ShimmerVaultPass` (форма), `Worldgen/ShimmerVaultDecor` (агат, островок, друзы), `Atmosphere/ShimmerVaultView*.cs` + `Effects/ShimmerVault.fx` (кольца агата и дальний грот поверх стен; шапка), `Atmosphere/AgatePainter` + `AgateSlab` (рисунок стен и островка считается по их форме), `Tiles/Nature/Agate_tile`, `QuartzTiles`, `Worldgen/AetherGrottoPass`, `Tiles/Shrines/AetherGate_tile` (свет и рельеф — `Effects/AetherGate.fx` + `AetherGate_Map.png`), `Items/Consumables/Keys/AetherKey` |
| Лавовое озеро и червь | `Worldgen/LavaLairPass` (скалы и клинья лавы; шапка), `Systems/LavaLairSystem` (место озера, появление червя), `Atmosphere/LavaLairBackdrop` (задник озера; шапка; анимации — `.Life.cs`), `NPCs/Bosses/LavaWorm/`, `Projectiles/LavaWorm/`; эссенция лавы падает только с него |
| Чёрный лес и куплеты | `Worldgen/TideOcean/TideOceanPass.Forest` (форма зала, ярусы, площадки; шапка), `.Lair` (логово змея), `.PearlTemple` (храм первой жемчужины), `.ForestPath` (гарантия прохода: где зал перекрыло, пробивает ход), `.Divers` (лагеря ныряльщиков, колокола, добыча), `.Air` (пузырницы), `.Roots` (корни), `.HollowTrees` (полые деревья), `Systems/BlackForest/`, `Systems/Verses/`, `Tiles/Shrines/VerseShell_tile`, `VerseAltar_tile`, `Tiles/Nature/ForestPropTile`, `Graphics/Atmosphere/ForestGiants` (кит-холм, шагающий ствол, большая рыба на заднике), `Players/Tide/VerseAirPlayer` (воздух), `Players/FlutePlayer` |
| Комната проклятого черепа | `Worldgen/SkullRoomPass` (зал в данже), `Systems/SkullRoomSystem` (место, сеть), `Tiles/Shrines/CursedSkull_tile`, `Graphics/Atmosphere/BoneCageView` (решётка с горой костей — намёк на босса; шапка) |
| Кровавая луна | `Systems/BloodTideSystem`, `Atmosphere/BloodMoonEye`, `NPCs/Bosses/DrownedElder`, `NPCs/Enemies/DrownedVillager`, `DrownedHauler`, `MooringLine` |
| Смотрительница маяка | `NPCs/Town/LighthouseKeeper`, `Systems/Keeper*`, `LighthouseKeeperSystem`, `UI/KeeperDialogue*`, `Tiles/Lighthouse` |

### Dev — только сборка разработчика

Есть только в `SoADev`. Кнопка «Собрать» в игре берёт `Dev/` всегда, а `dotnet build` — только с файлом `Dev/ENABLED`
(в git не попадает; отключить разово — `-p:SoaDev=false`). В версию для людей `Dev/` не попадает: её убирает `Dev/Release/release.py`.
Основной код не ссылается на типы из `Dev/`.

| Папка | Что внутри |
|---|---|
| `Commands` | `/soa` — список команд мода, отладочные команды (`/soacrab`, `/soaverse`, `/soavoid`, `/soablood`, `/soamoment`, `/soalife`, `/soaworm`…) |
| `Crab` | Rig Lab (F7), лаборатория и отладка Короля-краба |
| `DevMenu` | доска задач разработчика (ё), меню, снимки, `SoADevConfig` |
| `ForestGloom` | ползунок темноты Чёрного леса поверх игры (`/soaforest dark`) |
| `RoomDoors` | прототип: дверь, за которой комната вне карты мира, без загрузки (`/soadoor`). `DoorRooms` — вход, выход, сохранение (шапка), `SecondWorld` — подмена мира в памяти, `DoorRoom` — комната и её снимок, `RoomInterior` — что внутри, `DoorPassage` — переход |
| `StructureTool` | жезл структур и его интерфейс |
| `Release` | `release.py` — готовит папку `SoA` для людей; обычный значок мода |
| `Worldgen` | снимок Ничьего берега в `TideOceanPreview` после каждой генерации мира |

### Assets — то, что не привязано к классу

| Папка | Что внутри |
|---|---|
| `Effects` | шейдеры: `.fx` (источник), `.fxc` (собранный, его грузит игра), `Compiler/`. Устаревшие `.fxc` пересобираются сами при сборке мода; флаги fxc — строка `// fxc: …` в начале `.fx` |
| `Textures` | `Vfx/` — шумы и листы эффектов; `UI/`; `Ambience/` — живой мир |
| `Sounds` | `Weapons/` — всё оружие одной папкой, имя начинается с оружия; `KingCrab/`, `Keeper/`, `Glove/` (Перчатка азарта, список — `GloveSounds.cs`), `Wanderer/` (пушки и лучи, `WandererSounds.cs`), `LavaWorm/` (`LavaWormSounds.cs`), `Swamp/`, `Tide/` (эмбиент — ogg из Sonniss GDC 2026, авторство не требуется) |
| `Music` | музыка |
| `Gores` | горы, по атласу на моба: ряд одинаковых ячеек, по куску в каждой. Порядок и имена кусков — `Common/Utils/GoreAtlases.cs`, зеркальные копии делаются сами |
| `Structures` | постройки (`.str`, правятся жезлом структур): корабль, маяк, арена Скитальца, дома, лагеря и колокола ныряльщиков (`diver_camp_*`, `diving_bell*`), обломки и остов в логове змея (`lair_*`) |

## Общие компоненты — не растаскивать по владельцам

`SoAVfx`, `TideGeyserFx`, `SoACombat`, `WeaponPose` намеренно лежат в `Common`: ими пользуются
несколько владельцев. Копия в папке оружия — прямой путь к дублированию логики.

## Docs — в мод не попадает

`Docs/` в git не попадает. `build.txt` исключает из `.tmod` всю `Docs/`, исходники арта
(`*.aseprite`), шейдеров (`*.fx`, компилятор) и `*.md`/`*.py`.

| Путь | Что внутри |
|---|---|
| `Story.md` | канон сюжета |
| `BiomeConcept.md`, `JungleVillageConcept.md` | старые концепты (где расходятся со `Story.md`, прав `Story.md`) |
| `DevBoard.txt` | задачи доски разработчика |
| `art_sources/` | исходники `.aseprite` и других материалов (музыка Скитальца) |
| `art_refs/<тема>/` | референсы, превью, кадры со стендов |
| `unused_art/` | спрайты, на которые не ссылается код |
| `tools/` | `check_asset_paths.py`, `boss_intro_font.py` (ttf → шрифт заставки), скрипты построек |
| `Feature items.txt` | идеи предметов и врагов от игроков |
