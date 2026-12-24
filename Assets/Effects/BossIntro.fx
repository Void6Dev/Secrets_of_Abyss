// fxc: /Op
// Заставка босса (Common/UI/BossIntro.cs), общая для всех боссов: цвета — параметры.
// Техника Frame — рамка кадра одним квадом на весь экран:
//   • чёрные полосы с рваной кромкой; наклон — ступенькой по столбцам, как у спрайта, не поворотом;
//   • вдоль кромки цветной клин: у тонкого конца полосы широкий, у толстого сходит на нет;
//   • в окне скользят косые штрихи: у полос густо, на боссе почти нет;
//   • под именем мазок тушью со щетиной на концах, из-под него выглядывает мазок цвета босса.
// Техника Letters — буквы и эмблема: в атласе не цвета, а номера красок (Docs/tools/boss_intro_font.py).
// Всё считается в арт-пикселях от центра экрана. Рисовать с AlphaBlend (premultiplied).

sampler uImage0 : register(s0);
sampler uImage1 : register(s1); // WaveNoise.png, wrap

float uTime;       // тики
float2 uScreen;    // экран, px
float uPixel;      // арт-пиксель, px
float2 uHalf;      // половина экрана, арт-пиксели (целые)
float uBar;        // толщина полосы посередине экрана, арт-пиксели
float uSlope;      // наклон кадра: вправо — вверх
float uTorn;       // 0 — кромка ровная, 1 — рваная
float uWedge;      // 0..1 — ширина цветного клина
float uHot;        // 0..1 — полосы залиты цветом босса (первые кадры удара)
float uStreaks;    // 0..1
float uGlide;      // путь штрихов, арт-пиксели
float uFlash;      // 0..1 — вспышка в окне
float4 uBrush;     // мазок: начало x, длина, середина s, полувысота
float2 uBrushRun;  // мазок: пройдено кистью 0..1, стёрто сзади 0..1
float3 uInk;
float3 uAccent;
float3 uAccentDark;
float3 uGold;

float3 uShine;     // краски букв
float3 uLight;
float3 uMid;
float3 uDark;

float Hash(float2 p)
{
    float3 q = frac(p.xyx * float3(0.1031, 0.1030, 0.0973));
    q += dot(q, q.yzx + 33.33);
    return frac((q.x + q.y) * q.z);
}

float N(float2 p)
{
    return tex2Dlod(uImage1, float4(p, 0, 0)).r;
}

// Мазок кистью: x — вдоль, s — поперёк. Пряди по две строки: у каждой свой вылет в начале и в конце,
// крайние короче средних, между ними просветы сухой щетины
float Brush(float2 q, float s, float4 b, float2 run, float seed)
{
    float across = (s - b.z) / b.w;
    if (abs(across) > 1.15)
        return 0;
    float row = floor((s - b.z) / 2.0);
    float hair = Hash(float2(row, seed));
    float lock = Hash(float2(floor(row / 4.0), seed + 7.0));
    float ragged = hair * 0.45 + lock * 0.55;
    float along = q.x - b.x;
    float bow = across * across * 26.0;
    float head = b.y * run.x - (ragged * 60.0 + bow) * step(run.x, 0.999);
    float tail = b.y * run.y - 40.0 + ragged * 58.0 + bow;
    // Край мазка гуляет: кисть вели с нажимом
    float wave = N(float2(floor(along / 3.0) * 0.009 + seed * 0.13, 0.37 + step(0, across) * 0.4));
    float inside = step(abs(across), 0.82 + 0.33 * wave) * step(tail, along) * step(along, head);
    // Просветы: чаще у начала мазка и по краям
    float dry = step(0.62, hair) * step(0.35, abs(across) + saturate(0.5 - along / 160.0));
    float gap = step(0.50, N(float2(floor(along / 4.0) * 0.006 + hair * 3.0, row * 0.17)));
    return inside * (1.0 - dry * gap);
}

