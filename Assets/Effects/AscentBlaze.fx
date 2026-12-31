// fxc: /Op
// Огонь вознесения (AscentBlaze.cs): из него собраны удары, следы и метки всех атак на звёздном круге. Сетка — арт-пиксель
// (2 px), тона ступенями с дизерингом. Один цвет на всех: жар идёт от белого через янтарь к вишнёвому и гаснет лиловым,
// как солнце в мешке; cool = 1 — тот же огонь, но звёздный, голубой: он не ранит.
//   BurstPass — удар о круг: вспышка, рваная корона, волна по стеклу.
//   WavePass  — вал: бежит по кругу, языки сносит назад.
//   TailPass  — хвост кометы за всем, что летит; с uTail.w — ударная волна перед тем, кто падает.
//   HearthPass — костёр на стекле: горит от разбитого фонаря или чайника.
//   MarkPass  — куда ударит: круг света на стекле и свет над ним, сжимается к удару. С uCool — проход, где не ударит.
//   SwirlPass — дуга за тем, что раскручивают.
//   ScarPass  — трещины в стекле круга: горят и затягиваются.
//   LanePass  — полоса на круге, по которой сейчас протащит.
//   RayPass   — веер лучей от врат.
// Рисовать в Immediate + AlphaBlend (premultiplied). Без пре-шейдеров: FNA считает их неверно.

sampler uImage0 : register(s0);
sampler uNoise : register(s1);    // шум (линейно, повтор)

float2 uSize;      // размер квада, px
float2 uAt;        // опорная точка в кваде, px
float uTime;
float uFade;
float4 uBurst;     // x — возраст 0..1, y — размах (px), z — зерно, w — cool
float4 uWave;      // x — куда (±1), y — сила 0..1, z — зерно, w — высота (px)
float4 uTail;      // x — длина, y — половина ширины (px), z — cool, w — ударная волна 0..1
float4 uTurn;      // xy — куда летит (единичный), z — зерно, w — жар 0..1
float uFloor;      // TailPass: ниже этой строки квада не рисовать, px
float4 uHearth;    // x — жар 0..1, y — половина ширины, z — высота (px), w — зерно
float4 uMark;      // x — половина ширины (px), y — близко 0..1, z — сила, w — высота света (px)
float uCool;       // MarkPass: 1 — проход, холодный ровный свет
float4 uSwirl;     // x — размах (px), y — угол головы, z — сколько дуги (рад), w — сплющен
float4 uScar;      // x — возраст 0..1, y — размах (px), z — зерно
float4 uDisc;      // xy — середина круга в кваде, zw — его полуоси (px)
float4 uLane;      // x — куда (±1), y — сила, z — зерно
float4 uRays;      // x — угол первого луча, y — шаг (рад), z — нити 0..1, w — лучи 0..1

static const float Tau = 6.2831853;

float Hash(float2 p)
{
    p = p - 289.0 * floor(p / 289.0);
    return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453);
}

float Bayer2(float2 a) { a = floor(a); return frac(a.x * 0.5 + a.y * a.y * 0.75); }
float Bayer4(float2 a) { return Bayer2(0.5 * a) * 0.25 + Bayer2(a); }
float N(float2 p) { return tex2Dlod(uNoise, float4(p, 0.0, 0.0)).r; }

// Жар 0..1 — цвет. Ступени неровные: белого мало, вишнёвого и лилового много
float3 Fire(float v, float cool)
{
    float3 h = v < 0.20 ? float3(0.30, 0.09, 0.42) : v < 0.38 ? float3(0.66, 0.15, 0.36) : v < 0.56 ? float3(0.95, 0.38, 0.22)
        : v < 0.74 ? float3(1.00, 0.66, 0.28) : v < 0.90 ? float3(1.00, 0.88, 0.55) : float3(1.00, 0.98, 0.90);
    float3 c = v < 0.20 ? float3(0.16, 0.09, 0.44) : v < 0.38 ? float3(0.24, 0.20, 0.78) : v < 0.56 ? float3(0.22, 0.48, 0.98)
        : v < 0.74 ? float3(0.36, 0.74, 1.00) : v < 0.90 ? float3(0.68, 0.93, 1.00) : float3(0.95, 1.00, 1.00);
    return lerp(h, c, cool);
}

