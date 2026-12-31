// fxc: /Op
// Разлом в ночном небе на месте убитого скитальца (WandererHole.cs): небо треснуло, как стекло. У дыры виден гранёный торец,
// за ней другое небо — туманность и звёзды в глубине, вокруг висят осколки, по трещинам бежит свет, вниз вытекает пустота.
// Квад рисуется в свою цель, точка за точку. Единица — арт-пиксель дальнего рисунка; для телескопа uScale крупнее, клетка та же.
// Свет пишется с альфой ниже цвета.
// Форма — WandererRiftShape.png, 2 рисунка в ряд:
//   0: R — расстояние до края дыры (0.5 — край, 1/64 на единицу, внутри меньше), G — тон треснувшей пластины, B — сила трещины;
//   1: R — путь по трещине от дыры к кончику, G — куда смотрит край (1 — вверх-влево), B — фаза трещины.
// Числа Center, Along, Across повторены в Docs/art_sources/WandererHole/shape.py. Без пре-шейдеров: FNA считает их неверно.

sampler uImage0 : register(s0);
sampler uNoise : register(s1);    // шум (линейно, повтор)
sampler uShape : register(s2);    // точечно

float2 uCells;     // клеток в кваде
float uScale;      // клеток в единице
float uTime;       // секунды
float uOpen;       // 0 — неба не касались, 1 — разбито

static const float2 Center = float2(80.0, 50.0);
static const float2 Along = float2(0.7547, -0.6561);
static const float2 Across = float2(0.6561, 0.7547);
static const float Reach = 46.0;        // от середины до кончика дыры

static const float NoiseMean = 0.447;   // среднее SwampNoise.png

static const float3 Void = float3(2, 0, 8) / 255.0;
static const float3 Haze = float3(34, 18, 84) / 255.0;
static const float3 Deep = float3(70, 40, 176) / 255.0;
static const float3 Mid = float3(132, 74, 240) / 255.0;
static const float3 Hot = float3(206, 122, 255) / 255.0;
static const float3 Core = float3(252, 226, 255) / 255.0;
static const float3 Ice = float3(120, 214, 255) / 255.0;
static const float3 Gold = float3(255, 206, 120) / 255.0;

// Свободные осколки: место вдоль и поперёк разлома, размер, угол (он же зерно)
static const float4 Shards[10] =
{
    float4(-30, -21, 6.0, 0.4), float4(-9, -27, 3.8, 1.9), float4(19, -22, 5.2, 2.7), float4(42, -10, 3.2, 0.9), float4(31, 17, 6.6, 3.6),
    float4(8, 29, 7.6, 5.1), float4(-15, 24, 4.6, 4.4), float4(-39, 10, 4.0, 2.2), float4(-3, 1.5, 3.6, 1.2), float4(20, 41, 3.4, 0.2)
};

float N(float2 p) { return tex2Dlod(uNoise, float4(p, 0, 0)).r; }

float Hash(float2 p)
{
    p -= 289.0 * floor(p / 289.0);
    return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453);
}

float3 Shape(float tile, float2 p)
{
    float2 c = p * uScale / uCells;
    if (c.x < 0.0 || c.x > 1.0 || c.y < 0.0 || c.y > 1.0)
        return float3(1, 0, 0);
    return tex2Dlod(uShape, float4((c.x + tile) / 2.0, c.y, 0, 0)).rgb;
}

// Поверх, с альфой, и свет без альфы
void Over(inout float4 c, float3 col, float a) { c = float4(lerp(c.rgb, col, a), max(c.a, a)); }

float3 Fire(float k) { return k > 0.86 ? Core : k > 0.66 ? lerp(Hot, Core, 0.45) : k > 0.42 ? Hot : k > 0.2 ? Mid : Deep; }

// ---------- другое небо ----------

// Туманность ровными ступенями: тёплая (фиалка — розовый) и холодная (синий — лёд)
float3 Warm(float k)
{
    return k < 1.0 ? Void : k < 2.0 ? float3(18, 7, 50) / 255.0 : k < 3.0 ? float3(46, 17, 104) / 255.0
         : k < 4.0 ? float3(96, 32, 168) / 255.0 : k < 5.0 ? float3(176, 58, 206) / 255.0 : float3(250, 142, 230) / 255.0;
}

