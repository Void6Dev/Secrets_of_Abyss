// Screen-фильтр болота у деревни (SwampHazeFx в SwampAtmosphere.cs): воздух над стоячей водой
// и сама вода.
//   • грейд: тени уходят в глубокий зелёный, полутона — в оливу, кадр темнеет; яркое
//     (огни, окна, светлячки) почти не трогается — сумрак болота не гасит его огней;
//   • туман жмётся к земле и воде, рвётся на клочья с просветами и ползёт; выше — редкий,
//     задник не заливает. В тени он темнее, в луче светится. Над самым зеркалом озера
//     стелется свой тонкий слой (uWaterMist) — гуще на рассвете и в дождь;
//   • лучи сквозь полог — редкие пучки на случайном расстоянии друг от друга: в каждой клетке
//     вдоль лучей не больше одного, центр — где угодно в клетке, а «гнёзда» (медленный шум
//     вдоль лучей) решают, где пучков группа, где один-два, где пусто. Каждый пучок сам
//     загорается и гаснет, широкий или тонкий, со своей длиной; наклон — от солнца; по ним
//     проходят тени облаков. Начинаются под пологом (uRayTopY) и гаснут книзу: утром и вечером
//     длинные (uRayLength), в полдень короткие и бледные; в дождь их нет (C#). Тень от блоков
//     и крон — маска (A): сквозь землю свет не идёт. Туман светится в луче, в нём плавают
//     пылинки, то, что в нём стоит, освещено; уходя в воду, луч круто преломляется и гаснет;
//   • вода озера — своя: ванильная (непрозрачная) перекрашивается целиком, от живого зеркала
//     до дна. uImage3 — столбцы SwampWaterSurface (волна, зеркало, дно, ряска, берег рядом,
//     муть), uImage4 — свет мира по тайлам: вода ничем не светится сама, ночью и в тени тёмная.
//       – толща чайно-оливковая у зеркала, вглубь почти чёрная; у берега и свай — светлая
//         взвесь, от дна клубится ил, поднятый ходьбой; медленно ползут мутные пятна;
//       – тёмное зеркало: кадр над водой вверх ногами (задник, сваи, хижины, небо, игрок),
//         с волной, рябью и наклоном волны; чем ниже, тем слабее; яркое (окна, светлячки)
//         отражается ярко; дождь рвёт его рябью;
//       – по зеркалу: блик кромки (гребни к солнцу светлее), острова ряски, маслянистая
//         плёнка, грязная пена у берега и свай, круги от капель дождя;
//       – под водой: преломлённые лучи гаснут вглубь, по дну — блики;
//   • виньетка: кадр смыкается, как под пологом.
// Воздух — только под открытым небом: маска uImage1 (тексель на тайл, размыта) говорит, где земля.
// R — туман 0..1 (в грунт гаснет за ~8 тайлов, в доме ослаблен), G — высота над землёй
// (0..1 на MaskHeightTiles), B — грейд (гаснет в грунт гораздо мягче, за ~24 тайла: цвет
// уходит под землю плавно, без полосы по линии поверхности), A — сколько солнца доходит сюда
// сквозь всё, что выше по лучу. Виньетка — эффект экрана, маской не режется.
// Пиксели эффектов 2x2, как у спрайтов. Глубины и экспоненты ограничены: inf * 0 = NaN.
// Объявлены ВСЕ стандартные параметры ScreenShaderData (без любого из них — NRE в Apply).
sampler uImage0 : register(s0); // экран
sampler uImage1 : register(s1); // маска неба (линейно)
sampler uImage2 : register(s2); // шум SwampNoise (линейно, по кругу)
sampler uImage3 : register(s3); // столбцы зеркала озера (по точкам)
sampler uImage4 : register(s4); // свет мира по тайлам, та же сетка, что у маски (линейно)
float3 uColor;          // цвет тумана
float3 uSecondaryColor; // цвет лучей
float uOpacity;         // присутствие 0..1
float2 uScreenResolution;
float2 uScreenPosition;
float2 uTargetPosition;
float2 uDirection;
float uProgress;
float uTime;
float uIntensity;       // сила грейда 0..1
float2 uImageOffset;
float2 uZoom;
// Свои параметры (ставят SwampHazeFx и SwampHazeShaderData)
float3 uLift;           // куда уходят тени
float uLiftAmount;
float3 uGrade;          // множитель цвета грейда
float uDarken;
float uFogDensity;
float uGroundMistTiles; // туман гаснет вверх от земли в e раз за столько тайлов
float uRays;            // сила лучей
float uRaySlant;        // px вбок на px вниз
float uRayPivotY;       // px мира: вокруг этой высоты лучи поворачиваются за солнцем
float uRayTopY;         // px мира: отсюда, из-под полога, лучи начинаются
float uRayLength;       // px: за столько луч гаснет в e раз
float uVignette;
float2 uWorldTopLeft;   // px мира в левом верхнем углу кадра
float2 uWorldViewSize;  // сколько px мира видно в кадре
float2 uMaskOriginTiles;
float2 uMaskSizeTiles;
// Вода
float uWater;           // 0..1, 0 — воды не трогаем
float uWaveLeft;        // px мира левого столбца
float uWaveWidth;       // px мира на всю текстуру столбцов
float uSurfaceBase;     // px мира, от которого отсчитаны высоты зеркала и дна
float3 uWaterTop;       // толща у зеркала и в глубине, до света мира
float3 uWaterDeep;
float3 uSilt;           // взвесь и ил
float uMirror;          // сила зеркала у кромки
float uRain;            // 0..1: рябь, круги от капель, рваное отражение
float uWaterMist;       // туман над зеркалом