// Пиксель огня: ниже порога пусто; тёмные языки полупрозрачны, белое — плотное
float4 Flame(float v, float cool, float bay)
{
    float k = saturate(v + (bay - 0.5) * 0.14);
    if (k < 0.07)
        return float4(0.0, 0.0, 0.0, 0.0);
    float a = lerp(0.42, 0.94, smoothstep(0.10, 0.52, k));
    return float4(Fire(k, cool) * a, a * 0.92);
}

// Мягкий свет вокруг: только прибавляет
float3 Halo(float v, float cool, float bay)
{
    v = floor(saturate(v) * 9.0 + bay * 0.9) / 9.0;
    return lerp(float3(0.92, 0.36, 0.20), float3(0.22, 0.46, 1.0), cool) * v;
}

// ---------- УДАР ----------

// uAt — место удара
float4 BurstPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 px = floor(uv * uSize / 2.0);
    float2 d = px * 2.0 + 1.0 - uAt;
    float bay = Bayer4(px);
    float a = uBurst.x, reach = uBurst.y, seed = uBurst.z, cool = uBurst.w;
    float grow = 1.0 - pow(1.0 - a, 3.4);

    // корона: у каждого угла своя длина языка, середина выгорает первой, края рвёт и уносит вверх
    float up = max(-d.y, 0.0);
    float2 q = float2(d.x, up) / reach;
    q.y -= a * a * 0.10;
    q += (float2(N(q * 0.9 + seed), N(q * 0.9 + seed * 2.3 + 0.4)) - 0.5) * 0.30 * (0.3 + a);
    float r = length(q) + 0.0001;
    float turn = atan2(max(q.y, 0.0), abs(q.x)) / (Tau * 0.25);         // 0 — вдоль круга, 1 — вверх
    float2 dir = q / r;
    float tongue = N(dir * 0.36 + seed) * 0.55 + N(dir * 1.05 + seed * 2.7) * 0.45;
    float high = lerp(1.05, 0.78, smoothstep(0.05, 0.45, turn)) + 0.40 * smoothstep(0.72, 1.0, turn);
    float front = grow * (0.62 + 1.10 * tongue) * high;
    float curl = N(q * 0.62 + float2(seed, seed * 1.7 + a * 0.5)) * 0.58 + N(q * 1.7 + float2(-seed, a * 0.9)) * 0.42;
    float shell = saturate((front - r) / (0.10 + 0.16 * (1.0 - a)));
    float eaten = front * saturate(a * 1.45 - 0.20);
    float hollow = lerp(1.0, smoothstep(eaten - 0.16, eaten + 0.12, r), saturate(a * 4.0));
    float fire = shell * hollow * (1.12 - a * 0.62) + (curl - 0.50 - 0.10 * a) * (0.75 + 1.1 * a);
    fire *= step(0.001, shell) * step(d.y, 0.0) * smoothstep(0.0, 0.16, shell) * saturate((1.0 - a) * 2.6);

    // волна по стеклу: круг лежит, поэтому сплющен
    float2 f = float2(d.x, d.y * 9.6) / reach;
    float fr = length(f) + 0.0001;
    float lap = N(f / fr * 0.6 + seed) * 0.22;
    float ringAt = grow * 1.38 + lap - 0.10;
    float ring = saturate(1.0 - abs(fr - ringAt) / (0.05 + 0.24 * (1.0 - a))) * (1.0 - a) * step(fr, ringAt + 0.05);
    float pool = saturate(1.0 - fr / (0.35 + 1.0 * grow)) * saturate(1.15 - a * 1.7);
    float floor2 = max(ring * 1.05, pool * 0.95) * step(abs(d.y), uSize.y);
    fire = max(fire, floor2 + (curl - 0.5) * 0.35 * step(0.05, floor2));

    // вспышка в первый миг: столб и лежачий блик
    float flash = saturate(1.0 - a * 5.5);
    float spike = saturate(1.0 - abs(d.x) / (3.0 + 26.0 * flash * saturate(1.0 - up / (reach * 1.35)))) * saturate(1.0 - up / (reach * 1.35)) * step(d.y, 4.0);
    float glare = saturate(1.0 - abs(d.y + 3.0) / (2.0 + 12.0 * flash)) * saturate(1.0 - abs(d.x) / (reach * 1.5));
    float blob = saturate(1.25 - length(float2(d.x, d.y > 0.0 ? d.y * 7.0 : d.y * 1.15)) / (reach * (0.20 + 0.42 * tongue)));      // не шар: полукупол с рваным краем
    fire = max(fire, max(max(spike, glare) * 1.15, blob * 1.5) * step(0.01, flash) * (0.35 + 0.65 * flash));

    // искры: летят из середины, хвостом к ней
    float lane = floor(atan2(d.x, max(up, 0.01)) * 15.0 + seed * 31.0);
    float h = Hash(float2(lane, floor(seed * 97.0)));
    float fly = reach * (0.55 + 1.25 * h) * grow;
    float along = length(float2(d.x, up));
    float thin = abs(frac(atan2(d.x, max(up, 0.01)) * 15.0 + seed * 31.0) - 0.5) * along / 15.0;
    float spark = step(thin, 1.6) * step(along, fly) * saturate(1.0 - (fly - along) / (10.0 + 46.0 * (1.0 - a))) * step(h, 0.74) * step(d.y, 0.0) * saturate((1.0 - a) * 2.4);
    fire = max(fire, spark * (1.0 - 0.45 * a));

    float4 o = Flame(fire, cool, bay);
    float light = saturate(1.0 - length(float2(d.x, d.y * (d.y > 0.0 ? 3.4 : 1.0))) / (reach * 1.55));
    o.rgb += Halo(light * light * (0.80 * flash + 0.46 * (1.0 - a) * (1.0 - a)), cool, bay) * (1.0 - o.a);
    return float4(saturate(o.rgb), o.a) * uFade * vertexColor.a;
}

