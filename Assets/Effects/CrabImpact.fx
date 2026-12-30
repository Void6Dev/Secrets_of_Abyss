// Ударный набор Короля-краба (SoAImpactFx): крупные пиксельные формы поверх частиц.
//   • BurstPass  — кадр удара: звезда с рваными лучами, белая сердцевина, за 2–3 тика раскрывается
//                  в кольцо осколков и рвётся на куски;
//   • DustPass   — вал пыли по грунту: два катящихся клуба расходятся от точки удара, висят и оседают;
//   • ArcPass    — ударное кольцо: тонкая чёткая дуга, к концу рвётся на штрихи;
//   • PillarPass — столб грунта или воды: веер струй вверх, оседает занавесом;
//   • SmearPass  — штрихи скорости за рывком.
//   • HornPass   — звуковой серп рога: дуга бежит от раструба по оси, толстая на оси и
//                  тонкая к краям конуса, за ней тонкое эхо; к концу рвётся на штрихи.
// Всё на сетке 2 px и тоном в 3 ступени, как спрайты вокруг; края рвутся комьями (Clump), без сетки и мыла.
// Свет даёт только сердцевина удара и кольцо (альфа ниже цвета — складываются с кадром),
// пыль и грунт непрозрачны и освещены миром (цвет приходит уже умноженным на свет).
// Рисовать в Immediate + AlphaBlend (premultiplied), сэмплер точечный.

sampler uImage0 : register(s0); // текстура квада не читается
float uOpacity;
float uTime;
float uProgress;        // 0..1 жизнь эффекта
float3 uColor;          // основной тон
float3 uSecondaryColor; // кромка (удар, кольцо) или тень (пыль, столб)
float2 uSizePx;         // размер квада в мировых px
float uSeed;
float uHalf;            // 1 — центр формы на нижней кромке квада (удар о грунт), 0 — в центре
float uDir;             // SmearPass: +1 — движение вправо, -1 — влево
float2 uAxis;           // HornPass: ось звука (единичный вектор, y вверх)
float uSpread;          // HornPass: полуугол конуса, рад

static const float PixelPx = 2.0;
static const float TwoPi = 6.2831853;

float Hash11(float p)
{
    p = frac(p * 0.1031);
    p *= p + 33.33;
    p *= p + p;
    return frac(p);
}

float ClumpHash(float2 v)
{
    return frac(sin(dot(v, float2(12.9898, 78.233))) * 43758.5453);
}

// Комья в пару пикселей, 0..1: порог по ним рвёт форму кусками, а не сеткой
float Clump(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    float n = lerp(lerp(ClumpHash(i), ClumpHash(i + float2(1.0, 0.0)), f.x),
        lerp(ClumpHash(i + float2(0.0, 1.0)), ClumpHash(i + 1.0), f.x), f.y);
    return saturate((n - 0.15) / 0.7);
}

// Общая геометрия: клетка, точка в px от центра формы (y вверх), радиус формы
void Frame(float2 uv, out float2 cell, out float2 d, out float radius)
{
    float2 cells = max(uSizePx / PixelPx, 1.0);
    cell = floor(uv * cells);
    float2 p = (cell + 0.5) * PixelPx;
    float2 origin = float2(uSizePx.x * 0.5, lerp(uSizePx.y * 0.5, uSizePx.y, uHalf));
    d = float2(p.x - origin.x, origin.y - p.y);
    radius = lerp(min(uSizePx.x, uSizePx.y) * 0.5, min(uSizePx.x * 0.5, uSizePx.y), uHalf);
}

