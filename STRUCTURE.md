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
public override string Texture => "SoA/Content/Projectiles/RoyalSpear/RoyalSpearProjectile";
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

## Где что лежит

### Content — игровой контент

| Папка | Что внутри |
|---|---|
| `Items/Weapons` | оружие; парами код+спрайт |
| `Items/Accessories` | одиночные аксессуары плоско; папка `<Аксессуар>/` — только если кроме кода и спрайта есть слои отрисовки и прочее (`BoneToPick`, `MermaidsWreath`, `GamblingGlove`). Семейства с общей основой лежат одной папкой: `AnglerTags` — бирки рыбака, `FightTackle` — снасти для схватки с рыбой |
| `Items/Consumables/` | `Potions` — зелья, `Food` — съедобная рыба, `Keys` — ключи печатей, каюты и домов деревни (`ResidentKeys`); плоско — `DepthPearl` (навсегда ослабляет давление, счётчик в `TidePressurePlayer`), мешок и приманка Короля-краба |
| `Items/Materials/` | `Fishes` — рыба-сырьё и квестовая рыба, `Ores` — минералы (осколок лавы, звезда преисподней), `MonsterDrops` — дроп с мобов и боссов, `FishingDrops` — затонувшая снасть и части удочки из неё |
| `Items/Tools/` | `FishingRods` — удочки (основа — `RingRod`), остальные инструменты и крюк `HarpoonHook` плоско |
| `Items/Placeables` | всё, что ставится, включая рыболовные ящики (`TideCrate`, `AbyssCrate`, общий лут — `CrateMetals`) |
| `Items/Ammo`, `Items/Armor` (и маски) | предметы по назначению |
| `Items/DevTools` | палочка структур, её рендерер (выделение и призрак размещения) и `icons/` |
| `Projectiles/<Владелец>/` | снаряды, сгруппированные по оружию/боссу, которому принадлежат. Снаряд из одного класса со своим спрайтом лежит плоско в `Projectiles`. `LiveBait/` — удочка «На живца»: `LiveBaitHook` (крючок, удочка в руках, урон), `HookedCaptive` (движение твари на леске и в броске). `ShardedSpear/` — Осколочное копьё: `ShardedSpearHoldout` (копьё в руках, клик/зажатие, лист клинка по числу осколков), `ShardedSpearShard` (осколок-узел; сколько их в клинке, считается по снарядам в мире), `ShardedSpearBeam` (луч через осколки, шейдер `ShardedBeam.fx`) |
| `NPCs/Bosses/KingCrab` | босс. В корне — `King_crab.cs` (состояние, AI, сеть), `King_crab.Debug.cs` (`/soacrab` и оверлей хитбоксов), все спрайты короля, `CrabSounds`, `KingCrabStorm` (шторм над ареной: стена воды на горизонте, молнии, радуга после боя), `KingCrabVisualTicker`. Остальные части `partial class King_crab` разложены по подпапкам (неймспейс у всех общий): **`Body/`** — тело и анимация: Animation, AnimEvents, Clips (хореография), Rig (числа позы и походки), Physique (инерция туши, разворот, панцирь, челюсть, усики), Legs, Claws, Crown; **`Combat/`** — механика боя: Strikes (рывок и захлоп), Impacts (уровни ударов), Tempo (темп и связки), Rage, Stagger (оглушение на промахе), SandClaw (клешня из песка), Underground, Ground (трещины и дрожь грунта), Swim, LastTide (финальная волна); **`Staging/`** — постановка: Cinematics (появление и смерть), Direction (камера и погода по ходу боя), Feast (жемчужина в интро), IntroToss, WaterIntro, DeathFx, Vfx, Particles; **`Court/`** — свита: `CrabKnight`, `CrabMage` (спрайты рядом, у классов оверрайд `Texture`) и `King_crab.Court.cs` — связки под управлением короля; **`Summon/`** — призыв: `CrabSummonSystem` (событие мира на сервере, фазы по сети), `CrabArena` (проверка площадки), `CrabSummonFx` (эффекты призыва, волна-переход `CrabTransit.fx`, кинополосы), `CrabAltarClaw` |
| `NPCs/Bosses/DrownedElder` | Утонувший староста — мини-босс кровавой луны: `DrownedElder.cs` (состояния, сеть, выбор атаки), `.Attacks.cs` (атаки, зов, нырок), `.Visuals.cs` (поза, рука со сваей, звук), `.Swell.cs` (смерть: раздувается и лопается). Неймспейс — общий `Bosses`. Его снаряды — `Projectiles/DrownedElder/` |
| `NPCs/Bosses/VoidWanderer` | Пустотный скиталец, секретный босс: созвездие-путник с мешком-плащом. `VoidWanderer.cs` (состояния, сеть, мешок), `.Visuals.cs` (кадры, созвездие, искры, звук), `.Stars.cs` (точки звёзд в каждом кадре, выгружены вместе со спрайтом), `.Sky.cs` (он же на небе, в телескопе). Темп: `.Pace.cs` (передышки, связки рывков, накал). Смена частей боя ровно на музыкальной фразе: `.Turn.cs` (удары вязнут, рывки до фразы, предупреждает музыку). Атаки: `.Attacks.cs` (порядок, урон, оглушение, сеть), `.Acts.cs` (какие кадры играет тело в каждой атаке), `.AttackVisuals.cs` (перо и общий вызов рисунка), `.Dash.cs` (рывок: путь, строчка, тени, нити звёзд — их же берёт `.Three.cs`), `.Hold.cs` (кого и где держат, полёт). Сами атаки с рисунком и звуком: `.Sack.cs`, `.Road.cs` (созвездие-клетка и заплатки), `.Comet.cs`, `.Cord.cs`, `.Three.cs`, `.Cloak.cs` (переворот и пушки), `.Sun.cs` (дальний план, рывки, нити к солнцу и луне; жизнь звезды по тикам и ожоги — `Projectiles/VoidWanderer/StolenSun.cs`, рисунок — `.Draw.cs`, свет и тень от построек — `.Light.cs`, осколки луны — `MoonShard.cs`, туманность после взрыва — `StarRemnant` в `StarShader.cs`; диск — `StolenSun.fx`, те же формулы, что у спрайта `StolenSun.png`, остальное — `StarDeath.fx`; как звезда светит на подкладку мешка — `uStar*` в `ArenaPass` из `PocketSpace.fx`), `.Pole.cs`, `.Ladder.cs` и `.LadderVisuals.cs` (вознесение: ход, темп, лестница, камера), `.LadderStops.cs` и `.LadderStopsVisuals.cs` (порядок шести его атак и четыре из них: «Перезвон», «Соскок», «Осыпь», «Лучи врат»), `.Ballast.cs` («Балласт»: вещи и якорь), `.Beasts.cs` и `.BeastsVisuals.cs` («Звери неба»), `.Blows.cs` (удары по кругу: валы, осколки, кольца), `SkyBeast` (рисует зверей из частей атласа `SkyBeasts` — `SkyBeast.fx`), `.Farewell.cs` (прощание, мешок, спуск домой), `AscensionSky` (небо, врата, круг, столбы, лучи и валы — `Ascension.fx`). Листы вознесения: `AscentStep`, `AscentHome`, `AscentSack`, `AscentKin`, `AscentAnchor` (16 поворотов), звери — `SkyBeasts`, крупные вещи — `Projectiles/VoidWanderer/AscentLuggage`. Рядом: `NightRifts` — прорехи в космос за бегущим (проход `RiftPass` в `PocketSpace.fx`); `ConstellationStar` — звезда фигуры, её можно сбить; `WandererHoldPlayer` — игрок в его власти (удержание, петля и клавиши побега, полёт); `WandererCordHint` — клавиши побега на экране; `WandererMusic` — музыка боя: какая часть песни идёт, громкость, пауза; `WandererScore` — сама песня: один файл `Assets/Music/WandererTheme.ogg` с картой частей в тегах, переходы по тактам через связки (ноты, сведение и стенд — `Docs/art_sources/WandererMusic`, пересобрать — `render.sh`). Снаряды — `Projectiles/VoidWanderer` (`SpatFlavor` — чем отплёвывается мешок за какую стрелу). Листы 8×9, кадр 150×132: сам спрайт — пустой мешок, `_Body` — тело-туманность в мешке, `_Bare` — оно же без мешка, `_Mask` — свет подкладки и плотность газа; исходник — `Docs/art_sources/VoidWanderer.aseprite`. Призвать — `/soavoid`, сразу вторая фаза — `/soavoid 2`, конец фазы — `/soavoid 3`, одна атака — `/soavoid <dash, sack, stars, patches, comet, cord, three, flip, burn, cannons, pole, ladder, chime, ballast, slam, beasts, crumble, rays, farewell>` (сборка разработчика) |
| `Items/Accessories/GamblingGlove` | Перчатка азарта: клавиша останавливает время и раскрывает вокруг героя рулетку, исход решает расстояние от ставки до шарика. `GamblingGlove` — предмет; `GloveRoulette` — одна ставка: стадии, ротор, путь шарика (чистая логика, по тикам); `GamblingGlovePlayer` — ввод, последствия (удача `HotHandBuff`, рывки `TiltDebuff`, перезарядка `EmptyPocketsDebuff`), сеть; `GloveRouletteSystem` — клавиша, остановка времени (в одиночной — ванильная пауза, в сети замирают мобы и снаряды рядом), скрытие интерфейса; `GloveRouletteDraw` — колесо (`GloveRoulette.fx`), цифры, фишка, монеты; `GloveTimeFx` — экран (`GloveTimeStop.fx`); `GloveCardsLayer` — тузы вокруг героя |
| `Items/Tools/PocketVoid` | Карманная пустота, добыча со скитальца: мешок разворачивает вокруг игрока комнату 12×8 (с рамкой 14×10) и сворачивает её обратно, возвращая место как было. Запись мест и раскрытие/сворачивание — `Common/Systems/PocketRoom/PocketRoomSystem`, снимок области с сундуками, табличками и сущностями блоков — `PocketSnapshot` (тайлы через `Utils/Structures/StructureIO`), подсветка отказа — `PocketVoidFx`; мешок в руках, воронка и волна пустоты — `Projectiles/PocketVoid/PocketVoidHoldout`; рамка и стена комнаты — `Tiles/VoidMasonry`, `Walls/VoidMasonryWall`; космос на стенах, пустота, воронка и солнце-пасхалка — `PocketSpace` + шейдер `Assets/Effects/PocketSpace.fx` |
| `NPCs/Town` | жители. `LighthouseKeeper` — Смотрительница маяка: живёт на маяке, жильё ей не нужно; дом, появление и возврат после смерти — `Common/Systems/LighthouseKeeperSystem`, звон колокольчика — `Projectiles/KeeperBellChime` |
| `NPCs/Enemies`, `NPCs/Critters` | остальные NPC; пойманная зверушка-предмет (`PlanktonWispItem`) лежит рядом со своей зверушкой. `HermitCrab` — рак-отшельник с пляжа, `Heron` — цапля на озере у деревни. Кровавая луна: `DrownedHauler` (наследник `DrownedVillager`, тащит игрока в воду) и `MooringLine` — верёвка-швартов, которую можно перерубить; она же держит старосту |
| `Tiles/Nature` | природа биома: грунт, кораллы (общая основа — `CoralTile`, посадка при генерации — `ReefDecor`), ракушки, просоленная пальма (`SaltPalm`, росток `SaltPalmSapling_tile`, ночной свет плодов — `Common/Graphics/Atmosphere/SaltPalmGlow`), коряги (`Driftwood_tile`; посадка на пляже — `TideOceanPass.Beach`), находки на песке (`Flotsam_tile`; приносит их к рассвету `Common/Systems/Tide/TideFlotsam`), приливная флора (`Tidekelp_tile` — тайл, его текстура — атлас подводного леса с `_Glow` и `_Haze`; рисует лес `Common/Graphics/Kelp`) |
| `Tiles/Furniture` | мебель и утварь: факел, костёр, ящик, телескоп |
| `Tiles/Lighthouse` | маяк: лампа (+ её TileEntity) и цепь |
| `Tiles/Shrines` | сюжетные тайлы: алтарь краба, святилище жемчужины, печати прилива и их барьер |
| `Walls` | стены биома: общая основа `TideWall`, узор 4×2 тайла выбирает `Common/Utils/PatternWall`; природные стены и их `*Placed_wall` для построек игрока, предметы — `Items/Placeables/TideWalls`; `VoidMasonryWall` — задник комнаты Карманной пустоты |
| `Dusts` | пыль |
| `Buffs` | баффы и дебаффы, всё плоско |
| `Water` | стиль воды Ничьего берега |
| `Biomes` | биом Ничьего берега и его мировые данные (`NobodysShoreWorldData`: зоны, глубина) |
| `Sounds` | звуки |

