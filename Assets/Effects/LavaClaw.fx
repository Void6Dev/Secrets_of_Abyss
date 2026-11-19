// Когти Лавовой Тени: весь огонь оружия одним эффектом (LavaClawFx.cs).
//   SlashPass  — три раскалённых разреза и серп воздуха за ними;
//   BurstPass  — взрыв лавовой метки: клеймо когтей, звезда, шар и рваный фронт;
//   ImpactPass — искра попадания, вытянутая вдоль удара;
//   ScarPass   — ожог от когтей на теле врага;
//   DashPass   — след рывка: чёрная тень с лавовыми жилами и раскалённым ядром.
//
// Форма считается в мировых пикселях по сетке 2x2 (как спрайты), цвета — ступени палитры
// спрайта Когтей плюс белый накал, полупрозрачность — упорядоченным дизерингом. Поэтому
// эффект читается как нарисованный, а не как мягкое свечение поверх пиксель-арта.
//
// Квад заякорен на сетке, uPivot — опорная точка внутри него. Рисовать в Immediate +
// AlphaBlend (premultiplied): непрозрачный расплав и копоть вместе с аддитивным ореолом
// (rgb > 0 при a = 0) одним проходом.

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

static const float PixelPx = 2.0;
static const float Pi = 3.14159265;

// Палитра спрайта, от холодного к горячему; белый и бледно-жёлтый — накал сверх неё
static const float3 CDark = float3(50.0, 30.0, 34.0) / 255.0;
static const float3 CMaroon = float3(115.0, 23.0, 45.0) / 255.0;
static const float3 CCrimson = float3(180.0, 32.0, 42.0) / 255.0;
static const float3 CRed = float3(232.0, 28.0, 13.0) / 255.0;
static const float3 COrange = float3(250.0, 106.0, 10.0) / 255.0;
static const float3 CGold = float3(249.0, 163.0, 27.0) / 255.0;
static const float3 CPale = float3(255.0, 217.0, 102.0) / 255.0;
static const float3 CWhite = float3(255.0, 248.0, 214.0) / 255.0;

