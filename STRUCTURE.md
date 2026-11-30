# Структура проекта SoA

## Правило раскладки

1. **Верхний уровень — по типу контента** (как ждёт tML и как устроены пути к ассетам):
   `Content/Items`, `Content/Projectiles`, `Content/NPCs`, `Content/Tiles`, `Content/Buffs`.
2. **Внутри типа — подпапка на владельца**, если файлов больше одного:
   `Content/Projectiles/ScytheOfFireStorm/`, `Common/Players/RoyalSpear/`.
3. **Пара «код + одноимённый спрайт» — это один файл, а не группа**: `Aquasaw.cs` +
   `Aquasaw.png` лежат плоско в `Content/Items/Weapons`, папку под них не создаём.
4. **Спрайт едет вместе с кодом.** Отсюда единственная ловушка — см. ниже.

## ⚠️ Ловушка: путь к спрайту берётся из пространства имён

tML ищет текстуру по `namespace + имя класса`, **не по расположению файла**. Пространства
имён здесь не совпадают с папками (иначе `namespace ...Projectiles.RoyalSpear` конфликтовал
бы с классом `RoyalSpear` — `CS0118`), поэтому у каждого класса, чей спрайт лежит в
подпапке владельца, стоит явный оверрайд:

```csharp
public override string Texture => "SoA/Content/Projectiles/Aquasaw/AquasawProjectile";
```

Забыл оверрайд — компилятор промолчит, а в игре будет «Asset could not be found».
**После любого переноса файлов** запусти `python3 Docs/tools/check_asset_paths.py`: он
обходит все строки `"SoA/..."` и `Assets.Request(...)` и все текстурные классы без
оверрайда и называет каждый спрайт, которого нет там, где его ищет tML. Должно быть 0 ошибок.

Перенос только `.cs` (без спрайта) безопасен и без смены пространства имён. Сохранённые
миры переносы не ломают: tML хранит тайлы и предметы по имени класса, а не по неймспейсу.

## Где что лежит

### Content — игровой контент

| Папка | Что внутри |
|---|---|
| `Items/Weapons` | оружие; парами код+спрайт |
| `Items/Accessories/<Аксессуар>/` | аксессуар + его ModPlayer + слои отрисовки |
| `Items/Consumables/` | постоянные улучшения как плод жизни (`DepthPearl` — ослабляет давление, счётчик в `TidePressurePlayer`) |
| `Items/Ammo`, `Items/Materials`, `Items/Placeables`, `Items/Fishing`, `Items/BossSummons`, `Items/Critters`, `Items/Armor`, `Items/Vanity`, `Items/Keys` (ключи печатей) | предметы по назначению |
| `Items/DevTools` | палочка структур, её рендерер (выделение и призрак размещения) и `icons/` |
| `Projectiles/<Владелец>/` | снаряды, сгруппированные по оружию/боссу, которому принадлежат |
| `NPCs/Bosses/KingCrab` | босс. В корне — `King_crab.cs` (состояние, AI, сеть), `King_crab.Debug.cs` (`/soacrab` и оверлей хитбоксов), все спрайты короля, `CrabSounds`, `KingCrabStorm` (шторм над ареной: стена воды на горизонте, молнии, радуга после боя), `KingCrabVisualTicker`. Остальные части `partial class King_crab` разложены по подпапкам (неймспейс у всех общий): **`Body/`** — тело и анимация: Animation, AnimEvents, Clips (хореография), Rig (числа позы и походки), Physique (инерция туши, разворот, панцирь, челюсть, усики), Legs, Claws, Crown; **`Combat/`** — механика боя: Strikes (рывок и захлоп), Impacts (уровни ударов), Tempo (темп и связки), Rage, Stagger (оглушение на промахе), SandClaw (клешня из песка), Underground, Ground (трещины и дрожь грунта), Swim, LastTide (финальная волна); **`Staging/`** — постановка: Cinematics (появление и смерть), Direction (камера и погода по ходу боя), Feast (жемчужина в интро), IntroToss, WaterIntro, DeathFx, Vfx, Particles; **`Court/`** — свита: `CrabKnight`, `CrabMage` (спрайты рядом, у классов оверрайд `Texture`) и `King_crab.Court.cs` — связки под управлением короля; **`Summon/`** — призыв: `CrabSummonSystem` (событие мира на сервере, фазы по сети), `CrabArena` (проверка площадки), `CrabSummonFx` (эффекты призыва, волна-переход `CrabTransit.fx`, кинополосы), `CrabAltarClaw` |
| `NPCs/Town` | жители. `LighthouseKeeper` — Смотрительница маяка: живёт на маяке, жильё ей не нужно; дом, появление и возврат после смерти — `Common/Systems/LighthouseKeeperSystem`, звон колокольчика — `Projectiles/KeeperBellChime` |
| `NPCs/Enemies`, `NPCs/Critters` | остальные NPC |
| `Tiles/Nature` | природа биома: грунт, кораллы, ракушки, приливная флора (`Tidekelp_tile` — тайл, его текстура — атлас подводного леса с `_Glow` и `_Haze`; рисует лес `Common/Graphics/Kelp`) |
| `Tiles/Furniture` | мебель и утварь: факел, костёр, ящик |
| `Tiles/Lighthouse` | маяк: лампа (+ её TileEntity) и цепь |
| `Tiles/Shrines` | сюжетные тайлы: алтарь краба, святилище жемчужины, печати прилива и их барьер |
| `Walls` | стены биома |
| `Dusts` | пыль |
| `Buffs` | баффы и дебаффы; `LavaExplosion/` — дебафф вместе со своим GlobalNPC |
| `Water` | стиль воды Прилива Теней |
| `Biomes` | биом Прилива Теней и его мировые данные (`TideOfShadowsWorldData`: зоны, глубина) |
| `Sounds` | звуки |

