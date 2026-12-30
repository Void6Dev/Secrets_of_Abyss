// fxc: /Op
// Луч Осколочного копья (ShardedSpearBeam): свет, пропущенный через воду и осколки клинка.
//   BeamPass  — один отрезок ломаной: белое ядро, бегущие по течению языки, мягкое сияние.
//               Отрезок — капсула, а стык двух капсул делится по биссектрисе, поэтому на изломе
//               луч не сужается, не рвётся и не светит вдвое.
//   FlarePass — гранёная вспышка: остриё копья, осколки, место удара в стену.
// Каждый осколок преломляет: край луча уходит из синего в зелень клинка (uBend).
// Всё по мировой сетке 2x2. Цвет премультиплицирован: ядро непрозрачно, сияние складывается.

sampler uImage0 : register(s0);
sampler uImage1 : register(s1); // WaveNoise, wrap: прожилки, как блики на дне
sampler uImage2 : register(s2); // TrailNoise, wrap: длинные струи

float uTime;
float uOpacity;
float2 uFrom;     // начало отрезка (центр вспышки) по модулю сетки, px
float2 uDir;      // направление отрезка
float uWidth;     // ширина квада, px; на столько же квад длиннее отрезка
float uLength;    // длина отрезка, px
float uOffset;    // сколько ломаной уже позади: поток не рвётся на узлах
float uThickness; // 1 — обычный луч, больше — в воде и после осколков
float uFade;      // 1 — луч цел, к 0 истончается и рвётся
float uOpenEnd;   // 1 — конец свободный: сходит на нет
float uOpenStart; // 1 — отрезок от копья: разгоняется из острия
float uBend;      // 0 — до осколков, 1 — преломлён всеми шестью
float4 uJoin;     // xy — вектор к началу прошлого отрезка, zw — от конца к концу следующего
float2 uHasJoin;  // есть ли прошлый и следующий
float uSeed;      // рисунок граней вспышки

static const float PIXEL = 2.0;
static const float RADIUS = 15.0;

static const float3 WHITE  = float3(1.00, 1.00, 1.00);
static const float3 B_PALE = float3(0.70, 0.92, 1.00);
static const float3 B_LIT  = float3(0.30, 0.68, 1.00);
static const float3 B_MID  = float3(0.13, 0.36, 0.98);
static const float3 B_DEEP = float3(0.08, 0.15, 0.72);
static const float3 G_PALE = float3(0.76, 1.00, 0.88);
static const float3 G_LIT  = float3(0.30, 0.95, 0.70);
static const float3 G_MID  = float3(0.08, 0.70, 0.56);
static const float3 G_DEEP = float3(0.03, 0.34, 0.42);

float Hash(float x) { return frac(sin(x * 127.1 + 3.7) * 43758.5453); }

float2 Snap(float2 p) { return (floor((uFrom + p) / PIXEL) + 0.5) * PIXEL - uFrom; }

// Жар 0..1 → цвет с альфой: снаружи тёмная прозрачная вода, внутри белое ядро
float4 Ramp(float heat, float green)
{
    float3 deep = lerp(B_DEEP, G_DEEP, green);
    float3 mid  = lerp(B_MID,  G_MID,  green);
    float3 lit  = lerp(B_LIT,  G_LIT,  green);
    float3 pale = lerp(B_PALE, G_PALE, green);
    float4 c = 0;
    if (heat > 0.00) c = float4(deep * 0.55, 0.45);
    if (heat > 0.12) c = float4(mid * 0.85, 0.75);
    if (heat > 0.30) c = float4(mid, 0.9);
    if (heat > 0.44) c = float4(lit, 1.0);
    if (heat > 0.62) c = float4(pale, 1.0);
    if (heat > 0.78) c = float4(WHITE, 1.0);
    return c;
}

float ToSegment(float2 p, float2 a, float2 b)
{
    float2 ab = b - a;
    float t = saturate(dot(p - a, ab) / max(dot(ab, ab), 0.01));
    return length(p - a - ab * t);
}