static const float PixelPx = 2.0;
static const float TilePx = 16.0;
static const float MaskHeightTiles = 32.0;
static const float MaxWave = 8.0;        // = SwampWaterSurface.MaxWavePx
static const float WaveBandPx = 14.0;    // волна сдвигает кадр на столько px вверх и вниз от зеркала
static const float DeepPx = 150.0;       // за столько px от зеркала толща темнеет до глубинной
static const float MirrorFadePx = 170.0; // отражение слабеет книзу в e раз за столько px
static const float FogIntoWaterPx = 20.0; // туман над водой заходит в толщу не глубже
static const float BeamCell = 150.0;     // px вдоль луча на клетку: в клетке не больше одного пучка
static const float RayGain = 1.1;
static const float3 Luma = float3(0.299, 0.587, 0.114);
static const float3 DuckLight = float3(0.46, 0.62, 0.16);  // ряска: светлые и тёмные крупинки
static const float3 DuckDark = float3(0.22, 0.36, 0.1);
static const float3 Foam = float3(0.66, 0.64, 0.5);         // грязная пена

// Хэши без синуса (Hoskins): синус в ps_3_0 дорог, а хэшей на пиксель — десятки
float Hash(float2 p)
{
    float3 p3 = frac(p.xyx * 0.1031);
    p3 += dot(p3, p3.yzx + 33.33);
    return frac((p3.x + p3.y) * p3.z);
}

float4 Hash4(float p)
{
    float4 p4 = frac(p * float4(0.1031, 0.1030, 0.0973, 0.1099));
    p4 += dot(p4, p4.wzxy + 33.33);
    return frac((p4.xxyz + p4.yzzw) * p4.zywx);
}

float4 MaskAt(float2 world)
{
    return tex2Dlod(uImage1, float4((world / TilePx - uMaskOriginTiles) / uMaskSizeTiles, 0.0, 0.0));
}

float3 LightAt(float2 world)
{
    return tex2Dlod(uImage4, float4((world / TilePx - uMaskOriginTiles) / uMaskSizeTiles, 0.0, 0.0)).rgb;
}

float ColumnU(float worldX)
{
    return (worldX + 1.0 - uWaveLeft) / max(uWaveWidth, 1.0);
}

float Height16(float4 c)
{
    return uSurfaceBase + round(c.g * 255.0) * 256.0 + round(c.b * 255.0);
}