// ---------- ВАЛ ----------

// uAt — передний край у самого круга
float4 WavePS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 px = floor(uv * uSize / 2.0);
    float2 d = px * 2.0 + 1.0 - uAt;
    float bay = Bayer4(px);
    float back = -d.x * uWave.x;                         // px позади края
    float up = -d.y / uWave.w;
    float power = uWave.y, seed = uWave.z;
    float dip = d.y > 0.0 ? saturate(1.0 - d.y / (9.0 * power + 0.01)) : 1.0;       // подножие лежит на стекле
    up = max(up, 0.0);

    // языки отстают от подножия: чем выше, тем дальше назад
    float lag = up * up * 62.0 + (N(float2(up * 0.40 - uTime * 0.7, seed + uTime * 0.21)) - 0.5) * 30.0 * up;
    float s = back - lag;
    float2 w2 = float2(s, up * uWave.w);
    float run = N(float2(w2.x / 330.0 - uTime * 1.7 + seed, w2.y / 300.0 + uTime * 1.05)) * 0.58 + N(float2(w2.x / 120.0 - uTime * 2.7, w2.y / 135.0 + uTime * 1.9 + seed)) * 0.42;
    float lead = smoothstep(-13.0, 6.0, s);
    float tall = lead * (0.70 * exp(-max(s - 22.0, 0.0) / 46.0) + 0.42 * exp(-max(s, 0.0) / 120.0));       // стена и след за ней
    tall *= 0.52 + 0.95 * run;
    float v = (tall * power * 1.16 - up) * 1.55 + (run - 0.55) * 0.55;
    v *= smoothstep(-0.02, 0.12, tall * power * 1.16 - up);
    // раскалённая кромка впереди: до самого гребня
    float lick = N(float2(w2.x / 46.0 - uTime * 1.6 + seed, w2.y / 170.0 + uTime * 1.5));       // узкие языки внутри стены
    v = v / (1.0 + 0.40 * max(v, 0.0)) + (lick - 0.5) * 0.60 * saturate(v * 2.0);
    float lip = saturate(1.0 - abs(s - 4.0) / 8.0) * saturate((power * (0.80 + 0.32 * run) - up) * 3.0);
    v = max(v, lip * (0.66 + 0.48 * run)) * dip;

    float4 o = Flame(v, 0.0, bay);
    // сорванные искры
    float2 cell = floor(float2(px.x + uTime * 210.0 * uWave.x * -1.0, px.y + uTime * 62.0) / 5.0);
    float h = Hash(cell + floor(seed * 53.0));
    float2 in2 = frac(float2(px.x - uTime * 210.0 * uWave.x, px.y + uTime * 62.0) / 5.0) * 5.0;
    float mote = step(h, 0.075) * step(in2.x, 1.0) * step(in2.y, 1.0) * step(0.0, s - 6.0) * step(d.y, 0.0) * step(up, power * 1.2) * exp(-max(s, 0.0) / 90.0);
    o = lerp(o, float4(1.0, 0.80, 0.44, 0.8), step(0.25, mote) * step(o.a, 0.3) * power);
    float light = saturate(1.0 - length(float2((back - 14.0) / 110.0, d.y > 0.0 ? d.y / 22.0 : up / 1.15)));
    o.rgb += Halo(light * light * 0.42 * power, 0.0, bay) * (1.0 - o.a);
    return float4(saturate(o.rgb), o.a) * uFade * vertexColor.a;
}

