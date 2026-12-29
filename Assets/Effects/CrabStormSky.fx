// fxc: /Op
// Небо и море финала боя с Королём-крабом (KingCrabMaelstrom). Квад — кадр сверху до горизонта моря:
// ниже — море задника (OceanBackdrop). Пиксели 2x2, тона ступенями, как у задников.
//
// SkyPass — воронка туч над морем: потолок туч в перспективе крутится вокруг глаза, под ним
//   полосы дождя и светлая щель у горизонта; из туч к морю опускаются смерчи (uSpouts).
// WallPass — стена воды во весь горизонт: три вала друг за другом, гребни загибаются к берегу
//   клешнями, вода по стене тянется вверх, внутри — тень затонувшего корабля.
// Рисовать в Immediate + AlphaBlend (premultiplied).

sampler uImage0 : register(s0); // квад, не читается
sampler uImage1 : register(s1); // WaveNoise.png, wrap (SoAVfx.BindNoise)
sampler uImage2 : register(s2); // OceanShipwreck.png, clamp
float2 uSize;       // квад, px экрана
float uHorizon;     // линия горизонта, px от верха квада
float uScreenH;
float uTime;
float uOpacity;
float uScroll;      // камера, px мира: стена и тучи отстают от неё, как дальние слои
float uShore;       // куда берег: 1 — вправо, -1 — влево
float uSwell;       // подъём стены 0..1
float uSpouts;      // смерчи опустились 0..1
float2 uFlash;      // x — вспышка молнии 0..1, y — где она, px экрана
float uFlicker;     // сила зарниц в тучах (настройка вспышек)
float3 uLight;      // свет неба: днём 1, ночью темнее
float4 uShip;       // xy — середина корабля (px экрана; y — над горизонтом), z — наклон, w — виден ли
float2 uShipSize;   // px экрана

static const float TAU = 6.2831853;
static const float3 Cloud0 = float3(0.050, 0.062, 0.140);
static const float3 Cloud1 = float3(0.080, 0.105, 0.205);
static const float3 Cloud2 = float3(0.120, 0.165, 0.285);
static const float3 Cloud3 = float3(0.180, 0.260, 0.390);
static const float3 Cloud4 = float3(0.290, 0.415, 0.540);
static const float3 EyeCol = float3(0.580, 0.780, 0.880);
static const float3 Haze   = float3(0.190, 0.300, 0.440);
static const float3 Bolt   = float3(0.700, 0.820, 1.000);

static const float3 Sea0 = float3(0.022, 0.058, 0.150);
static const float3 Sea1 = float3(0.030, 0.100, 0.220);
static const float3 Sea2 = float3(0.040, 0.165, 0.305);
static const float3 Sea3 = float3(0.065, 0.270, 0.410);
static const float3 Sea4 = float3(0.140, 0.430, 0.560);
static const float3 Foam = float3(0.560, 0.780, 0.880);

// WaveNoise: пятно — около 1/16 текстуры, значения 0.38..0.74; растянуто на 0..1
float N(float2 p)
{
    return saturate((tex2Dlod(uImage1, float4(p, 0, 0)).r - 0.38) / 0.36);
}

float Hash(float n)
{
    return frac(sin(n * 12.9898) * 43758.5453);
}

float3 CloudTone(float k)
{
    k = floor(saturate(k) * 6.0) / 5.0;
    return k < 0.1 ? Cloud0 : k < 0.3 ? Cloud1 : k < 0.5 ? Cloud2 : k < 0.7 ? Cloud3 : k < 0.9 ? Cloud4 : lerp(Cloud4, EyeCol, 0.5);
}

float Clouds(float u, float lr)
{
    float t = uTime * 1.5;
    float a = N(float2(u + lr * 0.34 - t * 0.010, lr * 0.20 + t * 0.006));
    float b = N(float2(u * 2.0 + lr * 0.80 - t * 0.026, lr * 0.46 + t * 0.016 + 0.37));
    float c = N(float2(u * 5.0 + lr * 1.90 - t * 0.075, lr * 1.10 + t * 0.040 + 0.71));
    return a * 0.50 + b * 0.32 + c * 0.18;
}