// Ряд 0: x — волна (px, + вверх), y — ровное зеркало (px мира), z — 1 вода, 0.5 свая в воде, 0 нет
float3 Column(float worldX)
{
    float4 c = tex2Dlod(uImage3, float4(ColumnU(worldX), 1.0 / 6.0, 0.0, 0.0));
    float wave = (c.r * 255.0 - 127.5) / 127.5 * MaxWave;
    return float3(wave, Height16(c), c.a);
}

// Ряд 1: x — ряска 0..1, y — дно (px мира), z — берег или свая рядом 0..1; ряд 2: w — муть со дна
float4 ColumnMore(float worldX)
{
    float4 b = tex2Dlod(uImage3, float4(ColumnU(worldX), 3.0 / 6.0, 0.0, 0.0));
    float4 c = tex2Dlod(uImage3, float4(ColumnU(worldX), 5.0 / 6.0, 0.0, 0.0));
    return float4(b.r, Height16(b), b.a, c.r);
}

// Пучок, живущий в клетке k вдоль лучей: есть ли он (гнёзда — медленный шум вдоль лучей: где-то
// густо, где-то пусто), где центр (любое место клетки — шага не видно), тонкий он или широкий,
// какой длины, из какого просвета полога (на разной высоте) и как живёт: медленно загорается,
// светит и гаснет. below — сколько px под верхом полога
float BeamIn(float u, float k, float below)
{
    float4 h = Hash4(k + 71.0);
    float nest = tex2Dlod(uImage2, float4(k * BeamCell / 6100.0 + uTime * 0.0011, 0.47, 0.0, 0.0)).r;
    float chance = smoothstep(0.4, 0.74, nest) * 0.75;
    float wide = step(0.62, h.z);
    float w = wide > 0.5 ? lerp(44.0, 110.0, (h.z - 0.62) / 0.38) : lerp(10.0, 24.0, h.z / 0.62);
    float soft = w * 0.32;
    float d = abs(u - (k + h.y) * BeamCell);
    float core = 1.0 - smoothstep(w * 0.5 - soft, w * 0.5 + soft, d);
    float e = saturate(d / (w * 0.5 + soft));
    core *= 0.65 + 0.35 * (1.0 - e * e);
    float life = smoothstep(0.1, 0.4, abs(frac(uTime * (0.015 + 0.025 * h.w) + h.w * 7.0) - 0.5));
    float gap = below - frac(h.y * 13.7) * 220.0;                   // просвет, из которого бьёт пучок
    float along = max(gap, 0.0) * sqrt(1.0 + uRaySlant * uRaySlant);
    float reach = exp(-min(along / (uRayLength * (0.6 + 0.8 * frac(h.w * 7.3))), 30.0));
    return core * life * reach * smoothstep(0.0, 220.0, gap) * step(h.x, chance) * (wide > 0.5 ? 1.0 : 0.6);
}

// Лучи вдоль u = x - slant * (y - pivot): на одном луче u одно и то же. Полог качается — края
// дышат; по лучам проходят тени облаков
float Shafts(float u, float y)
{
    float below = y - uRayTopY;
    u += sin(uTime * 0.4 + u * 0.01) * 2.0;
    float k = floor(u / BeamCell);
    float sum = BeamIn(u, k - 1.0, below) + BeamIn(u, k, below) + BeamIn(u, k + 1.0, below);
    float cloud = 0.55 + 0.45 * smoothstep(0.25, 0.65, tex2Dlod(uImage2, float4(u / 7000.0 - uTime * 0.004, 0.91, 0.0, 0.0)).b);
    return saturate(sum) * cloud;
}