// ---------- ХВОСТ ----------

// uAt — голова; uTurn.xy — куда летит
float4 TailPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 px = floor(uv * uSize / 2.0);
    float2 d = px * 2.0 + 1.0 - uAt;
    float bay = Bayer4(px);
    float back = -dot(d, uTurn.xy), off = d.x * -uTurn.y + d.y * uTurn.x;
    float wide = uTail.y, u = back / uTail.x, seed = uTurn.z, cool = uTail.z;
    float sway = (N(float2(back / 420.0 - uTime * 1.7, seed)) - 0.5) * wide * 1.5 * saturate(u * 1.6);
    float w = wide * (1.0 - 0.62 * saturate(u));
    float side = abs(off + sway) / max(w, 0.5);
    float nose = back < 0.0 ? length(float2(back, off)) / wide : side;
    float run = N(float2(back / 260.0 - uTime * 3.0, off / 95.0 + seed)) * 0.58 + N(float2(back / 105.0 - uTime * 4.6, off / 38.0 - seed)) * 0.42;
    float v = (1.0 - nose) * (1.15 - 0.75 * saturate(u)) * 1.15 + (run - 0.52) * (0.60 + 1.0 * saturate(u)) - 0.30 * saturate(u) * u;
    v *= step(u, 1.0) * step(nose, 1.0) * smoothstep(0.0, 0.14, 1.0 - nose);
    // падает сам: тело не закрыто, огонь огибает его и смыкается позади
    float arc = back - off * off / (wide * 0.62) + wide * 0.86;           // парабола: 0 — самый край волны, дальше внутрь
    float skin = wide * (0.30 + 1.10 * saturate((back + wide * 0.8) / (wide * 2.6)));
    float sheet = saturate(arc / (wide * 0.07)) * saturate(1.0 - arc / skin) * saturate(2.0 - abs(off) / (wide * 0.85));
    float shock = (sheet * (0.70 + 0.55 * run) + (run - 0.55) * 0.75 * step(0.01, sheet)) * saturate(1.25 - u * 1.25);
    float clear = smoothstep(0.30, 0.95, saturate(u - 0.20) * 2.2);
    v = lerp(v, max(v * clear, shock), uTail.w);
    v *= uTurn.w;
    float dry = step(px.y * 2.0, uFloor);
    float4 o = Flame(v, cool, bay);
    float2 near = float2(back > 0.0 ? back / (uTail.x * 0.8) : back / (wide * 1.7), off / (wide * 2.1));
    float light = saturate(1.0 - length(near));
    o.rgb += Halo(light * light * 0.40 * uTurn.w, cool, bay) * (1.0 - o.a);
    return float4(saturate(o.rgb), o.a) * dry * uFade * vertexColor.a;
}

// ---------- КОСТЁР ----------

// uAt — середина подножия на круге
float4 HearthPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 px = floor(uv * uSize / 2.0);
    float2 d = px * 2.0 + 1.0 - uAt;
    float bay = Bayer4(px);
    float heat = uHearth.x, seed = uHearth.w;
    float dip = uHearth.y * 0.16;
    float c = abs(d.x) / uHearth.y;
    float foot = dip * sqrt(saturate(1.0 - c * c));                      // лежит на круге передней дугой
    float up = (foot - d.y) / uHearth.z;
    float sway = (N(float2(up * 0.5 - uTime * 0.8, seed)) - 0.5) * 40.0 * saturate(up);
    float x = d.x + sway;
    float tongue = N(float2(x / 150.0 + seed, uTime * 0.42)) * 0.55 + N(float2(x / 58.0 - seed, uTime * 0.80 + 0.4)) * 0.45;
    float run = N(float2(x / 130.0 + seed, up * 0.55 + uTime * 1.15)) * 0.58 + N(float2(x / 52.0 - seed, up * 1.25 + uTime * 1.9)) * 0.42;
    float tall = pow(saturate(1.0 - c * c), 0.65) * (0.36 + 0.95 * tongue) * heat;
    float v = saturate((tall - up) * 1.7) * 1.05 + (run - 0.52) * (0.55 + 0.7 * up);
    v *= smoothstep(0.0, 0.12, tall - up) * step(0.0, up);
    float2 e = float2(d.x / (uHearth.y + 22.0), d.y / (dip + 7.0));
    float pool = saturate(1.0 - length(e)) * heat;
    v = max(v, pool * 0.75 * step(up, 0.02));
    float4 o = Flame(v, 0.0, bay);
    float light = saturate(1.0 - length(float2(d.x / (uHearth.y * 2.0), d.y > 0.0 ? d.y / 40.0 : d.y / (uHearth.z * 1.25))));
    o.rgb += Halo(light * light * 0.55 * heat, 0.0, bay) * (1.0 - o.a);
    return float4(saturate(o.rgb), o.a) * uFade * vertexColor.a;
}

