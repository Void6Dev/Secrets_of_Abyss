// Задник болота у деревни (SwampBackdrop.cs). Три прохода:
//   LayerPass — слой растительности. Слой — это ДАННЫЕ, а не цвет (make_swamp_backdrop.py):
//     R — тон 0..1, G — материал (0 дерево, 0.5 листва, 1 седой мох), B — блик по кромке,
//     A — покрытие. Цвет даёт время суток: тень, свет, мох, блик и туман приходят из C#,
//     туман — воздушная перспектива: чем дальше слой, тем сильнее он растворён.
//     Ветер — по объектам (карта движения uImage2, make_motion.py): каждый пиксель знает
//     якорь своего объекта, род и гибкость. Крона и кусок полога сдвигаются целиком и почти
//     стоят — лишь «дышат» и клонятся на арт-пиксель в порыве; мох и лозы висят на кроне и
//     гнутся ниже крепления, тростник — от корня; стволы, корни и земля не движутся. Порыв
//     берётся в якоре объекта: фронты бегут по самому слою слева направо, налетают резко,
//     стихают медленно, — и лес клонится волной, а не дёргается по пикселю. Сдвиг — целый
//     шаг в арт-пиксель; пиксель кадра собирается из соседей: кто из них своим сдвигом
//     пришёл сюда, тот и виден (прядь впереди кроны, крона впереди ствола), никто — то, что
//     было позади (B карты), или пусто. Силуэт поэтому не рвётся и не мылится.
//     StillPass — то же без ветра: самый дальний слой.
//   MistPass — полоса тумана перед слоем: густая у его подножия, вверх редеет клочьями.
//     Узор — два слоя шума (uImage1), сетка 2x2 едет вместе с туманом, а не стоит на экране.
//   WaterPass — вода под ближними слоями (гиганты и тростник стоят в озере; дальние слои —
//     на земле, её рисует StillPass полосой данных _Ground): от подножия слоя до низа кадра
//     тёмное чайное зеркало. В нём — сам слой вверх ногами (стволы и корни уходят в воду), а
//     где слой пуст — блик неба; отражение дрожит рябью и тем слабее, чем ниже (ближе к нам:
//     на мелком угле зеркало ярче). Кромка — тонкий блик неба, над ней стелется туман; в толще
//     ползёт муть, вглубь темнее, вдали тонет в тумане слоя.
// Рисовать в SpriteSortMode.Immediate + AlphaBlend (premultiplied), пасс — вручную.

sampler uImage0 : register(s0);   // LayerPass: данные слоя (точечно, по кругу); MistPass: квад
sampler uImage1 : register(s1);   // шум SwampNoise (линейно, по кругу)
sampler uImage2 : register(s2);   // LayerPass: карта движения — R якорь объекта (128 + сдвиг до него,
                                  // арт-пикс), G род * 64 + гибкость * 63, B тон того, что позади
                                  // (0 — пусто) (точечно, по кругу)
sampler uImage3 : register(s3);   // WaterPass: данные слоя над водой — отражение (точечно, по кругу)

// --- LayerPass ---
float3 uShadow;       // цвет тона 0
float3 uLit;          // цвет тона 1
float3 uMoss;         // мох на тоне 1
float3 uRim;          // блик кромки (добавляется)
float3 uFog;          // цвет тумана
float uFogAmount;     // 0..1 растворение слоя в тумане
float2 uTexSize;      // размер текстуры слоя, тексели
float uSway;          // размах качания свободного конца, арт-пикселей
float uTileX;         // px слоя у левого края этой плитки: порыв бежит по слою, а не по экрану
float uGustShift;     // сдвиг поля порывов слоя: у соседних слоёв порыв приходит не одновременно
float uGustPower;     // сила порывов: ветер мира, ветреные и тихие минуты, дождь (C#)
float uWindDir;       // куда дует: 1 вправо, -1 влево; при смене ветра плавно проходит через 0,
                      // и качание стихает, а не перескакивает в другую сторону
float uTime;

// --- MistPass, WaterPass ---
float4 uRect;         // x, y, w, h квада, px кадра (до зума)
float2 uScroll;       // параллакс и дрейф тумана, px
float uBaseY;         // подножие полосы, px кадра
float uBand;          // высота, на которой туман редеет в e^2.2 раз, px
float uDensity;       // 0..1

// --- WaterPass ---
float3 uWaterTop;     // вода у кромки и в глубине — уже под светом времени суток
float3 uWaterDeep;
float uLayerStartX;   // px кадра, где начинается плитка слоя: отражение — тот же слой
float uWaterRise;     // px: вода стоит выше подножия слоя — корни уходят в неё
float uMirror;        // сила зеркала у кромки (дождь рвёт его рябью)

