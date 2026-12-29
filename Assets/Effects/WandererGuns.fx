// fxc: /Op
// Краденые пушки скитальца (WandererGunFx.cs): выстрел, разрыв ядра и метка. Сетка — арт-пиксель (2 px), тона ступенями
// с дизерингом, огонь того же цвета, что в AscentBlaze.fx; дым — ночной, лиловый.
//   BlastPass  — разрыв в воздухе: вспышка на весь радиус, клубящийся шар, волна по кромке, потом дым.
//   MuzzlePass — вспышка из дула: струя вперёд, два боковых языка, кольцо дыма.
//   MarkPass   — куда упадёт ядро: кромка опасного круга и второе кольцо, которое сходится к ней к моменту удара.
// Рисовать в Immediate + AlphaBlend (premultiplied). Без пре-шейдеров: FNA считает их неверно.

sampler uImage0 : register(s0);
sampler uNoise : register(s1);    // шум (линейно, повтор)

float2 uSize;      // размер квада, px
float2 uAt;        // опорная точка в кваде, px
float uTime;
float uFade;
float4 uBlast;     // x — возраст 0..1, y — радиус поражения (px), z — зерно, w — яркость вспышки 0..1
float4 uShot;      // x — возраст 0..1, y — длина струи (px), z — зерно, w — яркость вспышки 0..1
float2 uWay;       // куда смотрит дуло (единичный)
float4 uMark;      // x — радиус (px), y — близко 0..1, z — сила 0..1, w — зерно

static const float Tau = 6.2831853;

float Hash(float2 p)
{
    p = p - 289.0 * floor(p / 289.0);
    return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453);
}

float Bayer2(float2 a) { a = floor(a); return frac(a.x * 0.5 + a.y * a.y * 0.75); }
float Bayer4(float2 a) { return Bayer2(0.5 * a) * 0.25 + Bayer2(a); }
float N(float2 p) { return tex2Dlod(uNoise, float4(p, 0.0, 0.0)).r; }

float3 Fire(float v)
{
    return v < 0.20 ? float3(0.30, 0.09, 0.42) : v < 0.38 ? float3(0.66, 0.15, 0.36) : v < 0.56 ? float3(0.95, 0.38, 0.22)
        : v < 0.74 ? float3(1.00, 0.66, 0.28) : v < 0.90 ? float3(1.00, 0.88, 0.55) : float3(1.00, 0.98, 0.90);
}

float4 Flame(float v, float bay)
{
    float k = saturate(v + (bay - 0.5) * 0.14);
    if (k < 0.07)
        return float4(0.0, 0.0, 0.0, 0.0);
    float a = lerp(0.42, 0.94, smoothstep(0.10, 0.52, k));
    return float4(Fire(k) * a, a * 0.92);
}

// Клуб: lit — сколько на нём света, body — плотность 0..1
float4 Smoke(float body, float lit, float bay)
{
    float k = body + (bay - 0.5) * 0.22;
    if (k < 0.30)
        return float4(0.0, 0.0, 0.0, 0.0);
    lit = floor(saturate(lit) * 4.0 + bay * 0.8) / 4.0;
    float3 c = lerp(float3(0.10, 0.07, 0.20), float3(0.60, 0.48, 0.70), lit);
    float a = k < 0.44 ? 0.34 : 0.60;
    return float4(c * a, a);
}

float4 Over(float4 top, float4 low) { return top + low * (1.0 - top.a); }

// ---------- РАЗРЫВ ----------