// ---------- Кадр удара ----------
float4 BurstPS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 cell, d;
    float radius;
    Frame(uv, cell, d, radius);
    float t = saturate(uProgress);
    float r = length(d);
    float ang = atan2(d.y, d.x);

    // Лучи: 14 секторов, у каждого своя длина; между лучами форма проваливается к сердцевине
    float a = ang / TwoPi * 14.0 + uSeed;
    float id = floor(a);
    float f = frac(a);
    float rnd = Hash11(id + uSeed * 7.31);
    float spike = pow(saturate(1.0 - abs(f * 2.0 - 1.0)), 0.8);
    float grow = 1.0 - pow(1.0 - t, 3.0);
    float outer = radius * grow * (0.34 + 0.66 * (0.4 + 0.6 * rnd) * spike);

    // Сердцевина выгорает изнутри: звезда раскрывается в кольцо, кольцо — в осколки лучей
    float hollow = smoothstep(0.18, 0.95, t);
    float inner = radius * grow * hollow * (0.55 + 0.5 * rnd * spike);
    float solid = step(r, outer) * step(inner, r);

    // К концу рвётся на куски
    float erode = smoothstep(0.66, 1.0, t);
    solid *= step(erode, Clump(cell / 3.0 + uSeed) * 0.9 + 0.1);

    // Три тона: белая сердцевина → основной → кромка
    float rel = saturate((r - inner) / max(outer - inner, 1.0));
    float white = step(rel, lerp(0.75, 0.2, t)) * step(t, 0.55);
    float rim = step(0.72, rel) + step(0.7, t);
    float3 color = lerp(uColor, uSecondaryColor, saturate(rim));
    color = lerp(color, float3(1.0, 1.0, 1.0), white);

    float alpha = solid * uOpacity;
    return float4(color * alpha, alpha * 0.72); // светится: альфа ниже цвета
}

// ---------- Вал пыли по грунту ----------
float4 DustPS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 cells = max(uSizePx / PixelPx, 1.0);
    float2 cell = floor(uv * cells);
    float2 p = (cell + 0.5) * PixelPx;
    float x = p.x - uSizePx.x * 0.5;
    float up = uSizePx.y - p.y;
    float t = saturate(uProgress);
    float ax = abs(x);
    float side = x >= 0.0 ? 1.0 : -1.0;

    // Фронт уходит в стороны с торможением; клубы едут вместе с ним
    float front = uSizePx.x * 0.5 * (1.0 - pow(1.0 - t, 2.4)) + 8.0;
    float u = ax / front; // 0 — центр, 1 — фронт
    float inside = step(u, 1.0);

    // Клубы: перекрывающиеся круглые горбы разного радиуса, привязаны к фронту — берём верхний
    float spacing = max(uSizePx.y * 0.36, 12.0);
    float kk = (front - ax) / spacing + uSeed + side * 3.7;
    float id0 = floor(kk);
    float top = 0.0;
    for (int j = -1; j <= 1; j++)
    {
        float id = id0 + j;
        float rr = Hash11(id + side * 11.0 + uSeed * 3.1);
        float centre = id + 0.5 + (rr - 0.5) * 0.5;
        float dx = (kk - centre) * spacing;
        float R = spacing * (0.4 + 0.34 * rr);
        top = max(top, sqrt(max(R * R - dx * dx, 0.0)) * (0.5 + 1.1 * rr));
    }

    // Высота: голова у фронта выше, хвост к центру оседает; вся волна проседает с возрастом
    float head = smoothstep(0.0, 0.05, 1.0 - u) * (0.5 + 0.5 * u);
    float rise = smoothstep(0.0, 0.1, t);
    float settle = lerp(1.0, 0.55, smoothstep(0.3, 1.0, t));
    float height = (uSizePx.y * 0.14 + top * 1.25) * head * rise * settle;
    float lift = t * t * 8.0; // под конец клуб отрывается от земли
    float body = step(up, height + lift) * step(lift * (1.0 - u), up) * inside * step(4.0, height);
    // Под конец вал тает снизу: остаются макушки клубов, они поднимаются и рассыпаются по одной
    float cut = (height + lift) * smoothstep(0.4, 0.95, t) * 0.86;
    body *= step(cut, up) * step(t, 0.96);

    // Распад: сзади и с возрастом вал рвётся на комья, они едут вместе с клубами
    float erode = smoothstep(0.35, 1.0, t) * (0.55 + 0.45 * (1.0 - u)) + (1.0 - u) * 0.25 * t;
    body *= step(erode, Clump(float2((front - ax) / 9.0 + side * 17.0, (up - lift) / 6.0) + uSeed) * 0.85 + 0.15);

    // Тон ступенями: светлая кромка сверху, тело, тень у земли и под горбами
    float depth = (height + lift - up);
    float shade = step(depth, PixelPx * 2.0) * 1.0                       // кромка
                + step(PixelPx * 2.0, depth) * step(up, height * 0.38);  // низ: 1 → тень
    float isRim = step(depth, PixelPx * 2.0);
    float isLow = (1.0 - isRim) * step(up - lift, height * 0.36);
    float3 mid = uColor;
    float3 light = lerp(uColor, float3(1.0, 1.0, 1.0), 0.42);
    float3 color = lerp(mid, light, isRim);
    color = lerp(color, uSecondaryColor, isLow);

    float alpha = body * uOpacity * (1.0 - 0.35 * smoothstep(0.6, 1.0, t));
    return float4(color * alpha, alpha);
}

