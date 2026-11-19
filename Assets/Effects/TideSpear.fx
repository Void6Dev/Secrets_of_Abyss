// Королевское копьё: вся вода оружия одним эффектом (TideSpearFx.cs).
//   ThrustPass — водяное лезвие из острия, спираль воды вокруг древка, кольцо пробоя
//                и штрихи скорости. Рисуется в два слоя: uC.x = 0 — всё, что за древком,
//                uC.x = 1 — передние витки спирали и кольцо, поверх спрайта;
//   SweepPass  — серп волны за взмахом древка: пенный гребень, брызги с кромки;
//   ImpactPass — пробой: луч навылет, короткий луч назад, корона капель, кольцо;
//   VortexPass — водоворот замаха вокруг острия, на полном заряде — пенное кольцо;
//   WakePass   — кильватер брошенного копья: пенный клин, струи, кольца разгона;
//   DashPass   — приливный рывок: водяной рукав с пенными кромками и пузырями;
//   ForgePass  — пересборка песком: фронт идёт по спрайту копья (SpearForge.cs).
//
// Как LavaClaw.fx: форма в мировых пикселях по сетке 2x2, цвета — ступени палитры прилива
// (та же, что у короля и его волн), полупрозрачность — упорядоченным дизерингом.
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

float Noise(float x, float y)
{
    return tex2D(uNoise, float2(x, y)).r;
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
    float dither = Bayer4(cell);
    float time = frac(uTime * 0.5);
    float life = 1.0 - fade;
    float back = 1.0 - front;

    float3 color = float3(0.0, 0.0, 0.0);
    float alpha = 0.0;

    // ---- Штрихи скорости: тонкие светлые струи вдоль оси, позади острия и вокруг лезвия
    float row = floor(q.y / PixelPx);
    float rowN = Hash(row * 0.731 + uSeed * 17.0);
    float band = abs(q.y) / (hw * 2.8 + 8.0);
    float seg = frac((q.x + rowN * 173.0 + fade * 52.0) / (30.0 + 34.0 * rowN));
    float span = step(-shaft * (0.5 + 0.7 * rush), q.x) * step(q.x, len * grow * 0.75);
    float streak = step(0.62 - 0.16 * heavy, rowN) * step(seg, 0.5) * span * step(band, 1.0)
        * rush * (1.0 - band) * life;
    float streakOn = step(dither * 0.6 + 0.2, streak) * back;
    color += lerp(CLite, CCrest, step(band, 0.45)) * 0.75 * streakOn;

    // ---- Спираль воды вокруг древка: два витка, передний светлый, задний тёмный
    float behind = saturate(-q.x / max(shaft, 1.0));
    float amp = hw * (0.8 + 0.85 * behind);
    float k = 2.0 * Pi / (28.0 + 10.0 * heavy);
    float phase = q.x * k + fade * 6.0 + uSeed * 6.2831;
    float wake = SafePow(grow, 1.4) * SafePow(life, 0.8) * exp(-behind * (2.6 - 0.8 * heavy))
        * step(-shaft, q.x) * step(q.x, 4.0);
    float wakeOn = step(dither * 0.85 + 0.1, wake * 1.5);
    float sA = Strand(q.y, phase, amp, k);
    float sB = Strand(q.y, phase + Pi, amp, k);
    float frontA = step(0.0, cos(phase));
    float frontB = 1.0 - frontA;
    // Сторона витка, которая сейчас ближе к зрителю, ложится поверх древка
    float strandBack = max(sA * (1.0 - frontA), sB * (1.0 - frontB)) * wakeOn * back;
    float strandFront = max(sA * frontA, sB * frontB) * wakeOn * front;
    color = lerp(color, lerp(CDeep, CMid, step(0.5, wake)), strandBack);
    alpha = max(alpha, strandBack);
    color = lerp(color, lerp(CLite, CFoam, step(0.55, wake)), strandFront);
    alpha = max(alpha, strandFront);

    // ---- Водяное лезвие из острия
    float lenNow = len * grow;
    float s = saturate(q.x / max(lenNow, 1.0));
    float edgeN = Noise(q.x / 110.0 + uSeed - time * 2.0, 0.3 + uSeed);
    float w = hw * SafePow(1.0 - s, 1.15) * (0.55 + 0.45 * smoothstep(0.0, 0.2, s)) * (0.82 + 0.36 * edgeN);
    w *= 1.0 - 0.5 * SafePow(fade, 1.2);
    w = max(w, 0.01);
    float v = abs(q.y) / w;
    float flow = Noise(q.x / 64.0 - time * 3.0 + uSeed, q.y / 36.0 + uSeed);
    float t = (1.0 - v * v) * (0.6 + 0.42 * (1.0 - s)) + (flow - 0.5) * 0.32;
    t += 0.24 * step(v, 0.3) * step(s, 0.85);                         // пенная жила по оси
    t *= 0.62 + 0.38 * life;
    float erode = Noise(q.x / 26.0 + uSeed * 3.0, q.y / 20.0 + uSeed);
    float keep = step(erode, (1.0 - SafePow(fade, 1.3)) * 1.12);
    float inLance = step(-4.0, q.x) * step(q.x, lenNow) * step(0.02, grow) * keep * back;
    float lanceOn = inLance * step(v, 1.0);

    // Тёмная кромка в арт-пиксель: лезвие читается и на светлом небе
    float rim = abs(q.y) - w;
    float rimOn = inLance * step(0.0, rim) * step(rim, PixelPx) * step(dither, 0.9 * life);
    color = lerp(color, CAbyss, rimOn);
    alpha = lerp(alpha, 0.85, rimOn);

    color = lerp(color, Ramp(saturate(t + 0.04 * heavy + (dither - 0.5) * 0.05)), lanceOn);
    alpha = lerp(alpha, 1.0, lanceOn);

    // Мягкий ореол вокруг лезвия, ступенями
    float haloFall = abs(q.y) / (w + 10.0);
    float halo = exp(-haloFall * haloFall) * step(-6.0, q.x) * step(q.x, lenNow + 6.0) * life * grow * back;
    float haloQ = floor(halo * 3.0 + dither * 0.999) / 3.0;
    color += CLite * haloQ * 0.35 * step(0.001, haloQ) * step(alpha, 0.001);

    // ---- Кольцо пробоя: сплюснутый эллипс, срывается с острия вперёд и расходится
    float rg = SafePow(saturate(ring), 0.6);
    float ringAlive = step(0.0, ring) * step(ring, 1.0);
    float cx = lenNow * 0.62 + rg * (16.0 + 18.0 * heavy);
    float ry = hw * (1.5 + 2.4 * rg) * (1.0 + 0.4 * heavy);
    float rx = ry * 0.3;
    float rd = RingDistance(q, cx, rx, ry);
    float ang = atan2(q.y / ry, (q.x - cx) / rx);
    float gap = Noise(ang * 0.31 + uSeed, 0.62 + ring * 0.35);
    float ringOn = step(rd, PixelPx * (0.6 + 1.1 * (1.0 - ring))) * step(ring * 0.75, gap + 0.12) * ringAlive;
    // Задняя половина кольца прячется за лезвием, передняя — поверх всего
    float ringFront = step(cx, q.x);
    float ringT = lerp(0.98, 0.52, ring) - 0.18 * (1.0 - ringFront);
    float ringDraw = ringOn * lerp(back * (1.0 - ringFront), front, ringFront);
    color = lerp(color, Ramp(ringT), ringDraw);
    alpha = max(alpha, ringDraw);

    // Тяжёлый выпад: второе кольцо, меньше и позади первого
    float cx2 = cx - 20.0 - 10.0 * rg;
    float ry2 = ry * 0.68;
    float rd2 = RingDistance(q, cx2, ry2 * 0.3, ry2);
    float ring2 = saturate(ring * 1.25);
    float ring2On = step(rd2, PixelPx * (0.5 + 0.9 * (1.0 - ring2))) * step(ring2, 0.999) * ringAlive * heavy
        * step(ring2 * 0.8, gap + 0.1);
    float ring2Front = step(cx2, q.x);
    float ring2Draw = ring2On * lerp(back * (1.0 - ring2Front), front, ring2Front);
    color = lerp(color, Ramp(lerp(0.88, 0.48, ring2) - 0.18 * (1.0 - ring2Front)), ring2Draw);
    alpha = max(alpha, ring2Draw);

    return float4(color, alpha) * uOpacity;
}