float3 Ramp(float t)
{
    float3 c = CDark;
    c = lerp(c, CMaroon, step(0.12, t));
    c = lerp(c, CCrimson, step(0.24, t));
    c = lerp(c, CRed, step(0.38, t));
    c = lerp(c, COrange, step(0.54, t));
    c = lerp(c, CGold, step(0.70, t));
    c = lerp(c, CPale, step(0.84, t));
    c = lerp(c, CWhite, step(0.93, t));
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

float2 ToLocal(float2 p)
{
    return float2(p.x * uRot.x - p.y * uRot.y, p.x * uRot.y + p.y * uRot.x);
}

// Безопасная степень: pow(0, y) на части видеокарт даёт NaN
float SafePow(float x, float y)
{
    return pow(max(x, 0.0001), y);
}

// Один разрез. x — температура (0 вне разреза), y — расстояние от оси в полуширинах, z — ореол
float3 Gash(float u, float r, float head, float behind, float cool, float baseR, float spacing, float width,
    float heavy, float k, float from, float to, float widthMul, float nseed)
{
    float s = (u - from) / (to - from);
    float vis = step(0.0, s) * step(s, 1.0) * step(u, head);
    float sc = saturate(s);

    float env = SafePow(saturate(sin(Pi * SafePow(sc, 0.72))), 0.6);
    float fan = 0.65 + 0.35 * sc;
    float centerR = baseR + k * spacing * fan;

    float edge = Noise(u * 0.55 + nseed + uSeed, nseed * 3.0);
    float w = width * widthMul * env * (0.70 + 0.60 * edge);
    w *= SafePow(smoothstep(0.0, 0.07, behind), 0.6);   // голова острая
    w = max(w, 0.01);

    float d = abs(r - centerR);
    float v = d / w;

    float heat = exp(-max(behind, 0.0) * lerp(1.7, 1.15, heavy));
    float coolHere = saturate(cool * (1.7 - 0.7 * saturate(u / max(head, 0.001))));
    float life = 1.0 - coolHere;

    float crack = Noise(u * 2.2 + nseed, r / 300.0 + uSeed);
    float t = (1.0 - v * v * v) * (0.46 + 0.62 * heat * SafePow(1.0 - coolHere, 0.7)) * (0.5 + 0.5 * life);
    t += (crack - 0.5) * 0.14;

    // Остывший разрез крошится
    float erode = Noise(u * 5.0 + nseed * 2.0, r / 70.0);
    t *= step(erode, (1.0 - SafePow(coolHere, 1.5)) * 1.1);
    t *= vis * step(v, 1.0);

    float glow = exp(-(d / (w + 9.0)) * (d / (w + 9.0))) * (0.25 + 0.75 * heat) * life * life * vis;
    return float3(max(t, 0.0), lerp(9.0, v, vis), glow);
}

float4 SlashPS(float2 uv : TEXCOORD0) : COLOR0
{
    float side = uA.x;      // ±1: куда идёт взмах
    float arc = uA.y;       // полураствор дуги, рад
    float head = uA.z;      // где сейчас коготь на дуге, 0..1
    float cool = uA.w;      // 0 пока идёт удар, 1 — остыл
    float reach = uB.x;
    float spacing = uB.y;
    float width = uB.z;     // полуширина разреза
    float heavy = uB.w;

    float2 cell = floor(uv * uSizePx / PixelPx);
    float2 q = ToLocal((cell + 0.5) * PixelPx - uPivot);
    float dither = Bayer4(cell);

    float r = length(q);
    float u = 0.5 - 0.5 * atan2(q.y, q.x) * side / arc;
    float behind = head - u;
    float inside = step(0.0, u) * step(u, head);
    float baseR = reach * (0.82 + 0.28 * sin(saturate(u) * Pi)) - 6.0;

    float3 color = float3(0.0, 0.0, 0.0);
    float alpha = 0.0;

    // Серп воздуха: масса взмаха, ярче к внешнему краю
    float rOut = baseR + spacing * 1.15 + 5.0;
    float rIn = rOut * 0.34;
    float radial = saturate((r - rIn) / (rOut - rIn));
    float outerCut = 1.0 - smoothstep(rOut - 3.0, rOut + 3.0, r);
    float streak = Noise(u * 0.9 + uSeed - frac(uTime * 0.8), r / 520.0);
    float tailFade = exp(-max(behind, 0.0) * lerp(5.5, 4.0, heavy));
    float ends = smoothstep(0.0, 0.1, u) * (1.0 - smoothstep(0.86, 1.0, u)) * smoothstep(0.0, 0.06, behind);
    float body = SafePow(radial, 2.2) * outerCut * tailFade * ends * inside;
    body *= (0.55 + 0.9 * streak) * SafePow(1.0 - cool, 1.5) * 1.25;
    float bodyQ = floor(min(body, 1.0) * 5.0 + dither * 0.999) / 5.0;
    color += Ramp(saturate(bodyQ * lerp(0.62, 0.8, heavy))) * saturate(bodyQ * 0.95) * step(0.001, bodyQ);

    // Три разреза: средний во всю дугу, крайние короче и смещены, как пальцы разной длины
    float3 a = Gash(u, r, head, behind, cool, baseR, spacing, width, heavy, -1.0, 0.12, 0.88, 0.86, 0.37);
    float3 b = Gash(u, r, head, behind, cool, baseR, spacing, width, heavy, 0.0, 0.0, 1.0, 1.15, 0.11);
    float3 c = Gash(u, r, head, behind, cool, baseR, spacing, width, heavy, 1.0, 0.2, 0.95, 0.9, 0.71);
    float temp = max(a.x, max(b.x, c.x));
    float nearest = min(a.y, min(b.y, c.y));
    float glow = max(a.z, max(b.z, c.z));

    // Гребень тяжёлого удара: тонкая дуга уходит наружу и истончается
    float shock = saturate((head - 0.55) / 0.45) * 0.45 + cool * 0.55;
    float shockR = rOut + 1.0 + shock * 46.0;
    float shockV = abs(r - shockR) / (3.2 * (1.0 - shock) + 1.0);
    float shockEnv = SafePow(saturate(sin(saturate(u) * Pi)), 0.8);
    float shockOn = heavy * step(0.55, head) * inside * step(shockV, 1.0) * step(shock * 0.8 + dither * 0.12, shockEnv);
    float shockT = (1.0 - shockV * shockV) * SafePow(1.0 - shock, 0.7) * 0.95;
    color = lerp(color, Ramp(saturate(shockT)), shockOn);
    alpha = max(alpha, shockOn);

    // Ореол ступенями
    float glowQ = floor(glow * 4.0 + dither * 0.999) / 4.0;
    color += Ramp(saturate(glowQ * 0.58)) * SafePow(glowQ, 1.2) * 0.75 * step(0.001, glowQ);

    // Обугленная кромка: разрез читается и на светлом фоне
    float charAmount = saturate((1.45 - nearest) / 0.45) * step(1.0, nearest) * (1.0 - cool * cool);
    float charOn = step(dither, charAmount * 0.82) * step(0.001, charAmount);
    color = lerp(color, CDark * 0.9, charOn);
    alpha = lerp(alpha, 0.85, charOn);

    // Расплав
    float molten = step(0.001, temp);
    color = lerp(color, Ramp(saturate(temp + (dither - 0.5) * 0.05)), molten);
    alpha = lerp(alpha, 1.0, molten);

    return float4(color, alpha) * uOpacity;
}

// Один гигантский разрез клейма: температура внутри, 0 снаружи
float RakeLine(float2 q, float k, float off, float len, float rake, float appear)
{
    float ll = len * appear;
    float sa = saturate(1.0 - abs(q.x + 0.1 * k) / max(ll, 0.001));
    float w = 0.095 * SafePow(sa, 0.7);
    float d = abs(q.y - off - q.x * 0.06 * k);
    float v = d / max(w, 0.001);
    return step(d, w) * (1.0 - v * v) * (0.55 + 0.75 * rake);
}

float4 BurstPS(float2 uv : TEXCOORD0) : COLOR0
{
    float t = uA.x;            // 0..1, жизнь взрыва
    float radius = uA.y;       // настоящий радиус поражения, px
    float intensity = uA.z;

    float2 cell = floor(uv * uSizePx / PixelPx);
    float2 p = (cell + 0.5) * PixelPx - uPivot;
    float dither = Bayer4(cell);

    float r = length(p) / radius;
    float au = atan2(p.y, p.x) / (2.0 * Pi);
    float grow = 1.0 - SafePow(1.0 - t, 3.2);

    float nA = Noise(au * 2.0 + uSeed, 0.31 + uSeed * 0.3);
    float nB = Noise(au * 3.0 + uSeed * 1.7, r * 0.33 - t * 0.5);
    float nC = Noise(p.x / radius * 0.19 + uSeed, p.y / radius * 0.19 - t * 0.25);

    // Огненный шар: к концу выгорает изнутри
    float front = grow * 0.92;
    float edge = front + (nB - 0.55) * 0.42 * grow;
    float fill = saturate((edge - r) / max(front * 0.85, 0.02));
    float hollowR = SafePow(saturate((t - 0.22) / 0.78), 1.4) * front * 1.04;
    float hollow = smoothstep(hollowR - 0.14, hollowR + 0.1, r + (nC - 0.5) * 0.3);
    float temp = SafePow(fill, 0.55) * hollow * step(r, edge);
    temp *= 1.0 - 0.80 * SafePow(t, 1.25);
    temp += (nC - 0.5) * 0.25 * step(0.0001, temp);
    temp = lerp(0.0, temp + (dither - 0.5) * 0.06, step(0.0001, temp));

    // Звёздный всплеск в первые кадры
    float starLen = (0.30 + SafePow(nA, 2.4)) * saturate(t / 0.12) * (1.0 - saturate((t - 0.08) / 0.3)) * (1.0 + 0.35 * intensity);
    float starT = saturate(1.05 - r / max(starLen, 0.01)) * 0.5 + 0.55;
    temp = lerp(temp, max(temp, starT), step(r, starLen));

    // Фронт: тонкий, рваный
    float ringR = (1.0 - SafePow(1.0 - t, 2.6)) * 1.12;
    float ringW = 0.095 * (1.0 - t) + 0.016;
    float ringV = abs(r + (nA - 0.5) * 0.05 - ringR) / ringW;
    float gap = Noise(au * 4.0 + uSeed * 0.7, 0.77 + t * 0.2);
    float ringOn = step(ringV, 1.0) * step(0.33 + 0.45 * t, gap);
    float ringT = (1.0 - ringV * ringV * 0.5) * (1.0 - t * 0.85);
    temp = lerp(temp, max(temp, ringT), ringOn);

    // Клеймо: три гигантских разреза по последнему удару
    float rake = saturate(1.0 - t / 0.42);
    float appear = SafePow(saturate(t / 0.07), 0.6);
    float2 q = ToLocal(p) / radius;
    float rakeT = max(RakeLine(q, -1.0, -0.24, 0.92, rake, appear),
        max(RakeLine(q, 0.0, 0.0, 1.22, rake, appear), RakeLine(q, 1.0, 0.24, 1.0, rake, appear)));
    temp = max(temp, rakeT * step(0.0001, rake));

    float3 color = float3(0.0, 0.0, 0.0);
    float alpha = 0.0;
    float molten = step(0.03, temp);

    // Мягкий жар вокруг, ступенями
    float heatFall = r / (0.65 + 0.8 * grow);
    float heat = exp(-heatFall * heatFall) * SafePow(1.0 - t, 1.6);
    float heatQ = floor(heat * 5.0 + dither * 0.999) / 5.0;
    color += Ramp(saturate(heatQ * 0.6)) * SafePow(heatQ, 1.1) * 0.7 * step(0.001, heatQ) * (1.0 - molten);

    // Копоть на излёте
    float soot = saturate((t - 0.45) / 0.55) * (1.0 - saturate((t - 0.82) / 0.18)) * saturate(1.0 - abs(r - grow * 0.82) / 0.28);
    float sootOn = step(dither * 0.9 + 0.08, soot * (0.6 + 0.8 * nC)) * (1.0 - molten);
    color = lerp(color, CDark * 0.75, sootOn);
    alpha = lerp(alpha, 0.8, sootOn);

    color = lerp(color, Ramp(saturate(temp)), molten);
    alpha = lerp(alpha, saturate(0.35 + temp * 1.6), molten);

    return float4(color, alpha) * uOpacity;
}

// Ромб: > 0 внутри, 1 в центре
float Diamond(float x, float y, float len, float halfWidth)
{
    return 1.0 - (abs(x) / max(len, 0.01) + abs(y) / max(halfWidth, 0.01));
}

float4 ImpactPS(float2 uv : TEXCOORD0) : COLOR0
{
    float t = uA.x;        // 0..1, жизнь искры
    float size = uA.y;     // длина главного луча, px

    float2 cell = floor(uv * uSizePx / PixelPx);
    float2 q = ToLocal((cell + 0.5) * PixelPx - uPivot);
    float g = 1.0 - SafePow(1.0 - t, 2.4);
    float thin = SafePow(1.0 - t, 0.9);
    float r = length(q);

    // Длинный луч вдоль удара, короткий поперёк, тонкие диагонали
    float d = Diamond(q.x, q.y, size * g, size * 0.2 * thin + 1.0);
    d = max(d, Diamond(q.y, q.x, size * 0.5 * g, size * 0.13 * thin + 1.0));
    float dx = (q.x - q.y) * 0.7071;
    float dy = (q.x + q.y) * 0.7071;
    d = max(d, Diamond(dx, dy, size * 0.36 * g, size * 0.06 * thin + 1.0));
    d = max(d, Diamond(dy, dx, size * 0.36 * g, size * 0.06 * thin + 1.0));

    // Ближе к концу серединка выгорает
    float hole = step(t * t * size * 0.6, r);
    float on = step(0.0001, d) * hole;
    float temp = saturate(d * 1.8 + 0.25) * (1.2 - 0.9 * t);

    // Тонкое кольцо только в первые кадры
    float ringOn = step(t, 0.22) * step(abs(r - g * size * 0.5), PixelPx);

    float3 color = Ramp(saturate(0.8 - t)) * ringOn;
    float alpha = ringOn;
    color = lerp(color, Ramp(saturate(temp)), on);
    alpha = max(alpha, on);
    return float4(color, alpha) * uOpacity;
}

float ScarLine(float2 q, float k, float len, float spacing, float width, float heat)
{
    float offs = k * spacing + q.x * 0.12 * k;
    float sa = saturate(1.0 - abs(q.x + k * 2.0) / max(len, 0.01));
    float edge = Noise(q.x / 90.0 + uSeed + k * 0.3, uSeed * 2.0);
    float w = width * SafePow(sa, 0.6) * (0.75 + 0.5 * edge);
    float v = abs(q.y - offs) / max(w, 0.01);
    return step(v, 1.0) * step(0.0001, sa) * (1.0 - v * v * 0.7) * (0.3 + 0.75 * heat);
}

float4 ScarPS(float2 uv : TEXCOORD0) : COLOR0
{
    float heat = uA.x;      // 1 — свежий, 0 — едва тлеет
    float len = uA.y;       // полудлина среднего штриха, px
    float spacing = uA.z;
    float width = uA.w;

    float2 cell = floor(uv * uSizePx / PixelPx);
    float2 q = ToLocal((cell + 0.5) * PixelPx - uPivot);
    float dither = Bayer4(cell);

    float temp = max(ScarLine(q, -1.0, len * 0.8, spacing, width, heat),
        max(ScarLine(q, 0.0, len, spacing, width, heat), ScarLine(q, 1.0, len * 0.72, spacing, width, heat)));

    // Жар вокруг ожога — только у свежего
    float fall = length(q / float2(len + 6.0, spacing * 2.0 + 6.0));
    float glow = saturate(1.0 - fall) * heat;
    float glowQ = floor(glow * 3.0 + dither * 0.999) / 3.0;
    float3 color = Ramp(saturate(glowQ * 0.55)) * glowQ * 0.6 * step(0.001, glowQ);

    float on = step(0.0001, temp);
    color = lerp(color, Ramp(saturate(temp)), on);
    return float4(color, on) * uOpacity;
}

float4 DashPS(float2 uv : TEXCOORD0) : COLOR0
{
    float len = uA.x;       // длина пути, px
    float head = uA.y;      // докуда дошла голова, 0..1
    float cool = uA.z;      // 0 — горит, 1 — истлел

    float2 cell = floor(uv * uSizePx / PixelPx);
    float2 q = ToLocal((cell + 0.5) * PixelPx - uPivot);
    float dither = Bayer4(cell);
    float time = frac(uTime * 0.5);   // множители шума ниже целые: на переходе frac шум не дёргается

    float along = q.x / len;
    float behind = head - along;
    float inside = step(0.0, along) * step(along, head);
    float coolHere = saturate(cool * (1.6 - 0.6 * along));

    // Тело тени: острое у старта и у головы, край рвётся своим шумом с каждой стороны
    float env = SafePow(saturate(along / 0.1), 0.6) * SafePow(saturate(behind / 0.09 + 0.06), 0.5);
    float edgeA = Noise(q.x / 300.0 + uSeed - time, 0.2 + uSeed);
    float edgeB = Noise(q.x / 300.0 + uSeed * 2.0 - time, 0.7);
    float halfWidth = (11.0 + 13.0 * lerp(edgeB, edgeA, step(q.y, 0.0))) * env * (1.0 - 0.45 * coolHere);
    float v = abs(q.y) / max(halfWidth, 0.01);

    float smoke = Noise(q.x / 170.0 + uSeed - time * 2.0, q.y / 120.0 + uSeed);
    float shadowAmount = (1.0 - v) * 1.3 + (smoke - 0.5) * 0.9;
    float shadowOn = step(SafePow(coolHere, 1.4) * 1.6 + dither * 0.25, shadowAmount) * inside * step(v, 1.0);

    float heat = exp(-max(behind, 0.0) * 2.3) * SafePow(1.0 - coolHere, 0.8);

    // Лавовые жилы: изолиния шума внутри тени
    float vn = Noise(q.x / 90.0 + uSeed * 3.0, q.y / 64.0 - time);
    float vein = 1.0 - abs(vn - 0.52) / 0.07;
    float veinOn = step(0.0001, vein) * shadowOn;
    float veinT = saturate(vein) * (0.4 + 0.75 * heat) * step(v, 0.9);

    // Раскалённое ядро
    float coreW = (2.6 + 3.2 * heat * env) * (1.0 - coolHere);
    float wobble = Noise(q.x / 60.0 + uSeed, 0.45);
    float coreV = abs(q.y + (wobble - 0.5) * 8.0) / max(coreW, 0.01);
    float coreOn = step(coreV, 1.0) * inside * step(0.02, env);
    float coreT = (1.0 - coreV * coreV) * (0.55 + 0.6 * heat);

    float temp = max(veinT * veinOn, coreT * coreOn);
    float molten = step(0.02, temp);

    float3 color = CDark * 0.55 * shadowOn;
    float alpha = 0.92 * shadowOn;
    color = lerp(color, Ramp(saturate(temp + (dither - 0.5) * 0.05)), molten);
    alpha = lerp(alpha, 1.0, molten);

    float haloFall = abs(q.y) / 20.0;
    float halo = exp(-haloFall * haloFall) * heat * inside * env;
    float haloQ = floor(halo * 4.0 + dither * 0.999) / 4.0;
    color += Ramp(saturate(haloQ * 0.55)) * haloQ * 0.7 * step(0.001, haloQ) * step(alpha, 0.001);

    return float4(color, alpha) * uOpacity;
}

technique Technique1
{
    pass SlashPass
    {
        PixelShader = compile ps_3_0 SlashPS();
    }
    pass BurstPass
    {
        PixelShader = compile ps_3_0 BurstPS();
    }
    pass ImpactPass
    {
        PixelShader = compile ps_3_0 ImpactPS();
    }
    pass ScarPass
    {
        PixelShader = compile ps_3_0 ScarPS();
    }
    pass DashPass
    {
        PixelShader = compile ps_3_0 DashPS();
    }
}
