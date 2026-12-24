// Огненное торнадо Scythe of Fire Storm и паровой гейзер, в который оно превращается в воде.
// Форма считается в мировых px по сетке 2x2, цвет — ступени палитры косы, без дизеринга и ореолов.
//
// TornadoPass: воронка — поверхность вращения, видимая чуть сверху. По ней поднимаются огненные витки:
//   верхняя кромка витка раскалена, книзу он остывает; между витками — багровая толща и задняя стенка
//   с витками в обратную сторону. Витки выбиваются за силуэт, над устьем стоят языки, у земли — огненная юбка.
//   Умирает вихрь не прозрачностью: витки худеют, остывают и рвутся, начиная с макушки.
// SteamPass: клубы пара теми же ступенями.
//
// Квад без поворота, угол на сетке; uPivot — подошва вихря внутри квада. Immediate + AlphaBlend (premultiplied).
// fxc: /Op

sampler uImage0 : register(s0); // текстура квада не читается
sampler uImage1 : register(s1); // тайловый шум (WaveNoise.png, wrap)

float uTime;
float uOpacity;
float uProgress;  // 0..1 жизни (пар)
float2 uSizePx;   // размер квада, px
float2 uPivot;    // подошва вихря от левого верхнего угла квада, px
float2 uBody;     // ширина и высота воронки, px
float4 uA;        // накал 0..1, догорание 0..1, вспышка подпитки 0..1, фаза шума
float uLean;      // на сколько px макушка отстаёт от подошвы
float uGround;    // 1 — стоит на земле с огненной юбкой, 0 — летит, хвост заострён

static const float PixelPx = 2.0;
static const float PI = 3.14159265;
static const float Coils = 3.1;       // плотность витков по высоте
static const float SpinSpeed = 1.9;
static const float RingTilt = 0.24;   // сплюснутость колец: вид чуть сверху

static const float3 CSoot = float3(58.0, 20.0, 16.0) / 255.0;
static const float3 CMaroon = float3(112.0, 24.0, 10.0) / 255.0;
static const float3 CEmber = float3(176.0, 40.0, 6.0) / 255.0;
static const float3 CRed = float3(232.0, 66.0, 6.0) / 255.0;
static const float3 COrange = float3(254.0, 121.0, 10.0) / 255.0;
static const float3 CGold = float3(255.0, 176.0, 44.0) / 255.0;
static const float3 CYellow = float3(255.0, 221.0, 110.0) / 255.0;
static const float3 CPale = float3(255.0, 246.0, 206.0) / 255.0;

float3 Ramp(float t)
{
    float3 c = CSoot;
    c = lerp(c, CMaroon, step(0.10, t));
    c = lerp(c, CEmber, step(0.22, t));
    c = lerp(c, CRed, step(0.35, t));
    c = lerp(c, COrange, step(0.50, t));
    c = lerp(c, CGold, step(0.66, t));
    c = lerp(c, CYellow, step(0.80, t));
    c = lerp(c, CPale, step(0.92, t));
    return c;
}

float Noise(float x, float y)
{
    return tex2Dlod(uImage1, float4(x, y, 0.0, 0.0)).r;
}

// Полуширина воронки на высоте h (0 — земля, 1 — устье), px
float RadiusAt(float h)
{
    h = saturate(h);
    return uBody.x * (0.085 + 0.19 * h + 0.155 * h * h);
}

// Виток на стенке. lon — долгота в оборотах, h — высота кольца. x — жар 0..1, y — есть ли виток.
// Верхняя кромка ровная, нижняя рвётся на языки, которые тянутся за витком
float2 Coil(float lon, float h, float t, float seed, float width)
{
    float climb = Coils * log(1.0 + 3.5 * max(h, 0.0));
    float along = lon - t;
    float rough = Noise(along * 0.42 + seed, climb * 0.21 + seed);
    float phase = climb + lon - t + (rough - 0.55) * 0.5;
    float d = 1.0 - frac(phase);                 // 0 — верхняя раскалённая кромка, 1 — низ
    // Языки: шум почти вертикальный в координатах витка, с наклоном назад
    float lick = Noise((along + d * 0.22) * 1.25 + seed + 0.4, climb * 0.12 - uTime * 0.21);
    float small = Noise((along + d * 0.3) * 2.9 + seed, climb * 0.2 + uTime * 0.33);
    float len = width * saturate(0.16 + 1.9 * (lick * 0.65 + small * 0.35 - 0.32));
    float on = step(d, len);
    float heat = pow(saturate(1.0 - d / max(len, 0.04)), 0.8);
    // Струи внутри витка
    float streak = Noise(along * 0.55 + seed + 0.7, d * 0.24 + floor(phase) * 0.37);
    heat = saturate(heat + (streak - 0.55) * 0.55 * step(0.08, d));
    return float2(heat * on, on);
}

// Язык пламени на кромке: треугольный профиль с шумной высотой, 0 — ниже порога
float Tongue(float along, float seed)
{
    float n = Noise(along * 0.62 + seed, uTime * 0.21 + seed) * 0.6 + Noise(along * 1.6 + seed + 0.3, uTime * 0.37) * 0.4;
    return saturate((n - 0.40) * 3.0);
}

