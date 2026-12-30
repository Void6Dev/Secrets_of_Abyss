// Разлом грунта — ударная волна Короля-краба (KingCrabShockwave).
// Не столб, который едет, а сам грунт: у фронта из земли вздымаются каменные шипы и
// оседают позади. Шипы привязаны к МИРОВОЙ сетке, поэтому стоят на месте, а бежит
// только волна, которая их поднимает. Пиксели 2x2, цвет — грунт под волной; у основания
// фронта тёплая полоса: видно, где сейчас опасно. Позади хитбокса (передние HitDepth px)
// шипы гаснут в тёмную осыпь без светлой кромки: ранит только фронт, и это видно.
//
// Квад заякорен низом на поверхности. Рисовать в Immediate + AlphaBlend (premultiplied).

sampler uImage0 : register(s0); // текстура квада не читается
float uOpacity;
float uTime;
float uProgress;   // 0..1 жизнь волны: проявление и угасание
float3 uColor;     // цвет грунта
float2 uSizePx;    // размер квада в мировых px
float uWorldLeft;  // мировой X левого края квада
float uFront;      // мировой X фронта
float uDir;        // направление хода: +1 вправо, -1 влево

static const float PixelPx = 2.0;
static const float MaxHeight = 64.0;  // высота самого высокого шипа, px
static const float SpikeWidth = 20.0; // шаг шипов в ряду по мировой сетке, px; рядов два, второй сдвинут на полшага
static const float HitDepth = 34.0;   // = ширина хитбокса KingCrabShockwave: столько px за фронтом ранит

// Хеш без sin: на мировых координатах (десятки тысяч px) sin теряет точность
float Hash11(float p)
{
    p = frac(p * 0.1031);
    p *= p + 33.33;
    p *= p + p;
    return frac(p);
}

float4 RupturePS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 cells = max(uSizePx / PixelPx, 1.0);
    float2 cell = floor(uv * cells);
    float worldX = uWorldLeft + (cell.x + 0.5) * PixelPx; // столбец в мире
    float up = uSizePx.y - (cell.y + 0.5) * PixelPx;      // px над грунтом
    float behind = (uFront - worldX) * uDir;               // > 0 — позади фронта

    // Огибающая: впереди резкий подъём, позади — медленное оседание
    float envelope = smoothstep(-16.0, 2.0, behind) * exp(-max(behind - 6.0, 0.0) / 46.0);

    // Шип — каменный клык, наклонён по ходу волны: пологая спина, отвесный лоб. Ближний ряд
    // перекрывает дальний, дальний темнее
    float height = 0.0;
    float rnd = 0.0;
    float local = 0.0;
    float row = 0.0;
    for (int k = 0; k < 2; k++)
    {
        float x = worldX / SpikeWidth + 0.5 * k;
        float r = Hash11(floor(x) + 17.0 + 91.0 * k);
        float l = frac(x);
        l = lerp(1.0 - l, l, step(0.0, uDir));              // 0 — задняя сторона шипа
        float peak = 0.62 + 0.24 * r;
        float side = l < peak ? pow(l / peak, 1.35) : 1.0 - pow((l - peak) / (1.0 - peak), 0.7);
        float h = envelope * MaxHeight * (0.45 + 0.55 * r) * saturate(side) * (1.0 - 0.18 * k);
        float take = step(up, h) * step(height, up) + step(height, h) * step(up, h) * (1.0 - k);
        take = saturate(max(take, (1.0 - k)));
        row = lerp(row, k, take * step(up, h));
        rnd = lerp(rnd, r, take);
        local = lerp(local, l / peak, take);
        height = lerp(height, h, take);
    }

    // Осевший шип ниже 3 px не рисуем: иначе за волной тянулась бы ниточка в пиксель
    float solid = step(up, height) * step(3.0, height);

    // Тон ступенями: светлая кромка сверху, тень у земли и на дальней от света стороне
    // Осыпь за хитбоксом: темнее, без светлой кромки — читается как обломки, а не как угроза
    float rubble = smoothstep(HitDepth - 4.0, HitDepth + 14.0, behind);
    float shade = 0.62 + 0.38 * saturate(up / max(height, 1.0)) + 0.12 * (rnd - 0.5);
    shade += step(height - up, PixelPx * 1.5) * 0.25 * (1.0 - rubble);
    shade -= step(up, 4.0) * 0.18;
    shade -= step(1.0, local) * 0.2;                        // лоб шипа в тени
    shade += step(0.72, local) * step(local, 1.0) * 0.1;    // светлая грань у ребра
    shade -= row * 0.16;
    shade -= rubble * 0.3;
    shade = floor(saturate(shade) * 5.0 + 0.5) / 5.0 * 0.85 + 0.25;

    // Крошка над гребнем у самого фронта: отдельные пиксели, мерцают
    float crumb = step(0.985, Hash11(cell.x * 13.1 + cell.y * 3.3 + floor(uTime * 20.0) * 7.7))
                * step(up, height + 22.0) * step(0.5, envelope) * step(behind, 30.0) * (1.0 - solid);

    float alpha = saturate(solid + crumb);
    float3 rock = uColor * lerp(0.9, shade, solid);

    // Горячая кромка: у фронта шипы раскалены снизу — разлом светится изнутри, макушки остаются
    // камнем. Позади хитбокса жар гаснет вместе с опасностью. Тон ступенями, как у камня
    float heat = (1.0 - rubble) * saturate(1.0 - up / (height * 0.42 + 1.0)) * solid;
    heat = floor(heat * 2.0 + 0.5) / 2.0;
    float3 ember = lerp(float3(1.0, 0.34, 0.08), float3(1.0, 0.84, 0.46), heat);
    rock = lerp(rock, ember, saturate(heat * 1.1));

    // Тёплая полоса фронта у основания: эмиссия поверх, альфы не добавляет
    float glow = exp(-(behind - 4.0) * (behind - 4.0) / 260.0) * exp(-up / 20.0) * 1.25;
    glow *= step(up, max(height, 4.0)); // только на шипах и у самой земли: в воздухе стоял столб света

    float fade = smoothstep(0.0, 0.08, uProgress) * (1.0 - smoothstep(0.8, 1.0, uProgress)) * uOpacity;
    float3 color = rock * alpha + float3(1.0, 0.6, 0.2) * glow;
    return float4(color * fade, alpha * fade); // premultiplied под AlphaBlend
}

technique Technique1
{
    pass RupturePass
    {
        PixelShader = compile ps_3_0 RupturePS();
    }
}
