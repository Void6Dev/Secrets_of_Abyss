// fxc: /Op
// Вода и песок Короля-краба одним набором (KingCrabFx.cs): рваные формы вместо ровных колец,
// решёток из струй и стопки силуэтов.
//   • ShockPass  — ударный фронт: гребень разной толщины, снаружи чёткий кант, изнутри рвётся
//                  на клочья; у грунта — дугой над ним, ниже uFloor не рисуется;
//   • PlumePass  — выброс песка: столб из круглых комьев, взлетает грибом, рвётся снизу и опадает;
//   • SplashPass — всплеск воды: языки от поверхности с пеной на макушках, опадают обратно, над ними капли;
//   • RibbonPass — лента по пути (след клешни, вода за рывком): пенный лоб, пряди к хвосту.
//                  Геометрия — полоса треугольников, но пиксели кладутся по мировой сетке.
//                  uStrands = 1 — не полотно, а отдельные струи: они срываются с туши и рвутся на капли.
// Тон — ступени палитры uRamp (4 цвета от тени к пене), без ореолов и дизеринга. Пиксели 2x2.
// Рисовать в AlphaBlend (premultiplied).

sampler uImage0 : register(s0); // квад, не читается
sampler uNoise : register(s1);  // WaveNoise, wrap

float4x4 uWorldViewProjection;  // только лента
float uOpacity;
float uTime;
float uProgress;    // 0..1 жизнь формы
float2 uSizePx;     // размер квада в мировых px
float uSeed;
float uHalf;        // 1 — центр формы на нижней кромке квада
float uFloor;       // ShockPass: сколько px от центра вниз до грунта (огромное — грунта нет)
float4 uCone;       // ShockPass: xy — ось звука (y вверх), z — полуугол конуса, рад; 0 — круг целиком
                    // w = 1 — воздух втягивается к точке: одни иглы, без обода
float uFade;        // RibbonPass: 0 — свежая, 1 — рассыпалась
float uTear;        // RibbonPass: насколько рвётся к хвосту
float uStrands;     // RibbonPass: 1 — отдельные струи, 0 — сплошное полотно
float uBare;        // RibbonPass: первые px ленты закрыты тушей — рваться и худеть она начинает за ними
float2 uScreenTL;   // RibbonPass: мировой левый верх экрана
float3 uRamp0;      // тень
float3 uRamp1;      // тело
float3 uRamp2;      // свет
float3 uRamp3;      // пена, макушки

static const float PixelPx = 2.0;
static const float Pi = 3.14159265;

float N(float x, float y)
{
    return tex2Dlod(uNoise, float4(x, y, 0, 0)).r;
}

float Smooth(float x, float y)
{
    const float o = 0.02;
    return (N(x - o, y - o) + N(x + o, y - o) + N(x - o, y + o) + N(x + o, y + o)) * 0.25;
}

float Hash(float n)
{
    return frac(sin(n * 12.9898) * 43758.5453);
}

float Hash2(float2 v)
{
    return frac(sin(dot(v, float2(12.9898, 78.233))) * 43758.5453);
}

float3 Ramp(float t)
{
    float3 c = uRamp0;
    c = lerp(c, uRamp1, step(0.25, t));
    c = lerp(c, uRamp2, step(0.5, t));
    c = lerp(c, uRamp3, step(0.75, t));
    return c;
}

// Точка в px от центра формы, y вверх
float2 Local(float2 uv)
{
    float2 p = (floor(uv * uSizePx / PixelPx) + 0.5) * PixelPx;
    float2 origin = float2(uSizePx.x * 0.5, lerp(uSizePx.y * 0.5, uSizePx.y, uHalf));
    return float2(p.x - origin.x, origin.y - p.y);
}

