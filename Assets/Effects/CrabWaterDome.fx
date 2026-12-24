// fxc: /Op
// Водяной купол: щит короля в борьбе за корону и купол игрока (PlayerDome). Живая вода, натянутая на шар. Рисовать в BeginPixelImmediate.
// Вся форма — в px мира по клеткам 2x2, цвета и прозрачность — ступенями, без дымки.
sampler uImage0 : register(s0);
float uOpacity;
float uTime;
float2 uSizePx;   // квад, px
float2 uAxes;     // полуоси оболочки, px; центр — середина квада
float uGround;    // y грунта в px квада; ниже — ничего нет. В прыжке — за квадом
float uFlow;      // накопленное течение: чем сильнее побит щит, тем быстрее бежит вода
float uLean;      // купол отстаёт от короля: сдвиг верхушки, px
float uHurt;      // 0..1 сколько щит выдержал: вода рвётся ступенями
float uFlash;     // вспышка от удара
float uGrow;      // 0..1 вода поднимается из песка
float uBurst;     // 0..1 прорыв от места последнего удара
float4 uBreak;    // xyz — точка прорыва на шаре
float4 uHits[4];  // xyz — точка удара на шаре, w — возраст, с (< 0 — нет)
float uLight;     // ночью вода темнее, пена почти нет
float uFront;     // 1 — слой поверх игроков: только лёгкая вода и пена у ног, кромка уже нарисована под ними
float uSwell;     // 1 — край дышит в полную силу; у укрытия почти 0: край купола = край безопасного места

static const float3 Foam0 = float3(1.0, 1.0, 1.0);
static const float3 Foam1 = float3(0.745, 0.933, 0.980);
static const float3 Foam2 = float3(0.451, 0.820, 0.902);
static const float3 Water1 = float3(0.180, 0.600, 0.800);
static const float3 Water2 = float3(0.094, 0.400, 0.660);
static const float3 Water3 = float3(0.050, 0.200, 0.440);

float Hash21(float2 p)
{
    float3 q = frac(p.xyx * float3(0.1031, 0.1030, 0.0973));
    q += dot(q, q.yzx + 33.33);
    return frac((q.x + q.y) * q.z);
}

// Гладкий шум, клуб — единица координат. Текстурный здесь зернистый: тонкие жилки рассыпались в крошку
float N(float2 p)
{
    float2 i = floor(p), f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(Hash21(i), Hash21(i + float2(1, 0)), f.x),
                lerp(Hash21(i + float2(0, 1)), Hash21(i + float2(1, 1)), f.x), f.y);
}