static const float ArtPx = 2.0;
static const float MassFlex = 0.5;     // = MASS_FLEX в make_motion.py: на нём висят пряди
static const float MassRate = 0.6;     // своё колыхание: масса «дышит» раз в ~10 с...
static const float StrandRate = 1.9;   // ...прядь и тростинка — раз в ~3 с

// Хэш без синуса (Hoskins): дёшево, а сдвиг считается до шести раз на пиксель
float Hash11(float p)
{
    p = frac(p * 0.1031);
    p *= p + 33.33;
    p *= p + p;
    return frac(p);
}

// Порыв в точке слоя x (px, по ветру): фронты бегут по ветру, налетают резко и медленно
// стихают. Два ряда фронтов разной длины и скорости, у каждого фронта своя сила
float Gust(float x)
{
    float2 s = float2(uTime * 95.0 - x, uTime * 150.0 - x + 700.0) / float2(2900.0, 1650.0);
    float2 front = floor(s);
    float2 p = s - front;                                      // 0 — фронт только что пришёл
    float2 decay = saturate((0.65 - p) / 0.58);
    float2 shape = saturate(p / 0.07) * decay * decay;
    float2 power = 0.35 + 0.65 * frac(front * 0.618034 + float2(0.13, 0.71));
    return max(shape.x * power.x, shape.y * power.y * 0.6) * uGustPower;
}

// Целый сдвиг пикселя по ветру в арт-пикселях. Зависит только от его карты движения и места
// x в слое: откуда бы на этот пиксель ни посмотрели, он сдвинут одинаково — поэтому сбор не
// рвёт объект. y — порыв в якоре: в порыв листва поворачивается к свету
float2 Shift(float4 motion, float x, float reach, float dir)
{
    float code = floor(motion.g * 255.0 + 0.5);
    float kind = floor(code / 64.0);
    [branch] if (kind > 2.5)
        return float2(0.0, 0.0);
    float flex = (code - kind * 64.0) / 63.0;
    float anchor = x + (floor(motion.r * 255.0 + 0.5) - 128.0) * ArtPx;
    float gust = Gust(anchor * dir + uGustShift);
    float h = Hash11(anchor);
    float rate = kind < 0.5 ? MassRate : StrandRate;
    float idle = sin(uTime * rate * (0.8 + 0.4 * h) + h * 6.2832) * abs(uWindDir);
    float mass = gust * 0.9 + idle * 0.25 * (0.6 + 0.8 * gust);
    float strand = gust + idle * 0.45 * (0.5 + 0.8 * gust);
    float d = kind < 0.5 ? flex * mass : (kind < 1.5 ? MassFlex * mass + flex * strand : flex * strand);
    return float2(clamp(floor(d * uSway + 0.5), -1.0, reach), gust);
}

// Кто впереди, если на пиксель пришли двое: прядь и тростинка впереди кроны, крона — ствола
float Rank(float4 motion)
{
    float code = floor(motion.g * 255.0 + 0.5);
    float kind = floor(code / 64.0);
    return kind > 2.5 ? 0.0 : (kind < 0.5 ? 1.0 : 2.0 + (code - kind * 64.0) / 63.0);
}

float4 LayerColor(float4 d, float gust, float vertexAlpha)
{
    float mossWeight = saturate((d.g - 0.75) * 4.0);
    float3 leaf = lerp(uShadow, uLit, d.r);
    float3 moss = lerp(uShadow, uMoss, d.r);
    float3 color = lerp(leaf, moss, mossWeight) + uRim * d.b;
    // В порыв листва поворачивается к свету: кромки вспыхивают сильнее
    if (d.g > 0.25)
        color += uRim * (d.b * 0.6 + 0.12) * gust;
    color = lerp(color, uFog, uFogAmount);
    float alpha = d.a * vertexAlpha;
    return float4(color * alpha, alpha);
}

// reach — на сколько арт-пикселей по ветру самый дальний сдвиг слоя (против ветра — на один).
// Соседи-источники лежат против ветра: k арт-пикселей назад — сдвиг k сюда
float4 LayerPS(uniform float reach, float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float dir = uWindDir < 0.0 ? -1.0 : 1.0;
    float x = uTileX + uv.x * uTexSize.x;
    float4 best = float4(0.0, 0.0, 0.0, 0.0);
    float bestRank = -1.0;
    float bestGust = 0.0;
    [loop] for (int k = -1; k <= (int)reach; k++)
    {
        float4 src = float4(uv.x - dir * k * ArtPx / uTexSize.x, uv.y, 0.0, 0.0);
        float4 d = tex2Dlod(uImage0, src);
        float4 m = tex2Dlod(uImage2, src);
        [branch] if (d.a > 0.5)
        {
            float2 shift = Shift(m, x - dir * k * ArtPx, reach, dir);
            float rank = shift.x == k ? Rank(m) : -1.0;
            if (rank > bestRank)
            {
                best = d;
                bestRank = rank;
                bestGust = shift.y;
            }
        }
    }
    // Сюда никто не пришёл: внутри силуэта остаётся то, что было позади (листва, ствол)
    if (bestRank < 0.0)
    {
        float behind = tex2D(uImage2, uv).b;
        best = behind > 0.0 ? float4((behind * 255.0 - 1.0) / 254.0, 0.0, 0.0, 1.0) : best;
    }
    return LayerColor(best, bestGust, vertexColor.a);
}