float3 Cool(float k)
{
    return k < 1.0 ? Void : k < 2.0 ? float3(8, 12, 56) / 255.0 : k < 3.0 ? float3(18, 40, 116) / 255.0
         : k < 4.0 ? float3(30, 92, 186) / 255.0 : k < 5.0 ? float3(70, 168, 236) / 255.0 : float3(176, 240, 255) / 255.0;
}

// Слой звёзд: chance — доля занятых клеток, big — доля крестиков среди них
float3 Stars(float2 q, float cell, float chance, float seed, float big)
{
    q = floor(q * uScale) / uScale;
    float2 c = floor(q / cell);
    float h = Hash(c + seed);
    float2 at = c * cell + 1.5 + floor(float2(Hash(c + seed + 3.1), Hash(c + seed + 7.7)) * (cell - 3.0));
    float2 d = abs(q - floor(at * uScale) / uScale) * uScale;
    float tw = 0.55 + 0.45 * sin(uTime * (0.9 + 2.0 * Hash(c + seed + 1.7)) + h * 90.0);
    float core = step(d.x + d.y, 0.5);
    float arm = step(min(d.x, d.y), 0.5) * step(max(d.x, d.y), 1.5) * step(h, chance * big);
    float hue = Hash(c + seed + 11.3);
    float3 tint = hue < 0.5 ? float3(0.80, 0.88, 1.0) : hue < 0.78 ? Ice : Gold;
    return step(h, chance) * tint * max(core * (0.5 + 0.5 * tw), arm * 0.6 * tw);
}

// near — насколько далеко от края дыры: у стенок темно, оттого и глубина
float3 Cosmos(float2 p, float near)
{
    float2 from = p - Center, q = from * 0.0125, go = uTime * float2(0.0040, -0.0026);
    float n = N(q + go), m = N(q * 2.7 - go * 1.6 + n * 0.16), f = N(q * 6.1 + go * 2.3 + m * 0.12), cold = N(q * 0.9 + go * 0.6 + 0.43);
    float band = 1.0 - abs(dot(from, Across) + 1.0) / 13.0;
    // Наверху шкала сжата: розовое и лёд — редкие всполохи, иначе дыра временами заливается одним пятном
    float x = (n * 0.30 + m * 0.42 + f * 0.28 - NoiseMean) * 2.5 + 0.24 + 0.26 * band;
    float k = floor(saturate(x < 0.55 ? x : 0.55 + (x - 0.55) * 0.5) * near * 5.99);
    float3 c = cold > NoiseMean + 0.035 ? Cool(k) : Warm(k);
    c += Stars(from + 200.0 + uTime * float2(0.10, -0.05), 5.0, 0.34, 3.0, 0.0) * 0.5 * near;

    // Раз в несколько секунд там падает звезда
    float turn = uTime / 6.5, id = floor(turn), fly = (turn - id) * 7.0;
    float2 head = Along * (30.0 - 60.0 * fly) + Across * ((Hash(float2(id, 5.0)) - 0.5) * 9.0 + 4.0 * fly);
    float2 dir = normalize(Across * 4.0 - Along * 60.0);
    float back = -dot(from - head, dir), off = abs(dot(from - head, float2(-dir.y, dir.x)));
    if (fly < 1.0 && back > -0.5 && back < 11.0 && off < 0.6)
        c = lerp(c, back < 2.0 ? Core : back < 6.0 ? Ice : Mid, 1.0 - back / 14.0);

    return c + Stars(from + 200.0 + uTime * float2(0.24, -0.13), 8.0, 0.40, 17.0, 0.35) * saturate(near * 1.5);
}

// ---------- пустота ----------

