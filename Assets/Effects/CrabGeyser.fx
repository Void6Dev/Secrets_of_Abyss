// Столб воды (гейзер мага из свиты и посоха краба-мага).
// Квад стоит на грунте (низ — поверхность) и выше самого столба в HeadRoom раз: сверху место
// под пенный гребень и брызги. uRise 0..1 — на какую долю высоты поднялась вода, uFall 0..1 —
// спад: вершина проседает, столб худеет и рвётся на куски, гребень рассыпается.
//
// Из чего собран:
//   тело    — сужается кверху, кромки бегут волной вверх, внутри струи и пузырьки;
//             тон цилиндрический: блик слева, тень справа, пена по кромке;
//   юбка    — у грунта вода разбивается и уходит вбок двухтонной пеной;
//   гребень — три комка пены с объёмом (свет сверху-слева), дышат во времени;
//   брызги  — капли 2 и 4 px летят вверх над гребнем.
// Палитра — 4 тона воды от uColor и белая пена, без сглаживания и дизеринга.
// Пиксели 2x2, как у спрайтов; рисунок привязан к миру (uWorldX), а не к кваду.
// Прототип с теми же формулами: Docs/art_refs/crab_geyser/proto.py. Премультиплированная альфа.

sampler uImage0 : register(s0);
float uOpacity;
float uTime;
float3 uColor;
float2 uSizePx;
float uRise;
float uFall;
float uWorldX;

static const float PixelPx = 2.0;
static const float HeadRoom = 1.18;
static const float WidthFrac = 0.19;   // полуширина тела от ширины квада

float Hash2(float x, float y) { return frac(sin(x * 12.9898 + y * 78.233) * 43758.5453); }

float Noise(float x, float y)
{
    float ix = floor(x), iy = floor(y);
    float fx = x - ix, fy = y - iy;
    fx = fx * fx * (3.0 - 2.0 * fx);
    fy = fy * fy * (3.0 - 2.0 * fy);
    float a = Hash2(ix, iy), b = Hash2(ix + 1.0, iy);
    float c = Hash2(ix, iy + 1.0), d = Hash2(ix + 1.0, iy + 1.0);
    return lerp(lerp(a, b, fx), lerp(c, d, fx), fy);
}

float3 Tone(float i)
{
    float3 c = uColor;
    if (i < 0.5) return c * float3(0.16, 0.30, 0.55);   // глубина
    if (i < 1.5) return c * float3(0.38, 0.62, 0.86);   // тело
    if (i < 2.5) return c;                               // свет
    if (i < 3.5) return float3(0.78, 0.93, 1.0);         // блик
    return float3(0.95, 0.99, 1.0);                      // пена
}

