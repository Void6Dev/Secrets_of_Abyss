// Королевское копьё: вся вода оружия одним эффектом (TideSpearFx.cs).
//   ThrustPass — водяное лезвие из острия, лента воды вокруг древка, кольцо пробоя
//                и струи скорости. Рисуется в два слоя: uC.x = 0 — всё, что за древком,
//                uC.x = 1 — ближние витки ленты и кольцо, поверх спрайта;
//   SweepPass  — серп волны за взмахом древка: пенный край, внутрь рвётся на пряди;
//   HitPass    — попадание копья: струя навылет и венец водяных клиньев;
//   ImpactPass — всплеск посоха краба-мага: луч навылет, корона капель, кольцо;
//   VortexPass — водоворот вокруг навершия посоха краба-мага (копьё им больше не пользуется);
//   SheathPass — водяной бур вокруг наконечника: замах и разогнанный полёт;
//   WakePass   — хвост брошенного копья: пенный лоб и рваные пряди;
//   DashPass   — приливный рывок: волна вдоль ломаного пути, опадает кусками;
//   ForgePass  — пересборка песком: фронт идёт по спрайту копья (SpearForge.cs).
//
// Как LavaClaw.fx: форма в мировых пикселях по сетке 2x2, цвета — ступени палитры прилива
// (та же, что у короля и его волн), без ореолов и дизеринга
// (он остался только в ImpactPass, VortexPass и ForgePass).
// Рисовать в Immediate + AlphaBlend (premultiplied): непрозрачная вода и кромка вместе
// с аддитивным свечением (rgb > 0 при a = 0) одним проходом.

sampler uImage0 : register(s0); // текстура квада не читается
sampler uNoise : register(s1);  // WaveNoise, wrap (SoAVfx.BindNoise)

float uOpacity;
float uTime;      // Main.GlobalTimeWrappedHourly
float2 uSizePx;   // размер квада в мировых px
float2 uPivot;    // опорная точка в px от левого верхнего угла квада
float2 uRot;      // cos и sin угла, на который поворачиваем в локальные оси
float uSeed;      // 0..1, своя россыпь шума у каждого удара
float4 uA;        // параметры прохода — см. распаковку в начале каждого шейдера
float4 uB;
float4 uC;

static const float PixelPx = 2.0;
static const float Pi = 3.14159265;

// Палитра прилива, от глубины к пене
static const float3 CAbyss = float3(0.02, 0.09, 0.19);
static const float3 CDeep = float3(0.035, 0.15, 0.28);
static const float3 CMid = float3(0.05, 0.33, 0.52);
static const float3 CLite = float3(0.22, 0.62, 0.78);
static const float3 CCrest = float3(0.45, 0.82, 0.90);
static const float3 CFoam = float3(0.88, 0.97, 1.0);
static const float3 CWhite = float3(1.0, 1.0, 1.0);

float3 Ramp(float t)
{
    float3 c = CAbyss;
    c = lerp(c, CDeep, step(0.14, t));
    c = lerp(c, CMid, step(0.28, t));
    c = lerp(c, CLite, step(0.46, t));
    c = lerp(c, CCrest, step(0.64, t));
    c = lerp(c, CFoam, step(0.82, t));
    c = lerp(c, CWhite, step(0.95, t));
    return c;
}

float Bayer2(float2 a)
{
    a = floor(a);
    return frac(a.x / 2.0 + a.y * a.y * 0.75);
}