float4 TornadoPS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 cell = floor(uv * uSizePx / PixelPx);
    float2 p = (cell + 0.5) * PixelPx - uPivot;
    float seed = uA.w;
    float t = uTime * SpinSpeed;
    float burn = uA.y;
    float h = -p.y / uBody.y;

    // Ось гуляет и отстаёт от хода макушкой
    float axis = sin(h * 5.5 - uTime * 3.1 + seed * 40.0) * uBody.x * 0.05 * (0.3 + h) - uLean * h * h;
    float x = p.x - axis;
    float r = RadiusAt(h);

    // Огонь выбивается за силуэт языками: они отгибаются наружу и вверх
    float side = x < 0.0 ? -0.25 : 0.25;
    float over = max(abs(x) - r * 0.86, 0.0);
    float hs = h - over * 1.3 / uBody.y;
    float2 limb = Coil(side, hs, t, seed, 0.9);
    float lick = Noise(side * 1.7 + seed, hs * 1.5 - uTime * 0.6);
    r *= lerp(smoothstep(-0.06, 0.24, h), 1.0, uGround);
    r *= 0.93 + 0.12 * limb.y * (0.35 + limb.x) + 0.34 * saturate(lick - 0.42) * (0.5 + h);
    float xn = x / max(r, 1.0);
    float inside = step(abs(xn), 1.0);
    float xc = clamp(xn, -0.995, 0.995);
    float facing = sqrt(1.0 - xc * xc);
    float lon = asin(xc) / (2.0 * PI);

    // Высоты колец, которые видны в этой точке спереди и сзади
    float drop = RingTilt * r * facing / uBody.y;
    float hf = h + drop;
    float hb = h - drop;
    float width = lerp(0.72, 0.95, uA.x) * (1.0 - 0.6 * burn);

    float2 front = Coil(lon, hf, t, seed, width);
    float2 back = Coil(0.5 - lon, hb, t, seed + 0.31, width * 0.85);
    float frontOn = inside * step(0.0, hf) * step(hf, 1.0);
    float backOn = inside * step(0.0, hb) * step(hb, 1.0);

    float gain = 0.84 + 0.16 * uA.x + 0.16 * uA.z - 0.45 * burn;
    float frontHeat = (0.20 + 0.80 * front.x) * (0.60 + 0.40 * facing) * gain + 0.10 * saturate(0.5 - h);
    float backHeat = (0.14 + 0.34 * back.x) * gain;

    // Между витками — сплошная багровая толща, у подошвы раскалённая. Сажи в ней нет: на тёмном фоне
    // она читается дырой. Рвётся толща, только когда вихрь догорает
    float core = saturate(1.0 - h * 2.6) * facing;
    float murk = Noise(xn * 0.10 + seed + t * 0.05, h * 0.45 - uTime * 0.55);
    float thick = step(burn * (0.75 + 0.35 * saturate(h)), murk + 0.02);
    float fillHeat = 0.12 + 0.30 * core * gain + 0.11 * step(0.46, murk) + 0.13 * step(0.64, murk);

    float heat = fillHeat;
    float alpha = max(frontOn, backOn) * thick;
    float onB = back.y * backOn;
    heat = lerp(heat, backHeat, onB);
    alpha = lerp(alpha, 1.0, onB);
    float onF = front.y * frontOn;
    heat = lerp(heat, frontHeat, onF);
    alpha = lerp(alpha, 1.0, onF);

    // Языки над устьем: растут с дальней и ближней кромки и едут вместе с ней
    float rimR = RadiusAt(1.0) * 0.96;
    float bend = max(-p.y - uBody.y, 0.0) * 0.35;    // ветер вращения сносит вершины
    float rimX = clamp((x + bend) / rimR, -0.995, 0.995);
    float rimXb = clamp((x - bend) / rimR, -0.995, 0.995);
    float inF = step(abs(x + bend), rimR);
    float inB = step(abs(x - bend), rimR);
    float faceF = sqrt(1.0 - rimX * rimX);
    float faceB = sqrt(1.0 - rimXb * rimXb);
    float rise = -p.y - uBody.y;
    float tall = uBody.y * (0.08 + 0.17 * uA.x + 0.08 * uA.z) * (1.0 - burn);
    float tipB = tall * Tongue((0.5 - asin(rimXb) / (2.0 * PI) - t) * 2.0, seed) + 2.0;
    float tipF = tall * 0.75 * Tongue((asin(rimX) / (2.0 * PI) - t) * 2.0, seed + 0.6);
    // Дальняя кромка заходит на стенку на 4 px: без нахлёста между ними светилась щель
    float yb = rise - RingTilt * rimR * faceB;
    float yf = rise + RingTilt * rimR * faceF;
    float crownB = inB * step(-4.0, yb) * step(yb, tipB);
    float crownF = inF * step(0.0, yf) * step(yf, tipF);
    float heatB = (0.56 - 0.38 * yb / max(tipB, 1.0)) * gain;
    float heatF = (0.80 - 0.50 * yf / max(tipF, 1.0)) * gain;
    heat = lerp(heat, heatB, crownB);
    alpha = max(alpha, crownB * 0.95);
    heat = lerp(heat, heatF, crownF);
    alpha = max(alpha, crownF);

    // Юбка у подошвы: рваные языки, их затягивает к хоботу
    float skirtR = uBody.x * (0.20 + 0.07 * uA.x);
    float sx = p.x / skirtR;
    float pull = sx * (1.0 - 0.5 * saturate(-p.y / (uBody.y * 0.12)));
    float ns = Noise(pull * 0.17 - uTime * 0.42 + seed, uTime * 0.4) * 0.55 + Noise(pull * 0.42 - uTime * 0.7, uTime * 0.6 + seed) * 0.45;
    float peak = uGround * uBody.y * 0.21 * pow(saturate(1.0 - abs(sx)), 0.6) * saturate((ns - 0.30) * 2.4) * (1.0 - burn);
    float skirt = step(0.0, -p.y) * step(-p.y, peak);
    float skirtHeat = (0.88 - 0.62 * (-p.y) / max(peak, 1.0)) * gain * (0.62 + 0.38 * saturate(1.0 - abs(sx)));
    heat = lerp(heat, max(heat, skirtHeat), skirt);
    alpha = max(alpha, skirt);

    // Догорание: рвётся крупными клочьями, макушка первой
    float keep = Noise(p.x * 0.0045 + seed, p.y * 0.003 + uTime * 0.25) * 0.75 + 0.35 * (1.0 - h);
    alpha *= step(burn * 1.25, keep + 0.02);

    heat += 0.10 * uA.z * step(0.3, heat);
    alpha *= uOpacity;
    return float4(Ramp(heat) * alpha, alpha);
}