float4 ColumnPS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 cells = max(uSizePx / PixelPx, 1.0);
    float2 cell = floor(uv * cells);
    float x = (cell.x + 0.5) * PixelPx - uSizePx.x * 0.5;   // px от оси
    float up = uSizePx.y - (cell.y + 0.5) * PixelPx;        // px от грунта
    float wx = floor((x + uWorldX) / PixelPx);
    float t = uTime;

    float colH = uSizePx.y / HeadRoom;
    float baseHW = uSizePx.x * WidthFrac;
    float top = uRise * colH * (1.0 - 0.75 * uFall);
    float thin = 1.0 - 0.55 * uFall;

    // ---------- тело и юбка ----------
    float wob = (Noise((sign(x) + 3.0) * 7.3, up / 22.0 - t * 5.0) - 0.5) * 7.0;
    float hw = baseHW * (1.0 - 0.28 * saturate(up / max(colH, 1.0))) * thin + wob;
    float skirt = saturate(1.0 - up / 26.0);
    hw += baseHW * 0.85 * skirt * skirt * saturate(uRise * 3.0) * thin;
    float edge = hw - abs(x);

    bool body = edge > 0.0 && up <= top && up >= 0.0;
    float tear = Noise(wx * 0.5, up / 14.0 - t * 2.0);
    body = body && tear > uFall * 1.15 - 0.15 * saturate(up / 40.0);

    // ---------- гребень: три комка пены ----------
    float capK = saturate(1.0 - uFall * 1.6) * saturate(uRise * 4.0 - 0.3);
    bool inCap = false;
    float capTone = 0.0;
    [unroll] for (int k = 0; k < 3; k++)
    {
        float ox = k == 0 ? -0.55 : (k == 1 ? 0.5 : 0.0);
        float oy = k == 0 ? 9.0 : (k == 1 ? 8.0 : 4.0);
        float r = k == 0 ? 0.62 : (k == 1 ? 0.66 : 0.72);
        float ph = t * 9.0 + k * 2.1;
        float rr = baseHW * r * (1.0 + 0.12 * sin(ph)) * capK;
        float cx = baseHW * ox * capK + sin(ph * 0.7) * 2.0;
        float cy = top - oy * capK;
        float2 dv = float2(x - cx, up - cy);
        float jit = (Hash2(floor(atan2(dv.y, dv.x) * 4.0), floor(t * 12.0) + k) - 0.5) * 3.0;
        if (rr > 2.0 && length(dv) < rr + jit)
        {
            inCap = true;
            float lit = dv.y / rr * 0.8 - dv.x / rr * 0.45;
            float pocket = step(0.8, Hash2(floor(dv.x / 4.0) + k * 13.0, floor(dv.y / 4.0) + floor(t * 6.0)));
            capTone = (lit > 0.05 ? 4.0 : (lit > -0.5 ? 3.0 : 2.0)) - pocket;
        }
    }

    // ---------- брызги над гребнем ----------
    float above = up - top;
    float sy = (up - t * 160.0) / 8.0;
    float gx = floor(x / 8.0), gy = floor(sy);
    float2 local = float2(frac(x / 8.0), frac(sy)) * 8.0;
    float2 dotPos = float2(Hash2(gx, gy + 7.0), Hash2(gx + 3.0, gy)) * 6.0;
    float dotSize = Hash2(gx + 9.0, gy + 2.0) > 0.7 ? 4.0 : 2.0;
    bool onDot = all(local >= dotPos) && all(local < dotPos + dotSize);
    float sprayLim = 46.0 * (1.0 - uFall) + 1.0;
    float sprayP = saturate(1.0 - above / sprayLim) * 0.55;
    bool spray = onDot && Hash2(gx + 31.0, gy) < sprayP && above > -4.0
        && abs(x) < baseHW * (1.1 + above / 40.0) && uRise > 0.3;

    if (!body && !inCap && !spray)
        return float4(0.0, 0.0, 0.0, 0.0);

    // ---------- тон тела: цилиндр, струи вверх, пена по кромке ----------
    float s = clamp(x / max(hw, 1.0), -1.0, 1.0);
    float flow = Noise(wx * 0.55, up / 26.0 - t * 9.0);
    float flow2 = Noise(wx * 1.3 + 40.0, up / 9.0 - t * 15.0);
    float tone = 1.2 + 0.9 * (1.0 - s * s);
    tone += (flow - 0.5) * 1.6 + step(0.78, flow2) * 0.9;
    float hl = (s + 0.5) / 0.16;
    tone += 1.3 * exp(-hl * hl);
    tone -= 0.8 * saturate(s - 0.55) / 0.45;
    tone = floor(clamp(tone, 0.0, 3.4));

    bool foamEdge = edge < PixelPx * (1.5 + 1.5 * skirt);
    bool bubble = Hash2(wx, floor((up - t * 120.0) / 2.0)) > 0.985 && edge > 4.0;
    if ((foamEdge && !inCap) || bubble)
        tone = 4.0;
    if (skirt > 0.45 && body)
    {
        float churn = Noise((abs(x) - t * 40.0) / 5.0, up / 4.0 + t * 3.0);
        tone = churn > 0.45 ? 4.0 : 3.0;
    }
    if (inCap)
        tone = capTone;
    if (spray && !body && !inCap)
        tone = 4.0;

    float alpha = tone >= 3.5 ? 0.95 : (tone >= 2.5 ? 0.9 : 0.8);
    alpha *= uOpacity * (1.0 - 0.35 * uFall);
    float3 color = Tone(tone);
    float glow = tone >= 3.5 ? 0.08 : 0.0;
    return float4(color * alpha + uColor * glow * uOpacity, alpha);
}

// ЛУЖА ЗАРЯДА посоха краба-мага (PoolPass): низкий кипящий горб воды на грунте, рябь бежит
// по грунту в стороны, сверху срываются капли кипения. Квад тот же: низ — поверхность.
// Горб занимает MoundFrac ширины квада на сторону, остальное — место под рябь.
//   uRise — заряд 0..1: горб выше, рябь чаще, кипит сильнее; на полном — пульсирует;
//   uFall — слив 0..1: горб оседает, плёнка рвётся, рябь гаснет.
// Тона те же, что у столба: столб бьёт из этой лужи. Прототип: Docs/art_refs/crab_staff/pool_proto.py
static const float MoundFrac = 0.27;

