// Телепорт Портального камня (PortalRiftFx): воздух рвётся щелью, щель раскрывается в воронку
// размером с диск StonePortal.png, воронка срывается наружу спиральными рукавами. Уход — то же
// самое в обратную сторону: рукава стягиваются в воронку, воронка схлопывается в щель и гаснет.
//   uProgress 0..Slit — щель растёт, ..Full — раскрывается (с проскоком), дальше срывается.
// Числа Full/HalfDisc продублированы в PortalRiftFx.cs. Сетка 2 px, палитра спрайта, без дизеринга.
// Рисовать в Immediate + AlphaBlend (premultiplied), сэмплер точечный.
// fxc: /Op

sampler uImage0 : register(s0); // белый квад, не читается
float uOpacity;
float uProgress;
float2 uSizePx;
float uSeed;
float uSpin;            // тики: вращение не зависит от хода времени эффекта
float uInward;          // 1 — уход: рукава стягиваются, яркие концы смотрят внутрь

static const float TwoPi = 6.2831853;
static const float2 HalfDisc = float2(22.0, 31.0);
static const float SlitEnd = 0.16;
static const float Full = 0.42;
static const float Reach = 1.55;   // насколько дальше диска улетают рукава, в его радиусах

static const float3 Void0 = float3(10, 6, 26) / 255.0;
static const float3 Void1 = float3(22, 12, 52) / 255.0;
static const float3 Void2 = float3(52, 20, 104) / 255.0;
static const float3 Deep = float3(92, 34, 168) / 255.0;
static const float3 Mid = float3(140, 76, 232) / 255.0;
static const float3 Light = float3(186, 128, 255) / 255.0;
static const float3 Pale = float3(222, 190, 255) / 255.0;
static const float3 Core = float3(250, 240, 255) / 255.0;

float Hash11(float p)
{
    p = frac(p * 0.1031);
    p *= p + 33.33;
    p *= p + p;
    return frac(p);
}

float BackOut(float t)
{
    float u = t - 1.0;
    return 1.0 + u * u * (2.9 * u + 1.9);
}

float4 RiftPS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 cells = max(uSizePx / 2.0, 1.0);
    float2 d = (floor(uv * cells) + 0.5) * 2.0 - uSizePx * 0.5;   // px от центра, y вниз

    float slit = saturate(uProgress / SlitEnd);
    float open = saturate((uProgress - SlitEnd * 0.8) / (Full - SlitEnd * 0.8));
    float gone = saturate((uProgress - Full) / (1.0 - Full));
    float wide = BackOut(open);
    float grow = 1.0 - pow(1.0 - gone, 2.2);

    // ---------- Воронка ----------
    float2 radii = float2(lerp(1.6, HalfDisc.x, saturate(wide)) * max(1.0, wide), HalfDisc.y * (1.0 - pow(1.0 - slit, 2.0)));
    // Щель растёт с рваными краями: у каждой строки своя длина
    radii.y *= 1.0 + 0.10 * (1.0 - open) * sin(d.x * 1.7 + uSeed);
    float2 n = d / max(radii, 0.5);
    float r = length(n);
    float th = atan2(n.y, n.x);
    float len = max(length(d), 1.0);

    // Недокрученная воронка раскручивается, пока открывается
    float ph = 2.0 * th + 4.6 * log(r + 0.22) + uSpin * 0.22 + (1.0 - open) * 5.0;
    float arm = cos(ph);
    float faint = cos(ph + 2.98);
    float armWidth = 0.52 - 0.30 * (1.0 - r);

    float depth = r + 0.08 * arm;
    float3 disc = depth < 0.30 ? Void0 : depth < 0.58 ? Void1 : depth < 0.80 ? Void2 : Deep;
    disc = arm > 1.0 - armWidth * 0.95 ? Deep : disc;
    disc = arm > 1.0 - armWidth * 0.62 ? Mid : disc;
    disc = arm > 1.0 - armWidth * 0.27 ? (r > 0.45 ? Light : Pale) : disc;
    disc = (faint > 0.93 && r > 0.35) ? Mid : disc;
    disc = r > 0.88 ? Light : disc;
    disc = r < 0.21 ? Pale : disc;
    disc = r < 0.13 ? Core : disc;
    // Щель — сплошной свет, цвета воронки проступают с раскрытием
    disc = open < 0.16 ? (abs(d.x) < 2.0 ? Core : Pale) : disc;

    // Кромка в одну клетку, как контур спрайта
    float body = step(r, 1.0);
    float edge = step(1.0, r) * step(r * (1.0 - 2.2 / len), 1.0) * step(0.16, open);

    // Срыв: воронка пустеет от середины, край дыры рваный по рукавам
    float hole = grow * 1.5 + 0.16 * arm * step(0.001, gone);
    float left = step(hole, r + 0.001);
    body *= left;
    edge *= left * step(gone, 0.30);

    // ---------- Рукава наружу ----------
    float2 m = d / HalfDisc;
    float R = length(m);
    float front = 0.92 + Reach * grow;
    float tail = lerp(1.05, 0.50, gone);
    // Рукава отстают от вращения воронки; при уходе загиб обратный — они отстают и там
    float twist = lerp(2.6, -2.6, uInward);
    float lane = 7.0 * (atan2(m.y, m.x) / TwoPi + 0.5) + twist * (R - front) + uSpin * 0.05 + uSeed;
    // Семь рукавов, номер по кругу замкнут
    float id = floor(lane) - 7.0 * floor(floor(lane) / 7.0);
    float rnd = Hash11(id + 3.0 + floor(uSeed));
    float side = abs(frac(lane) * 2.0 - 1.0);
    float tip = 0.92 + (front - 0.92) * (1.0 - 0.45 * rnd);         // рукава разной длины
    float along = (R - (tip - tail)) / tail;                        // 0 — хвост, 1 — голова
    float inside = step(0.0, along) * step(along, 1.0);
    along = lerp(along, 1.0 - along, uInward);
    float width = pow(saturate(along), 1.4) * (1.0 - smoothstep(0.90, 1.0, along) * 0.55) * (0.92 - 0.62 * gone);
    float streak = inside * step(side, width) * step(0.001, gone) * step(gone, 0.97);
    float hot = along * (1.0 - 0.45 * gone) + 0.12 * (1.0 - side);
    float3 streakColor = hot > 0.86 ? Core : hot > 0.66 ? Pale : hot > 0.44 ? Light : hot > 0.24 ? Mid : Deep;

    // Тонкое кольцо срывается первым и рвётся
    float ringR = 0.95 + 1.15 * (1.0 - pow(1.0 - gone, 3.0));
    float ringSeg = Hash11(floor((atan2(m.y, m.x) / TwoPi + 0.5) * 24.0) + floor(uSeed) * 7.0);
    float ring = step(abs(R - ringR) * len / max(R, 0.05), 1.3) * step(0.001, gone) * step(gone * 1.7, ringSeg + 0.12);

    float3 color = streak > 0.5 ? streakColor : Light;
    color = (body + edge) > 0.5 ? disc : color;
    color = edge > 0.5 ? Void0 : color;
    float lit = max(streak, ring) * 0.95;
    float solid = saturate(body + edge);
    float alpha = max(solid, lit) * uOpacity * step(0.001, uProgress);
    // Рукава и кольцо светятся (альфа ниже цвета), воронка непрозрачна
    return float4(color * alpha, alpha * (solid > 0.5 ? 1.0 : 0.55));
}

technique Technique1
{
    pass RiftPass
    {
        PixelShader = compile ps_3_0 RiftPS();
    }
}