### Common — механика и инфраструктура

| Папка | Что внутри |
|---|---|
| `Players` | ModPlayer'ы; `RoyalSpear/` — состояние копья и полоска приливного удара; `Fishing/` — заброс, вываживание, рыбалка в Приливе; `Tide/` — течения, давление глубины, ощущение воды |
| `Systems` | `SoASystem` (регистрация шейдеров), `DownedBossSystem`, `SwampWater` — вязкая вода озера у деревни (растекание как у лавы, мобы вязнут; игрока держит `Players/SwampWaterPlayer`), мелкие системы |
| `Systems/Tide` | механика Прилива Теней: печати (`TideSealSystem`), течения, возмущения воды пловцами, физика стеблей водорослей (`TideKelpPhysics`) |
| `Commands` | чат-команды; `/soa` — список всех команд мода (собирается сам из `Description`) |
| `Systems/Worldgen` | генерация: проходы, `TideOcean/` — океан Прилива Теней |
| `Graphics` | `SoAVfx` (примитивы поверх шейдеров), `Screen/` — экранные эффекты: `ScreenShake` (вся тряска экрана — только через него, её выключает конфиг), `CameraFocusFx`, `RoarShockwaveFx`, `SpriteSpine` (кадр спрайта, натянутый на гнущийся позвоночник — угорь), `Geyser/` — гейзер (`TideGeyserFx` и его настройки), `Screen/FinaleScreenFx` — экранный фильтр кульминации босса (мир колышется за стенкой купола, кадр удара, вспышка, цветокоррекция сцены смерти), `Animation/`, `Kelp/` — подводный лес (стебли-меши по физической цепи, пиксельный рендер в цель, дальний лес вместо стен II зоны; атлас и превью — `Docs/art_refs/tidekelp`), `Atmosphere/` — атмосфера Прилива Теней (экранный фильтр воды, фоновые частицы и биолюминесцентный след, сцена снятия печати `TideSealCinematic`, поверхность воды `TideWaterFx` — всплески, капли, рябь; болото у деревни на сваях — `SwampAtmosphere` (присутствие, вид по времени суток, карта поверхности `SwampSurface`), экранная дымка `SwampHazeFx`, шестислойный задник `SwampBackdrop` (под слоями — непрозрачная вода текстурой ванильных водных блоков), светлячки, споры, листья и пузыри газа `SwampAmbience`; слои, шум и офлайн-превью — `Docs/art_refs/swamp`) |
| `Audio` | `AmbientSoundscape` — звуковой фон: петли болота (день, ночь, плеск у свай) и Прилива Теней (прибой, гул глубины, гул Бездны) плавно смешиваются по присутствию, времени суток и глубине; разовые лягушки и далёкий рёв снизу. Громкость — ванильный ползунок «Окружение» |
| `UI/DevMenu`, `UI/StructureTool` | самодельный интерфейс инструментов разработки; у построек — тулбар, окна сохранения и библиотеки, интерактивное превью (`StructureViewport`) и рендер в RenderTarget |
| `UI` (плоско) | `SoAHudDraw`, `ToolText` — общие примитивы рисования интерфейса |
| `UI/KeeperDialogue` | своё окно разговора со Смотрительницей маяка вместо ванильного (хук `Main.GUIChatDrawInner`): латунная рамка, портрет в иллюминаторе-циферблате, текст по буквам под тиканье часов, `*слово*` — выделение. Арт — `Assets/Textures/UI/Keeper` (`Docs/art_refs/lighthouse_keeper/make_dialogue_ui.py`), звук — `Assets/Sounds/Keeper` (`make_tick.py`); выключается в клиентском конфиге |
| `Utils` | `SoACombat` (проверка «промок»), `SoAEasing` (кривые плавности), шум |
| `Utils/Structures` | структуры: `StructureData`/`StructureIO`, библиотека, выделение, размещение, история отмены, фильтры |
| `Weapons` | общие основы оружия: `ClubItem` + `ClubProjectile` — тяжёлое оружие «замах → зарядка по ступеням → взмах» (Зубодробилка, Коса огненной бури); `HeldProjectiles` — удержание снаряда в руке и зеркалирование рук |
| `Config` | `SoAClientConfig` — настройки игрока (тряска экрана), `SoADevConfig` — для разработки |
| `CustomClasses` | по одному файлу на назначение |
| `Backgrounds` | фоны: `Ocean/` — задник Прилива Теней (гряды, корабль, вода; рисует `OceanBackdrop`, исходники `Docs/art_sources/Ocean`, сборка `Docs/art_refs/ocean/build_ocean_layers.sh`); `TideOfShadows_background*` — прежний фон биома, не используется; `Swamp/` — слои-данные задника болота у деревни (`SwampLayer_0..4` и `2b`: тон, материал, блик; у дальних — грунт `_Ground`; рисует `SwampBackdrop`, слои неподвижны). Рисовать — в `SwampLayer_*_Color.png` (настоящие цвета), данные из них собирает `Docs/art_refs/swamp/build_swamp_layers.sh`. tML регистрирует как фоновый слот всё, что лежит под `Backgrounds/` |