// Четыре ленты чернил: у дыры слиты, книзу расходятся, сужаются и рвутся; в них падают звёзды. gate — докуда уже натекло
void Pour(inout float4 c, float2 q, float gate)
{
    float4 t0 = (q.y - float4(13, 9, 9, 3)) / float4(40, 74, 52, 36), t = saturate(t0), ph = float4(0.0, 1.9, 4.1, 5.3);
    float4 mid = float4(-17, -7, 4, 15) - 11.0 * t * sqrt(t) + (3.4 * sin(t * 4.2 - uTime * 0.42 + ph) + 1.3 * sin(t * 9.0 - uTime * 0.75 + ph * 2.0)) * t;
    float4 body = float4(3.6, 6.6, 4.6, 3.0) * (1.0 - 0.9 * t) * (0.85 + 0.15 * sin(t * 11.0 - uTime * 1.1 + ph)) * saturate((gate * 1.25 - t) * 3.5) - abs(q.x - mid);
    float torn = (N(float2(q.x * 0.022 + 0.1 * sin(q.y * 0.05 - uTime * 0.2), q.y * 0.011 - uTime * 0.030)) - NoiseMean) * 6.0
               + (N(float2(q.x * 0.060, q.y * 0.030 - uTime * 0.055 + 0.4)) - NoiseMean) * 9.0;
    body += torn * t * (1.05 - 0.45 * t) - 0.8 * t * t;
    body -= saturate((t - gate * 1.25 + 0.3) * 4.0) * 12.0 * step(gate, 0.999);
    body = (t0 >= 0.0 && t0 < 1.0 && gate > 0.0) ? body : -9.0;     // обрез после шума, иначе шум замостит весь квад
    float deep = max(max(body.x, body.y), max(body.z, body.w));
    if (deep <= 0.0)
        return;
    float far = body.x == deep ? t.x : body.y == deep ? t.y : body.z == deep ? t.z : t.w;
    float axis = body.x == deep ? mid.x : body.y == deep ? mid.y : body.z == deep ? mid.z : mid.w;
    float dim = 1.0 - far * far;
    if (deep < 1.0)
        Over(c, q.x < axis ? lerp(Deep, Mid, 0.75 * dim) : lerp(Haze, Deep, dim), 0.35 + 0.65 * dim);
    else
    {
        Over(c, deep < 2.1 ? Haze * (0.45 + 0.45 * dim) : Void, 0.95);
        c.rgb += (Stars(q + float2(300.0, 300.0 - uTime * 4.6), 6.0, 0.30, 41.0, 0.0) + Stars(q + float2(500.0, 300.0 - uTime * 7.5), 9.0, 0.30, 47.0, 0.5)) * dim;
    }
}