// ---------- МЕТКА ----------

// uAt — середина метки на круге
float4 MarkPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 px = floor(uv * uSize / 2.0);
    float2 d = px * 2.0 + 1.0 - uAt;
    float bay = Bayer4(px);
    float wide = uMark.x, near = uMark.y, power = uMark.z;
    float2 e = float2(d.x, d.y / 0.24) / wide;
    float r = length(e) + 0.0001;
    float ang = atan2(e.y, e.x) / Tau;
    float thick = 2.6 / wide * lerp(1.0, 1.0 / 0.24, abs(e.y) / r);             // линия в арт-пиксель под любым углом
    float hot = lerp(near * near, 0.72, uCool);

    float spin = ang + uTime * 0.10;
    float rim = step(abs(r - 0.965), thick * 0.62);
    float teeth = step(0.80, r) * step(r, 0.92) * step(abs(frac(spin * 24.0) - 0.5), 0.15);
    float shut = lerp(1.0, 0.10, near);                                       // кольцо сходится к середине
    float close = step(abs(r - shut * 0.94), thick * 0.95);
    float sweep = saturate(1.0 - (r - shut * 0.94) / 0.34) * step(shut * 0.94, r) * step(r, 0.95);
    float fill = step(r, 0.95) * (0.20 + 0.34 * hot) + sweep * (0.16 + 0.44 * near);
    float glow = N(e * 0.33 + float2(uTime * 0.05, -uTime * 0.03));
    fill = floor(saturate(fill * (0.62 + 0.8 * glow)) * 7.0 + bay * 0.9) / 7.0;
    float3 ember = lerp(float3(0.96, 0.36, 0.24), float3(0.20, 0.42, 0.96), uCool), amber = lerp(float3(1.0, 0.72, 0.36), float3(0.42, 0.80, 1.0), uCool),
        pale = lerp(float3(1.0, 0.97, 0.86), float3(0.90, 1.0, 1.0), uCool);
    float3 col = lerp(ember, amber, near) * fill;
    float solid = fill * 0.45;
    float line2 = max(rim, teeth * 0.75);
    col = lerp(col, lerp(amber, pale, hot * 0.7), line2 * (0.62 + 0.38 * near));
    col = lerp(col, pale, close);
    solid = max(solid, max(line2 * 0.8, close * 0.9));

    // свет над ней: столбом, края ярче, к удару сжимается
    float up = -d.y / uMark.w;
    float lean = wide * lerp(0.97, 0.80, hot);
    float c = abs(d.x) / lean;
    float foot = 0.24 * wide * sqrt(saturate(1.0 - c * c)) / uMark.w;
    float rise = up + foot;
    float beam = step(c, 1.0) * step(0.0, rise) * saturate(1.0 - rise);
    float ray = N(float2(d.x / 120.0 + uMark.x * 0.013, uTime * 0.22)) * 0.6 + N(float2(d.x / 42.0, 0.4 - uTime * 0.31)) * 0.4;
    float shaft = beam * beam * (0.10 + 0.62 * hot) * (0.35 + 1.15 * ray) * (0.55 + 0.75 * c * c);
    shaft = floor(shaft * 8.0 + bay * 0.85) / 8.0;
    col += lerp(ember, amber, hot) * shaft * (1.0 - solid);
    // искры тянет вверх
    float lane = floor(px.x / 4.0), h = Hash(float2(lane, floor(wide)));
    float way = frac(h * 9.0 + uTime * (0.5 + 0.7 * h) + 0.2 * near * near);     // разгон отдельно: uTime * near скакал бы каждый кадр
    float at = rise - way * 0.92;
    float mote = step(h, 0.22 + 0.4 * near) * step(abs(px.x - lane * 4.0 - floor(h * 23.0) % 4.0), 0.5) * step(at, 0.0) * saturate(1.0 + at * uMark.w / (8.0 + 26.0 * near)) * step(c, 0.95) * (1.0 - way);
    col += lerp(amber, pale, mote) * mote * (0.45 + 0.55 * near);
    return float4(saturate(col), saturate(solid)) * power * uFade * vertexColor.a;
}