### Common — механика и инфраструктура

| Папка | Что внутри |
|---|---|
| `Players` | ModPlayer'ы; `RoyalSpear/` — состояние копья и полоска приливного удара; `Fishing/` — заброс, вываживание, рыбалка на Ничьём берегу; `Tide/` — течения, давление глубины, ощущение воды |
| `Systems` | `SoASystem` (регистрация шейдеров), `DownedBossSystem`, `SwampWater` — вязкая вода озера у деревни (растекание как у лавы, мобы вязнут; игрока держит `Players/SwampWaterPlayer`), `SunkenShipSystem` — затонувший корабль после генерации: не ломается до победы над Королём-крабом, каюта капитана заперта до ключа (`Items/Consumables/Keys/CaptainsKey`, его таскает `NPCs/Enemies/KeyThiefCrab` — краб-воришка, спавнер там же), `VillageLockSystem` — запертые дома деревни на озере: не ломаются и не открываются до ключа хозяина (раздаёт `FishingVillagePass`), `BloodTideSystem` — кровавая луна с глазом: первая перед Глазом Ктулху, дальше по своему правилу (кто и когда встаёт из воды; сама луна — `Graphics/Atmosphere/BloodMoonEye`; проверка — `/soablood`, `/soablood elder`), мелкие системы |
| `Systems/Loot` | добыча: `BagRounds` — честные мешки (набор «одно из нескольких» не повторяется, пока не выпал весь; все мешки боссов и мини-боссов, помнит `Players/BagRoundsPlayer`), `DropPerPlayerRule` — предмет каждому участнику боя. Мешки мини-боссов — `Items/Consumables/MiniBossBag` (основа) и `ElderCatch` |
| `Systems/Tide` | механика Ничьего берега: печати (`TideSealSystem`), течения, возмущения воды пловцами, физика стеблей водорослей (`TideKelpPhysics`) |
| `Systems/Telescope` | вид в телескоп (`Tiles/Furniture/Telescope_tile`) и призыв Пустотного скитальца. `TelescopeView.cs` — открыть, закрыть, труба за мышью, интерфейс и управление; `.Sky.cs` — что где на небе: звёзды, созвездия, дуги луны, солнца и Скитальца; `.Draw.cs` — рисунок, шейдер `Assets/Effects/TelescopeSky.fx`; `.Scene.cs` — сцена призыва по тикам. `TelescopeSummon` — когда он приходит, сеть и появление босса |
| `Systems/CloakArena` | вторая фаза Пустотного скитальца: он накрывает игроков мешком, и бой идёт на его изнанке. Постройка — `Assets/Structures/CloakArena.str` (правится жезлом структур; стенки — `Tiles/WandererVelvet`), встаёт на пустое место в небе и после боя исчезает. `CloakArenaSystem` — место, постановка, уборка, сеть, форма полости (`Fit` — не дать телу зайти за стенку); `CloakArenaPlayer` — перенос игрока туда и обратно, невесомость под пустотой; `CloakArenaView` — волна пустоты на весь экран, подкладка, свет, карта; `CloakArenaLocks` — внутри ничего не сломать, не поставить и не открыть |
| `Commands` | чат-команды; `/soa` — список всех команд мода (собирается сам из `Description`) |
| `Systems/AmbientSoundscape` | звуковой фон: петли болота (день, ночь, плеск у свай) и Ничьего берега (прибой, гул глубины, гул Бездны) плавно смешиваются по присутствию, времени суток и глубине; разовые лягушки и далёкий рёв снизу; затишье болота (`AmbientMoments.SwampHush`) глушит насекомых. Громкость — ванильный ползунок «Окружение» |
| `Systems/Worldgen` | генерация: проходы, `TideOcean/` — океан Ничьего берега |
| `Graphics` | `SoAVfx` (примитивы поверх шейдеров), `Screen/` — экранные эффекты: `ScreenShake` (вся тряска экрана — только через него, её выключает конфиг), `CameraFocusFx`, `RoarShockwaveFx`, `SpriteSpine` (кадр спрайта, натянутый на гнущийся позвоночник — угорь), `Geyser/` — гейзер (`TideGeyserFx` и его настройки), `Screen/FinaleScreenFx` — экранный фильтр кульминации босса (мир колышется за стенкой купола, кадр удара, вспышка, цветокоррекция сцены смерти), `Animation/`, `Kelp/` — подводный лес (стебли-меши по физической цепи, пиксельный рендер в цель, дальний лес вместо стен II зоны; атлас и превью — `Docs/art_refs/tidekelp`), `Atmosphere/` — атмосфера Ничьего берега (экранный фильтр воды, фоновые частицы и биолюминесцентный след, сцена снятия печати `TideSealCinematic`, поверхность воды `TideWaterFx` — всплески, капли, рябь; болото у деревни на сваях — `SwampAtmosphere` (присутствие, вид по времени суток, карта поверхности `SwampSurface`), экранная дымка `SwampHazeFx`, луна-глаз кровавой ночи `BloodMoonEye` (вместо ванильной луны, за задником), шестислойный задник `SwampBackdrop` (под слоями — непрозрачная вода текстурой ванильных водных блоков), светлячки, споры, листья и пузыри газа `SwampAmbience`; слои, шум и офлайн-превью — `Docs/art_refs/swamp`; живой мир — стаи рыб и прыгуны над морем и озером `TideFishSchools`, редкие моменты `AmbientMoments` (чудовище, колокол, испуг стай, затишье в болоте, чайки); охота чудовища `DeepBeast` — сцена порта, в которой можно погибнуть (две встречи на персонажа, а после Мунлорда, пока глаз не вырван, — изредка ещё, `DeepBeastPlayer`): поведение и стадии — `DeepBeast.cs`, свет из глаз, он же смертельная зона и единственный способ увидеть игрока, — `DeepBeast.Light.cs` (`DeepBeastLight.fx`), укус без смерти и плевок — `DeepBeast.Spit.cs`; взрыв в раскрытой пасти прогоняет его, а после Мунлорда вырывает глаз — `DeepBeast.Choke.cs`, это оружие «Дурной глаз» (`Items/Weapons/EvilEye`, `Projectiles/EvilEye/`: глаз в руках и конус — `EvilEyeHoldout`, вызов зверя — `EvilEyeBite`), призванного зверя рисует `DeepBeast.Phantom.cs` тем же кодом, что и охоту; за кораблём светит сквозь дыры в его стенах, укрывает только целая стена, рисунок — `DeepBeast.Render.cs`: тело-сетка по следу головы в трёх измерениях (`DeepBeastMesh.fx` рисует величины в цель вполразмера, `DeepBeast.fx` кладёт её в толщу, а при броске — поверх мира), голова — спрайт `Assets/Textures/Ambience/DeepBeastHead*.png` (исходник `Docs/art_sources/DeepBeastHead.aseprite`); вызвать из списка NPC (DragonLens) — моб-оболочка `NPCs/Enemies/TideBeast`; пока оно рядом, `DeepBeast.Dread` глушит любую музыку, море и лучи, `DeepBeast.Danger` — сердце; экранный фильтр охоты — `Screen/DeepBeastScreenFx` (`DeepBeastScreen.fx`: мир выцветает, зерно, темнота с краёв в такт сердцу); звуки — `Docs/art_refs/audio/make_beast.py`; спрайты рыб — `Docs/art_refs/ambience/make_ambience_sprites.py`, отладка — `/soamoment`) |
| `UI/DevMenu`, `UI/StructureTool` | самодельный интерфейс инструментов разработки; у построек — тулбар, окна сохранения и библиотеки, интерактивное превью (`StructureViewport`) и рендер в RenderTarget |
| `UI` (плоско) | `SoAHudDraw`, `ToolText` — общие примитивы рисования интерфейса |
| `UI/KeeperDialogue` | своё окно разговора со Смотрительницей маяка вместо ванильного (хук `Main.GUIChatDrawInner`): латунная рамка, портрет в иллюминаторе-циферблате, текст по буквам под тиканье часов, `*слово*` — выделение. Арт — `Assets/Textures/UI/KeeperDialogSheet.png` (`Docs/art_refs/lighthouse_keeper/make_dialogue_ui.py`), звук — `Assets/Sounds/Keeper` (`make_tick.py`); выключается в клиентском конфиге |
| `Utils` | `SoACombat` (проверка «промок»), `SoAEasing` (кривые плавности), `WaterShore` (открытая вода и берег для тварей, прыжок по дуге `ArcHop`), шум |
| `Utils/PatternTile` | тайл с узором крупнее клетки (4×2 тайла) и своей кромкой на скосах и вогнутых углах: выбор кадра листа для `VoidMasonry` и `WandererVelvet` |
| `Utils/Structures` | структуры: `StructureData`/`StructureIO`, библиотека, выделение, размещение, история отмены, фильтры |
| `Weapons` | общие основы оружия: `ClubItem` + `ClubProjectile` — тяжёлое оружие «замах → зарядка по ступеням → взмах» (Зубодробилка, Коса огненной бури); `HeldProjectiles` — удержание снаряда в руке и зеркалирование рук |
| `Config` | `SoAClientConfig` — настройки игрока (тряска экрана); `SoADevConfig` — в `Dev/DevMenu` |
| `CustomClasses` | по одному файлу на назначение |
| `Backgrounds` | фоны: `Ocean/` — задник Ничьего берега (гряды, корабль, вода; рисует `OceanBackdrop`, исходники `Docs/art_sources/Ocean`, сборка `Docs/art_refs/ocean/build_ocean_layers.sh`); `NobodysShore_background*` — прежний фон биома, не используется; `Swamp/` — слои-данные задника болота у деревни (`SwampLayer_0..4` и `2b`: тон, материал, блик; у дальних — грунт `_Ground`; рисует `SwampBackdrop`, слои неподвижны). Рисовать — в `SwampLayer_*_Color.png` (настоящие цвета), данные из них собирает `Docs/art_refs/swamp/build_swamp_layers.sh`. tML регистрирует как фоновый слот всё, что лежит под `Backgrounds/`. Задники, нарисованные своим кодом, обязаны проверять `Main.BackgroundEnabled` («Фон» в настройках видео) |