float4 HazePS(float2 uv : TEXCOORD0) : COLOR0
{
    float t = uTime;
    float2 world = uWorldTopLeft + uv * uWorldViewSize;
    world = floor(world / PixelPx) * PixelPx;
    float4 scene = tex2D(uImage0, uv);
    float3 color = scene.rgb;
    float inWater = 0.0;
    float waterDepth = 0.0;
    float aboveLake = 1000.0;                            // px над живым зеркалом (туман над водой)

    // ---- Вода ----
    float3 col = Column(world.x);
    col.y = floor(col.y / PixelPx) * PixelPx;            // зеркало — по сетке арт-пикселей
    [branch] if (col.z > 0.25 && uWater > 0.001 && world.y > col.y - WaveBandPx - 1.0)
    {
        float wave = col.x * step(0.75, col.z) * uWater;
        float rest = world.y - col.y;                   // под ровным зеркалом
        float band = saturate(1.0 - abs(rest) / WaveBandPx);
        float shift = round(wave * band / PixelPx) * PixelPx;
        scene = tex2Dlod(uImage0, float4(uv + float2(0.0, shift / uWorldViewSize.y), 0.0, 0.0));
        color = scene.rgb;
        float live = col.y - round(wave / PixelPx) * PixelPx;   // живое зеркало
        float depth = world.y - live;
        float4 more = ColumnMore(world.x);
        inWater = step(0.0, depth) * step(world.y, more.y) * uWater;
        aboveLake = live - world.y;
        // Дальше всё умножается на inWater — а высоко над зеркалом exp(-depth) уходит в
        // бесконечность, и inf * 0 = NaN. Поэтому глубина — только вниз
        float below = max(depth, 0.0);
        waterDepth = below;
        float3 light = LightAt(world);

        // Толща: чай у зеркала, вглубь почти черно; у берега и свай — взвесь, от дна — ил
        float murk = tex2Dlod(uImage2, float4(world.x / 420.0 + t * 0.004, world.y / 260.0 - t * 0.003, 0.0, 0.0)).b;
        float3 water = lerp(uWaterTop, uWaterDeep, saturate(below / DeepPx)) * (0.82 + 0.36 * murk);
        float cloud = tex2Dlod(uImage2, float4(world.x / 160.0 - t * 0.006, world.y / 90.0 + t * 0.02, 0.0, 0.0)).g;
        float silt = more.z * (0.35 + 0.65 * cloud) * exp(-below / 70.0) * 0.6;
        float fromBed = max(more.y - world.y, 0.0);
        float stir = more.w * smoothstep(0.3, 0.75, cloud) * exp(-fromBed / (24.0 + 90.0 * more.w));
        water = lerp(water, uSilt, saturate(silt + stir * 0.85));

        // Солнце под водой: луч у зеркала преломляется круче и гаснет вглубь, по дну — блики
        float sunAtSurface = MaskAt(float2(world.x, col.y - 12.0)).a * uRays;
        water *= light;
        [branch] if (sunAtSurface > 0.003 && below < 200.0)
        {
            float uWaterRay = world.x - uRaySlant * 0.6 * below - uRaySlant * (col.y - uRayPivotY);
            float caustic = smoothstep(0.55, 0.8, tex2Dlod(uImage2, float4(world.x / 140.0 + t * 0.02, world.y / 70.0 - t * 0.015, 0.0, 0.0)).g);
            float under = Shafts(uWaterRay, col.y) * sunAtSurface * exp(-below / 40.0) * (0.5 + caustic);
            water += uSecondaryColor * under * 0.22 * light;
        }

        // Тёмное зеркало: кадр над водой вверх ногами, сдвинутый наклоном волны и рябью
        float slope = Column(world.x + PixelPx).x - Column(world.x - PixelPx).x;
        float ripple = tex2Dlod(uImage2, float4(world.x / 90.0 + t * 0.21, world.y / 7.0 - t * 0.5, 0.0, 0.0)).g - 0.5;
        float jitter = round((slope * 1.5 + ripple * (3.0 + below * 0.05 + 14.0 * uRain)) / PixelPx) * PixelPx;
        float2 mirrorWorld = float2(world.x + jitter, 2.0 * live - world.y - PixelPx);
        float2 mirrorUv = (mirrorWorld - uWorldTopLeft + 0.5) / uWorldViewSize;
        float3 mirror = tex2Dlod(uImage0, float4(mirrorUv, 0.0, 0.0)).rgb;
        float bright = smoothstep(0.5, 0.9, dot(mirror, Luma));
        float fresnel = uMirror * exp(-min(below / MirrorFadePx, 20.0)) * saturate(mirrorUv.y * 30.0) * (1.0 - 0.55 * uRain);
        water = lerp(water, mirror * lerp(0.62, 1.0, bright), fresnel);

        // По зеркалу. Кромка: гребни к солнцу ловят небо, впадины темнее
        float edge = step(depth, 1.5);
        float facing = slope * sign(uRaySlant + 0.0001);
        water += light * uColor * edge * (0.18 + 0.3 * saturate(facing * 0.5));
        // Маслянистая плёнка: радужные разводы у самого зеркала
        float sheenN = tex2Dlod(uImage2, float4((world.x - t * 0.8) / 260.0, world.y / 90.0 + t * 0.01, 0.0, 0.0)).r;
        float sheen = smoothstep(0.64, 0.72, sheenN) * exp(-below / 10.0) * (1.0 - more.x);
        float3 sheenColor = lerp(float3(0.55, 0.8, 0.45), float3(0.75, 0.6, 0.95), frac(world.x / 300.0 + t * 0.02));
        water += sheenColor * sheen * 0.1 * light;
        // Ряска: крупинки по арт-пикселю у зеркала, у густой — в два ряда
        float speck = Hash(float2(floor(world.x / PixelPx), 1.0));
        float duckRow = step(depth, 1.5) * step(speck, more.x * 0.97)
                      + step(1.5, depth) * step(depth, 3.5) * step(speck, more.x - 0.4);
        float3 duck = lerp(DuckDark, DuckLight, step(0.5, Hash(float2(floor(world.x / PixelPx), 7.0))));
        water = lerp(water, duck * light, saturate(duckRow));
        // Пена у берега и свай: грязные крупинки, их больше, когда волна бьёт
        float foamN = Hash(float2(floor(world.x / PixelPx), floor(t * 1.5 + Hash(float2(floor(world.x / 8.0), 3.0)) * 7.0)));
        float foam = step(depth, 3.5) * step(foamN, more.z * (0.45 + abs(col.x) * 0.12) * (1.0 - 0.6 * step(1.5, depth)));
        water = lerp(water, Foam * light, foam);
        // Круги от капель: две черты разбегаются по зеркалу от места, куда упала капля
        [branch] if (uRain > 0.01 && depth < 2.5)
        {
            float cellX = floor(world.x / 24.0);
            float tc = t * 2.6 + Hash(float2(cellX, 9.1)) * 10.0;
            float n = floor(tc);
            float drop = step(Hash(float2(cellX, n)), uRain * 0.85);
            float centre = (cellX + 0.2 + 0.6 * Hash(float2(cellX, n + 0.5))) * 24.0;
            float ringX = abs(abs(world.x - centre) - frac(tc) * 12.0);
            water += light * uColor * drop * step(ringX, 1.0) * (1.0 - frac(tc)) * 0.6;
        }

        color = lerp(color, water, inWater);
    }

    // ---- Воздух ----
    float4 mask = MaskAt(world);
    float fogMask = mask.r * uOpacity * lerp(1.0, exp(-min(waterDepth / FogIntoWaterPx, 20.0)), inWater);
    float gradeMask = mask.b * uOpacity;
    float height = mask.g * MaskHeightTiles;

    float luma = dot(color, Luma);
    float keep = smoothstep(0.62, 0.95, luma);

    // Грейд — по своей, мягкой маске
    float3 graded = color * (1.0 - uLiftAmount) + uLift * uLiftAmount;
    graded = lerp(graded, graded * uGrade, uIntensity);
    graded *= 1.0 - uDarken;
    graded = lerp(graded, color, keep);
    float3 base = color;
    color = lerp(base, graded, gradeMask);

    // Свет в этой точке воздуха: узор лучей и тень от всего выше по лучу (A). Ночью, в тени
    // и под пологом без просвета лучей нет — и считать их незачем
    float u = world.x - uRaySlant * (world.y - uRayPivotY);
    float sun = mask.a * uRays;
    float light = 0.0;
    [branch] if (sun > 0.003 && world.y > uRayTopY)
        light = Shafts(u, world.y) * sun;
    float glow = saturate(light * 2.2);

    // Туман жмётся к земле и воде и рвётся на клочья с просветами, выше — редкий.
    // В тени он темнее, в луче — светится: так и видно, где идёт свет
    float n = tex2D(uImage2, float2(world.x / 900.0 + t * 0.004, world.y / 420.0)).r * 0.6
            + tex2D(uImage2, float2(world.x / 340.0 - t * 0.008, world.y / 200.0)).b * 0.4;
    float wisp = smoothstep(0.32, 0.62, n);
    float ground = exp(-height / uGroundMistTiles);
    float dens = (0.05 + 0.95 * ground) * (0.2 + 0.8 * wisp);
    float3 fogColor = lerp(uColor * 0.72, uColor + uSecondaryColor * 0.5, glow);
    color = lerp(color, fogColor, saturate(uFogDensity * dens) * (1.0 - keep * 0.6) * fogMask);
    // Над зеркалом — свой слой: стелется прядями, медленно тянется вдоль воды и чуть заходит
    // за кромку; чем он гуще (рассвет, дождь), тем выше поднимается
    float mistHeight = 16.0 + 56.0 * uWaterMist;
    float2 m = float2(world.x, aboveLake);
    float wisps = tex2D(uImage2, float2(m.x / 380.0 - t * 0.011, m.y / (mistHeight * 1.6) + t * 0.004)).g * 0.6
                + tex2D(uImage2, float2(m.x / 150.0 + t * 0.017, m.y / (mistHeight * 0.7))).r * 0.4;
    float lift = smoothstep(-4.0, 10.0, aboveLake) * exp(-clamp(aboveLake, 0.0, 400.0) / mistHeight);
    float overWater = uWaterMist * lift * smoothstep(0.38, 0.72, wisps) * uOpacity;
    color = lerp(color, fogColor * 1.05, saturate(overWater * 0.75) * (1.0 - keep * 0.6));
    dens = saturate(dens + overWater);

    // Лучи: свет, рассеянный воздухом вдоль пучка, — немного всегда, в тумане сильнее.
    // Вокруг — слабое широкое сияние. Что стоит в луче, освещено им
    float halo = smoothstep(0.3, 0.85, tex2D(uImage2, float2(u / 5200.0, 0.19)).g) * sun * 0.08
               * smoothstep(0.0, 96.0, world.y - uRayTopY);
    float beam = saturate(light * (0.55 + 1.1 * dens) * RayGain + halo);

    // Пылинки: по одной на клетку 24 px у трети клеток, качаются и мерцают; видны только в луче
    [branch] if (glow > 0.01)
    {
        float2 cell = floor(world / 24.0);
        float4 h = Hash4(cell.x * 157.0 + cell.y);
        float2 mote = cell * 24.0 + 4.0 + h.yz * 14.0
                    + float2(sin(t * 0.35 + h.x * 40.0), cos(t * 0.27 + h.w * 25.0)) * 3.0;
        mote = floor(mote / PixelPx) * PixelPx;
        float2 md = abs(world - mote);
        float speckle = step(h.x, 0.35) * step(md.x + md.y, 0.5) * (0.5 + 0.5 * sin(t * 1.7 + h.w * 60.0));
        beam = saturate(beam + speckle * glow * 0.8);
    }

    float air = fogMask * (1.0 - inWater);
    float3 shafted = (1.0 - (1.0 - color) * (1.0 - uSecondaryColor * beam)) * (1.0 + light * 0.3);
    color = lerp(color, shafted, air * (1.0 - keep));

    // Виньетка — эффект кадра, не мира: только по присутствию
    float2 centered = uv - 0.5;
    float vignette = 1.0 - uVignette * uOpacity * smoothstep(0.25, 0.75, dot(centered, centered) * 2.0);
    color *= lerp(1.0, vignette, 1.0 - keep);

    return float4(color, scene.a);
}

technique Technique1
{
    pass HazePass
    {
        PixelShader = compile ps_3_0 HazePS();
    }
}