float4 SkyPS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 p = (floor(uv * uSize / 2.0) + 0.5) * 2.0;
    float t = uTime;
    float up = max(uHorizon - p.y, 0.0) / uScreenH;         // 0 — горизонт
    float eyeX = uSize.x * (0.5 - uShore * 0.16) - uScroll * 0.01;
    float dx = (p.x - eyeX) / uScreenH;

    // Потолок туч — плоскость над морем; глаз на ней — круг, на экране сплюснут
    float z = 0.17 / (up + 0.035);
    const float EyeZ = 0.43;
    float2 q = float2(dx * z / EyeZ, (z - EyeZ) * 1.5);
    float r = max(length(q), 0.004);
    float lr = log(r);
    float u = atan2(q.y, q.x) / TAU;

    float c = Clouds(u, lr);
    float inner = Clouds(u, lr - 0.16);
    float arms = 0.5 + 0.5 * sin(TAU * (u * 3.0 + lr * 0.95 - t * 0.045));
    float eye = saturate(1.0 - r / 0.17);
    float glow = saturate(1.0 - r / 0.95);
    // Свет идёт из глаза: край тучи, обращённый к нему, светлый
    float k = 0.10 + 0.34 * c + 0.16 * arms * c + (c - inner) * 0.85 + glow * glow * 0.42 + eye * 0.9;

    // Зарницы: туча вспыхивает изнутри в случайном месте
    float slot = floor(t * 0.7), age = frac(t * 0.7);
    float2 at = float2((Hash(slot) - 0.5) * 2.4, 0.10 + 0.8 * Hash(slot + 7.0));
    float sheet = step(0.45, Hash(slot + 3.0)) * exp(-age * 7.0) * (0.55 + 0.45 * step(0.5, frac(age * 14.0)));
    float lit = sheet * saturate(1.0 - length(q - at) / 0.75) * uFlicker;
    float near = saturate(1.0 - abs(p.x - uFlash.y) / (0.75 * uScreenH));
    lit += uFlash.x * (0.25 + 0.75 * near);
    k += lit * (0.18 + 0.55 * c);

    float3 col = CloudTone(k);
    col = lerp(col, Bolt, saturate(lit) * 0.22);
    // Глаз: просвет ступенями, самая середина почти белая, по ней тянет рваные облачка
    float hole = eye + (c - 0.5) * 0.45;
    col = lerp(col, EyeCol * 0.82, step(0.40, hole));
    col = lerp(col, EyeCol, step(0.56, hole));
    col = lerp(col, lerp(EyeCol, 1.0, 0.35), step(0.74, hole));

    // Щель под тучами: дальняя дымка светлее, на ней стоят силуэты. По ней идут косые полосы дождя
    float fog = saturate(1.0 - (up - 0.03) / 0.17);
    float rain = N(float2((p.x + uShore * -(uHorizon - p.y) * 0.28) / 2600.0 - uShore * t * 0.004, 0.13 + t * 0.002));
    float strands = N(float2((p.x + uShore * -(uHorizon - p.y) * 0.28) / 520.0, up * 0.35 + t * 0.10));
    float3 haze = Haze * (0.62 + 0.55 * saturate(1.0 - abs(dx) * 0.9)) * (1.0 + 0.6 * uFlash.x * near);
    haze *= 1.0 - 0.45 * floor(saturate(rain * 1.5 - 0.35 + 0.25 * strands) * 4.0) / 4.0;
    col = lerp(col, haze, floor(fog * 7.0 + 0.5) / 7.0 * 0.92);

    // Смерчи: опускаются из туч, крутятся, качаются. Дальние светлее — в дымке
    for (int i = 0; i < 3; i++)
    {
        float s1 = Hash(i * 3.1 + 1.0), s2 = Hash(i * 5.7 + 2.0);
        float w = (0.046 - 0.011 * i) * uScreenH;
        float base = uSize.x * (0.5 + uShore * (i == 0 ? 0.30 : i == 1 ? -0.40 : 0.06)) - uScroll * (0.030 - 0.007 * i)
                   + sin(t * (0.09 + 0.04 * s1) + s2 * 9.0) * 0.06 * uSize.x;
        float topUp = 0.45 - 0.05 * i;
        float v = up / topUp;                                // 0 — море, 1 — тучи
        float reach = 1.0 - saturate(uSpouts * 1.5 - 0.22 * i);
        float bend = sin(v * 3.2 - t * 0.9 + i * 2.0) * (0.25 + 0.75 * (1.0 - v)) * w * 0.9 + (v - 0.5) * (v - 0.5) * w * 2.2 * (s1 - 0.5);
        float hw = w * (0.20 + 0.16 * v + 1.30 * v * v * v * v) * (0.93 + 0.07 * sin(v * 26.0 - t * 5.0));
        hw *= saturate((v - reach) * 5.0);
        float d = (p.x - base - bend) / max(hw, 0.5);
        float cyl = asin(clamp(d, -1.0, 1.0)) / 3.14159;
        float tex = N(float2(cyl * 0.16 - t * 0.17, v * 0.17 - cyl * 0.06 + t * 0.035 + i * 0.3));
        float shade = 0.24 + 0.34 * tex + 0.40 * pow(abs(d), 3.0) + 0.06 * i + lit * 0.4;
        float3 body = lerp(CloudTone(shade), haze, 0.18 * i + 0.25 * saturate(1.0 - v * 3.0));
        float top = floor(saturate((1.22 - v) * 2.0 + (c - 0.5) * 0.5) * 5.0) / 5.0;  // верх ступенями тает в туче
        float on = step(abs(d), 1.0) * step(reach, v) * top * step(1.0, hw);
        col = lerp(col, body, on);
        // Пар и брызги у подножия
        float2 f = float2(p.x - base - bend * 0.6, (up - 0.085) * uScreenH) / (w * 1.5);
        float spray = step(length(f * float2(1.0, 1.7)) + (N(float2(p.x / 700.0 - t * 0.05, up * 0.9 - t * 0.10)) - 0.5) * 0.9, 0.55) * step(reach, 0.02);
        col = lerp(col, lerp(haze, Cloud4, 0.5), spray * 0.55);
    }

    col *= lerp(uLight, 1.0, saturate(lit) * 0.6);
    // Приходит клочьями: сперва густые места
    float a = saturate((uOpacity * 1.5 - (1.0 - c) * 0.5) * 1.0) * step(0.001, uOpacity);
    a = lerp(a, 1.0, step(0.999, uOpacity));
    return float4(col * a, a);
}