float4 SweepPS(float2 uv : TEXCOORD0) : COLOR0
{
    float side = uA.x;      // ±1: куда идёт взмах
    float arc = uA.y;       // полураствор дуги, рад
    float head = uA.z;      // где сейчас древко на дуге, 0..1
    float cool = uA.w;      // 0 — удар идёт, 1 — волна опала
    float reach = uB.x;     // радиус острия (с водяным лезвием)
    float width = uB.y;     // толщина гребня волны
    float heavy = uB.z;

    float2 cell = floor(uv * uSizePx / PixelPx);
    float2 q = ToLocal((cell + 0.5) * PixelPx - uPivot);
    float dither = Bayer4(cell);
    float time = frac(uTime * 0.5);
    float life = 1.0 - cool;

    float r = length(q);
    float u = 0.5 - 0.5 * atan2(q.y, q.x) * side / arc;
    float behind = head - u;
    float inside = step(0.0, u) * step(u, head);

    float3 color = float3(0.0, 0.0, 0.0);
    float alpha = 0.0;

    // Кромка волны рвётся шумом и к хвосту опадает
    float edgeN = Noise(u * 1.4 + uSeed - time, 0.4 + uSeed);
    float tail = exp(-max(behind, 0.0) * lerp(3.4, 2.6, heavy));
    float ends = smoothstep(0.0, 0.08, u) * smoothstep(-0.02, 0.04, behind);
    float rOut = reach + width * 0.3 + (edgeN - 0.5) * width * (0.4 + 1.2 * saturate(behind));
    float rIn = reach * 0.4;

    // Тело: светлая толща воды, к центру редеет до свечения
    float radial = saturate((r - rIn) / max(rOut - rIn, 1.0));
    float flow = Noise(u * 2.2 + uSeed - time * 2.0, r / 280.0 + uSeed);
    float body = SafePow(radial, 1.7) * step(r, rOut) * tail * ends * inside * SafePow(life, 1.3);
    body *= 0.6 + 0.8 * flow;
    float bodyQ = floor(min(body, 1.0) * 5.0 + dither * 0.999) / 5.0;
    color += Ramp(saturate(bodyQ * 0.7 + 0.1)) * saturate(bodyQ * 0.9) * step(0.001, bodyQ);

    // Гребень: непрозрачная вода у наружного края, пена по самой кромке и на голове
    float bandW = width * (1.0 - 0.55 * saturate(behind / 0.7)) * ends * (1.0 - 0.6 * cool);
    float bv = (rOut - r) / max(bandW, 0.01);
    float erode = Noise(u * 4.0 + uSeed * 2.0, r / 60.0);
    float keep = step(erode, (1.0 - SafePow(cool, 1.4)) * 1.1) * step(erode * 0.9, tail + 0.25);
    float crestOn = inside * step(0.0, bv) * step(bv, 1.0) * keep * step(0.5, bandW);
    float crestT = (1.0 - bv) * 0.55 + 0.3 + 0.35 * exp(-max(behind, 0.0) * 10.0) + (flow - 0.5) * 0.2;
    crestT = lerp(crestT, 0.97, step(bv, 0.22) * step(0.25, life));
    crestT *= 0.7 + 0.3 * tail;

    // Тёмная кромка снаружи гребня
    float rimD = r - rOut;
    float rimOn = inside * step(0.0, rimD) * step(rimD, PixelPx) * step(0.5, bandW) * keep * step(dither, 0.85 * life);
    color = lerp(color, CAbyss, rimOn);
    alpha = lerp(alpha, 0.85, rimOn);

    color = lerp(color, Ramp(saturate(crestT + (dither - 0.5) * 0.05)), crestOn);
    alpha = lerp(alpha, 1.0, crestOn);

    // Брызги, сорванные с гребня: редкие капли чуть снаружи кромки, к хвосту дальше
    float du = floor(u * 46.0);
    float dr = floor((r - rOut) / 5.0);
    float h = Hash(du * 3.17 + dr * 11.3 + uSeed * 29.0);
    float dropZone = step(PixelPx, rimD) * step(rimD, 6.0 + 22.0 * saturate(behind * 1.6)) * step(0.06, behind) * step(behind, 0.9);
    float dropOn = dropZone * step(h, 0.09 + 0.07 * heavy) * step(dither, life * 1.2);
    color = lerp(color, lerp(CLite, CFoam, step(0.5, Hash(du + dr))), dropOn);
    alpha = max(alpha, dropOn);

    return float4(color, alpha) * uOpacity;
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

// Кильватер брошенного копья. Опора — острие, ось — полёт: два пенных уса расходятся
// назад клином, между ними струи, за копьём остаются кольца разгона
float4 WakePS(float2 uv : TEXCOORD0) : COLOR0
{
    float len = uA.x;       // длина кильватера, px
    float spearLen = uA.y;  // длина копья: от него кильватер расходится
    float power = uA.z;     // 0..1
    float ring = uA.w;      // 0..1 — фаза кольца, которое копьё сбросило последним

    float2 cell = floor(uv * uSizePx / PixelPx);
    float2 q = ToLocal((cell + 0.5) * PixelPx - uPivot);
    float dither = Bayer4(cell);
    float time = frac(uTime * 0.5);

    float3 color = float3(0.0, 0.0, 0.0);
    float alpha = 0.0;

    float back = -q.x;                               // сколько позади острия
    float along = saturate(back / max(len, 1.0));
    float behind = step(0.0, back) * step(back, len);

    // Усы клина: от острия назад, расходятся
    float spread = (0.16 + 0.12 * power) * back + 2.0;
    float whisker = abs(abs(q.y) - spread);
    float dashes = Noise(back / 90.0 + time * 4.0 + uSeed, step(0.0, q.y) * 0.5 + uSeed);
    float fadeBack = SafePow(1.0 - along, 1.2) * power;
    float whiskerOn = behind * step(whisker, PixelPx * (0.6 + 0.6 * (1.0 - along)))
        * step(0.3, dashes) * step(dither * 0.9 + 0.05, fadeBack * 1.6);
    float whiskerT = lerp(0.97, 0.5, along);

    // Струи внутри клина
    float row = floor(q.y / PixelPx);
    float rowN = Hash(row * 0.731 + uSeed * 13.0);
    float seg = frac((back + rowN * 211.0 + time * 300.0) / (26.0 + 30.0 * rowN));
    float inWedge = step(abs(q.y), spread - PixelPx);
    float streak = behind * inWedge * step(0.55, rowN) * step(seg, 0.45) * step(dither * 0.7 + 0.15, fadeBack * 1.3);
    color += lerp(CLite, CCrest, step(0.75, rowN)) * 0.7 * streak;

    // Кольца разгона: каждое сброшено с острия и уходит назад, расширяясь
    float rr = SafePow(ring, 0.7);
    float cx = -spearLen * 0.4 - rr * len * 0.55;
    float ry = (8.0 + 18.0 * rr) * (0.7 + 0.5 * power);
    float rd = RingDistance(q, cx, ry * 0.3, ry);
    float ringOn = step(rd, PixelPx * (0.5 + 0.9 * (1.0 - ring))) * step(dither * 0.9, (1.0 - ring) * power * 1.4);
    color = lerp(color, Ramp(lerp(0.95, 0.5, ring)), ringOn);
    alpha = max(alpha, ringOn);

    color = lerp(color, Ramp(whiskerT), whiskerOn);
    alpha = max(alpha, whiskerOn);
    return float4(color, alpha) * uOpacity;
}

// Приливный рывок: водяной рукав вдоль пути, пенные кромки, пузыри внутри, пенная
// голова. Остывает от старта к концу: рукав рвётся, сужается и уходит пузырями
float4 DashPS(float2 uv : TEXCOORD0) : COLOR0
{
    float len = uA.x;       // длина пути, px
    float head = uA.y;      // докуда дошла голова, 0..1
    float cool = uA.z;      // 0 — свежий, 1 — опал
    float width = uA.w;     // полуширина рукава

    float2 cell = floor(uv * uSizePx / PixelPx);
    float2 q = ToLocal((cell + 0.5) * PixelPx - uPivot);
    float dither = Bayer4(cell);
    float time = frac(uTime * 0.5);

    float along = q.x / max(len, 1.0);
    float behind = head - along;
    float inside = step(0.0, along) * step(along, head);
    float coolHere = saturate(cool * (1.6 - 0.6 * along));
    float life = 1.0 - coolHere;

    float env = SafePow(saturate(along / 0.08), 0.6) * SafePow(saturate(behind / 0.06 + 0.1), 0.5);
    float edgeA = Noise(q.x / 260.0 + uSeed - time, 0.2 + uSeed);
    float edgeB = Noise(q.x / 260.0 + uSeed * 2.0 - time, 0.7);
    float hw = width * (0.7 + 0.6 * lerp(edgeB, edgeA, step(q.y, 0.0))) * env * (1.0 - 0.55 * coolHere);
    hw = max(hw, 0.01);
    float v = abs(q.y) / hw;

    float erode = Noise(q.x / 40.0 + uSeed * 3.0, q.y / 30.0 + uSeed);
    float keep = step(erode, (1.0 - SafePow(coolHere, 1.3)) * 1.12);
    float tube = inside * step(v, 1.0) * keep;

    float flow = Noise(q.x / 70.0 + uSeed - time * 4.0, q.y / 40.0 + uSeed);
    float t = 0.42 + 0.22 * (1.0 - v * v) + (flow - 0.5) * 0.35;
    t = lerp(t, 0.86, step(0.72, v));                    // пенные кромки
    t += 0.4 * exp(-max(behind, 0.0) * 18.0);            // пенная голова
    t *= 0.65 + 0.35 * life;

    // Пузыри: кружки на сетке 10 px, в каждой ячейке — свой случай
    float2 bc = floor(q / 10.0);
    float bh = Hash(bc.x * 7.13 + bc.y * 3.71 + uSeed * 17.0);
    float2 bp = (bc + 0.5) * 10.0 + (float2(Hash(bh * 9.1), Hash(bh * 5.3)) - 0.5) * 4.0;
    float br = 1.5 + 2.0 * Hash(bh * 2.7);
    float bd = abs(length(q - bp) - br);
    float bubble = step(bh, 0.22) * step(bd, 1.1) * inside * step(abs(bp.y), hw) * keep;

    float rim = abs(q.y) - hw;
    float rimOn = inside * keep * step(0.0, rim) * step(rim, PixelPx) * step(dither, 0.85 * life);

    float3 color = float3(0.0, 0.0, 0.0);
    float alpha = 0.0;
    color = lerp(color, CAbyss, rimOn);
    alpha = lerp(alpha, 0.85, rimOn);

    // Толща полупрозрачна: дизеринг пропускает фон, кромки и голова — сплошные
    float solid = step(dither, 0.55 + 0.45 * step(0.72, v) + 0.6 * exp(-max(behind, 0.0) * 18.0));
    float waterOn = tube * solid;
    color = lerp(color, Ramp(saturate(t + (dither - 0.5) * 0.05)), waterOn);
    alpha = lerp(alpha, 1.0, waterOn);
    color = lerp(color, CFoam, bubble);
    alpha = max(alpha, bubble);

    // Свечение вокруг свежего рукава
    float haloFall = abs(q.y) / (hw + 14.0);
    float halo = exp(-haloFall * haloFall) * inside * env * life * 0.6;
    float haloQ = floor(halo * 3.0 + dither * 0.999) / 3.0;
    color += CLite * haloQ * 0.4 * step(0.001, haloQ) * step(alpha, 0.001);

    return float4(color, alpha) * uOpacity;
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
//       (раскрывается шире, выгорает в пену и рассыпается пикселями), z — половина: 0 весь,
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
    float dither = Bayer4(cell);
    float alive = step(dither, 1.0 - flare);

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

    return float4(color + glow * step(dither, 0.5 + 0.5 * charge), alpha) * uOpacity * uC.x;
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
    pass ImpactPass
    {
        PixelShader = compile ps_3_0 ImpactPS();
    }
}