float4 PoolPS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 cells = max(uSizePx / PixelPx, 1.0);
    float2 cell = floor(uv * cells);
    float x = (cell.x + 0.5) * PixelPx - uSizePx.x * 0.5;
    float up = uSizePx.y - (cell.y + 0.5) * PixelPx;
    float wx = floor((x + uWorldX) / PixelPx);
    float ax = abs(x);
    float t = uTime;
    float power = saturate(uRise);
    float drain = saturate(uFall);
    float keep = 1.0 - drain;
    float full = step(0.999, power);

    float hw = uSizePx.x * MoundFrac;
    float reach = uSizePx.x * 0.5 - 2.0;

    // ---------- горб: купол, по нему бегут волны ----------
    float s = clamp(x / hw, -1.0, 1.0);
    float dome = sqrt(saturate(1.0 - s * s));
    float peak = (4.0 + 12.0 * power) * keep;
    peak += (sin(t * 7.0) * (0.5 + 1.5 * power) + full * sin(t * 19.0) * 1.5) * keep;
    float wave = (Noise(wx * 0.35 - t * 2.5, t * 1.7) - 0.5) * (2.0 + 5.0 * power) * keep;
    float surf = peak * dome + wave * sqrt(dome);
    bool mound = ax < hw && up < surf;

    // ---------- плёнка по грунту, на сливе рвётся ----------
    float filmW = hw * (1.2 + 0.25 * power);
    bool film = ax < filmW && up < 2.0 && Noise(wx * 0.5, t * 1.3 + 9.0) > drain * 1.25 - 0.15;

    // ---------- рябь: гребешки бегут от горба наружу ----------
    bool ripple = false;
    float rippleTone = 0.0;
    float speed = 2.0;   // темп постоянный: время общее, при растущем заряде фаза скакала бы
    [unroll] for (int k = 0; k < 3; k++)
    {
        float ph = frac(t * speed + k / 3.0);
        float r = hw * 0.9 + ph * (reach - hw * 0.9);
        float halfLen = 2.0 + 3.0 * (1.0 - ph);
        float dr = abs(ax - r);
        float tall = (ph < 0.4 && dr < 1.5) ? 4.0 : 2.0;
        bool on = power + 0.25 >= k * 0.33 && keep > 0.25 && ph < 0.85
            && Hash2(wx, floor(t * 8.0) + k) > 0.15 + 0.5 * ph;
        if (on && dr < halfLen && up < tall && !ripple)
        {
            ripple = true;
            rippleTone = ph < 0.45 ? 4.0 : 3.0;
        }
    }

    // ---------- капли кипения над горбом ----------
    float above = up - surf;
    float sy = (up - t * 70.0) / 6.0;
    float gx = floor(x / 6.0), gy = floor(sy);
    float2 local = float2(frac(x / 6.0), frac(sy)) * 6.0;
    float2 dotPos = float2(Hash2(gx, gy + 7.0), Hash2(gx + 3.0, gy)) * 4.0;
    bool onDot = all(local >= dotPos) && all(local < dotPos + 2.0);
    float prob = saturate(1.0 - above / (6.0 + 16.0 * power)) * (0.12 + 0.38 * power) * keep;
    bool spray = onDot && Hash2(gx + 31.0, gy) < prob && above > 0.0 && ax < hw * 0.8;

    if (!mound && !film && !ripple && !spray)
        return float4(0.0, 0.0, 0.0, 0.0);

    // ---------- тон горба: тело глубокое, свет сверху-слева, струи кружат ----------
    // (верхняя половина течёт вправо, нижняя влево — вода ходит по кругу)
    float depth = surf - up;
    float pk = max(peak, 1.0);
    float edgeH = hw * sqrt(saturate(1.0 - (up / pk) * (up / pk))) - ax;
    float tone = depth < 4.0 ? 2.0 : 1.0;
    float swirl = up > surf * 0.5 ? 1.0 : -1.0;
    float flow = Noise((x - swirl * t * 70.0) / 7.0 + swirl * 20.0, up / 3.0);
    tone += flow > 0.7 ? 1.0 : 0.0;
    float hl = (s + 0.45) / 0.18;
    tone += (exp(-hl * hl) > 0.5 && depth < 8.0) ? 1.0 : 0.0;
    tone -= (s > 0.55 && depth > 2.0) ? 1.0 : 0.0;
    tone = floor(clamp(tone, 0.0, 3.4));
    bool crest = depth < 2.0 && dome > 0.35;
    if (crest)
        tone = Noise(wx * 0.6 + t * 3.0, t * 5.0) > 0.6 - 0.35 * power ? 4.0 : 3.0;
    if (edgeH < 2.0 && !crest)
        tone = s < 0.0 ? 3.0 : 2.0;
    if (Hash2(wx, floor((up - t * 50.0) / 2.0)) > 0.975 - 0.03 * power && depth > 2.0 && edgeH > 2.0)
        tone = 4.0;

    if (!mound)
    {
        if (ripple)
            tone = rippleTone;
        else if (film)
            tone = Hash2(wx, floor(t * 4.0)) > 0.7 ? 3.0 : 2.0;
        else
            tone = 4.0;
    }

    float alpha = tone >= 3.5 ? 0.95 : (tone >= 2.5 ? 0.9 : 0.8);
    alpha *= uOpacity * (1.0 - 0.4 * drain);
    float3 color = Tone(tone);
    float glow = tone >= 3.5 ? 0.08 : 0.0;
    return float4(color * alpha + uColor * glow * uOpacity, alpha);
}

technique Technique1
{
    pass ColumnPass
    {
        PixelShader = compile ps_3_0 ColumnPS();
    }
    pass PoolPass
    {
        PixelShader = compile ps_3_0 PoolPS();
    }
}