float4 WallPS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 p = (floor(uv * uSize / 2.0) + 0.5) * 2.0;
    float t = uTime;
    float y = uHorizon - p.y;                                // px над горизонтом
    float full = (0.08 + 0.38 * uSwell) * uScreenH;
    float side = saturate(0.5 - uShore * (p.x / uSize.x - 0.5)); // 1 — со стороны моря
    float4 result = 0;
    float near = saturate(1.0 - abs(p.x - uFlash.y) / (0.8 * uScreenH));
    float flash = uFlash.x * (0.3 + 0.7 * near);

    for (int j = 0; j < 3; j++)
    {
        float hj = full * (j == 0 ? 1.0 : j == 1 ? 0.60 : 0.40) * (0.70 + 0.30 * side);
        float Y = y / hj;
        float x = p.x * uShore + uScroll * uShore * (0.020 + 0.010 * j);
        // Гребни загнуты к берегу: чем выше, тем сильнее их сносит вперёд
        float period = (j == 0 ? 0.86 : j == 1 ? 0.52 : 0.34) * uScreenH;
        float cy = saturate(Y);
        float xs = x - cy * cy * cy * period * 0.30 + sin(Y * 5.0 + j) * 4.0;
        float ph = xs / period + 0.37 * j - t * (0.020 + 0.012 * j);
        float id = floor(ph);
        float f = ph - id;
        float tall = 0.55 + 0.45 * Hash(id + j * 17.0);
        float shape = pow(f, 2.4) * tall * smoothstep(1.0, 0.985, f);
        float breathe = 0.025 * sin(t * 0.8 + id * 2.0 + j);
        float jag = (N(float2(x / 1500.0 - t * 0.02, 0.2 * j + 0.1)) - 0.5) * 0.10 + (N(float2(x / 380.0 - t * 0.06, 0.2 * j + 0.5)) - 0.5) * 0.05;
        float peak = 0.62 + 0.38 * shape + breathe * f + jag;
        float surf = peak - Y;
        float in0 = step(0.0, surf) * step(0.0, y);

        // Вода тянется по стене вверх, к гребню сходится
        float streak = N(float2(xs / 1100.0 + 0.2 * j, Y * 0.12 - t * 0.030));
        float fine = N(float2(xs / 330.0 + 0.5, Y * 0.16 - t * 0.055 + 0.3 * j));
        float back = saturate(1.0 - surf / 0.42);             // тонкий верх просвечивает
        float k = 0.06 + 0.50 * back * back + 0.26 * streak + 0.18 * (fine - 0.4) + 0.10 * (2 - j) * 0.5 + flash * (0.15 + 0.45 * back);
        // Вокруг корабля толща светлее — иначе тень в ней не видна
        float2 sd = p - float2(uShip.x, uHorizon - uShip.y);
        k += (j == 0 ? 0.26 : 0.0) * uShip.w * saturate(1.0 - length(sd / (uShipSize * float2(0.62, 0.95))));
        k = floor(saturate(k) * 6.0) / 5.0;
        float3 col = k < 0.1 ? Sea0 : k < 0.3 ? Sea1 : k < 0.5 ? Sea2 : k < 0.7 ? Sea3 : Sea4;

        // Корабль со дна: тень в толще дальнего вала
        if (j == 0)
        {
            float cs = cos(uShip.z), sn = sin(uShip.z);
            float2 su = float2(sd.x * cs + sd.y * sn, -sd.x * sn + sd.y * cs) / uShipSize + 0.5;
            su.x = uShore > 0.0 ? 1.0 - su.x : su.x;
            float ship = tex2Dlod(uImage2, float4(su, 0, 0)).a * step(0.0, su.x) * step(su.x, 1.0) * step(0.0, su.y) * step(su.y, 1.0);
            col = lerp(col, Sea0 * 0.55, step(0.5, ship) * uShip.w * (0.80 + 0.2 * flash));
        }

        // Пена: рваная шапка гребня и сползающие с неё языки
        float cap = 0.014 + 0.036 * fine + 0.05 * f * f * tall;
        float tongue = saturate(N(float2(xs / 240.0 + 0.7 * j, Y * 0.05 - t * 0.02)) * 2.0 - 1.05) * 0.24 * (0.4 + f);
        float foam = step(surf, cap) * 1.0 + step(surf, cap + tongue) * step(cap, surf) * 0.5;
        float shadow = step(surf, cap + 0.02) * step(cap, surf);
        col = lerp(col, Foam * (0.92 - 0.17 * j), foam * 0.9);
        col = lerp(col, col * 0.7, shadow * (1.0 - foam));

        // Внизу — водяная пыль: стена уходит за острова без черты
        float mist = saturate(1.0 - y / (0.17 * uScreenH) + (N(float2(x / 1700.0 - t * 0.015, y / 900.0 + 0.3 * j)) - 0.5) * 0.7);
        col = lerp(col, Haze * (0.85 + 0.5 * flash), floor(mist * 6.0) / 6.0 * 0.60);
        // Дальний вал — в дымке
        col = lerp(col, Haze * 0.75, 0.14 - 0.07 * j);

        col *= lerp(uLight, 1.0, max(foam * 0.25, saturate(flash) * 0.6));
        result = lerp(result, float4(col, 1.0), in0);

        // Сорванные ветром брызги над гребнем
        float2 cell = floor(float2(p.x + uShore * -t * 150.0, y - t * 26.0) / 14.0);
        float h1 = Hash(cell.x * 1.7 + cell.y * 57.3 + j * 9.0);
        float2 inCell = frac(float2(p.x + uShore * -t * 150.0, y - t * 26.0) / 14.0) * 7.0;
        float drop = step(1.0 - 0.22 * f, h1) * step(-0.13, surf) * step(surf, 0.0) * step(floor(inCell.x), 1.0) * step(floor(inCell.y), 0.0);
        result = lerp(result, float4(Foam * 0.75 * lerp(uLight, 1.0, 0.2), 1.0), drop * step(0.0, y) * 0.8);
    }
    return result * uOpacity;
}

technique Technique1
{
    pass SkyPass
    {
        PixelShader = compile ps_3_0 SkyPS();
    }
    pass WallPass
    {
        PixelShader = compile ps_3_0 WallPS();
    }
}
