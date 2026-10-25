// Задник болота у деревни (SwampBackdrop.cs). Три прохода:
//   LayerPass — слой растительности. Слой — это ДАННЫЕ, а не цвет (make_swamp_backdrop.py):
//     R — тон 0..1, G — материал (0 дерево, 0.5 листва, 1 седой мох), B — блик по кромке,
//     A — покрытие. Цвет даёт время суток: тень, свет, мох, блик и туман приходят из C#,
//     туман — воздушная перспектива: чем дальше слой, тем сильнее он растворён.
//     Ветер — по объектам, а не полосами: карта движения слоя (uImage2) даёт каждому пикселю
//     фазу его объекта (пучок листвы, борода мха, лоза, тростинка — у каждого свой ритм)
//     и гибкость: 0 у крепления, 1 на свободном конце. Мох и лозы гнутся от места, где висят,
//     тростник — от корня, лианы качаются серединой, массы полога почти стоят, дерево не
//     движется вовсе. По лесу бегут порывы (шум): в порыве всё клонится по ветру, кончики
//     приподнимаются по дуге и ловят свет. Качающийся пиксель берётся со сдвигом,
//     неподвижный — на месте: листва ходит поверх стволов, не разрезая их. Сдвиг — шагом
//     в арт-пиксель (2 тексела), пиксель-арт не мылится.
//   MistPass — полоса тумана перед слоем: густая у его подножия, вверх редеет клочьями.
//     Узор — два слоя шума (uImage1), сетка 2x2 едет вместе с туманом, а не стоит на экране.
//   WaterPass — вода под слоем, от его подножия до низа кадра, как водные блоки мира: та же
//     текстура ванильного стиля воды (светлая кромка, полоса волны, тело), только непрозрачная
//     и под светом задника. Вязкая: кадры волны сменяются медленно, кромка лениво вспучивается
//     на арт-пиксель, в толще ползут мутные пятна; вглубь темнее, вдали тонет в тумане слоя.
// Рисовать в SpriteSortMode.Immediate + AlphaBlend (premultiplied), пасс — вручную.

sampler uImage0 : register(s0);   // LayerPass: данные слоя (точечно, по кругу); MistPass: квад
sampler uImage1 : register(s1);   // шум SwampNoise (линейно, по кругу)
sampler uImage2 : register(s2);   // LayerPass: карта движения слоя — R фаза объекта, G гибкость,
                                  // B тон дерева под листвой (0 — нет) (точечно)
sampler uImage3 : register(s3);   // WaterPass: текстура воды текущего стиля (точечно)

// --- LayerPass ---
float3 uShadow;       // цвет тона 0
float3 uLit;          // цвет тона 1
float3 uMoss;         // мох на тоне 1
float3 uRim;          // блик кромки (добавляется)
float3 uFog;          // цвет тумана
float uFogAmount;     // 0..1 растворение слоя в тумане
float2 uTexSize;      // размер текстуры слоя, тексели
float uSway;          // размах качания свободного конца, тексели
float uPhase;         // сдвиг порывов слоя: у соседних слоёв порыв приходит не одновременно
float uTime;

// --- MistPass, WaterPass ---
float4 uRect;         // x, y, w, h квада, px кадра (до зума)
float2 uScroll;       // параллакс и дрейф тумана, px
float uBaseY;         // подножие полосы, px кадра
float uBand;          // высота, на которой туман редеет в e^2.2 раз, px
float uDensity;       // 0..1

// --- WaterPass ---
float2 uLiquidSize;   // размер текстуры воды, тексели (кадры по 16 px с зазором 2)
float uLiquidFrame;   // кадр волны на кромке
float3 uWaterLight;   // свет и оттенок времени суток для воды

static const float ArtPx = 2.0;

float4 LayerPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float4 motion = tex2D(uImage2, uv);
    float phase = motion.r;
    float flex = motion.g;

    // Порыв: бегущая по слою волна шума. Период шума кратен ширине слоя — шва на стыке нет
    float gustU = uv.x * 2.0 - uTime * 0.035 + uPhase;
    float gust = smoothstep(0.35, 0.8, tex2D(uImage1, float2(gustU, 0.3 + uv.y * 0.15)).g);

    // Свой неровный ритм у каждого объекта; в порыв качается сильнее и клонится по ветру
    float beat = uTime * (1.2 + phase * 0.8) + phase * 6.2832;
    float swing = sin(beat) * 0.6 + sin(beat * 2.3 + 1.7) * 0.25;
    float dx = (swing * (0.5 + 0.7 * gust) + gust * 1.1) * uSway * flex;
    float dy = -abs(dx) * 0.35 * flex;                     // кончик уходит вбок по дуге, чуть вверх
    float2 offset = round(float2(dx, dy) / ArtPx) * ArtPx;

    float4 still = tex2D(uImage0, uv);
    float4 moved = tex2D(uImage0, uv - offset / uTexSize);
    bool movedSways = moved.a > 0.5 && moved.g > 0.25;
    bool stillStays = still.a > 0.5 && still.g < 0.25;
    // Листва отошла, а под ней был ствол — показываем ствол, а не дыру в нём
    float4 hidden = motion.b > 0.0 ? float4(motion.b, 0.0, 0.0, 1.0) : float4(0.0, 0.0, 0.0, 0.0);
    float4 d = movedSways ? moved : (stillStays ? still : hidden);

    float mossWeight = saturate((d.g - 0.75) * 4.0);
    float3 leaf = lerp(uShadow, uLit, d.r);
    float3 moss = lerp(uShadow, uMoss, d.r);
    float3 color = lerp(leaf, moss, mossWeight) + uRim * d.b;
    // В порыв листва поворачивается к свету: кромки вспыхивают сильнее
    if (d.g > 0.25)
        color += uRim * (d.b * 0.6 + 0.12) * gust;
    color = lerp(color, uFog, uFogAmount);

    float alpha = d.a * vertexColor.a;
    return float4(color * alpha, alpha);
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
    float x = floor((screen.x + uScroll.x) / ArtPx) * ArtPx;
    // Кромка лениво вспучивается на арт-пиксель (квад начинается на арт-пиксель выше подножия)
    float swell = step(0.55, 0.5 + 0.5 * sin(x / 70.0 + uTime * 0.5) * sin(x / 23.0 - uTime * 0.3));
    float depth = floor((screen.y - uBaseY) / ArtPx) * ArtPx + swell * ArtPx;
    if (depth < 0.0)
        return float4(0.0, 0.0, 0.0, 0.0);

    // Текстура воды как у блока: столбец 16 px со своим кадром волны, ниже 16 px — тело
    float column = floor(x / 16.0);
    float frame = fmod(uLiquidFrame + floor(frac(sin(column * 12.9898) * 43758.5453) * 17.0), 17.0);
    float2 texel = float2(frame * 18.0 + (x - column * 16.0), min(depth, 15.0));
    float3 color = tex2D(uImage3, (texel + 0.5) / uLiquidSize).rgb;

    // Мутная толща: медленные пятна, вглубь темнее
    float murk = tex2D(uImage1, float2(x / 520.0 + uTime * 0.003, depth / 300.0 - uTime * 0.002)).r;
    color *= uWaterLight * (0.88 + 0.24 * murk) * lerp(1.0, 0.7, saturate(depth / 320.0));
    color = lerp(color, uFog, uFogAmount);
    float alpha = vertexColor.a;
    return float4(color * alpha, alpha);
}

technique Technique1
{
    pass LayerPass
    {
        PixelShader = compile ps_3_0 LayerPS();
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