float4 BlastPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 px = floor(uv * uSize / 2.0);
    float2 d = px * 2.0 + 1.0 - uAt;
    float bay = Bayer4(px);
    float a = uBlast.x, seed = uBlast.z;
    float2 q = d / uBlast.y;                    // 1 — кромка поражения
    float r = length(q) + 0.0001;
    float2 dir = q / r;
    float grow = 1.0 - pow(1.0 - a, 4.0);

    // шар: клубы — два слоя шума, которые выворачиваются наружу
    float2 roll = q * 0.34 - dir * grow * 0.22;
    float lump = N(roll * 1.25 + seed) * 0.52 + N(roll * 2.9 + float2(-seed, seed * 1.7)) * 0.48;
    float edge = (0.62 + 0.36 * grow) + (N(dir * 0.30 + seed * 1.3) - 0.5) * 0.40 + (N(dir * 0.85 - seed) - 0.5) * 0.30;       // рваный край, не дальше кромки
    float body = saturate((edge - r) / 0.34);
    float burn = saturate(1.0 - a * 2.1);       // огонь живёт первую половину
    float hollow = smoothstep(grow * 0.85 - 0.62, grow * 0.85 + 0.05, r + (lump - 0.5) * 0.7);
    float fire = body * lerp(1.0, hollow, saturate(a * 6.0)) * (0.50 + 0.52 * burn) + (lump - 0.52) * (1.35 + 0.9 * a) - 0.16 * dir.y * r;
    fire *= step(0.001, body) * smoothstep(0.0, 0.18, burn);

    // вспышка: первый миг круг закрыт целиком — видно, где уже больно
    float flash = saturate(1.0 - a * 9.0) * uBlast.w;
    fire = max(fire, step(r, 1.0) * flash * (1.12 - 0.62 * r));

    // волна: тонкая кромка ровно по радиусу, рвётся и тает
    float hem = 0.98 + 0.16 * grow * a;
    float wave = saturate(1.0 - abs(r - hem) / (0.018 + 0.055 * saturate(1.0 - a * 2.4)));
    wave *= saturate(1.5 - a * 3.4) * step(a * 1.7 - 0.25, N(dir * 0.42 - seed));
    fire = max(fire, wave * 1.05);

    // осколки: летят наружу, хвостом к середине
    float turn = atan2(d.y, d.x) / Tau * 34.0 + seed * 31.0;
    float h = Hash(float2(floor(turn), floor(seed * 97.0)));
    float fly = (0.55 + 0.95 * h) * grow;
    float thin = abs(frac(turn) - 0.5) * length(d) * Tau / 34.0;
    float spark = step(thin, 1.7) * step(r, fly) * saturate(1.0 - (fly - r) / (0.06 + 0.34 * (1.0 - a))) * step(h, 0.62) * saturate((1.0 - a) * 1.9 - 0.35);
    fire = max(fire, spark);

    // дым: остаётся после огня, всплывает и дырявится
    float2 up = q + float2(0.0, a * a * 0.34);
    float fog = N(up * 0.36 - dir * grow * 0.16 + seed * 1.9) * 0.58 + N(up * 0.95 - seed) * 0.42;
    float smoky = saturate((0.96 + 0.12 * a - length(up)) / 0.34) * (0.62 + 1.5 * (fog - 0.42)) - 0.95 * saturate(a * 1.6 - 0.62);
    float lit = 0.5 - 0.55 * dir.y * r + (fog - 0.5) * 1.8;
    float4 o = Over(Flame(fire, bay), Smoke(smoky * saturate(a * 7.0), lit, bay));

    float light = saturate(1.0 - r / 1.5);
    float v = floor(saturate(light * light * (0.75 * flash + 0.50 * burn * burn)) * 9.0 + bay * 0.9) / 9.0;
    o.rgb += float3(0.92, 0.36, 0.20) * v * (1.0 - o.a);
    return float4(saturate(o.rgb), o.a) * uFade * vertexColor.a;
}

// ---------- ВЫСТРЕЛ ----------