float Bayer4(float2 a)
{
    return Bayer2(0.5 * a) * 0.25 + Bayer2(a);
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

float Noise(float x, float y)
{
    return tex2D(uNoise, float2(x, y)).r;
}

// Шум без мелкой ряби: среднее соседних отсчётов — пятна крупнее арт-пикселя
float Smooth(float x, float y)
{
    const float o = 0.02;
    return (Noise(x - o, y - o) + Noise(x + o, y - o) + Noise(x - o, y + o) + Noise(x + o, y + o)) * 0.25;
}

float Hash(float n)
{
    return frac(sin(n * 12.9898) * 43758.5453);
}

float2 ToLocal(float2 p)
{
    return float2(p.x * uRot.x - p.y * uRot.y, p.x * uRot.y + p.y * uRot.x);
}

float SafePow(float x, float y)
{
    return pow(max(x, 0.0001), y);
}

// Ромб: > 0 внутри, 1 в центре
float Diamond(float x, float y, float len, float halfWidth)
{
    return 1.0 - (abs(x) / max(len, 0.01) + abs(y) / max(halfWidth, 0.01));
}

// Перспективное кольцо (эллипс, сплюснутый вдоль оси удара). Возвращает расстояние до
// линии в px; знак x — перед/зад кольца
float RingDistance(float2 q, float cx, float rx, float ry)
{
    float2 p = float2((q.x - cx) / rx, q.y / ry);
    float e = length(p);
    float2 g = float2((q.x - cx) / (rx * rx), q.y / (ry * ry)) / max(e, 0.001);
    return abs(e - 1.0) / max(length(g), 0.0001);
}

// Виток спирали вокруг древка: 1 на линии, 0 вне её. phase — фаза витка, amp — радиус
float Strand(float y, float phase, float amp, float k)
{
    float y0 = amp * sin(phase);
    float slope = amp * k * abs(cos(phase));
    return step(abs(y - y0), PixelPx * (0.7 + 0.5 * slope));
}

// Лента воды, обвивающая древко: цилиндр радиуса r вокруг оси x. phase — где лента (обороты),
// count — сколько лент, share — какую долю витка занимает одна. Возвращает: x — 1 на ленте,
// y — тон 0..1 (пенная кромка впереди витка, к хвосту темнее). side: 1 — ближняя к зрителю
// половина витка, -1 — дальняя, она за древком и темнее
float2 Ribbon(float y, float r, float phase, float count, float share, float side)
{
    float v = clamp(y / max(r, 0.01), -1.0, 1.0);
    float theta = asin(v) / (2.0 * Pi);
    theta = lerp(0.5 - theta, theta, step(0.0, side));
    float f = frac((phase - theta) * count);
    float on = step(f, share) * step(abs(y), r);
    float lead = 1.0 - f / max(share, 0.01);
    float tone = 0.34 + 0.42 * lead - 0.16 * v;
    tone = lerp(tone, 0.9, step(0.74, lead));
    tone -= 0.3 * step(side, 0.0);
    return float2(on, tone);
}

float4 ThrustPS(float2 uv : TEXCOORD0) : COLOR0
{
    float len = uA.x;       // полная длина водяного лезвия, px
    float hw = uA.y;        // его полуширина у основания
    float grow = uA.z;      // 0..1 — насколько лезвие выросло
    float fade = uA.w;      // 0 — бьёт, 1 — рассыпалось
    float heavy = uB.x;
    float shaft = uB.y;     // длина древка позади острия: по ней вьётся спираль
    float ring = uB.z;      // жизнь кольца пробоя 0..1; меньше нуля — кольца нет
    float rush = uB.w;      // 0..1 — сила штрихов скорости
    float front = uC.x;     // 0 — задний слой, 1 — передний

    float2 cell = floor(uv * uSizePx / PixelPx);
    float2 q = ToLocal((cell + 0.5) * PixelPx - uPivot);
    float time = frac(uTime * 0.5);
    float life = 1.0 - fade;
    float back = 1.0 - front;

    float3 color = float3(0.0, 0.0, 0.0);
    float alpha = 0.0;

    // ---- Струи скорости: цельные клинья вдоль оси, с острым хвостом назад
    float row = floor(q.y / (PixelPx * 2.0));
    float rowN = Hash(row * 0.731 + uSeed * 17.0);
    float band = abs(q.y) / (hw * 2.6 + 8.0);
    float seg = frac((q.x + rowN * 173.0 + fade * 60.0) / (70.0 + 50.0 * rowN));
    float inRow = abs(frac(q.y / (PixelPx * 2.0)) - 0.5) * 2.0;
    float streakLen = 0.5 * rush * life * (1.0 - band);
    float streakOn = step(0.66 - 0.14 * heavy, rowN) * step(seg, streakLen) * step(inRow, 0.4 + seg / max(streakLen, 0.01))
        * step(-shaft * (0.5 + 0.7 * rush), q.x) * step(q.x, len * grow * 0.75) * step(0.45, band) * step(band, 1.0) * back;
    color = lerp(color, lerp(CMid, CCrest, step(0.55, seg / max(streakLen, 0.01))), streakOn);
    alpha = max(alpha, streakOn);

    // ---- Лента воды вокруг древка: дальняя половина под спрайтом, ближняя поверх
    float behind = saturate(-q.x / max(shaft, 1.0));
    float amp = hw * (1.15 + 0.5 * behind) * (1.0 - 0.35 * fade);
    float share = 0.42 * SafePow(grow, 1.4) * saturate(1.0 - 8.0 * fade) * saturate(1.15 - behind * (1.5 - 0.5 * heavy));
    float2 rib = Ribbon(q.y, amp, q.x / (46.0 + 14.0 * heavy) - fade * 0.8 + uSeed, 1.0, share, lerp(-1.0, 1.0, front));
    float ribOn = rib.x * step(-shaft, q.x) * step(q.x, 2.0) * step(0.06, share);
    color = lerp(color, Ramp(rib.y), ribOn);
    alpha = max(alpha, ribOn);

    // ---- Водяное лезвие из острия
    float lenNow = len * grow;
    float s = saturate(q.x / max(lenNow, 1.0));
    float edgeN = Noise(q.x / 110.0 + uSeed - time * 2.0, 0.3 + uSeed);
    float w = hw * SafePow(1.0 - s, 1.15) * (0.55 + 0.45 * smoothstep(0.0, 0.2, s)) * (0.82 + 0.36 * edgeN);
    w *= 1.0 - 0.5 * SafePow(fade, 1.2);
    w *= lerp(1.0, sqrt(saturate(s / 0.45)), step(0.001, fade));      // сорвалось с острия — сзади сходится каплей
    w = max(w, 0.01);
    float v = abs(q.y) / w;
    float flow = Smooth(q.x / 160.0 - time * 5.0 + uSeed, q.y / 80.0 + uSeed);
    float t = (1.0 - v * v) * (0.6 + 0.42 * (1.0 - s)) + (flow - 0.5) * 0.32;
    t += 0.24 * step(v, 0.3) * step(s, 0.85);                         // пенная жила по оси
    t *= 0.62 + 0.38 * life;
    float erode = Smooth(q.x / 120.0 + uSeed * 3.0, q.y / 60.0 + uSeed);
    float keep = step(erode, (1.0 - fade * fade * 0.75) * 1.05);
    float inLance = step(-4.0, q.x) * step(q.x, lenNow) * step(0.02, grow) * keep * back;
    float lanceOn = inLance * step(v, 1.0);

    // Тёмная кромка в арт-пиксель: лезвие читается и на светлом небе
    float rim = abs(q.y) - w;
    float rimOn = inLance * step(0.0, rim) * step(rim, PixelPx) * step(0.15, life);
    color = lerp(color, CAbyss, rimOn);
    alpha = lerp(alpha, 0.85, rimOn);

    color = lerp(color, Ramp(saturate(t + 0.04 * heavy)), lanceOn);
    alpha = lerp(alpha, 1.0, lanceOn);

    // ---- Кольцо пробоя: сплюснутый венок воды, срывается с острия вперёд. Толщина своя у
    // каждого места, тонкие рвутся первыми. Шум — по точке на круге: у угла был бы шов
    float rg = SafePow(saturate(ring), 0.6);
    float ringAlive = step(0.0, ring) * step(ring, 1.0);
    float cx = lenNow * 0.55 + rg * (16.0 + 14.0 * heavy);
    float ry = hw * (1.3 + 1.5 * rg) * (1.0 + 0.2 * heavy);
    float rx = ry * 0.32;
    float2 onRing = normalize(float2((q.x - cx) / rx, q.y / ry) + 0.0001);
    float body = Smooth(onRing.x * 0.24 + uSeed, onRing.y * 0.24 + uSeed * 2.0);
    float ringW = PixelPx * (9.0 * (body - 0.4) + 0.4) * (1.0 - ring * 0.8) * (1.0 + 0.5 * heavy);
    float ringOn = step(RingDistance(q, cx, rx, ry), ringW) * step(PixelPx * 0.45, ringW) * ringAlive;
    // Задняя половина кольца прячется за лезвием, передняя — поверх всего
    float ringFront = step(cx, q.x);
    float ringDraw = ringOn * lerp(back * (1.0 - ringFront), front, ringFront);
    color = lerp(color, Ramp(lerp(0.92, 0.55, ring) - 0.3 * (1.0 - ringFront)), ringDraw);
    alpha = max(alpha, ringDraw);

    return float4(color, alpha) * uOpacity;
}

// Серп взмаха: толстый у головы, к хвосту сходит на нет, внутренний край рвётся на пряди
float4 SweepPS(float2 uv : TEXCOORD0) : COLOR0
{
    float side = uA.x;      // ±1: куда идёт взмах
    float arc = uA.y;       // полураствор дуги, рад
    float head = uA.z;      // где сейчас древко на дуге, 0..1
    float cool = uA.w;      // 0 — удар идёт, 1 — волна опала
    float reach = uB.x;     // наружный радиус
    float width = uB.y;     // толщина в самом широком месте, px

    float2 cell = floor(uv * uSizePx / PixelPx);
    float2 q = ToLocal((cell + 0.5) * PixelPx - uPivot);
    float time = frac(uTime * 0.5);

    float r = length(q);
    float u = 0.5 - 0.5 * atan2(q.y, q.x) * side / arc;
    float behind = head - u;
    float inside = step(0.0, u) * step(0.0, behind);
    float tail = saturate(behind / max(head, 0.05));          // 0 — голова, 1 — начало дуги

    // Опадая, волна расходится наружу и худеет
    float edge = Smooth(u * 0.9 + uSeed - time * 2.0, 0.4 + uSeed);
    float rOut = reach + (edge - 0.5) * width * (0.5 + 1.1 * tail) + cool * 12.0;
    float shape = sqrt(saturate(behind / 0.1)) * SafePow(1.0 - tail, 0.75) * (1.0 - 0.6 * cool);
    float strands = Smooth(u * 0.55 + uSeed - time * 4.0, r / 110.0 + uSeed * 2.0);
    float thick = max(width * shape * (0.55 + 0.9 * strands), 0.01);
    float v = (rOut - r) / thick;                             // 0 — наружный край, 1 — внутренний

    float tear = Smooth(u * 1.6 + uSeed * 3.0, r / 90.0 + uSeed);
    float keep = step(cool * 1.0, tear + 0.08) * step(tail * 0.5, strands + 0.12);
    float on = inside * step(0.0, v) * step(v, 1.0) * step(PixelPx, thick) * keep;

    float t = 0.74 - 0.4 * v + 0.7 * (strands - 0.5) - 0.1 * tail;
    t = lerp(t, 0.92, step(rOut - r, PixelPx * (1.0 + 1.6 * (1.0 - tail))) * step(tail, 0.85)); // пенный край
    t -= 0.18 * cool;
    return float4(Ramp(saturate(t)) * on, on) * uOpacity;
}

float4 ImpactPS(float2 uv : TEXCOORD0) : COLOR0
{
    float t = uA.x;         // 0..1, жизнь всплеска
    float size = uA.y;      // длина луча навылет, px
    float heavy = uA.z;

    float2 cell = floor(uv * uSizePx / PixelPx);
    float2 q = ToLocal((cell + 0.5) * PixelPx - uPivot);
    float dither = Bayer4(cell);
    float g = 1.0 - SafePow(1.0 - t, 2.6);
    float thin = SafePow(1.0 - t, 0.9);
    float r = length(q);

    // Пробой: длинный луч навылет, короткий назад, поперечный, два косых вперёд
    float fwd = size * g * lerp(0.34, 1.0, step(0.0, q.x));
    float d = Diamond(q.x, q.y, fwd, size * 0.15 * thin + 1.0);
    d = max(d, Diamond(q.y, q.x + size * 0.06 * g, size * 0.4 * g, size * 0.08 * thin + 1.0));
    float2 a1 = float2(q.x * 0.819 + q.y * 0.574, -q.x * 0.574 + q.y * 0.819);
    float2 a2 = float2(q.x * 0.819 - q.y * 0.574, q.x * 0.574 + q.y * 0.819);
    d = max(d, Diamond(a1.x - size * 0.12 * g, a1.y, size * 0.36 * g, size * 0.05 * thin + 1.0) * step(0.0, a1.x));
    d = max(d, Diamond(a2.x - size * 0.12 * g, a2.y, size * 0.36 * g, size * 0.05 * thin + 1.0) * step(0.0, a2.x));

    // Середина выгорает к концу: всплеск раскрывается, а не тлеет пятном
    float hole = step(t * t * size * 0.5, r);
    float on = step(0.0001, d) * hole;
    float temp = saturate(d * 1.7 + 0.28) * (1.18 - 0.8 * t);

    // Корона: капли по кругу, улетают наружу и мельчают
    float sectors = 12.0 + 6.0 * heavy;
    float ang = atan2(q.y, q.x);
    float sid = floor((ang / (2.0 * Pi) + 0.5) * sectors);
    float sa = (sid + 0.5) / sectors * 2.0 * Pi - Pi;
    float jit = Hash(sid * 1.37 + uSeed * 31.0);
    float2 dropC = float2(cos(sa), sin(sa)) * size * g * (0.42 + 0.34 * jit);
    // Вперёд по удару капли летят дальше
    dropC *= 1.0 + 0.35 * saturate(cos(sa));
    float dropR = PixelPx * (1.0 + heavy + (1.0 - t) * 1.5);
    float dropOn = step(length(q - dropC), dropR) * step(0.1, t) * step(jit, 0.8) * step(dither, 1.3 - t);

    // Тонкое кольцо в первые кадры
    float ringOn = step(t, 0.3) * step(abs(r - g * size * 0.5), PixelPx);

    float3 color = Ramp(saturate(0.85 - t)) * ringOn;
    float alpha = ringOn;
    color = lerp(color, Ramp(saturate(0.8 - 0.5 * t + 0.2 * jit)), dropOn);
    alpha = max(alpha, dropOn);
    color = lerp(color, Ramp(saturate(temp)), on);
    alpha = max(alpha, on);
    return float4(color, alpha) * uOpacity;
}

// Попадание копья: струя навылет и венец водяных клиньев, у каждого своя длина; с кончиков
// срываются капли. Всё мельчает к концу, а не тает
float4 HitPS(float2 uv : TEXCOORD0) : COLOR0
{
    float t = uA.x;         // 0..1, жизнь всплеска
    float size = uA.y;      // длина струи навылет, px
    float heavy = uA.z;

    float2 cell = floor(uv * uSizePx / PixelPx);
    float2 q = ToLocal((cell + 0.5) * PixelPx - uPivot);
    float g = 1.0 - SafePow(1.0 - t, 3.0);
    float thin = 1.0 - t;
    float r = length(q);
    float ang = atan2(q.y, q.x);

    // Венец: клин на сектор, вперёд по удару длиннее
    float sectors = 9.0 + 4.0 * heavy;
    float turn = frac(ang / (2.0 * Pi) + uSeed) * sectors;
    float id = floor(turn);
    float jit = Hash(id * 1.37 + uSeed * 31.0);
    float mid = ((id + 0.5) / sectors - uSeed) * 2.0 * Pi;
    float ahead = cos(mid);
    float spikeLen = size * g * (0.3 + 0.4 * jit) * (1.0 + 0.45 * ahead);
    float across = abs(frac(turn) - 0.5) * 2.0 * Pi / sectors * r;       // px от оси клина
    float along = r / max(spikeLen, 1.0);
    float hole = size * 0.62 * t * t;
    float spikeW = size * (0.1 + 0.05 * jit) * thin * saturate(1.0 - along) + 0.5;
    float spikeOn = step(along, 1.0) * step(across, spikeW) * step(hole, r) * step(PixelPx * 0.5, size * 0.1 * thin);
    float tone = 0.5 + 0.42 * along - 0.35 * t;
    tone += 0.16 * step(across, spikeW * 0.35);

    // Капля перед клином
    float2 dropAt = float2(ahead, sin(mid)) * spikeLen * (1.12 + 0.5 * t);
    float2 dd = abs(q - dropAt);
    float dropR = PixelPx * (0.6 + 1.5 * jit + 0.6 * heavy) * saturate(1.25 - t * 1.15);
    float dropOn = step(max(dd.x, dd.y), dropR) * step(0.12, t) * step(PixelPx * 0.5, dropR) * step(0.3, jit);

    // Струя навылет и короткий выброс назад
    float len = size * g * lerp(0.3, 1.05, step(0.0, q.x));
    float jet = Diamond(q.x, q.y, len, size * 0.15 * thin * thin + 1.0);
    float jetOn = step(0.0001, jet) * step(hole * 0.8, r);

    float3 color = Ramp(saturate(0.78 - 0.4 * t)) * dropOn;
    float alpha = dropOn;
    color = lerp(color, Ramp(saturate(tone)), spikeOn);
    alpha = max(alpha, spikeOn);
    color = lerp(color, Ramp(saturate(jet * 1.5 + 0.62 - 0.5 * t)), jetOn);
    alpha = max(alpha, jetOn);
    return float4(color, alpha) * uOpacity;
}

// Водоворот замаха вокруг острия. Смотрим на него сбоку, поэтому круг сплюснут вдоль
// оси копья. Рукава спирали стягиваются к острию и светлеют с силой замаха, на полной —
// замыкается пенное кольцо
float4 VortexPS(float2 uv : TEXCOORD0) : COLOR0
{
    float power = uA.x;     // 0..1
    float radius = uA.y;    // внешний радиус, px
    float spin = uA.z;      // фаза вращения, обороты
    float full = uA.w;      // 1 — замах набит

    float2 cell = floor(uv * uSizePx / PixelPx);
    float2 q = ToLocal((cell + 0.5) * PixelPx - uPivot);
    float dither = Bayer4(cell);

    float squash = 0.42;
    float2 p = float2(q.x / squash, q.y);
    float r = length(p) / radius;
    float ang = atan2(p.y, p.x);
    float arms = 3.0;

    // Рукава: закручиваются к центру; толщина в px считается по настоящей длине дуги
    float a = ang * arms / (2.0 * Pi) + r * 1.6 - spin * arms;
    float f = frac(a);
    float dPx = min(f, 1.0 - f) * 2.0 * Pi * length(p) / arms * lerp(squash, 1.0, abs(sin(ang)));
    float rIn = lerp(0.35, 0.18, power);
    float rOut = lerp(1.0, 0.75, power);
    float body = step(rIn, r) * step(r, rOut);
    float broken = Noise(a * 0.37 + uSeed, r * 0.8 + spin * 0.3);
    float armOn = body * step(dPx, PixelPx * (0.6 + 0.7 * power)) * step(0.32 - 0.25 * power, broken)
        * step(dither * 0.8 + 0.1, power * 1.6 + 0.2);
    // Ближе к острию рукав светлее
    float armT = lerp(0.95, 0.45, saturate((r - rIn) / max(rOut - rIn, 0.01))) * (0.6 + 0.5 * power);

    // Задняя половина водоворота (за древком) темнее
    armT -= 0.18 * (1.0 - step(0.0, p.y));

    // Пенное кольцо полного замаха: бегущие штрихи
    float ringR = 0.55;
    float ringD = abs(r - ringR) * radius;
    float dash = frac(ang / (2.0 * Pi) * 9.0 - spin * 2.0);
    float ringOn = full * step(ringD, PixelPx * 1.2) * step(dash, 0.6);

    float3 color = float3(0.0, 0.0, 0.0);
    float alpha = 0.0;

    // Тусклое свечение толщи под рукавами
    float glow = saturate(1.0 - r) * power * 0.6;
    float glowQ = floor(glow * 3.0 + dither * 0.999) / 3.0;
    color += CLite * glowQ * 0.35 * step(0.001, glowQ);

    color = lerp(color, Ramp(saturate(armT)), armOn);
    alpha = max(alpha, armOn);
    color = lerp(color, Ramp(0.9 + 0.08 * step(dash, 0.25)), ringOn);
    alpha = max(alpha, ringOn);
    return float4(color, alpha) * uOpacity;
}

// Водяной бур вокруг наконечника: на замахе растёт с силой, на разогнанном копье летит вместе
// с ним. Ленты накручены на веретено — от древка расширяется, впереди острия сходится. Рисуется
// дважды: дальняя половина витков до спрайта, ближняя поверх
float4 SheathPS(float2 uv : TEXCOORD0) : COLOR0
{
    float power = uA.x;     // 0..1
    float len = uA.y;       // сколько древка позади острия обвито, px
    float radius = uA.z;    // радиус веретена в самом широком месте, px
    float spin = uA.w;      // обороты
    float nose = uB.x;      // насколько бур выступает за острие, px
    float front = uB.y;     // 1 — ближняя половина витков, 0 — дальняя
    float full = uB.z;      // 1 — замах набит

    float2 cell = floor(uv * uSizePx / PixelPx);
    float2 q = ToLocal((cell + 0.5) * PixelPx - uPivot);

    float s = (q.x + len) / max(len + nose, 1.0);   // 0 — хвост бура, 1 — его жало
    float inside = step(0.0, s) * step(s, 1.0);
    s = saturate(s);
    float spindle = SafePow(saturate(s / 0.62), 0.7) * SafePow(saturate((1.0 - s) / 0.38), 0.75);
    float ripple = Noise(q.x / 70.0 - spin + uSeed, 0.31 + uSeed);
    float r = max(radius * spindle * (0.84 + 0.32 * ripple), PixelPx);

    // К хвосту лента тоньше и рвётся: вода стекается к острию, а не висит трубой
    float share = lerp(0.2, 0.34, power) * smoothstep(0.0, 0.45, s) + 0.06 * full * s;
    float torn = Noise(q.x / 34.0 + uSeed * 3.0 - spin, q.y / 60.0 + uSeed);
    share *= lerp(step(0.42, torn), 1.0, smoothstep(0.1, 0.4, s));
    float2 rib = Ribbon(q.y, r, q.x / lerp(34.0, 44.0, power) - spin, 1.0, share, lerp(-1.0, 1.0, front));

    // Жало: впереди острия витки смыкаются в цельную каплю
    float tipOn = step(3.0, q.x) * step(abs(q.y), r * 0.8) * step(0.55, power) * front * inside;
    float tipTone = 0.62 + 0.36 * step(abs(q.y), r * 0.35) - 0.3 * step(r * 0.55, q.y);

    float on = rib.x * inside * step(0.03, share);
    float tone = rib.y + 0.1 * power + 0.08 * full;
    tone = lerp(tone, tipTone, tipOn);
    on = max(on, tipOn);
    return float4(Ramp(saturate(tone)) * on, on) * uOpacity;
}

// Хвост брошенного копья. Опора — острие, ось — полёт: вода обтекает наконечник пенной
// дугой, тянется назад и рвётся на пряди. Пряди длинные: шум растянут вдоль полёта
float4 WakePS(float2 uv : TEXCOORD0) : COLOR0
{
    float len = uA.x;       // длина хвоста, px
    float hw = uA.y;        // полуширина в самом широком месте, px
    float power = uA.z;     // 0..1

    float2 cell = floor(uv * uSizePx / PixelPx);
    float2 q = ToLocal((cell + 0.5) * PixelPx - uPivot);
    float time = frac(uTime * 0.5);

    float back = 6.0 - q.x;
    float along = saturate(back / max(len, 1.0));
    float inside = step(0.0, back) * step(back, len);

    // Хвост виляет, у наконечника — нет
    float sway = (Smooth(back / 420.0 - time * 5.0 + uSeed, 0.83) - 0.5) * hw * 2.4 * along;
    float y = q.y - sway;
    float upper = step(y, 0.0);

    // Каплевидный контур: круглый лоб, широкое место у наконечника, длинный сужающийся хвост
    float brow = sqrt(saturate(back / 40.0));
    float edge = Smooth(back / 330.0 - time * 7.0 + uSeed, 0.21 + 0.4 * upper + uSeed);
    float w = hw * brow * (1.0 - 0.6 * along) * (0.55 + 0.9 * edge);
    float v = abs(y) / max(w, 0.01);

    // Хвост расходится на пряди: зазоры между ними шире к концу
    float lane = Smooth(y / 150.0 + uSeed * 2.0, back / 900.0 - time * 3.0);
    float strands = Smooth(back / 380.0 - time * 9.0 + lane + uSeed, y / 110.0 + uSeed * 2.0);
    float keep = step(along * along * 0.9, strands + 0.16 - 0.12 * v);
    float on = inside * step(v, 1.0) * keep * step(PixelPx, w);

    float t = 0.56 - 0.34 * along + 0.7 * (strands - 0.5);
    t += 0.14 * upper * (1.0 - v);
    t = lerp(t, 0.72, step(0.56, strands) * step(along, 0.7) * step(v, 0.7));  // светлые струи
    t = lerp(t, 0.9, step(0.8 + 0.4 * along, v) * step(along, 0.45));          // пенная кромка у лба
    t *= 0.85 + 0.15 * power;

    return float4(Ramp(saturate(t)) * on, on) * uOpacity;
}

// Приливный рывок: волна вдоль всего пути героя, пенный гребень по верхней стороне. Путь —
// ломаная из пяти точек (короткий путь повторяет последнюю): расстояние берётся до ближайшего
// отрезка, поэтому на повороте волна скруглена сама. Опала — рвётся на куски и падает вниз
float4 uPath[3];            // p0 p1 | p2 p3 | p4 — точки в px от uPivot

// xy — расстояние вбок и путь от начала, z — 1, если точка с верхней стороны
void NearSegment(float2 p, float2 a, float2 b, inout float travelled, inout float3 best)
{
    float2 ab = b - a;
    float segLen = length(ab);
    float k = saturate(dot(p - a, ab) / max(segLen * segLen, 0.01));
    float2 off = p - a - ab * k;
    float dist = length(off);
    // У вертикального отрезка «верх» — левая сторона
    float up = step(dot(off, float2(0.35, 1.0)), 0.0);
    float closer = step(dist, best.x) * step(0.5, segLen);
    best = lerp(best, float3(dist, travelled + segLen * k, up), closer);
    travelled += segLen;
}

float4 DashPS(float2 uv : TEXCOORD0) : COLOR0
{
    float cool = uA.x;      // 0 — волна идёт, 1 — опала
    float width = uA.y;     // полуширина у головы

    float2 cell = floor(uv * uSizePx / PixelPx);
    float2 p = (cell + 0.5) * PixelPx - uPivot;
    float time = frac(uTime * 0.5);

    // Опадая, вода проваливается вниз — куски с разной скоростью
    float lump = Noise(p.x / 120.0 + uSeed, 0.4 + uSeed);
    p.y -= cool * cool * (26.0 + 60.0 * lump);

    float total = 0.0;
    float3 best = float3(9999.0, 0.0, 0.0);
    NearSegment(p, uPath[0].xy, uPath[0].zw, total, best);
    NearSegment(p, uPath[0].zw, uPath[1].xy, total, best);
    NearSegment(p, uPath[1].xy, uPath[1].zw, total, best);
    NearSegment(p, uPath[1].zw, uPath[2].xy, total, best);

    float dist = best.x;
    float travel = best.y;
    float upper = best.z;       // сторона пути, дальше — верх самой волны
    float along = travel / max(total, 1.0);
    float toHead = total - travel;
    // Хвост опадает раньше головы
    float gone = saturate(cool * (1.7 - 0.7 * along));

    // Волна змеится вдоль пути; у старта и у героя сходится к самой линии
    float ends = saturate(travel / 90.0) * saturate(toHead / 90.0);
    float signedDist = lerp(dist, -dist, upper)
        - (Smooth(travel / 300.0 - time * 3.0 + uSeed, 0.83) - 0.5) * width * 3.2 * ends;
    upper = step(signedDist, 0.0);

    float edge = Smooth(travel / 240.0 - time * 5.0 + uSeed, 0.17 + 0.45 * upper + uSeed);
    float w = width * lerp(0.3, 1.0, sqrt(along)) * (0.5 + 1.0 * edge) * (1.0 - 0.45 * gone);
    w *= sqrt(saturate((travel + 6.0) / 60.0)) * lerp(0.6, 1.0, saturate(toHead / 60.0));
    float v = abs(signedDist) / max(w, 0.01);

    // Пряди: у старта волна уже расходится, у героя ещё цельная
    float strands = Smooth(travel / 380.0 - time * 7.0 + uSeed, signedDist / 100.0 + uSeed * 2.0);
    float tear = Smooth(travel / 150.0 + uSeed * 3.0, signedDist / 110.0 + uSeed);
    float keep = step(gone * 0.95, tear + 0.1) * step(SafePow(1.0 - along, 1.6) * 0.62, strands + 0.12);
    float on = step(v, 1.0) * keep * step(PixelPx, w);

    float t = 0.36 + 0.14 * along + 0.7 * (strands - 0.5) - 0.12 * v * (1.0 - upper);
    t += 0.12 * upper;
    t = lerp(t, 0.72, step(0.56, strands) * step(v, 0.7));                           // светлые струи в толще
    t = lerp(t, 0.9, step(w - PixelPx * 1.6, abs(signedDist)) * upper * step(0.25, along)); // пенная кромка
    t -= 0.25 * gone;

    return float4(Ramp(saturate(t)) * on, on) * uOpacity;
}

// Пересборка копья песком (SpearForge.cs): спрайт копья, по которому идёт фронт песка.
// uImage0 — сам спрайт, uOrder (s2) — очередь его арт-пикселей: в каком порядке они уходят
// из воткнутого копья и встают в копьё в руке. Порядок общий, поэтому песчинка, оторванная
// от пикселя там, встаёт в тот же пиксель здесь
sampler uOrder : register(s2);

static const float3 SandPale = float3(232.0, 216.0, 172.0) / 255.0;
static const float3 SandHot = float3(255.0, 236.0, 170.0) / 255.0;
static const float3 SandDark = float3(96.0, 80.0, 60.0) / 255.0;

float4 ForgePS(float4 tint : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float thr = uA.x;       // фронт в единицах очереди
    float edge = uA.y;      // ширина раскалённой кромки, в тех же единицах
    float hand = uA.z;      // 0 — воткнутое копьё (уходит), 1 — копьё в руке (собирается)
    float flash = uA.w;     // 0..1 — вспышка всего силуэта
    float2 texSize = uB.xy;

    float4 tex = tex2D(uImage0, uv);
    float order = tex2D(uOrder, uv).r;
    float2 cell = floor(uv * texSize / PixelPx);
    float dither = Bayer4(cell);

    // > 0 — пиксель на месте; около нуля — только что пришёл / вот-вот уйдёт
    float d = lerp(order - thr, thr - order, hand);
    float solid = step(0.01, tex.a);
    float on = step(0.0, d) * solid;
    float hot = saturate(1.0 - d / max(edge, 0.001)) * on;

    float3 c = tex.rgb * tint.rgb;
    // Кромка ступенями: у воткнутого — светлый сухой песок, у собранного — пена прилива
    float3 hotColor = lerp(SandHot, CFoam, hand);
    float3 warmColor = lerp(SandPale, CCrest, hand);
    float h1 = step(0.55, hot + (dither - 0.5) * 0.2);
    float h2 = step(0.2, hot + (dither - 0.5) * 0.2) * (1.0 - h1);
    c = lerp(c, hotColor, h1);
    c = lerp(c, lerp(c, warmColor, 0.65), h2);
    c = lerp(c, CFoam, saturate(flash) * step(dither, flash * 1.1));
    float alpha = on * tex.a;

    // У воткнутого копья за фронтом остаётся тёмная осыпь: силуэт крошится, а не тает
    float gone = thr - order;
    float crumble = solid * (1.0 - hand) * step(0.0001, gone) * step(gone, edge * 0.7)
        * step(dither, 0.6 - gone / max(edge, 0.001) * 0.6);
    c = lerp(c, SandDark * tint.rgb, crumble);
    alpha = max(alpha, crumble * 0.9);

    return float4(c * alpha, alpha) * uOpacity;
}

// Магический круг посоха краба-мага (SigilPass). Опора — центр круга. Круг лежит в перспективе:
// эллипс, сплюснутый вдоль локальной оси x (ось посоха — круг вокруг навершия; вертикаль мира —
// круг на грунте). Линии считаются на сетке 2x2 и держат толщину в 1 арт-пиксель при любом сплющивании.
// Из чего: внешнее кольцо с бегущими засечками, пояс рун между двумя кольцами, внутреннее
// пунктирное кольцо, шестиконечная звезда внутри (по желанию).
//   uA: x — радиус px, y — сплющивание (доля по оси x), z — вращение (обороты), w — заряд 0..1
//       (руны загораются по кругу, на полном горит всё и бежит пунктир);
//   uB: x — появление 0..1 (круг прочерчивается по ходу часовой от верха), y — вспышка 0..1
//       (раскрывается шире, выгорает в пену и рвётся на штрихи), z — половина: 0 весь,
//       1 только дальняя (верх в мире), 2 только ближняя (низ), w — 1: звезда внутри;
//   uC: x — прозрачность.
float SigilLine(float d, float th)
{
    return step(d, th);
}

float4 SigilPS(float2 uv : TEXCOORD0) : COLOR0
{
    float radius = uA.x;
    float squash = max(uA.y, 0.05);
    float spin = uA.z;
    float charge = saturate(uA.w);
    float appear = saturate(uB.x);
    float flare = saturate(uB.y);
    float halfMode = uB.z;
    float star = uB.w;

    float2 cell = floor(uv * uSizePx / PixelPx);
    float2 w = (cell + 0.5) * PixelPx - uPivot;
    if (halfMode > 0.5 && halfMode < 1.5 && w.y > 0.0)
        return float4(0.0, 0.0, 0.0, 0.0);
    if (halfMode > 1.5 && w.y <= 0.0)
        return float4(0.0, 0.0, 0.0, 0.0);

    float2 q = ToLocal(w);
    float2 p = float2(q.x / squash, q.y);
    float scale = radius * lerp(0.6, 1.0, sqrt(appear)) * (1.0 + 0.4 * flare);
    float r = length(p) / max(scale, 1.0);
    float ang = atan2(p.y, p.x);
    float a01 = ang / (2.0 * Pi) + 0.5;
    // Половина толщины линии в долях радиуса: 1 арт-пиксель в мире при любом наклоне
    float th = PixelPx * 0.55 / (max(scale, 1.0) * lerp(squash, 1.0, abs(sin(ang))));

    // Прочерчивание: от верха по часовой, вместе с вращением рисунок не «ездит»
    float traced = step(frac(a01 + 0.25), appear * 1.02);
    // Распад: линии рвутся на штрихи
    float alive = step(Clump(cell / 3.0 + uSeed * 19.0), 1.0 - flare);

    // ---------- кольца ----------
    float outer = SigilLine(abs(r - 1.0), th);
    float tickPh = frac(a01 * 24.0 - spin * 2.0);
    float ticks = step(tickPh, 0.22) * step(1.0 + th, r) * step(r, 1.0 + th * 4.0);
    float band1 = SigilLine(abs(r - 0.86), th * 0.9);
    float band2 = SigilLine(abs(r - 0.62), th * 0.9);
    float dash = step(frac(a01 * 18.0 + spin * 3.0), 0.55 + 0.45 * (1.0 - step(0.999, charge)));
    float inner = SigilLine(abs(r - 0.4), th * 0.9) * dash * step(0.34, charge);

    // ---------- руны: 10 знаков 3x3 между кольцами, крутятся навстречу ----------
    float runes = 8.0;
    float ra = frac(a01 - spin * 0.5);
    float idx = floor(ra * runes);
    float u = frac(ra * runes);
    float v = (r - 0.66) / 0.17;
    float gx = floor(saturate((u - 0.18) / 0.64) * 2.999);
    float gy = floor(saturate(v) * 2.999);
    float bit = step(0.45, Hash(idx * 7.0 + gx * 3.0 + gy * 11.0 + 1.0));
    float rune = bit * step(0.18, u) * step(u, 0.82) * step(0.0, v) * step(v, 1.0);
    float runeLit = step((idx + 0.5) / runes, charge * 1.001 + 0.001 * step(0.999, charge));

    // ---------- звезда: два треугольника, крутятся против круга ----------
    float starOn = 0.0;
    if (star > 0.5)
    {
        float sd = 99.0;
        [unroll] for (int k = 0; k < 6; k++)
        {
            float kk = k < 3 ? k : k - 3;
            float a0 = kk * 2.0 * Pi / 3.0 + (k >= 3 ? Pi / 3.0 : 0.0) - spin * 2.0 * Pi * 0.6;
            float2 v0 = float2(cos(a0), sin(a0)) * 0.6;
            float a1 = a0 + 2.0 * Pi / 3.0;
            float2 v1 = float2(cos(a1), sin(a1)) * 0.7;
            float2 rp = p / max(scale, 1.0);
            float2 ab = v1 - v0;
            float tt = saturate(dot(rp - v0, ab) / dot(ab, ab));
            sd = min(sd, length(rp - v0 - ab * tt));
        }
        starOn = step(sd, th * 0.9) * step(0.67, charge + 0.001);
    }

    // ---------- цвет ----------
    float3 color = float3(0.0, 0.0, 0.0);
    float alpha = 0.0;
    float hot = saturate(flare * 1.5 + step(0.999, charge) * 0.35);

    float onRing = max(outer, ticks);
    color = lerp(color, Ramp(0.7 + 0.2 * hot), onRing);
    alpha = max(alpha, onRing);
    float onBand = max(band1, band2);
    color = lerp(color, Ramp(0.5 + 0.3 * hot), onBand * (1.0 - onRing));
    alpha = max(alpha, onBand);
    color = lerp(color, Ramp(0.66 + 0.2 * hot), inner);
    alpha = max(alpha, inner);
    color = lerp(color, Ramp(0.55 + 0.35 * hot), starOn * (1.0 - onRing));
    alpha = max(alpha, starOn);
    float runeT = runeLit > 0.5 ? (0.84 + 0.12 * hot) : 0.32;
    color = lerp(color, Ramp(runeT), rune * (1.0 - onBand));
    alpha = max(alpha, rune);

    alpha *= traced * alive;
    color *= traced * alive;

    // Мягкий отсвет у внешнего кольца и под горящими рунами — аддитивно (a = 0)
    float halo = step(abs(r - 1.0), th * 4.0) * (1.0 - onRing) * 0.16;
    float inside = step(r, 1.0) * 0.05 * (0.3 + charge);
    float3 glow = CCrest * (halo + inside) * traced * (1.0 - flare);

    return float4(color + glow * (0.5 + 0.5 * charge), alpha) * uOpacity * uC.x;
}

technique Technique1
{
    pass ForgePass
    {
        PixelShader = compile ps_3_0 ForgePS();
    }
    pass VortexPass
    {
        PixelShader = compile ps_3_0 VortexPS();
    }
    pass SheathPass
    {
        PixelShader = compile ps_3_0 SheathPS();
    }
    pass WakePass
    {
        PixelShader = compile ps_3_0 WakePS();
    }
    pass DashPass
    {
        PixelShader = compile ps_3_0 DashPS();
    }
    pass ThrustPass
    {
        PixelShader = compile ps_3_0 ThrustPS();
    }
    pass SweepPass
    {
        PixelShader = compile ps_3_0 SweepPS();
    }
    pass SigilPass
    {
        PixelShader = compile ps_3_0 SigilPS();
    }
    pass HitPass
    {
        PixelShader = compile ps_3_0 HitPS();
    }
    pass ImpactPass
    {
        PixelShader = compile ps_3_0 ImpactPS();
    }
}