// ---------- РАСКРУТКА ----------

// uAt — середина вращения
float4 SwirlPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 px = floor(uv * uSize / 2.0);
    float2 d = px * 2.0 + 1.0 - uAt;
    float bay = Bayer4(px);
    float2 e = float2(d.x, d.y / uSwirl.w) / uSwirl.x;
    float r = length(e);
    float behind = uSwirl.y - atan2(e.y, e.x);
    behind = (behind - Tau * floor(behind / Tau)) / uSwirl.z;             // 0 — голова, 1 — конец дуги
    float run = N(float2(behind * uSwirl.z * 0.42 + uTurn.z, r * 0.95 + uTime * 0.2)) * 0.6 + N(float2(behind * uSwirl.z * 0.95 - uTurn.z, r * 2.3)) * 0.4;
    float wide = 0.30 * (1.0 - 0.55 * saturate(behind));
    float band = saturate(1.0 - abs(r - 1.0 + 0.10 * behind) / wide);
    float v = band * (1.0 - behind) * 1.15 + (run - 0.52) * 1.15 * step(0.01, band);
    v *= step(behind, 1.0) * uTurn.w * saturate(band * 4.0) * smoothstep(0.0, 0.07, behind);
    float4 o = Flame(v, 0.0, bay);
    return float4(saturate(o.rgb), o.a) * uFade * vertexColor.a;
}

// ---------- ТРЕЩИНЫ ----------

float2 Knot(float2 c, float seed) { return float2(Hash(c + seed), Hash(c + seed + 17.3)); }

// uAt — место удара; рисуется только по стеклу
float4 ScarPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 px = floor(uv * uSize / 2.0);
    float2 at = px * 2.0 + 1.0;
    float bay = Bayer4(px);
    float a = uScar.x, seed = floor(uScar.z * 200.0);
    float2 flat2 = (at - uDisc.xy) / uDisc.zw;
    float2 d = (at - uAt) * float2(1.0, uDisc.z / uDisc.w);               // как если смотреть сверху
    float r = length(d);
    float2 p = d / max(r, 1.0) * log2(1.0 + r / 14.0) * 0.74;            // к краям осколки крупнее
    float2 c = floor(p), f = frac(p);
    float2 best = float2(9.0, 9.0);
    float2 toBest = float2(0.0, 0.0);
    for (int y = -1; y <= 1; y++)
        for (int x = -1; x <= 1; x++)
        {
            float2 g = float2(x, y);
            float2 o2 = g + 0.12 + 0.76 * Knot(c + g, seed) - f;
            float far = dot(o2, o2);
            if (far < best.x) { best = float2(far, best.x); toBest = o2; }
            else if (far < best.y) best.y = far;
        }
    float gap = sqrt(best.y) - sqrt(best.x);                               // 0 — на трещине
    float reach = uScar.y * (0.55 + 0.45 * saturate(a * 16.0)) * (0.72 + 0.56 * N(d / max(r, 1.0) * 0.4 + uScar.z));
    float left = saturate(1.0 - r / reach);
    float heal = saturate(1.0 - a);
    float thin = (0.085 + 0.15 * left * heal) * saturate(heal * 2.4) * lerp(1.0, 1.9, abs(toBest.y) / (length(toBest) + 0.01));     // лежачая трещина иначе тоньше пикселя
    float crack = step(gap, thin) * step(0.02, left) * step(dot(flat2, flat2), 0.90);
    float heat = saturate(left * 0.75 + 0.55) * heal * heal * 1.15 + (N(at / 90.0 + uScar.z) - 0.5) * 0.3;
    float shard = saturate(1.0 - gap * 1.6) * left * heal * heal * step(dot(flat2, flat2), 0.92);     // отсвет на осколках
    shard = floor(shard * 6.0 + bay * 0.9) / 6.0;
    float3 col = float3(0.95, 0.40, 0.22) * shard * 0.55;
    float4 o = float4(col, shard * 0.18);
    if (crack > 0.5)
        o = float4(Fire(saturate(max(heat, 0.10)), 0.0), 1.0) * saturate(heal * 4.0);
    return o * uFade * vertexColor.a;
}