// uAt — срез дула
float4 MuzzlePS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 px = floor(uv * uSize / 2.0);
    float2 d = px * 2.0 + 1.0 - uAt;
    float bay = Bayer4(px);
    float a = uShot.x, seed = uShot.z;
    float grow = 1.0 - pow(1.0 - a, 3.2);
    float2 q = float2(dot(d, uWay), d.x * -uWay.y + d.y * uWay.x) / uShot.y;       // x — вперёд, y — вбок; 1 — длина струи
    float r = length(q) + 0.0001;

    // струя: веретено с рваным концом, гаснет от дула
    float n = N(float2(q.x * 0.55 - a * 1.1 + seed, q.y * 0.9 + seed * 1.7)) * 0.6 + N(float2(q.x * 1.6 - a * 2.0, q.y * 2.1 - seed)) * 0.4;
    float reach = 0.45 + 0.60 * grow;
    float along = q.x / reach;
    float wide = (0.11 + 0.52 * sqrt(saturate(along)) * saturate(1.12 - along)) * (0.75 + 0.5 * grow);
    float jet = saturate(1.0 - abs(q.y + (n - 0.5) * 0.16 * saturate(along)) / max(wide, 0.01)) * step(0.0, q.x) * step(along, 1.0);
    float gone = saturate(a * 1.7 - 0.35);
    float fire = jet * (1.30 - 0.85 * a) + (n - 0.52) * (0.55 + 1.3 * a) * step(0.001, jet) - gone * (1.25 - 0.6 * along) * step(0.001, jet);

    // боковые языки: бьют из-под среза чуть назад
    float2 s = float2(abs(q.y), q.x + 0.42 * abs(q.y));
    float side = saturate(1.0 - abs(s.y) / (0.12 * saturate(1.0 - s.x / (0.62 * (0.4 + 0.6 * grow))) + 0.001)) * step(s.x, 0.62 * (0.4 + 0.6 * grow));
    fire = max(fire, side * saturate(1.15 - a * 2.6) + (n - 0.5) * 0.5 * step(0.001, side) * saturate(1.0 - a * 2.4));

    // вспышка у среза
    float flash = saturate(1.0 - a * 5.0) * uShot.w;
    fire = max(fire, saturate(1.25 - r / 0.36) * 1.3 * flash * step(0.01, flash));

    // искры вперёд веером
    float turn = atan2(q.y, max(q.x, 0.001)) * 13.0 + seed * 17.0;
    float h = Hash(float2(floor(turn), floor(seed * 97.0)));
    float fly = (0.65 + 0.85 * h) * grow;
    float spark = step(abs(frac(turn) - 0.5) * r * uShot.y / 13.0, 1.6) * step(r, fly) * saturate(1.0 - (fly - r) / (0.05 + 0.30 * (1.0 - a))) * step(h, 0.66)
        * step(abs(q.y), q.x * 0.75) * saturate((1.0 - a) * 1.8 - 0.3);
    fire = max(fire, spark * 0.95);

    // дым: кольцо, которое катится вперёд и раскрывается, и клуб за ним
    float2 c = float2(q.x - (0.12 + 0.46 * grow), q.y);
    float open = 0.10 + 0.30 * grow;
    float hoop = saturate(1.0 - abs(length(float2(c.x * 2.1, c.y)) - open) / (0.10 + 0.08 * a));
    float puff = saturate(1.0 - length(float2((q.x - 0.22 * grow - 0.10) * 0.9, q.y)) / (0.16 + 0.22 * grow));
    float fog = N(q * 0.42 + float2(seed - a * 0.35, -seed)) * 0.58 + N(q * 1.1 - seed) * 0.42;
    float smoky = max(hoop, puff) * (0.95 + 1.5 * (fog - 0.42)) - 1.05 * saturate(a * 1.5 - 0.50);
    float4 o = Over(Flame(fire, bay), Smoke(smoky * saturate(a * 8.0), 0.45 - 0.9 * d.y / uShot.y + (fog - 0.5) * 1.8, bay));

    float light = saturate(1.0 - r / 0.95);
    float v = floor(saturate(light * light * (0.85 * flash + 0.40 * saturate(1.0 - a * 2.2))) * 9.0 + bay * 0.9) / 9.0;
    o.rgb += float3(0.92, 0.36, 0.20) * v * (1.0 - o.a);
    return float4(saturate(o.rgb), o.a) * uFade * vertexColor.a;
}

// ---------- МЕТКА ----------

float4 MarkPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 px = floor(uv * uSize / 2.0);
    float2 d = px * 2.0 + 1.0 - uAt;
    float bay = Bayer4(px);
    float radius = uMark.x, near = uMark.y;
    float r = length(d), turn = atan2(d.y, d.x) / Tau;

    // кромка: толще к удару, разбита на зубцы, которые ползут по кругу
    float teeth = abs(frac(turn * 12.0 + uTime * 0.22 + uMark.w) - 0.5) * 2.0;
    float hem = step(abs(r - radius), 1.0 + 2.0 * step(teeth, 0.52) * step(0.12, near));
    float v = hem * (0.46 + 0.36 * near);

    // насечки внутрь через четверть круга
    float quarter = abs(frac(turn * 4.0 + 0.5) - 0.5) * r * Tau / 4.0;
    v = max(v, step(quarter, 1.3) * step(radius - 14.0, r) * step(r, radius + 5.0) * (0.60 + 0.25 * near));

    // второе кольцо падает снаружи и садится на кромку в миг удара
    float fall = radius * (1.0 + 0.50 * pow(1.0 - near, 1.3));
    v = max(v, step(abs(r - fall), 1.3) * (0.24 + 0.64 * near) * step(0.02, near) * step(0.5 - 0.5 * near, abs(frac(turn * 24.0 - uTime * 0.3) - 0.5) * 2.0));

    // жар внутри: редкая сетка гуще к кромке и к удару
    float fill = (0.05 + 0.20 * near * near) * (0.35 + 0.65 * pow(saturate(r / radius), 2.0)) * step(r, radius);
    float wash = step(bay + 0.02, fill * 2.4);
    float4 o = float4(0.0, 0.0, 0.0, 0.0);
    if (v > 0.05)
        o = float4(Fire(v), 1.0) * lerp(0.55, 0.95, near);
    else if (wash > 0.0)
        o = float4(float3(0.95, 0.38, 0.22) * 0.34, 0.16);
    return o * uMark.z * uFade * vertexColor.a;
}

technique WandererGuns
{
    pass BlastPass { PixelShader = compile ps_3_0 BlastPS(); }
    pass MuzzlePass { PixelShader = compile ps_3_0 MuzzlePS(); }
    pass MarkPass { PixelShader = compile ps_3_0 MarkPS(); }
}