// Неподвижный слой (самый дальний, грунт под слоями): без карты движения
float4 StillPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    return LayerColor(tex2D(uImage0, uv), 0.0, vertexColor.a);
}

float4 MistPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 screen = uRect.xy + uv * uRect.zw;
    float2 q = floor((screen + uScroll) / ArtPx) * ArtPx;
    float y = floor(screen.y / ArtPx) * ArtPx;

    float n = tex2D(uImage1, q / float2(900.0, 520.0)).r * 0.6
            + tex2D(uImage1, (q + float2(-uTime * 7.0, 0.0)) / float2(380.0, 260.0)).b * 0.4;
    float h = (uBaseY - y) / uBand;
    float band = h < 0.0 ? 1.0 : exp(-h * 2.2);
    float alpha = uDensity * band * (0.3 + 0.7 * smoothstep(0.32, 0.78, n)) * vertexColor.a;
    return float4(uFog * alpha, alpha);
}

float4 WaterPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 screen = uRect.xy + uv * uRect.zw;
    float x = floor((screen.x + uScroll.x) / ArtPx) * ArtPx;   // px слоя: узор едет вместе со слоем
    float depth = floor((screen.y - uBaseY) / ArtPx) * ArtPx;
    if (depth < 0.0)
        return float4(0.0, 0.0, 0.0, 0.0);

    // Рябь: длинные пологие полосы, отражение в них съезжает вбок на арт-пиксель-два
    float ripple = tex2D(uImage1, float2(x / 380.0 + uTime * 0.01, depth / 9.0 - uTime * 0.05)).g;
    float wobble = floor((ripple - 0.5) * (2.0 + depth * 0.03) + 0.5) * ArtPx;

    // Зеркало: тот же слой вверх ногами от уровня воды вниз
    float mx = screen.x + wobble - uLayerStartX;
    float my = uTexSize.y - 1.0 - uWaterRise - depth;
    float4 d = tex2D(uImage3, float2(mx, my + 0.5) / uTexSize);
    d = my < 0.0 ? float4(0.0, 0.0, 0.0, 0.0) : d;
    float4 tree = LayerColor(d, 0.0, 1.0);
    // где слой пуст — отражается лес за ним: у кромки тёмный подлесок, ниже — кроны и небо
    float3 far = lerp(uShadow, uFog, 0.4 + 0.45 * smoothstep(0.0, 220.0, depth));
    float3 mirror = tree.rgb + far * (1.0 - tree.a);
    float grazing = uMirror * (1.0 - smoothstep(0.0, 260.0, depth));

    // Своя вода: чайная у кромки, вглубь почти чёрная, в толще ползут мутные пятна
    float murk = tex2D(uImage1, float2(x / 520.0 + uTime * 0.003, depth / 300.0 - uTime * 0.002)).r;
    float3 color = lerp(uWaterTop, uWaterDeep, saturate(depth / 140.0)) * (0.85 + 0.3 * murk);
    color = lerp(color, mirror * lerp(0.45, 0.7, ripple), grazing);

    // Кромка ловит небо — тонкая рваная черта; над водой у берега стелется туман
    float edge = step(depth, 0.5) * step(0.6, ripple);
    color += uFog * 0.3 * edge;
    float mist = 0.3 * exp(-depth / 10.0);
    color = lerp(color, uFog, saturate(uFogAmount + mist * (1.0 - uFogAmount)));
    float alpha = vertexColor.a;
    return float4(color * alpha, alpha);
}

technique Technique1
{
    // Ближние слои качаются до трёх арт-пикселей по ветру, кипарисы вдали — на один
    pass LayerPass
    {
        PixelShader = compile ps_3_0 LayerPS(3.0);
    }
    pass LayerPassFar
    {
        PixelShader = compile ps_3_0 LayerPS(1.0);
    }
    pass StillPass
    {
        PixelShader = compile ps_3_0 StillPS();
    }
    pass MistPass
    {
        PixelShader = compile ps_3_0 MistPS();
    }
    pass WaterPass
    {
        PixelShader = compile ps_3_0 WaterPS();
    }
}
