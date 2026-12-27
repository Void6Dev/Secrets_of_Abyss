// Задник болота у деревни (SwampBackdrop.cs). Проходы:
//   LayerPass — слой растительности. Слой — это ДАННЫЕ, а не цвет (make_swamp_backdrop.py):
//     R — тон 0..1, G — материал (0 дерево, 0.5 листва, 1 седой мох), B — блик по кромке,
//     A — покрытие. Цвет даёт время суток: тень, свет, мох, блик и туман приходят из C#,
//     туман — воздушная перспектива: чем дальше слой, тем сильнее он растворён. Слой неподвижен;
//     тот же проход красит и грунт под дальними слоями (_Ground).
//   MistPass — полоса тумана перед слоем: густая у его подножия, вверх редеет клочьями.
//     Узор — два слоя шума (uImage1), сетка 2x2 едет вместе с туманом, а не стоит на экране.
//   WaterPass — вода под ближними слоями (гиганты и тростник стоят в озере; дальние слои —
//     на земле, её рисует LayerPass полосой данных _Ground): от подножия слоя до низа кадра
//     тёмное чайное зеркало. В нём — сам слой вверх ногами (стволы и корни уходят в воду), а
//     где слой пуст — блик неба; отражение дрожит рябью и тем слабее, чем ниже (ближе к нам:
//     на мелком угле зеркало ярче). Кромка — тонкий блик неба, над ней стелется туман; в толще
//     ползёт муть, вглубь темнее, вдали тонет в тумане слоя.
//   ColorPass — подлесок у ног гигантов (картинка в цветах, не данные): свет суток и туман.
// Рисовать в SpriteSortMode.Immediate + AlphaBlend (premultiplied), пасс — вручную.

sampler uImage0 : register(s0);   // LayerPass: данные слоя (точечно, по кругу); MistPass: квад
sampler uImage1 : register(s1);   // шум SwampNoise (линейно, по кругу)
sampler uImage3 : register(s3);   // WaterPass: данные слоя над водой — отражение (точечно, по кругу)

// --- LayerPass ---
float3 uShadow;       // цвет тона 0
float3 uLit;          // цвет тона 1
float3 uMoss;         // мох на тоне 1
float3 uWood;         // кора на тоне 1
float3 uRim;          // блик кромки (добавляется)
float3 uFog;          // цвет тумана
float uFogAmount;     // 0..1 растворение слоя в тумане
float2 uTexSize;      // размер текстуры слоя, тексели (WaterPass: отражение)
float uTime;

// --- MistPass, WaterPass ---
float4 uRect;         // x, y, w, h квада, px кадра (до зума)
float2 uScroll;       // параллакс и дрейф тумана, px
float uBaseY;         // подножие полосы, px кадра
float uBand;          // высота, на которой туман редеет в e^2.2 раз, px
float uDensity;       // 0..1
float uBelow;         // px: > 0 — полоса-колокол вокруг подножия (вниз — на такой длине); 0 — вниз сплошной

// --- WaterPass ---
float3 uWaterTop;     // вода у кромки и в глубине — уже под светом времени суток
float3 uWaterDeep;
float uLayerStartX;   // px кадра, где начинается плитка слоя: отражение — тот же слой
float uWaterRise;     // px: вода стоит выше подножия слоя — корни уходят в неё
float uMirror;        // сила зеркала у кромки (дождь рвёт его рябью)

static const float ArtPx = 2.0;

float4 LayerColor(float4 d, float vertexAlpha)
{
    float mossWeight = saturate((d.g - 0.75) * 4.0);
    float3 leaf = lerp(uShadow, lerp(uLit, uWood, saturate(1.0 - d.g * 4.0)), d.r);
    float3 moss = lerp(uShadow, uMoss, d.r);
    float3 color = lerp(leaf, moss, mossWeight) + uRim * d.b;
    color = lerp(color, uFog, uFogAmount);
    float alpha = d.a * vertexAlpha;
    return float4(color * alpha, alpha);
}

// Слой растительности и грунт под дальними слоями
float4 LayerPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    return LayerColor(tex2D(uImage0, uv), vertexColor.a);
}

// Подлесок (SwampUndergrowth): слой в настоящих цветах, а не данные. Время суток — множителем,
// воздушная перспектива — туманом; ниже подножия заросли темнеют вглубь: depth = uDepthA +
// uv.y * uDepthB — px ниже низа картинки (внутри неё < 0)
float3 uColorMul;
float uDepthA;
float uDepthB;
float uDeepLen;      // px: на такой глубине тень полная
float uDeepMul;      // во сколько раз темнее в самой глубине

float4 ColorPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float4 c = tex2D(uImage0, uv);
    float depth = uDepthA + uv.y * uDepthB;
    float deep = lerp(1.0, uDeepMul, saturate(depth / uDeepLen));
    float3 color = c.rgb / max(c.a, 0.0001) * uColorMul * deep;
    color = lerp(color, uFog, uFogAmount);
    float alpha = c.a * vertexColor.a;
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
    // uBelow > 0 — полоса вокруг подножия: колокол в обе стороны, без излома (излом читался
    // линией); иначе — от подножия вверх редеет, вниз сплошной
    float d = h < 0.0 ? (y - uBaseY) / max(uBelow, 1.0) : h;
    float band = uBelow > 0.0 ? exp(-d * d * 2.2) : (h < 0.0 ? 1.0 : exp(-h * 2.2));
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
    float4 tree = LayerColor(d, 1.0);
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
    pass ColorPass
    {
        PixelShader = compile ps_3_0 ColorPS();
    }
}