// Паровой гейзер: узкая струя у воды раздувается в клубящийся плюмаж. Клубы ползут вверх,
// край и дыры между ними — порог по плотности, тона — ступени от света сверху-слева
static const float3 SWhite = float3(240.0, 247.0, 252.0) / 255.0;
static const float3 SLight = float3(202.0, 220.0, 234.0) / 255.0;
static const float3 SMid = float3(166.0, 190.0, 212.0) / 255.0;
static const float3 SDark = float3(128.0, 154.0, 184.0) / 255.0;

float Billow(float2 q)
{
    float rise = uTime * 0.42;
    float warp = Noise(q.x * 0.0022 + 0.3, (q.y + uTime * 60.0) * 0.0022) - 0.5;
    float big = Noise(q.x * 0.0034 + warp * 0.10 + uA.w, q.y * 0.0034 + rise);
    float small = Noise(q.x * 0.0085 + warp * 0.16 + 0.5, q.y * 0.0085 + rise * 1.9);
    // Клетки шума тёмные в центре: переворачиваем — получаются выпуклые клубы
    return 1.0 - (big * 0.66 + small * 0.34);
}

float4 SteamPS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 cell = floor(uv * uSizePx / PixelPx);
    float2 p = (cell + 0.5) * PixelPx - uPivot;
    float h = -p.y / uBody.y;

    // Стебель у воды, выше — плюмаж; макушка не срезана дугой, а собрана из клубов
    float grow = smoothstep(0.05, 0.80, h);
    float r = uBody.x * (0.10 + 0.05 * uGround * exp(-max(h, 0.0) * 26.0) + 0.34 * grow);
    float axis = (sin(uTime * 1.5 - h * 3.4) * 0.05 * h) * uBody.x - uLean * h * h;
    float xn = (p.x - axis) / max(r, 1.0);
    float top = max((h - 0.55) / 0.62, 0.0);

    float puff = saturate((Billow(p) - 0.24) * 1.9);
    float lit = puff - saturate((Billow(p + float2(-6.0, -8.0)) - 0.24) * 1.9);

    // У края плотность держат только сами клубы — силуэт бугристый и рваный
    float fade = smoothstep(0.40, 1.0, uProgress);
    float born = smoothstep(0.0, 0.06, uProgress);
    float density = 0.62 + 0.75 * puff * lerp(0.35, 1.0, grow) - 0.95 * xn * xn - 0.95 * top * top - 0.95 * fade * (0.6 + 0.6 * h);
    float on = step(0.0, density) * step(0.0, h) * step(h, 1.3 * born);

    float shade = puff * 0.62 + lit * 0.75 - xn * 0.12 + 0.16 * (1.0 - h);
    float3 col = SDark;
    col = lerp(col, SMid, step(0.16, shade));
    col = lerp(col, SLight, step(0.32, shade));
    col = lerp(col, SWhite, step(0.52, shade));

    // Редкая кромка просвечивает, середина плотнее
    float alpha = lerp(0.42, 0.80, step(0.20, density));
    alpha = lerp(alpha, 0.92, step(0.52, density)) * on * uOpacity;
    return float4(col * alpha, alpha);
}

technique Technique1
{
    pass TornadoPass
    {
        PixelShader = compile ps_3_0 TornadoPS();
    }
    pass SteamPass
    {
        PixelShader = compile ps_3_0 SteamPS();
    }
}