// ---------- Ударный фронт ----------
float4 ShockPS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 d = Local(uv);
    float t = saturate(uProgress);
    float radius = uSizePx.x * 0.5;
    float r = length(d);
    float2 n = d / max(r, 0.001);

    float grow = 1.0 - pow(1.0 - t, 2.6);
    // Шум по точке на круге: у угла был бы шов
    float big = Smooth(n.x * 0.30 + uSeed, n.y * 0.30 + uSeed * 1.7);
    float fine = Smooth(n.x * 0.85 + uSeed * 2.3 - t * 0.15, n.y * 0.85 + uSeed);
    float front = radius * (0.10 + 0.86 * grow) * (0.95 + 0.10 * big);
    float body = clamp(radius * 0.13, 7.0, 34.0);
    float w = body * (1.0 - 0.75 * t) * saturate((big - 0.34) * 3.4) * (0.55 + 0.9 * fine);
    // Звук: серп в конусе вокруг оси, к краям сходит на нет, на оси выгнут вперёд
    float side = acos(clamp(dot(n, uCone.xy), -1.0, 1.0)) / max(uCone.z, 0.01);
    float cone = step(0.01, uCone.z);
    front *= 1.0 - 0.14 * cone * side * side;
    w = lerp(w, body * (1.0 - 0.6 * t) * saturate(1.0 - side * side) * (0.35 + 1.1 * big), cone);
    float v = front - r;                         // 0 — наружный край, w — внутренний
    float on = step(0.0, v) * step(v, w) * step(PixelPx * 0.9, w);

    // К концу фронт рвётся целыми кусками, а не гаснет
    float tear = Smooth(n.x * 1.5 + uSeed * 3.1, n.y * 1.5 + r / 260.0);
    on *= step(smoothstep(0.35, 1.0, t) * 0.78, tear + 0.02);

    // Клочья за фронтом: летят следом и мельчают
    float a = (atan2(d.y, d.x) / (2.0 * Pi) + 0.5) * 26.0;
    float id = floor(a);
    float rnd = Hash(id + floor(uSeed * 7.0));
    float pull = radius * (0.05 + 0.95 * (1.0 - pow(1.0 - t, 1.25))); // иглы идут к точке ровно, без зависания на краю
    float cr = front - w - body * (0.35 + 1.1 * rnd) * (0.4 + t);
    float across = (frac(a) - 0.5) / 26.0 * 2.0 * Pi * r;
    float along = r - cr;
    float size = body * 0.24 * (1.0 - t) * (0.5 + rnd);
    on *= 1.0 - uCone.w;
    // Иглы: длинные, вдоль радиуса, у каждой свой путь к точке
    size = lerp(size, (1.7 + 1.3 * rnd) * saturate((1.0 - t) * 6.0), uCone.w);
    cr = lerp(cr, pull * (0.45 + 0.6 * Hash(id * 3.3 + 1.0)), uCone.w);
    along = lerp(along, (r - cr) * 0.24, uCone.w);
    float shard = step(cone * side, 0.8) * step(0.45, rnd) * step(abs(across) + abs(along) * 0.45, size) * step(0.12, t) * step(1.2, size) * step(r, radius);

    float floorOn = step(-uFloor, d.y);
    float tone = 0.86 - 0.62 * saturate(v / max(w, 1.0)) - 0.2 * t + (fine - 0.5) * 0.4;
    tone = lerp(tone, 0.9, step(v, PixelPx * (1.0 + 2.0 * (1.0 - t))));
    tone = lerp(tone, lerp(0.55, 0.9 - abs(along) * 0.25, uCone.w), shard * (1.0 - on));
    float alpha = max(on, shard) * floorOn * uOpacity;
    return float4(Ramp(tone) * alpha, alpha);
}