// ---------- Ударное кольцо ----------
float4 ArcPS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 cell, d;
    float radius;
    Frame(uv, cell, d, radius);
    float t = saturate(uProgress);
    float r = length(d);
    float ang = atan2(d.y, d.x);

    float grow = 1.0 - pow(1.0 - t, 2.6);
    float ringR = radius * (0.12 + 0.86 * grow);
    float thick = lerp(7.0, 2.0, smoothstep(0.0, 0.7, t));
    float dist = abs(r - ringR);
    float band = step(dist, thick);
    float core = step(dist, thick * 0.4);

    // К концу кольцо рвётся на штрихи
    float seg = Hash11(floor(ang / TwoPi * 36.0 + uSeed) + uSeed * 5.0);
    float gaps = step(smoothstep(0.35, 1.0, t) * 1.05, seg + 0.05);
    float fade = 1.0 - smoothstep(0.75, 1.0, t);
    float alpha = band * gaps * fade * uOpacity;

    float3 color = lerp(uSecondaryColor, uColor, core);
    color = lerp(color, float3(1.0, 1.0, 1.0), core * (1.0 - smoothstep(0.0, 0.35, t)));
    return float4(color * alpha, alpha * 0.6);
}

// ---------- Столб грунта / воды ----------
float4 PillarPS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 cells = max(uSizePx / PixelPx, 1.0);
    float2 cell = floor(uv * cells);
    float2 p = (cell + 0.5) * PixelPx;
    float up = uSizePx.y - p.y;
    float t = saturate(uProgress);
    float h = up / uSizePx.y; // 0 — грунт, 1 — верх

    // Веер: у земли столб узкий, кверху расходится
    float fan = 0.38 + 0.62 * pow(h, 0.7);
    float c = (p.x - uSizePx.x * 0.5) / (uSizePx.x * 0.5 * fan); // -1..1 внутри веера

    // Струи: каждая своей высоты и скорости; ближе к оси — выше
    float jetW = 14.0;
    float jx = (p.x - uSizePx.x * 0.5) / fan;
    float jetId = floor(jx / jetW + 0.5);
    float jr = Hash11(jetId + uSeed * 9.7);
    float jl = abs(frac(jx / jetW + 0.5) * 2.0 - 1.0); // 0 в центре струи
    float axis = saturate(1.0 - abs(c));
    float rise = 1.0 - pow(1.0 - saturate(t / (0.22 + 0.2 * jr)), 2.0);
    float fall = smoothstep(0.35 + 0.25 * jr, 1.0, t);
    float top = (0.35 + 0.65 * pow(axis, 0.6)) * (0.55 + 0.45 * jr) * rise * (1.0 - 0.35 * fall);
    float bottom = fall * fall * top * 0.85; // оторвался от земли и догоняет вершину
    // Плотное тело внизу, вверху струи расходятся пальцами
    float along = saturate((h - bottom) / max(top - bottom, 0.01));
    float width = lerp(1.05, 0.5, smoothstep(0.45, 1.0, along));
    float jet = step(h, top) * step(bottom, h) * step(jl, width) * step(abs(c), 1.0);

    // Разрывы бегут вверх только в верхней половине: низ столба сплошной
    float dash = Hash11(jetId * 3.3 + floor(up / 14.0 - uTime * (6.0 + 6.0 * jr)) + uSeed);
    jet *= step((0.1 + 0.5 * fall) * smoothstep(0.3, 0.8, along), dash + axis * 0.2);
    // Вода рвётся на капли, вытянутые по струе
    jet *= step(fall * 0.9, Clump(float2(p.x / 5.0, up / 11.0) + uSeed) + 0.08);

    // Тон: светлая кромка струи со стороны света, тело, тёмная сердцевина у земли
    float lit = step(frac(jx / jetW + 0.5), 0.28);
    float deep = step(h, top * 0.3) * (1.0 - lit);
    float3 color = lerp(uColor, lerp(uColor, float3(1.0, 1.0, 1.0), 0.4), lit);
    color = lerp(color, uSecondaryColor, deep);
    // Макушки струй — самые светлые
    color = lerp(color, lerp(uColor, float3(1.0, 1.0, 1.0), 0.6), step(top - h, 0.03) * (1.0 - fall));

    float alpha = jet * uOpacity;
    return float4(color * alpha, alpha);
}