### Assets — то, что не привязано к классу

| Папка | Что внутри |
|---|---|
| `Effects` | шейдеры: `.fx` (источник), `.fxo`, `.xnb` (то, что грузит игра), `Compiler/fxc.exe` |
| `Textures` | текстуры для шейдеров и интерфейса: `WaveNoise`, `BeamDistortion`, `TideGeyser` (лист струи), `RoyalTideBar*`; `Swamp/SwampNoise` — шум тумана болота (слои задника — в `Common/Backgrounds/Swamp`) |
| `Sounds` | эмбиент: `Swamp/` и `Tide/` — ogg из Sonniss GDC 2026 (лицензия GDC Game Audio, указание авторства не требуется); нарезка, громкость и швы петель — `Docs/art_refs/audio/make_ambience.py` |
| `Gores`, `Structures` | горы, файлы структур: `sunken_ship`, `breakwater_ruin` (руины волнолома у края мира, ждёт постройки; без файла там голый риф), `lighthouse` (маяк, восстановлен скриптом `Docs/tools/structures/lighthouse.py` по скриншоту) |

## Общие компоненты — не растаскивать по владельцам

`SoAVfx`, `TideGeyserFx`, `SoACombat` намеренно лежат в `Common`: гейзер заявлен под биом
и босса, проверка «промок» используется четырьмя оружиями. Копия в папке оружия — прямой
путь к дублированию логики.

## Docs — в мод не попадает

`build.txt` исключает из `.tmod` всю `Docs/`, исходники арта (`*.aseprite`), шейдеров (`*.fx`,
`*.fxo`, компилятор) и `*.md`/`*.py`.

| Папка | Что внутри |
|---|---|
| `art_refs/<тема>/` | референсы, генераторы спрайтов и превью (водоросли, печать, лампа маяка) |
| `art_sources/` | исходники `.aseprite` |
| `unused_art/` | спрайты, на которые не ссылается код (старые версии, черновики) |
| `Feature items.txt` | список идей предметов и врагов от игроков |
| `tools/` | скрипты: `check_asset_paths.py`, восстановление структур |