// ---------- Выброс ----------
// Семь струй веером по баллистике. Струя — цепочка круглых комьев от грунта к голове, к голове они
// крупнее; низ отрывается и догоняет голову, к концу остаются отдельные комья и опадают
float4 PlumePS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 d = Local(uv);
    float t = saturate(uProgress);
    float H = uSizePx.y;
    float W = uSizePx.x * 0.5;
    float2 q = float2(d.x / W, d.y / H);         // -1..1, 0..1

    float on = 0.0;
    float tone = 0.0;
    float near = -10.0;
    for (int i = 0; i < 7; i++)
    {
        float rnd = Hash(i * 3.7 + floor(uSeed * 13.0));
        float rnd2 = Hash(i * 9.1 + floor(uSeed * 13.0) + 3.0);
        float lane = (i - 3.0) / 3.0 + (rnd - 0.5) * 0.28;       // -1..1 по вееру
        float power = (1.0 - 0.52 * lane * lane) * (0.78 + 0.3 * rnd2);
        // Высота струи: корень из неё линеен по параметру s, поэтому x(s) = lane * s
        float life = t * (1.0 + 0.12 * rnd);
        float head = saturate(life / 0.34);
        head = 1.0 - (1.0 - head) * (1.0 - head);
        float drop = max(life - 0.38, 0.0);
        float sag = 2.1 * drop * drop;                           // всё опадает под своим весом
        float tail = saturate((life - 0.16) / 0.62);
        // s точки: какую долю пути к вершине прошёл ком на высоте этого пикселя
        float y = (q.y + sag) / max(power * 0.9, 0.01);
        float s1 = 1.0 - sqrt(saturate(1.0 - y));
        float along = y / max(head, 0.01);
        float axis = lane * (0.16 + 0.56 * pow(saturate(y), 0.75)) * (1.0 + 0.5 * drop);
        float2 px = float2(d.x - axis * W, d.y);

        // Комья вдоль струи
        float stepPx = W * lerp(0.17, 0.23, rnd2);
        float run = (d.y + sag * H) / stepPx - head * 3.0 * power + rnd * 9.0;
        for (int k = 0; k <= 2; k++)
        {
            float id = floor(run) + k - 1.0;
            float jr = Hash(id * 1.9 + i * 5.3);
            float cy = (id + 0.5 + (jr - 0.5) * 0.3 - rnd * 9.0 + head * 3.0 * power) * stepPx - sag * H;
            float yc = (cy / H + sag) / max(power * 0.9, 0.01);
            float a = saturate(yc / max(head, 0.01));
            float alive = step(0.0, yc) * step(yc, head) * step(tail * (0.55 + 0.6 * jr), a + 0.02);
            float R = W * (0.10 + 0.17 * pow(a, 1.6) + 0.10 * pow(1.0 - a, 4.0) * (1.0 - tail)) * (0.72 + 0.5 * jr) * (1.0 - 0.75 * smoothstep(0.45, 1.0, life));
            R = min(R, stepPx * 1.15);
            float cx = lane * (0.16 + 0.56 * pow(saturate(yc), 0.75)) * (1.0 + 0.5 * drop) * W + (jr - 0.5) * R * 0.9;
            float2 v = float2(d.x - cx, d.y - cy) / max(R, 0.01);
            float hit = alive * step(length(v), 1.0) * step(PixelPx, R);
            float key = 1.0 - abs(lane) + 0.3 * jr;              // средние струи ближе
            float take = hit * step(near, key);
            // Свет сверху слева: кант у кома, тело, тень снизу; ножка темнее головы
            float lit = dot(v, float2(-0.5, 0.86));
            float tt = 0.34 + 0.24 * a + 0.12 * (jr - 0.5);
            tt = lerp(tt, tt + 0.26, step(0.45, lit));
            tt = lerp(tt, tt - 0.24, step(lit, -0.35));
            tone = lerp(tone, tt, take);
            near = lerp(near, key, take);
            on = max(on, hit);
        }
    }
    on *= step(0.0, d.y);
    float alpha = on * uOpacity;
    return float4(Ramp(saturate(tone)) * alpha, alpha);
}