float4 WaterDomePS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 px = (floor(uv * uSizePx / 2.0) + 0.5) * 2.0;
    float2 v = px - uSizePx * 0.5;
    float base = min(uGround - uSizePx.y * 0.5, uAxes.y);
    float up = saturate((base - v.y) / (base + uAxes.y));     // 0 — у песка, 1 — верхушка
    v.x -= uLean * up * up;
    float2 q = v / uAxes;
    float r = length(q);
    float2 dir = q / max(r, 0.001);

    // Край дышит: крупная волна по окружности и мелкая дрожь
    float swell = (N(dir * 1.3 + float2(uFlow * 0.35, 7.2)) - 0.5) * 0.085
                + (N(dir * 3.1 - float2(4.0, uFlow * 0.60)) - 0.5) * 0.030 * (1.0 + uHurt * 1.5);
    swell *= uSwell;

    // Удары: вмятина и кольца по поверхности шара
    float3 rough = float3(q, sqrt(saturate(1.0 - r * r)));
    float ring = 0.0, splash = 0.0, push = 0.0;
    for (int i = 0; i < 4; i++)
    {
        float age = uHits[i].w;
        float on = step(0.0, age);
        float d = acos(clamp(dot(normalize(rough + 0.0001), uHits[i].xyz), -1.0, 1.0));
        float fade = saturate(1.0 - age / 0.42);
        float front = age * 3.0;
        // Кольцо тонкое и рваное: сплошные обручи закрывали короля
        float torn = N(float2(rough.x + i * 3.0, rough.y) * 5.0 + age);
        ring = max(ring, on * step(abs(d - front), 0.034 * fade) * step(0.03, age) * step(0.30 + age * 0.45, torn));
        ring = max(ring, on * step(abs(d - front * 0.6), 0.018 * fade) * step(0.12, age) * step(0.45, torn));
        float3 e = rough - uHits[i].xyz;
        float ray = N(float2(atan2(e.y, e.x) * 2.6 + i * 9.0, 4.0)) * N(float2(atan2(e.y, e.x) * 5.0, 11.0 + i));   // рваный всплеск, не кружок
        splash = max(splash, on * step(d, (0.05 + 0.52 * ray) * saturate(1.0 - age / 0.12)) * step(0.10 * saturate(age / 0.05), d));
        push += on * fade * (sin((d - front) * 9.0) * 0.035 * exp(-abs(d - front) * 2.2) - 0.13 * exp(-d * d * 9.0) * saturate(1.0 - age / 0.22));
    }
    float R = 1.0 + swell + push * lerp(0.4, 1.0, uSwell);
    r /= R;
    q /= R;
    float inside = step(r, 1.0);
    float z = sqrt(saturate(1.0 - r * r));
    float bend = asin(min(r, 1.0));
    float edgePx = (1.0 - r) * min(uAxes.x, uAxes.y);

    // Развёртка шара: к краю рисунок сжимается, поэтому плоское течение читается как выпуклое
    float2 fr = dir * bend;
    float t = uFlow;
    float2 warp = float2(N(fr * 1.9 + float2(0.0, t * 0.22)), N(fr * 1.9 + float2(5.0, -t * 0.19))) - 0.5;
    // Ось вращения наклонена к зрителю: витки огибают шар дугами, а не прямыми полосами
    float ny = q.y * 0.88 - z * 0.47, nz = q.y * 0.47 + z * 0.88;
    float lat = asin(clamp(ny, -1.0, 1.0));
    float lon = atan2(q.x, nz + sign(nz + 0.0001) * 0.0001);

    // Водоворот: витки бегут вокруг шара и сходятся к макушке
    float tw = lon * 3.0 + lat * 8.5 - t * 1.5 + warp.y * 3.2;
    float stream = 0.5 + 0.5 * sin(tw) * (0.55 + 0.7 * N(float2(lon * 1.5 - t * 0.5, lat * 2.0)));
    float web = smoothstep(0.90, 1.0, sin(tw + 0.75)) * step(0.40, N(float2(lon * 1.8 - t * 0.7, lat * 3.0 + 9.0)));
    float back = 0.5 + 0.5 * sin(-lon * 3.0 + lat * 7.0 + t * 1.1);

    // Толща: у края вода плотнее (смотрим вдоль стенки), середина почти чистая — короля видно
    float fres = 1.0 - z;
    float body = fres * 0.95 + (stream - 0.5) * (0.44 + 0.30 * fres) + uFlash * 0.18;
    float a = 0.10;
    float3 col = Water2;
    float bright = 0.0;
    float far = step(0.66, back) * step(fres, 0.75);
    a = lerp(a, 0.20, far);
    col = lerp(col, Water3, far * 0.6);
    if (body > 0.22) { a = 0.26; col = Water2; }
    if (body > 0.40) { a = 0.44; col = Water1; }
    if (body > 0.62) { a = 0.62; col = Water1; }
    if (body > 0.86) { a = 0.78; col = Foam2; bright = 0.5; }
    web *= lerp(0.62, 1.0, saturate(fres * 2.6));   // перед мордой короля жилки тоньше: глаза и замахи читаются
    if (web > 0.42) { a = max(a, 0.46); col = Foam2; bright = 0.7; }
    if (web > 0.82) { a = max(a, 0.80); col = Foam1; bright = 0.9; }

    // Свет сверху-слева: блик мнётся вместе с водой, а не нарисован
    float3 n = normalize(float3(q + warp * 0.30, z + 0.15));
    float sun = dot(n, normalize(float3(-0.52, -0.66, 0.54)));
    float glint = step(0.988, sun) * step(0.36, stream);
    float glow = step(0.962, sun);
    if (glow > 0.5) { a = max(a, 0.42); col = max(col, Foam2); bright = 0.7; }
    if (glint > 0.5) { a = 0.92; col = Foam0; bright = 1.0; }

    // Кромка: на свету толстая и белая, в тени тонкая и голубая
    float lit = saturate(0.55 + 0.6 * dot(dir, float2(-0.62, -0.78)));
    float rimW = 2.2 + 5.5 * lit * (0.5 + stream) + uFlash * 3.0;
    if (edgePx < rimW + 5.0) { a = max(a, 0.80); col = lerp(Water1, Foam2, step(0.4, lit)); bright = 0.6; }
    if (edgePx < rimW) { a = 0.96; col = lerp(Foam2, Foam0, step(0.35, lit)); bright = 1.0; }

    // Кольца ударов и всплеск в точке попадания
    if (ring > 0.5) { a = max(a, 0.86); col = Foam1; bright = 1.0; }
    if (splash > 0.5) { a = 1.0; col = Foam0; bright = 1.0; }

    // Побитый щит: вода рвётся, в ней дыры с пенным краем. Четыре ступени
    float hurt = floor(uHurt * 4.0 + 0.001) / 4.0;
    float tear = N(fr * 3.0 + warp * 1.2 + float2(2.1 + t * 0.12, 6.0 - t * 0.09)) * 0.78
               + N(fr * 7.5 - float2(t * 0.2, 3.0)) * 0.22;
    float holeAt = hurt > 0.0 ? 0.14 + hurt * 0.30 : -1.0;
    float gap = tear - holeAt;
    // Прорыв: дыра растёт от места удара и съедает весь шар
    float db = acos(clamp(dot(float3(q, z), uBreak.xyz), -1.0, 1.0));
    float gapB = uBurst > 0.0 ? db - uBurst * 3.3 + (tear - 0.5) * 0.9 : 9.0;
    // Подъём из песка: верх воды — рваный гребень
    float gapG = uGrow < 1.0 ? uGrow * 1.25 - up + (sin(q.x * 5.0 + uTime * 9.0) * 0.6 + sin(q.x * 11.0 - uTime * 13.0 + 1.3) * 0.4) * 0.07 : 9.0;
    float hole = min(min(gap * 1.0, gapB * 0.45), gapG * 0.60);
    if (hole < 0.070) { a = max(a, 0.72); col = Foam2; bright = 0.7; }
    if (hole < 0.032) { a = 0.95; col = Foam0; bright = 1.0; }
    a *= step(0.0, hole);
    if (uFront > 0.5)
    {
        a = 0.13; col = Water1; bright = 0.0;
        if (body > 0.40) a = 0.23;
        if (web > 0.42) { a = 0.42; col = Foam2; }
        if (max(ring, step(0.82, web)) > 0.5) { a = 0.60; col = Foam1; bright = 0.9; }
        a *= step(0.0, hole) * step(rimW + 5.0, edgePx);
    }

    // Пена, где купол стоит на песке: бугры бегут вдоль подошвы. Без грунта её нет
    float h = uGround - px.y;
    float wx = px.x - uSizePx.x * 0.5;
    float f1 = N(float2(wx / 46.0 - t * 0.40, 3.1 + t * 0.12));
    float f2 = N(float2(wx / 19.0 + t * 0.55, 7.7));
    float foot = uAxes.x * sqrt(saturate(1.0 - pow(saturate(base / uAxes.y), 2.0))) + 16.0 * min(1.0, uAxes.x / 204.0);   // подошва купола, с нахлёстом
    float foamH = (6.0 + 17.0 * f1 + 7.0 * f2) * min(1.0, uAxes.x / 204.0) * step(uGround, uSizePx.y) * saturate(uGrow * 3.0) * saturate(1.0 - uBurst * 1.3)
                * sqrt(saturate((foot - abs(wx)) / 34.0));
    float collar = step(h, foamH) * step(3.0, foamH);
    if (collar > 0.5)
    {
        float k = h / max(foamH, 1.0) + (f2 - 0.5) * 0.35;
        a = 0.95; bright = 1.0;
        col = k > 0.72 ? Foam0 : k > 0.34 ? Foam1 : Foam2;
        inside = 1.0;
    }

    col *= lerp(uLight, 1.0, bright * 0.75);
    a *= inside * step(0.0, h) * uOpacity;
    return float4(col * a, a);
}

technique Technique1
{
    pass WaterDomePass
    {
        PixelShader = compile ps_3_0 WaterDomePS();
    }
}