// ---------- ПОЛОСА ----------

// uAt.y — середина полосы по высоте
float4 LanePS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 px = floor(uv * uSize / 2.0);
    float2 ap = px * 2.0 + 1.0;
    float bay = Bayer4(px);
    float u = ap.x / uSize.x;
    u = uLane.x > 0.0 ? u : 1.0 - u;                                      // 1 — куда тянет
    float go = u * uSize.x;
    float y = ap.y - uAt.y;
    float half2 = 24.0;
    float lie = saturate(1.0 - abs(y) / half2);                            // полоса на стекле
    float ends = smoothstep(0.0, 0.16, u) * smoothstep(1.0, 0.90, u);
    float run = N(float2(go / 420.0 - uTime * 2.6, y / 60.0 + uLane.z)) * 0.55 + N(float2(go / 150.0 - uTime * 4.2, y / 26.0 - uLane.z)) * 0.45;
    float flow = saturate((run - 0.40) * 3.4) * lie * ends * (0.35 + 0.65 * u);
    // сгустки света бегут туда же: острый перёд, длинный хвост
    float beat = frac((go - abs(y) * 1.1 + 34.0 * N(float2(y / 40.0 + uLane.z, 0.3))) / 150.0 - uTime * 2.0);
    float crest2 = beat * beat * beat * lie * ends * smoothstep(0.0, 0.05, 1.0 - beat);
    float v = max(flow * 0.62, crest2 * (0.80 + 0.5 * u) + (run - 0.5) * 0.4 * step(0.05, crest2)) * uLane.y;
    float up = saturate(1.0 + y / 86.0) * step(y, 0.0);
    float mist = up * up * ends * (0.20 + 0.5 * run) * 0.42 * uLane.y;
    float4 o = Flame(v, 0.0, bay);
    o.rgb += Halo(mist, 0.0, bay) * (1.0 - o.a);
    return float4(saturate(o.rgb), o.a) * uFade * vertexColor.a;
}

// ---------- ЛУЧИ ВРАТ ----------

