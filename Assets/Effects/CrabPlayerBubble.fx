// fxc: /Op
// Пузырь на игроке, пока корона Короля-краба у игроков (PlayerBubbles.cs). Рисуется одним слоем поверх героя:
// середина почти чистая, вода видна у края. Форма — по клеткам 2x2, цвета и прозрачность — ступенями.
sampler uImage0 : register(s0);
float uOpacity;
float uFlow;     // время пузыря, с: у каждого игрока со своим сдвигом
float2 uSizePx;  // квад, px
float2 uAxes;    // полуоси, px; центр — середина квада
float uLean;     // верхушка отстаёт от бегущего, px
float uWobble;   // дрожь края, доля радиуса
float uBurst;    // 0..1 лопается
float uLight;    // ночью вода темнее, блики почти нет

static const float3 Foam0 = float3(1.0, 1.0, 1.0);
static const float3 Foam1 = float3(0.745, 0.933, 0.980);
static const float3 Foam2 = float3(0.451, 0.820, 0.902);
static const float3 Water1 = float3(0.180, 0.600, 0.800);
static const float3 Lilac = float3(0.690, 0.620, 0.960);
static const float3 Mint = float3(0.560, 0.930, 0.780);

float Hash21(float2 p)
{
    float3 q = frac(p.xyx * float3(0.1031, 0.1030, 0.0973));
    q += dot(q, q.yzx + 33.33);
    return frac((q.x + q.y) * q.z);
}

float N(float2 p)
{
    float2 i = floor(p), f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(Hash21(i), Hash21(i + float2(1, 0)), f.x),
                lerp(Hash21(i + float2(0, 1)), Hash21(i + float2(1, 1)), f.x), f.y);
}

float4 PlayerBubblePS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 v = (floor(uv * uSizePx / 2.0) + 0.5) * 2.0 - uSizePx * 0.5;
    float up = saturate(0.5 - v.y / (2.0 * uAxes.y));
    v.x -= uLean * up * up;
    float2 q = v / uAxes;
    float ang = atan2(q.y, q.x + 0.0001);
    float t = uFlow;
    q /= 1.0 + (sin(ang * 2.0 + t * 2.3) * 0.6 + sin(ang * 3.0 - t * 3.1) * 0.4) * uWobble + 0.16 * uBurst;
    float r = length(q);
    float2 dir = q / max(r, 0.001);
    float inside = step(r, 1.0);
    float z = sqrt(saturate(1.0 - r * r));
    float fres = 1.0 - z;
    float edgePx = (1.0 - r) * min(uAxes.x, uAxes.y);
    float2 fr = dir * asin(min(r, 1.0));   // развёртка шара: к краю рисунок сжимается
    float lit = saturate(0.55 + 0.6 * dot(dir, float2(-0.62, -0.78)));

    float a = 0.07, bright = 0.0;
    float3 col = Water1;
    if (fres > 0.30) a = 0.17;
    if (fres > 0.52) a = 0.32;

    // Плёнка переливается: ленты трёх цветов текут по шару и видны только ближе к краю
    float flow = fr.x * 0.9 + fr.y * 1.7 + N(fr * 1.6 + float2(t * 0.25, -t * 0.18)) * 1.6 - t * 0.33;
    float band = frac(flow);
    float film = step(0.62, band) * step(0.16, fres);
    float kind = frac(floor(flow) / 3.0 + 0.01) * 3.0;
    float3 tint = kind < 0.9 ? Foam2 : kind < 1.9 ? Lilac : Mint;
    if (film > 0.5) { a += 0.16; col = tint; bright = 0.4; }

    // Кромка: на свету толще и белая, в тени тонкая и голубая
    float rim = 1.6 + 1.6 * lit;
    if (edgePx < rim + 2.4) { a = 0.58; col = lerp(Water1, film > 0.5 ? tint : Foam2, step(0.35, lit)); bright = 0.6; }
    if (edgePx < rim) { a = 0.92; col = lerp(Foam2, lerp(Foam1, Foam0, step(0.80, lit)), step(0.40, lit)); bright = 1.0; }

    // Блик-дуга сверху-слева с точкой за ней, слабый отсвет снизу-справа
    float da = abs(ang + 2.28 + sin(t * 1.7) * 0.05), db = abs(ang + 1.62), dc = abs(ang - 0.80);
    if (max(step(da, 0.36) * step(abs(r - 0.78), 0.050), step(db, 0.075) * step(abs(r - 0.79), 0.040)) > 0.5) { a = 0.94; col = Foam0; bright = 1.0; }
    if (step(dc, 0.30) * step(abs(r - 0.80), 0.030) > 0.5) { a = 0.50; col = Foam1; bright = 0.8; }

    // Лопается: плёнка рвётся дырами с белым краем, середина пропадает сразу
    if (uBurst > 0.0)
    {
        float gap = N(fr * 3.4 + 7.0) * 0.8 + N(fr * 8.0) * 0.2 - uBurst * 1.05;
        float shell = step(0.34 + uBurst * 0.25, fres);
        if (gap < 0.05) { a = 0.92; col = Foam0; bright = 1.0; }
        a *= step(0.0, gap) * shell;
    }

    col *= lerp(uLight, 1.0, bright * 0.75);
    a *= inside * uOpacity;
    return float4(col * a, a);
}

technique Technique1
{
    pass PlayerBubblePass
    {
        PixelShader = compile ps_3_0 PlayerBubblePS();
    }
}
