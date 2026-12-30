// Адское пламя на враге (HellfireFx.cs). Огонь растёт из силуэта самого спрайта:
//   FlamePass — языки пламени за врагом: от каждого края тела вверх, качаются и рвутся шумом;
//   RimPass   — раскалённая кромка по краю тела поверх спрайта (аддитив).
//
// Шейдер читает альфу кадра NPC (uSprite) в мировых пикселях: обратное преобразование
// спрайтбатча (поворот, масштаб, отражение). Форма — по сетке 2x2, цвета — три цвета ванильной
// пыли факела (её же игра сыплет с горящих врагов), без дизеринга и ореола: огонь должен
// выглядеть как родной огонь Террарии, а не как отдельный эффект поверх неё.
//
// Квад заякорен на сетке, uPivot — точка отрисовки спрайта внутри него. Рисовать в Immediate +
// AlphaBlend (premultiplied).

sampler uImage0 : register(s0); // текстура квада не читается
sampler uNoise : register(s1);  // WaveNoise, wrap (SoAVfx.BindNoise)
sampler uSprite : register(s2); // лист кадров NPC, point clamp

float uOpacity;
float uTime;        // Main.GlobalTimeWrappedHourly
float2 uSizePx;     // размер квада в мировых px
float2 uPivot;      // точка отрисовки спрайта в px от левого верхнего угла квада
float2 uRot;        // cos и sin минус поворота спрайта
float2 uScale;      // масштаб кадра по осям
float uFlip;        // -1 — спрайт отражён по X, 1 — нет
float2 uOrigin;     // origin отрисовки в пикселях кадра
float4 uFrame;      // кадр в листе: x, y, w, h в пикселях
float2 uTexSize;    // размер листа
float uReach;       // высота языков над краем, px
float uSeed;        // своя фаза шума у каждого врага

static const float PixelPx = 2.0;
static const int Steps = 9;

// Пыль факела (DustID.Torch): от кромки языка к основанию
static const float3 CRed = float3(253.0, 62.0, 3.0) / 255.0;
static const float3 COrange = float3(254.0, 121.0, 2.0) / 255.0;
static const float3 CYellow = float3(253.0, 221.0, 3.0) / 255.0;

// tex2Dlod: выборки внутри цикла, градиентов там нет
float Noise(float x, float y)
{
    return tex2Dlod(uNoise, float4(x, y, 0.0, 0.0)).r;
}

// Альфа спрайта в точке d (мировые px от точки отрисовки)
float Alpha(float2 d)
{
    float2 l = float2(d.x * uRot.x - d.y * uRot.y, d.x * uRot.y + d.y * uRot.x) / uScale;
    float2 t = uOrigin + l;
    t.x = lerp(uFrame.z - t.x, t.x, step(0.0, uFlip));
    float inside = step(0.0, t.x) * step(t.x, uFrame.z - 0.001) * step(0.0, t.y) * step(t.y, uFrame.w - 0.001);
    float2 uv = (uFrame.xy + floor(t) + 0.5) / uTexSize;
    return tex2Dlod(uSprite, float4(uv, 0.0, 0.0)).a * inside;
}

float4 FlamePS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 cell = floor(uv * uSizePx / PixelPx);
    float2 p = (cell + 0.5) * PixelPx - uPivot;
    float t = uTime + uSeed * 37.0;

    // Жар: насколько близко снизу край тела. Чем выше над ним, тем холоднее; языки качаются
    float heat = 0.0;
    for (int i = 0; i < Steps; i++)
    {
        float k = i / (Steps - 1.0);
        float sway = (Noise(p.x * 0.004 + i * 0.071 + uSeed, p.y * 0.0025 + t * 0.35) - 0.5) * 14.0 * k;
        heat = max(heat, Alpha(p + float2(sway, k * uReach)) * pow(1.0 - k + 0.0001, 0.8));
    }
    // Слабый ободок по бокам и снизу: огонь обнимает тело, но не обводит его как наклейку
    float rim = max(max(Alpha(p + float2(-2.0, 0.0)), Alpha(p + float2(2.0, 0.0))), Alpha(p + float2(0.0, 2.0)));
    heat = max(heat, rim * 0.5);

    // Языки: вытянутый вверх шум бежит вверх
    float n = Noise(p.x * 0.007 + 0.1 + uSeed, (p.y + t * 45.0) * 0.0022);
    float f = heat * (0.25 + 0.95 * saturate((n - 0.3) * 2.2)) - 0.22;

    float on = step(0.0, f);
    float hot = step(0.2, f);
    float core = step(0.5, f);
    float3 color = lerp(lerp(CRed, COrange, hot), CYellow, core);
    float alpha = lerp(lerp(0.7, 0.85, hot), 1.0, core) * on;
    return float4(color * alpha, alpha) * uOpacity;
}

float4 RimPS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 cell = floor(uv * uSizePx / PixelPx);
    float2 p = (cell + 0.5) * PixelPx - uPivot;
    float t = uTime + uSeed * 37.0;

    float inside = Alpha(p);
    float around = min(min(Alpha(p + float2(0.0, -2.0)), Alpha(p + float2(-2.0, 0.0))),
        min(Alpha(p + float2(2.0, 0.0)), Alpha(p + float2(0.0, 2.0))));
    float edge = inside * (1.0 - around);

    float lick = Noise(p.x * 0.012 + 0.6 + uSeed, (p.y + t * 70.0) * 0.006);
    float on = step(0.0, edge * (0.5 + 0.7 * lick) - 0.4);
    return float4(CYellow * 0.35 * on, 0.0) * uOpacity;
}

technique Technique1
{
    pass FlamePass
    {
        PixelShader = compile ps_3_0 FlamePS();
    }
    pass RimPass
    {
        PixelShader = compile ps_3_0 RimPS();
    }
}