// Веер на весь экран; uAt — врата в кваде, uDisc — круг: в него лучи упираются
float4 RayPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 px = floor(uv * uSize / 2.0);
    float2 ap = px * 2.0 + 1.0;
    float2 g = ap - uAt;
    float bay = Bayer4(px);
    float r = length(g) + 0.01;
    float f = (atan2(g.y, g.x) - uRays.x) / uRays.y;
    float i = clamp(floor(f + 0.5), 0.0, 7.0);
    float off = (f - i) * uRays.y;
    float perp = r * sin(off), along = r * cos(off);
    float side = abs(perp);
    float warn = uRays.z, burn = uRays.w;
    float ahead = step(0.0, along) * step(abs(off), 0.5) * step(-20.0, g.y);

    // до чего луч достаёт: стекло круга, а мимо него — край ночи
    float2 e = (ap - uDisc.xy) / uDisc.zw;
    float inside = step(dot(e, e), 1.0);
    float2 from = (uAt - uDisc.xy) / uDisc.zw, path = e - from;
    float2 near = from + path * saturate(-dot(from, path) / dot(path, path));
    float below = step(dot(near, near), 1.0) * (1.0 - inside);
    float reach = saturate((1350.0 - along) / 420.0) * (1.0 - below);

    float stream = N(float2(along / 620.0 - uTime * 1.9, i * 0.23 + perp / 150.0)) * 0.55 + N(float2(along / 210.0 - uTime * 3.6, i * 0.41 + perp / 52.0)) * 0.45;
    float4 o = float4(0.0, 0.0, 0.0, 0.0);
    float light = 0.0;
    if (burn <= 0.0)
    {
        // свет ищет дорогу: тонкая жила, вокруг неё конус, по нему стекает пыль
        float wide = 5.0 + 11.0 * warn;
        float cone = saturate(1.0 - side / wide);
        float v = cone * (0.16 + 0.42 * warn * warn) * (0.45 + 1.0 * stream);
        float pulse = saturate(1.0 - abs(frac(along / 300.0 - uTime * 2.4 + i * 0.31) - 0.5) * 6.0);
        v += step(side, 1.2) * (0.30 + 0.40 * warn + 0.45 * pulse);
        v = floor(v * 8.0 + bay * 0.9) / 8.0;
        o.rgb = lerp(float3(0.95, 0.42, 0.24), float3(1.0, 0.86, 0.56), saturate(v * 1.3)) * v * (0.35 + 0.65 * warn) * ahead * reach;
        light = saturate(1.0 - r / (70.0 + 150.0 * warn)) * warn;
    }
    else
    {
        float grow = 0.20 + 0.80 * smoothstep(0.0, 260.0, along);
        // по лучу бегут сгустки: перед ними он тоньше и янтарный, в них — шире и белый
        float beat = frac(along / 380.0 - uTime * 2.3 + i * 0.37);
        float clot = smoothstep(0.0, 0.72, beat) * smoothstep(1.0, 0.86, beat);
        float wide = 21.0 * grow * burn;
        float edge = side / max(wide * (0.74 + 0.44 * stream + 0.20 * clot), 0.01);
        float twist = perp - sin(along / 34.0 - uTime * 26.0 + i * 2.1) * wide * 0.30;      // жила вьётся внутри
        float core = saturate(1.0 - abs(twist) / max(wide * 0.30, 0.01));
        float v = saturate(1.0 - edge) * 0.86 + core * (0.26 + 0.24 * clot) + clot * 0.16 + (stream - 0.5) * 0.74;
        v = max(v, 0.30 * step(edge, 0.8));
        v *= step(edge, 1.0) * ahead;
        o = Flame(v, 0.0, bay);
        o *= reach;
        // мягкий ореол и пыль, что плывёт в свету
        float veil = saturate(1.0 - side / (wide * 3.1)) * ahead * reach;
        float dust2 = smoothstep(0.62, 0.78, N(ap / 210.0 + float2(uTime * 0.02, uTime * 0.05))) * smoothstep(0.5, 0.7, N(ap / 58.0 - uTime * 0.04));
        light = veil * veil * (0.30 + 0.35 * dust2 + 0.20 * stream) * burn;
        // где луч уходит в стекло — лужа жара
        float hit = inside * saturate(1.0 - side / (wide * 1.9)) * ahead * burn;
        float rip = saturate(hit * (0.55 + 0.9 * N(float2(ap.x / 60.0, ap.y / 14.0 - uTime * 0.9))));
        o.rgb += float3(1.0, 0.52, 0.24) * floor(rip * 5.0 + bay * 0.9) / 5.0 * 0.55 * (1.0 - o.a);
        light = max(light, saturate(1.0 - r / 260.0) * burn);
    }
    // сами врата вспыхивают
    float power = max(burn, warn * warn * 0.6);
    float star = saturate(1.0 - r / (34.0 + 70.0 * power)) * power;
    float turn2 = atan2(g.y, g.x);
    float fan = N(float2(cos(turn2), sin(turn2)) * 0.9 + uTime * 0.03);
    light = max(light, saturate(1.0 - r / (120.0 + 200.0 * fan)) * saturate(fan * 2.4 - 0.85) * power * 0.5);
    float4 s4 = Flame(star * 1.5, 0.0, bay);
    o = lerp(o, s4, step(o.a, s4.a) * step(0.01, s4.a));
    o.rgb += Halo(light * 0.9, 0.0, bay) * (1.0 - o.a);
    return float4(saturate(o.rgb), o.a) * uFade * vertexColor.a;
}

technique AscentBlaze
{
    pass BurstPass { PixelShader = compile ps_3_0 BurstPS(); }
    pass WavePass { PixelShader = compile ps_3_0 WavePS(); }
    pass TailPass { PixelShader = compile ps_3_0 TailPS(); }
    pass HearthPass { PixelShader = compile ps_3_0 HearthPS(); }
    pass MarkPass { PixelShader = compile ps_3_0 MarkPS(); }
    pass SwirlPass { PixelShader = compile ps_3_0 SwirlPS(); }
    pass ScarPass { PixelShader = compile ps_3_0 ScarPS(); }
    pass LanePass { PixelShader = compile ps_3_0 LanePS(); }
    pass RayPass { PixelShader = compile ps_3_0 RayPS(); }
}