float4 BeamPS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 side = float2(uDir.y, -uDir.x);
    float2 p = Snap(uDir * (uv.y * (uLength + uWidth) - uWidth * 0.5) + side * ((uv.x - 0.5) * uWidth));
    float along = dot(p, uDir);
    float x = dot(p, side);
    float inside = clamp(along, 0.0, uLength);
    float d = length(float2(along - inside, x));

    // Пиксель рисует тот отрезок, к которому он ближе; наружный угол излома — прошлый
    float2 to = uDir * uLength;
    float dPrev = ToSegment(p, uJoin.xy, float2(0.0, 0.0));
    float dNext = ToSegment(p, to, to + uJoin.zw);
    float mine = 1.0;
    if (uHasJoin.x > 0.5 && dPrev <= d + 0.02) mine = 0.0;
    if (uHasJoin.y > 0.5 && dNext < d - 0.02) mine = 0.0;

    float run = inside + uOffset;
    float toEnd = uLength - inside;
    float across = (x >= 0.0 ? d : -d); // в наружном углу поперечная координата — расстояние до узла

    // Вытянуты вдоль потока; поперёк не чаще текселя на арт-пиксель, иначе край рябит
    float wave   = tex2D(uImage1, float2(run / 1000.0 - uTime * 1.05, across / 230.0 + 0.37)).r;
    float ripple = tex2D(uImage1, float2(run / 560.0 - uTime * 2.1, across / 120.0 + 0.71)).r;
    float streak = tex2D(uImage2, float2(run / 900.0 - uTime * 2.2, across / 340.0 + 0.19)).r;

    float tail = lerp(1.0, sqrt(saturate(toEnd / 260.0)), uOpenEnd);
    float head = lerp(1.0, 0.45 + 0.55 * saturate(inside / 70.0), uOpenStart);
    float breath = 1.0 + 0.07 * sin(run * 0.017 - uTime * 19.0);
    float radius = RADIUS * uThickness * tail * head * breath * (0.25 + 0.75 * uFade);

    float edge = d / max(radius, 0.01);
    // Ядро тонкое и ровное, вокруг него вода: светлые жилы и тёмные провалы бегут по течению
    float core = 1.0 - edge * 3.0;
    float body = 0.80 - edge * 0.72
        + (wave - 0.56) * 1.0 + (ripple - 0.56) * 1.0 + (streak - 0.16) * 0.8;
    float heat = max(core * 0.6 + 0.62, min(body, 0.77) * step(edge, 1.35));
    // Конец и погасание: поток расходится на отдельные струи
    float tear = max((1.0 - uFade) * 1.1, uOpenEnd * (1.0 - saturate(toEnd / 200.0)) * 0.7);
    heat -= tear * (1.15 - ripple) * 1.3;

    float green = saturate(uBend * 1.5 + 0.15) * smoothstep(-0.35, 0.5, across / RADIUS) * step(0.01, uBend);
    float4 col = Ramp(heat, green);

    // Сияние: складывается с кадром, поэтому альфы у него нет
    float reach = saturate(1.0 - d / (uWidth * 0.5));
    float3 glow = lerp(float3(0.06, 0.22, 0.85), float3(0.04, 0.62, 0.55), green);
    col.rgb += glow * (reach * reach * reach * 0.8 * uFade * tail * saturate(uThickness)) * (1.0 - col.a);

    return col * (mine * uOpacity);
}

// Грань — узкий ромб из центра: len вдоль, wide поперёк
float Facet(float2 p, float angle, float len, float wide)
{
    float s, c;
    sincos(angle, s, c);
    float2 q = abs(float2(p.x * c + p.y * s, p.y * c - p.x * s));
    return 1.0 - q.x / len - q.y / wide;
}

float4 FlarePS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 p = Snap((uv - 0.5) * uWidth);
    float size = uWidth * 0.5 * uThickness * max(sqrt(uFade), 0.05); // гаснет — стягивается в точку
    float beat = floor(uTime * 15.0);
    float base = atan2(uDir.y, uDir.x);

    float a = Facet(p, base + 1.5708, size * (0.75 + 0.25 * Hash(beat + uSeed)), size * 0.09);
    float b = Facet(p, base + 0.75 + 0.2 * Hash(uSeed * 3.0), size * (0.55 + 0.25 * Hash(beat + uSeed * 5.0)), size * 0.07);
    float c = Facet(p, base - 0.80 - 0.2 * Hash(uSeed * 7.0), size * (0.55 + 0.25 * Hash(beat + uSeed * 9.0)), size * 0.07);
    float ball = 1.0 - length(p) / (size * 0.28);

    float heat = max(max(a, ball * 1.1), max(b, c) * 0.85) * uFade;
    float green = saturate(uBend * 1.5 + 0.15) * step(0.01, uBend) * step(0.0, dot(p, float2(uDir.y, -uDir.x)));
    float4 col = Ramp(heat * 1.5, green);

    float reach = saturate(1.0 - length(p) / (uWidth * 0.5));
    float3 glow = lerp(float3(0.08, 0.30, 0.95), float3(0.05, 0.65, 0.60), green * 0.6);
    col.rgb += glow * (reach * reach * 0.6 * uFade * saturate(uThickness)) * (1.0 - col.a);
    return col * uOpacity;
}

technique Technique1
{
    pass BeamPass
    {
        PixelShader = compile ps_3_0 BeamPS();
    }
    pass FlarePass
    {
        PixelShader = compile ps_3_0 FlarePS();
    }
}