float4 RiftPS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 p = (floor(uv * uCells) + 0.5) / uScale, q = p - Center;
    float u = dot(q, Along), v = dot(q, Across);

    // Щель бежит в обе стороны, потом небо раздаётся с проскоком: всё, что вокруг дыры, раздвигается вместе с краями
    float slit = 1.0 - pow(1.0 - saturate(uOpen / 0.32), 3.0);
    float t = saturate((uOpen - 0.25) / 0.5), back = t - 1.0;
    float wide = 1.0 + back * back * (2.7 * back + 1.7);
    float fresh = 1.0 - smoothstep(0.5, 1.0, uOpen);
    float shut = (1.0 - wide) * 10.5 * saturate(1.0 - u * u / (Reach * Reach));
    float2 s = p + Across * (v < 0.0 ? -shut : shut);

    float3 a = Shape(0.0, s), b = Shape(1.0, s);
    float d = max((a.r - 0.502) * 64.0, abs(u) - (Reach + 2.0) * slit), inside = -d;
    float hole = step(d, 0.0) * step(0.02, wide) * step(0.25, uOpen);
    float4 c = 0;

    float halo = floor(saturate(exp(-max(d, 0.0) / 5.5) * (0.62 + 0.5 * fresh) * slit) * 5.0 + 0.3) / 5.0;
    c.rgb = (Deep * 0.55 * halo + Mid * 0.22 * halo * halo) * (1.0 - hole);
    c.a = halo * 0.16;

    if (hole < 0.5)
    {
        Pour(c, q, smoothstep(0.7, 1.0, uOpen));

        // Пластины треснувшего неба: у каждой свой тон, по ним ходит блик
        float plate = a.g * step(0.42, uOpen) * (d < 9.0 ? 1.0 : d < 16.0 ? 0.62 : 0.34);
        if (plate > 0.0)
        {
            float glint = frac(dot(p, float2(0.013, 0.021)) - uTime * 0.045 + a.g * 3.3);
            float3 k = lerp(float3(20, 14, 66), float3(58, 36, 146), a.g * a.g) / 255.0;
            Over(c, k + (glint < 0.030 ? Deep * 0.75 : glint < 0.045 ? Deep * 0.35 : 0.0), plate * 0.72);
        }

        // Трещины: наружу по ним бегут толчки света
        float beat = frac(uTime * (0.10 + 0.08 * b.b) + b.b * 5.0), run = exp(-abs(beat * 2.2 - 0.3 - b.r) * 6.0);
        float crack = a.b * step(0.02, a.b) * step(b.r, saturate((uOpen - 0.05) / 0.4) * 1.02) * step(abs(u), slit > 0.97 ? 99.0 : Reach * slit);
        if (crack > 0.0)
            Over(c, Fire(crack * (0.44 + 0.75 * run + 0.6 * fresh)), saturate(0.35 + crack * 0.9));
    }
    else
    {
        // Торец стекла гранями: снизу он виден широко, сверху едва. За ним другое небо
        float thick = 1.2 + 3.0 * (1.0 - b.g);
        float3 facet = b.g > 0.72 ? Deep * 0.75 : b.g > 0.45 ? Mid * 0.8 : b.g > 0.2 ? lerp(Mid, Ice, 0.45) : lerp(Hot, Ice, 0.25) * 0.85;
        c = float4(inside < thick ? facet * (inside > thick - 1.1 ? 0.55 : 1.0) : Cosmos(p, saturate((inside - 0.6) / 4.5)), 1.0);
    }

    // Кромка; где дыра ещё не раскрылась — сама щель
    float live = 0.45 + 0.9 * (N(float2(u * 0.02 - uTime * 0.05, 0.4)) - 0.25) + fresh * 0.5;
    float seam = step(abs(v), 0.62) * (1.0 - hole) * step(uOpen, 0.45) * step(wide, 0.95) * step(abs(u - 3.0), (Reach - 3.0) * slit);
    if ((abs(d) < 0.62 && wide > 0.02) || seam > 0.0)
        Over(c, Fire(live + 0.2 * (1.0 - b.g)), 1.0);

    // Осколки вылетают из дыры и остаются висеть
    float fly = smoothstep(0.36, 0.95, uOpen);
    fly = 1.0 - (1.0 - fly) * (1.0 - fly);
    for (int i = 0; i < 10; i++)
    {
        float4 h = Shards[i];
        float2 at = (Along * h.x + Across * h.y) * (0.35 + 0.65 * fly) + float2(sin(uTime * 0.31 + h.w * 3.0), cos(uTime * 0.37 + h.w * 5.0)) * 1.8;
        float2 r = q - at;
        // Четыре стороны, каждая под своим углом и на своём расстоянии
        float4 turn = h.w + 0.35 * sin(uTime * 0.23 + h.w * 7.0) + (1.0 - fly) * 5.0 + float4(0.0, 1.35 + 0.3 * sin(h.w * 9.0), 2.9, 4.5 + 0.35 * cos(h.w * 5.0));
        float4 nx = cos(turn), ny = sin(turn), e = h.z * float4(0.42, 1.25, 0.62, 0.95) - (r.x * nx + r.y * ny);
        float m = min(min(e.x, e.y), min(e.z, e.w)) * step(0.4, uOpen);
        if (m > 0.0)
        {
            float4 w = step(e, m + 0.001);
            float light = dot(w, nx * -0.4 + ny * -0.9) / dot(w, 1.0), flash = pow(saturate(0.5 + 0.5 * sin(uTime * 0.7 + h.w * 4.0)), 8.0);
            float shine = step(abs(r.x * ny.x - r.y * nx.x - (frac(uTime * 0.09 + h.w * 0.7) * 6.0 - 3.0) * h.z), 0.8);
            float3 body = (lerp(float3(26, 26, 96), float3(62, 66, 184), step(0.0, r.x * nx.y + r.y * ny.y)) + float3(70, 84, 120) * shine) / 255.0;
            Over(c, m >= 1.0 ? body : light > 0.25 ? lerp(Ice, Core, 0.3 + 0.7 * flash) : light > -0.3 ? Mid : Deep, 1.0);
        }
    }
    return saturate(c);
}

technique Technique1
{
    pass RiftPass
    {
        PixelShader = compile ps_3_0 RiftPS();
    }
}