float4 FramePS(float4 color : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 q = floor(uv * uScreen / uPixel) - uHalf;
    float s = q.y + floor(uSlope * q.x + 0.5);  // координата поперёк наклонённого кадра
    float side = s < 0 ? -1.0 : 1.0;
    float depth = abs(s);
    float edge = uHalf.y - uBar;
    float boil = floor(uTime / 7.0) % 3.0;      // рваный край «кипит» в три кадра, как рисованный

    float4 result = 0;

    // Окно: штрихи и вспышка
    float open = saturate(depth / max(edge, 1.0));
    float row = floor(s / 2.0);
    float lane = Hash(float2(row, 3.0));
    float speed = 0.6 + 1.6 * Hash(float2(row, 5.0));
    float len = 240.0 + 420.0 * Hash(float2(row, 9.0));
    float place = frac((q.x - uGlide * speed) / len + Hash(float2(row, 13.0)));
    float cut = 0.18 + 0.4 * Hash(float2(row, 17.0));
    float crowd = 1.0 - 0.34 * smoothstep(0.30, 1.0, open);
    float streak = step(crowd, lane) * step(place, cut) * uStreaks;
    float strong = step(0.5, Hash(float2(row, 21.0)));
    float3 streakTint = lerp(uAccent, uGold, strong);
    float streakAlpha = streak * (0.16 + 0.22 * open);
    result = float4(streakTint * streakAlpha, streakAlpha);
    float glare = uFlash * (0.35 + 0.65 * open);
    result = result * (1.0 - glare) + float4(lerp(uAccent, float3(1, 1, 1), 0.55) * glare, glare);

    // Клин босса и тонкая золотая линия перед ним
    float across = q.x * side / uHalf.x;        // -1 — тонкий конец полосы, 1 — толстый
    float wide = lerp(30.0, 3.0, saturate(across * 0.5 + 0.5)) * uWedge;
    float chip = floor(Hash(float2(floor(q.x / 5.0), side + boil)) * 2.0
        + N(float2(floor(q.x / 9.0) * 0.043, side * 0.3 + boil * 0.21)) * 4.0) * uTorn;
    float into = depth - edge + chip;           // >= 0 — внутри полосы
    float wedgeIn = into + wide;                // >= 0 — внутри клина
    if (uWedge > 0.01)
    {
        float rule = depth - edge + wide;           // ровная: рвётся только край полосы
        float gold = step(-7.0, rule) * step(rule, -5.5) * step(wedgeIn, -1.0);
        // Золотая линия не сплошная: к тонкому концу рвётся на штрихи
        gold *= step(0.30 - across * 0.35, N(float2(floor(q.x / 6.0) * 0.017 + side, 0.71)));
        result = lerp(result, float4(uGold, 1), gold * uWedge);
        if (wedgeIn >= 0)
        {
            float hatch = step(frac((q.x + s) / 9.0), 0.45) * step(6.0, wedgeIn);
            float3 tint = lerp(uAccent, uAccentDark, hatch * 0.75);
            result = float4(tint, 1);
        }
    }

    // Полоса
    if (into >= 0)
    {
        float3 bar = lerp(uInk, uAccentDark, 0.10 * step(into, 1.5) * uTorn);
        result = float4(lerp(bar, uAccent, uHot), 1);
    }

    // Мазок под именем
    if (uBrushRun.x > 0)
    {
        float4 under = float4(uBrush.x - 18.0, uBrush.y, uBrush.z - 6.0, uBrush.w);
        if (Brush(q, s, under, uBrushRun, 41.0) > 0.5)
            result = float4(uAccent, 1);
        if (Brush(q, s, uBrush, uBrushRun, 11.0) > 0.5)
            result = float4(uInk, 1);
    }

    return result;
}

float4 LettersPS(float4 color : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float4 tex = tex2D(uImage0, uv);
    float ink = floor(tex.r * 255.0 / 36.0 + 0.5); // 1 обводка, 2 толщина, 3 тень, 4 тело, 5 свет, 6 блик
    float3 paint = uInk;
    paint = ink > 1.5 ? uAccentDark : paint;
    paint = ink > 2.5 ? uDark : paint;
    paint = ink > 3.5 ? uMid : paint;
    paint = ink > 4.5 ? uLight : paint;
    paint = ink > 5.5 ? uShine : paint;
    // color.r — накал: ступенями, чтобы буква белела целыми красками
    float heat = floor(color.r * 4.0 + 0.5) / 4.0;
    paint = lerp(paint, float3(1, 1, 1), heat * step(1.5, ink));
    float alpha = step(0.5, tex.a) * color.a;
    return float4(paint * alpha, alpha);
}

technique Frame
{
    pass P0
    {
        PixelShader = compile ps_3_0 FramePS();
    }
}

technique Letters
{
    pass P0
    {
        PixelShader = compile ps_3_0 LettersPS();
    }
}