### Assets — то, что не привязано к классу

| Папка | Что внутри |
|---|---|
| `Effects` | шейдеры: `.fx` (источник), `.fxo`, `.xnb` (то, что грузит игра), `Compiler/fxc.exe` |
| `Textures` | `Vfx/` — шумы, свечения и листы эффектов (`WaveNoise`, `BeamDistortion`, `TideGeyser` — лист струи, `SwampNoise` — шум тумана болота; слои задника — в `Common/Backgrounds/Swamp`); `UI/` — шкала копья и окно Смотрительницы; `Ambience/` — живой мир |
| `Sounds` | `Weapons/` — звуки всего оружия одной папкой, имя начинается с оружия; `KingCrab/`, `Keeper/`; эмбиент: `Swamp/` и `Tide/` — ogg из Sonniss GDC 2026 (лицензия GDC Game Audio, указание авторства не требуется); нарезка, громкость и швы петель — `Docs/art_refs/audio/make_ambience.py`; `Tide/DrownedBell` — синтез, `Docs/art_refs/audio/make_bell.py` |
| `Gores`, `Structures` | горы, файлы структур: `sunken_ship`, `breakwater_ruin` (руины волнолома у края мира, ждёт постройки; без файла там голый риф), `lighthouse` (маяк, восстановлен скриптом `Docs/tools/structures/lighthouse.py` по скриншоту), `CloakArena` — арена Пустотного скитальца |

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