// ---------- Всплеск воды ----------
// Языки растут от поверхности, загибаются наружу и опадают в неё же: вода не отрывается комом,
// как песок. Макушка в пене, по левому краю блик, по правому тень
float4 SplashPS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 d = Local(uv);
    float t = saturate(uProgress);
    float H = uSizePx.y;
    float W = uSizePx.x * 0.5;
    float seed = floor(uSeed * 13.0);
    float ripple = Smooth(d.x / 52.0 + uSeed, d.y / 210.0 + t * 0.9);

    float on = 0.0;
    float tone = 0.0;
    float near = -10.0;
    for (int i = 0; i < 6; i++)
    {
        float r1 = Hash(i * 3.7 + seed);
        float r2 = Hash(i * 9.1 + seed + 3.0);
        float lane = (i - 2.5) / 2.5 + (r1 - 0.5) * 0.36;
        float life = t * (1.0 + 0.22 * r1);
        float up = 1.0 - pow(1.0 - saturate(life / 0.30), 2.2);
        float down = saturate((life - 0.32) / 0.66);
        float h = H * 0.95 * (1.0 - 0.55 * lane * lane) * (0.42 + 0.6 * r2) * up * (1.0 - down * down);
        float a = saturate(d.y / max(h, 1.0));
        float bend = (Smooth(d.y / 120.0 - t * 1.6 + r1 * 7.0, i * 0.31 + uSeed) - 0.5) * W * 0.34 * a;
        float axis = W * lane * (0.24 + 0.58 * a * a + 0.16 * down) + bend;
        // Стебель тоньше к середине, макушка — круглая капля
        float knob = sqrt(saturate(1.0 - pow((a - 0.84) / 0.16, 2.0)));
        float w = W * (0.20 * (1.0 - 0.45 * a) + 0.16 * pow(1.0 - a, 3.0)) * (1.0 - 0.35 * down) * sqrt(saturate((1.0 - a) * 7.0));
        w = max(w, W * (0.13 + 0.07 * r2) * knob * (1.0 - 0.45 * down));
        float m = (d.x - axis) / max(w, 0.01);
        float hit = step(abs(m), 1.0) * step(PixelPx * 0.8, w) * step(0.0, d.y) * step(d.y, h);
        float key = 1.0 - abs(lane) + 0.4 * r2;
        float take = hit * step(near, key);

        // Тело тёмное, свет только бликом и пеной: светлые грани читались льдом
        float tt = 0.17 - 0.10 * m + (ripple - 0.5) * 0.55 + 0.12 * a;
        tt = lerp(tt, 0.10, step(0.60, m) * step(PixelPx * 3.0, w));
        tt = lerp(tt, 0.60, step(m, -0.62) * step(-0.86, m) * step(PixelPx * 3.0, w) * step(0.35, a));
        tt = lerp(tt, 0.60, step(0.74 + 0.14 * ripple + 0.08 * abs(m), a));
        tt = lerp(tt, 0.9, step(0.84 + 0.14 * ripple + 0.08 * abs(m), a));
        tone = lerp(tone, tt, take);
        near = lerp(near, key, take);
        on = max(on, hit);
    }

    // Пена у поверхности: растекается и оседает
    float skirt = (5.0 + 16.0 * Smooth(d.x / 70.0 + uSeed, 0.4 + t * 0.3)) * saturate(t * 8.0) * (1.0 - t);
    float reach = W * (0.45 + 0.5 * saturate(t * 1.6));
    float foam = step(0.0, d.y) * step(d.y, skirt * saturate((reach - abs(d.x)) / 24.0));
    tone = lerp(tone, lerp(0.55, 0.9, step(skirt * 0.45, d.y)), foam);
    on = max(on, foam);

    // Капли: вылетели выше языков и падают по дуге
    for (int j = 0; j < 9; j++)
    {
        float r1 = Hash(j * 5.3 + seed + 11.0);
        float r2 = Hash(j * 2.9 + seed + 17.0);
        float side = (j - 4.0) / 4.0 + (r1 - 0.5) * 0.3;
        float s = saturate((t - 0.04 - 0.08 * r2) / (0.62 + 0.3 * r1));
        float2 c = float2(W * side * (0.18 + 0.80 * s), H * (0.55 + 0.45 * r2) * (1.0 - 0.45 * side * side) * 3.6 * s * (1.0 - s * 0.94));
        c.y = min(c.y, H * 0.97);
        float R = (3.0 + 4.0 * r1) * (1.0 - 0.6 * s);
        float2 v = float2(d.x - c.x, (d.y - c.y) * 0.75);
        float drop = step(0.001, s) * step(s, 0.999) * step(length(v), R) * step(0.0, d.y);
        tone = lerp(tone, lerp(0.35, 0.9, step(v.x * 0.6 - v.y, R * 0.15)), drop * (1.0 - on));
        on = max(on, drop);
    }

    float alpha = on * uOpacity;
    return float4(Ramp(saturate(tone)) * alpha, alpha);
}

// ---------- Лента ----------
struct RibbonVertex
{
    float4 Position : POSITION0;
    float4 Color : COLOR0;       // r — полуширина ленты / 256
    float2 TexCoord : TEXCOORD0; // x — px от головы, y — 0..1 поперёк (0 — ведущий край)
};
struct RibbonPixel
{
    float4 Position : POSITION0;
    float4 Color : COLOR0;
    float4 Tex : TEXCOORD0;      // xy — uv, zw — экранная точка в px мира
};

RibbonPixel RibbonVS(RibbonVertex input)
{
    RibbonPixel o;
    o.Position = mul(input.Position, uWorldViewProjection);
    o.Color = input.Color;
    o.Tex = float4(input.TexCoord, input.Position.xy);
    return o;
}

