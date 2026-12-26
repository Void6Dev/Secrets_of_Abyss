// Плита Врат Прилива (печать I, TideGateView): резной водоворот из пяти волн считается здесь, чтобы
// вращаться без мыла; кромка, медальоны и замок лежат в спрайтах TideGate_Slab / TideGate_Lock.
// Рисуется кусками спрайта плиты: цвет вершины — свет мира в этом месте. Сетка — арт-пиксели, 80x80 на плиту.
// Рисовать в Immediate + AlphaBlend (premultiplied).

sampler uImage0 : register(s0); // TideGate_Slab
sampler uImage1 : register(s1); // TideGate_Lock: 8 углов поворота, верхний ряд пустой, нижний с ключом
float uRot;          // поворот водоворота, рад
float uLit;          // 0..1 — свет по резьбе
float uFlow;         // бег света
float uSide;         // створа: -1 левая, 1 правая, 0 — плита целиком
float uThick;        // 1 — у створы виден торец
float2 uLockFrame;   // столбец и ряд листа замка

static const float Size = 80.0;
static const float TAU = 6.2831853;
static const float Twist = 1.55;
static const float Phase = 4.4805876;
static const float LockSize = 36.0;
static const float3 Violet = float3(0.6863, 0.4510, 1.0);
static const float3 Cyan = float3(0.4706, 0.9020, 1.0);

float3 Stone(float tone)
{
    float t = floor(tone + 0.5);
    float3 c = float3(0.0431, 0.0471, 0.0941);
    c = t > 0.5 ? float3(0.0902, 0.1020, 0.1804) : c;
    c = t > 1.5 ? float3(0.1490, 0.1686, 0.2784) : c;
    c = t > 2.5 ? float3(0.2275, 0.2627, 0.3922) : c;
    c = t > 3.5 ? float3(0.3373, 0.3922, 0.5333) : c;
    c = t > 4.5 ? float3(0.4980, 0.5529, 0.6902) : c;
    c = t > 5.5 ? float3(0.7020, 0.7529, 0.8471) : c;
    c = t > 6.5 ? float3(0.8863, 0.9176, 0.9569) : c;
    return c;
}

// Стык створ: S-образный, с зубцами в пиксель. Та же формула в TideGate.SeamX
float SeamX(float y)
{
    float u = saturate(abs(y) / 39.5);
    float bend = 15.0 * sin(3.14159265 * pow(max(u, 0.0001), 0.8)) * (1.0 - 0.25 * u);
    float row = floor(y / 3.0);
    return -sign(y) * bend + (row - 2.0 * floor(row * 0.5));
}

float4 GatePS(float4 light : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 cell = floor(uv * Size);
    float2 p = cell - 39.5;
    float r = length(p);
    float th = atan2(p.y, p.x);

    // Створа и её торец: светлая фаска, за ней три тёмных пикселя толщины
    float past = (p.x - SeamX(p.y)) * uSide;   // > 0 — внутри створы
    float inside = uSide == 0.0 ? 1.0 : (uSide < 0.0 ? step(0.00001, past) : step(0.0, past));
    if (inside < 0.5)
    {
        clip(uThick * (past + 4.0) - 0.001);
        float3 face = past > -1.0 ? Stone(6.0) : Stone(1.0);
        return float4(face * light.rgb, 1.0);
    }

    float lr = log(max(r, 5.0) / 12.0);
    float a = (th - uRot + Twist * lr) * 5.0 / TAU - Phase;
    float cellA = floor(a);
    float ph = a - cellA;
    float arm = cellA - 5.0 * floor(cellA / 5.0);

    float width = max(r, 6.0) * 0.70;
    float d = ph * width;
    float far = width - d;
    float sun = cos(th + 3.2207963);

    float foam = 1.3 + clamp((r - 12.0) / 14.0, 0.0, 1.4) * (1.0 + 1.5 * abs(sin(lr * 9.5)));
    float tone = 3.9 - 2.1 * ph + 0.5 * sun;
    float carve = 0.0;
    for (int n = 0; n < 3; n++)
    {
        float g = 0.4 + 0.2 * n;
        float t = (ph - g) * width;
        float on = step(abs(t), 0.5499) * step(15.001 + n * 5.0, r);
        tone -= 1.5 * on;
        tone += 0.8 * (1.0 - on) * step(0.00001, t) * step(t, 1.5999) * step(18.001 + n * 5.0, r);
        carve = max(carve, on);
    }
    tone = d < foam ? (d > foam - 1.0 ? 4.4 + 0.5 * sun : 5.4 + 0.9 * sun) : (d < foam + 1.0 ? 1.2 : tone);

    float claw = saturate(sin(lr * 19.0 + arm) * 1.5 + 0.2) * clamp((r - 15.0) / 9.0, 0.0, 1.5) * 2.6;
    tone = far < claw + 2.6 ? 0.9 : tone;
    tone = far < claw + 1.3 ? 0.4 : tone;
    tone = far < claw ? 4.9 + 0.8 * sun : tone;
    float foamy = max(step(d, foam), step(far, claw));
    tone -= 0.35 * saturate((r - 36.0) / 16.0);
    float3 albedo = Stone(clamp(tone, 0.0, 7.0));

    // Свет стекает по резьбе от краёв к скважине; волна первой, давно погасшей печати темна
    float front = saturate((uLit * 1.3 - (52.0 - r) / 40.0) * 5.0) * step(0.5, arm) * step(0.0001, uLit);
    float run = sin(lr * 9.0 + uFlow + arm * 2.1);
    run = 0.45 + 0.55 * run * run;
    float under = step(claw, far) * step(far, claw + 1.6);
    float3 em = (carve * run + under * 0.8) * front * 1.15 * lerp(Violet, Cyan, uLit * 0.8);
    em += foamy * front * uLit * 0.35 * float3(0.5, 0.85, 1.0);

    float4 slab = tex2D(uImage0, (cell + 0.5) / Size);
    float4 lock = 0.0;
    float2 q = cell - 22.0;
    if (min(q.x, q.y) >= 0.0 && max(q.x, q.y) < LockSize)
        lock = tex2D(uImage1, (q + 0.5 + uLockFrame * LockSize) / float2(288.0, 72.0));
    albedo = slab.a > 0.5 ? slab.rgb : albedo;
    albedo = lock.a > 0.5 ? lock.rgb : albedo;
    em *= step(slab.a + lock.a, 0.5);

    return float4(albedo * light.rgb + em * 0.95, 1.0);
}

technique Technique1
{
    pass GatePass
    {
        PixelShader = compile ps_3_0 GatePS();
    }
}