// ---------- Штрихи скорости ----------
float4 SmearPS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 cells = max(uSizePx / PixelPx, 1.0);
    float2 cell = floor(uv * cells);
    float along = uDir >= 0.0 ? 1.0 - uv.x : uv.x; // 0 — у туши, 1 — хвост
    float row = cell.y;
    float rr = Hash11(row * 1.37 + uSeed);
    float present = step(0.62, rr);                // занята примерно треть строк
    float len = 0.35 + 0.65 * Hash11(row * 2.11 + uSeed * 3.0);
    float offset = frac(Hash11(row * 5.3 + uSeed) + uTime * (1.5 + 2.0 * rr));
    float pos = frac(along / len - offset);
    float streak = step(pos, 0.55) * step(along, len);
    float edge = 1.0 - abs(uv.y * 2.0 - 1.0);      // к верху и низу полосы штрихи редеют
    streak *= step(0.25, edge + rr * 0.3);
    // Голова рвётся кусками с рваным началом по строкам: без плоского среза у туши
    float headIn = saturate((along - 0.06 * Hash11(row * 3.7 + uSeed)) / 0.16);
    float fade = (1.0 - along / len) * headIn * (1.0 - smoothstep(0.7, 1.0, uProgress)) * smoothstep(0.0, 0.1, uProgress);
    float alpha = present * streak * step(0.3, fade + Clump(cell / float2(4.0, 1.0) + uSeed) * 0.5) * uOpacity;
    float3 color = lerp(uSecondaryColor, uColor, step(pos, 0.2));
    return float4(color * alpha, alpha * 0.65);
}

// ---------- Звуковой серп рога ----------
float4 HornPS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 cell, d;
    float radius;
    Frame(uv, cell, d, radius);
    float t = saturate(uProgress);
    float r = length(d);
    float2 n = d / max(r, 0.001);
    float side = acos(clamp(dot(n, uAxis), -1.0, 1.0)) / max(uSpread, 0.01); // 0 — ось, 1 — край конуса

    float grow = 1.0 - pow(1.0 - t, 2.2);
    float ringR = radius * (0.08 + 0.92 * grow);
    float frontR = ringR * (1.0 - 0.16 * side * side);              // серп: на оси выгнут вперёд
    float taper = saturate(1.0 - side * side);
    float thick = lerp(7.0, 2.0, smoothstep(0.0, 0.8, t)) * taper;
    float dist = r - frontR;
    float inCone = step(side, 1.0);
    float band = step(abs(dist), max(thick, 1.0)) * inCone * step(0.05, taper);
    float core = step(abs(dist), thick * 0.45);

    // Эхо: тонкая дуга следом за фронтом, только в начале и ближе к оси
    float echoR = frontR - thick - 6.0 - 10.0 * grow;
    float echo = step(abs(r - echoR), 1.0) * step(side, 0.7) * step(t, 0.65) * step(8.0, echoR);

    // Края конуса рвутся, к концу дуга рвётся на штрихи
    float keep = step(smoothstep(0.6, 1.0, side), Clump(cell / 3.0 + uSeed) * 0.95 + 0.04);
    float seg = Hash11(floor((atan2(d.y, d.x) / TwoPi + 0.5) * 64.0 + uSeed) + uSeed * 5.0);
    float gaps = step(smoothstep(0.45, 1.0, t) * 1.05, seg + 0.05);
    float fade = 1.0 - smoothstep(0.72, 1.0, t);
    float alpha = saturate(band * keep * gaps + echo * 0.55 * keep) * fade * uOpacity;

    float3 color = lerp(uSecondaryColor, uColor, core);
    color = lerp(color, float3(1.0, 1.0, 1.0), core * (1.0 - smoothstep(0.0, 0.4, t)));
    alpha *= 0.85;
    return float4(color * alpha, alpha * 0.5);
}

technique Technique1
{
    pass BurstPass
    {
        PixelShader = compile ps_3_0 BurstPS();
    }
    pass DustPass
    {
        PixelShader = compile ps_3_0 DustPS();
    }
    pass ArcPass
    {
        PixelShader = compile ps_3_0 ArcPS();
    }
    pass PillarPass
    {
        PixelShader = compile ps_3_0 PillarPS();
    }
    pass SmearPass
    {
        PixelShader = compile ps_3_0 SmearPS();
    }
    pass HornPass
    {
        PixelShader = compile ps_3_0 HornPS();
    }
}