float4 RibbonPS(RibbonPixel input) : COLOR0
{
    // Центр арт-пикселя: сдвигаем uv на столько же, на сколько сдвинулась точка
    float2 w = input.Tex.zw + uScreenTL;
    float2 off = (floor(w / PixelPx) + 0.5) * PixelPx - w;
    float2 dx = ddx(input.Tex.zw);
    float2 dy = ddy(input.Tex.zw);
    float2 uv = input.Tex.xy + ddx(input.Tex.xy) * off.x / max(abs(dx.x), 0.001) * sign(dx.x)
                             + ddy(input.Tex.xy) * off.y / max(abs(dy.y), 0.001) * sign(dy.y);
    float len = uSizePx.x;                       // длина пути, px
    float halfW = input.Color.r * 256.0;
    float u = saturate((uv.x - uBare) / max(len - uBare, 1.0)); // 0 — голова, 1 — хвост
    float v = uv.y;                              // 0 — ведущий край
    float y = v * halfW * 2.0;

    float flow = uTime * 1.4;
    float strand = Smooth(uv.x / 420.0 - flow * 0.35 + uSeed, y / 78.0 + uSeed * 2.0);
    float fine = Smooth(uv.x / 240.0 - flow * 0.6 + uSeed * 3.0, y / 40.0 + uSeed);
    float shape = sqrt(saturate(uv.x / 26.0));   // голова скруглена
    // Поперёк лента сужается к хвосту неровно: край гуляет вместе с прядями
    float edge = 0.10 + 0.30 * u * uTear + (Smooth(uv.x / 200.0 - flow * 0.5 + uSeed, 0.31) - 0.5) * 0.5 * (0.25 + u);
    float inner = 1.0 - (0.06 + 0.62 * pow(u, 0.8)) - (Smooth(uv.x / 150.0 - flow * 0.45, 0.83 + uSeed) - 0.5) * 0.7 * (0.2 + u);
    edge = lerp(0.02, edge, shape);
    inner = lerp(0.35, inner, shape);
    float on = step(edge, v) * step(v, inner) * step(0.0, uv.x) * step(uv.x, len);
    // Пряди: к хвосту и с возрастом просветов больше
    on *= step(uTear * (0.18 + 0.52 * u) + uFade * 0.62, strand + 0.16 * (1.0 - u));

    float tone = 0.80 - 0.85 * saturate((v - edge) / max(inner - edge, 0.05)) - 0.22 * u + (fine - 0.5) * 1.1;
    tone = lerp(tone, 0.95, step((v - edge) * halfW * 2.0, 3.0 + 7.0 * (1.0 - u)) * step(u, 0.8));

    // Струи: поперёк лента поделена на полосы, у каждой своя длина и толщина, к концу она рвётся
    const float Lanes = 11.0;
    float sway = (Smooth(uv.x / 340.0 - flow * 0.35 + uSeed, v * 0.45 + uSeed * 1.3) - 0.5) * 2.6 * (0.35 + u);
    float q = v * Lanes + sway;
    float id = floor(q);
    float r1 = Hash(id * 3.7 + floor(uSeed * 11.0));
    float r2 = Hash(id * 8.3 + floor(uSeed * 11.0) + 5.0);
    float lane = halfW * 2.0 / Lanes;
    float k = u / lerp(0.16, 0.92, r1 * r1);                  // длинных немного, остальные коротко срываются
    // Толстых струй одна-две, прочие в пиксель-другой: ровный ряд читался щупальцами
    float beads = 0.55 + 0.9 * Smooth(uv.x / 90.0 - flow * 0.8 + r2 * 5.0, id * 0.61 + uSeed);
    float thick = lane * lerp(0.10, 0.62, r2 * r2 * r2) * saturate(1.0 - k * k) * shape * beads;
    float m = (frac(q) - 0.5 + (r1 - 0.5) * 0.3) * lane / max(thick, 0.01); // -1..1 поперёк струи, -1 — к ведущему краю
    float torn = Smooth(uv.x / 170.0 - flow * 0.55 + r1 * 7.0, id * 0.37 + uSeed);
    float strandOn = step(abs(m), 1.0) * step(PixelPx * 0.7, thick) * step(k, 1.0) * step(0.0, uv.x)
        * step(0.0, id) * step(id, Lanes - 1.0)
        * step(0.16 + smoothstep(0.15, 1.0, k) * 0.50 + uFade * 0.75, torn);
    float strandTone = 0.44 - 0.27 * m + (fine - 0.5) * 0.5 + 0.12 * k;
    strandTone = lerp(strandTone, 0.9, step((m + 1.0) * thick, PixelPx * 1.5) * step(k, 0.7) * step(PixelPx * 2.5, thick));
    on = lerp(on, strandOn, uStrands);
    tone = lerp(tone, strandTone, uStrands);

    float alpha = on * uOpacity;
    return float4(Ramp(saturate(tone)) * alpha, alpha);
}

technique Technique1
{
    pass ShockPass
    {
        PixelShader = compile ps_3_0 ShockPS();
    }
    pass PlumePass
    {
        PixelShader = compile ps_3_0 PlumePS();
    }
    pass SplashPass
    {
        PixelShader = compile ps_3_0 SplashPS();
    }
    pass RibbonPass
    {
        VertexShader = compile vs_3_0 RibbonVS();
        PixelShader = compile ps_3_0 RibbonPS();
    }
}
