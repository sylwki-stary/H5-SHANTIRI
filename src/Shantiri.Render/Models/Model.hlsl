// Wzory koloru modeli. H5-Render: docs/pseudocode/shaders.md §4, docs/pseudocode/lighting.md §3 i §4.
// Każdy wierzchołek ma dwa kolory, "w słońcu" i "w cieniu", a wybiera między nimi mapa cienia.

float4 ViewProjection[4] : register(c0);
float3 Eye : register(c4);
float3 ToSun : register(c5);
float3 Ambient : register(c6);
float3 Light : register(c7);          // nadwyżka ponad Ambient, tak jak trzy następne
float3 Shade : register(c8);
float3 IncidentShadow : register(c9);
float3 Back : register(c10);          // światło na ścianie odwróconej od słońca
float4 MaterialColor : register(c11); // w = 1: materiał świeci sam

// Światła efektów. Część ruszana kośćmi ma jeden wspólny kierunek światła, a sztywna osobny dla każdego wierzchołka.
float4 LitPart : register(c12);       // środek części i ćwierć kwadratu jej promienia, a przy sztywnej w = -1
float4 PointPlaces[16] : register(c13); // w: odwrotność kwadratu zasięgu
float4 PointColors[16] : register(c29); // sześciany kolorów

float4 ShadowU : register(c45);       // rzut na mapę cienia
float4 ShadowV : register(c46);
float ShadowHeightScale : register(c47);
float4 Sway : register(c48);          // kołysanie: razem z drugą współrzędną tekstury daje przesunięcie w poziomie
float4 VertexOptions : register(c49); // x = 1: liczy się krycie wierzchołków; y: powiększenie obrazu; z = 1: przybój; w: zegar przyboju od 0 do 1
float4 Fog : register(c50);           // mgła: czynnik i dodatek dla odległości, a potem dla wysokości
float4 Place[3] : register(c51);      // miejsce części na scenie
float NormalScale : register(c54);    // przywraca normalnym długość 1, gdy część jest powiększona

struct Input
{
    float3 position : POSITION;
    float3 normal : NORMAL;
    float2 uv : TEXCOORD0;
    float2 uv2 : TEXCOORD1;
    float4 color : COLOR0;
};

struct Pixel
{
    float2 uv : TEXCOORD0;
    float2 uv2 : TEXCOORD1;
    float3 lit : TEXCOORD2;
    float4 shade : TEXCOORD3;         // w: krycie wierzchołka
    float3 normal : TEXCOORD4;
    float3 halfway : TEXCOORD5;
    float3 shadow : TEXCOORD6;        // miejsce na mapie cienia i własna wysokość
    float3 screen : TEXCOORD7;        // położenie na ekranie przed podzieleniem przez z
    float seen : TEXCOORD8;           // ile widać przez mgłę, od 0 do 1
};

struct Output
{
    float4 position : POSITION;
    Pixel pixel;
};

// H5-Render: docs/pseudocode/lighting.md §4, VA 00CF9880 (siła światła) i 00CF8F30 (kolory dodają się jako sześciany)
float3 FindPointLight(float3 position, float3 normal)
{
    float3 sum = 0;
    for (int i = 0; i < 16; i++)
    {
        float3 delta = PointPlaces[i].xyz - (LitPart.w < 0 ? position : LitPart.xyz);
        float square = dot(delta, delta);
        float u = (square + max(LitPart.w, 0)) * PointPlaces[i].w;
        float strength = 0.25 * max(0, 1 - u) / (64 * u + 0.25);
        sum += PointColors[i].rgb * (strength * max(0, dot(normal, delta / sqrt(max(square, 0.000001)))));
    }
    return sum;
}

float3 AddPointLight(float3 color, float3 light)
{
    return pow(saturate(color * color * color + light), 1.0 / 3);
}

float3 FindPlace(Input v)
{
    float4 p = float4(v.position, 1);
    return float3(dot(Place[0], p), dot(Place[1], p), dot(Place[2], p)) + float3(dot(Sway.xy, v.uv2), dot(Sway.zw, v.uv2), 0);
}

// Decyduje gęstsza z dwóch mgieł. H5-Render: docs/pseudocode/particle-shading.md §3, VA 009ADD40
float FindSeen(float distance, float height)
{
    return max(0, min(distance * Fog.x + Fog.y, height * Fog.z + Fog.w));
}

float3 FindShadowPlace(float3 position)
{
    // Pod poziomem zero mapa nie ma już wysokości, więc bez obcięcia wszystko byłoby tam w cieniu.
    return float3(dot(ShadowU, float4(position, 1)), dot(ShadowV, float4(position, 1)), saturate(position.z * ShadowHeightScale));
}

Output FindVertex(Input v, float3 pointLight)
{
    Output o;
    float4 p = float4(v.position, 1);
    o.position = float4(dot(ViewProjection[0], p), dot(ViewProjection[1], p), dot(ViewProjection[2], p), dot(ViewProjection[3], p));
    o.position.xy *= VertexOptions.y;
    o.pixel.screen = o.position.xyw;
    o.pixel.seen = FindSeen(o.position.w, v.position.z);
    o.pixel.shadow = FindShadowPlace(v.position);
    o.pixel.uv = v.uv;
    o.pixel.uv2 = v.uv2;

    float d = dot(v.normal, ToSun);
    float3 lit = saturate(Ambient + Light * max(d, 0) + Back * max(-d, 0));
    float3 shadow = saturate(Ambient + IncidentShadow * max(d, 0) + Shade * max(-d, 0));
    // 0.25 to tekstura bez zmian, bo wynik jest mnożony przez 4.
    lit = lerp(lit, 0.25, MaterialColor.w) * v.color.rgb;
    shadow = lerp(shadow, 0.25, MaterialColor.w) * v.color.rgb;
    if (any(pointLight))
    {
        lit = AddPointLight(lit, pointLight);
        shadow = AddPointLight(shadow, pointLight);
    }
    o.pixel.lit = lit * MaterialColor.rgb;
    o.pixel.shade = float4(shadow * MaterialColor.rgb, lerp(1, v.color.a, VertexOptions.x));
    o.pixel.normal = v.normal;
    o.pixel.halfway = normalize(Eye - v.position) + ToSun;
    return o;
}

// Fala wchodzi na brzeg i cofa się. Druga liczba tekstury niesie przesunięcie fali w czasie i jedynkę na krawędzi, która się przesuwa.
// Założenie: krycie fali mnoży się przez krycie wierzchołka, bo tylko wtedy pasek zanika na końcach.
// H5-Render: docs/pseudocode/water-sky.md §6, VA 00896890, program VS57
Input MoveSurf(Input v)
{
    float edge = step(1, v.uv.y);
    float time = frac(v.uv.y + VertexOptions.w);
    float back = (2 * time - 1) * (2 * time - 1);
    v.position.xy += v.uv2 * (time < 0.5 ? edge * (1 - back) : edge - 0.5 * back);
    v.color.a *= 1 - back;
    v.uv = float2(2 * frac(v.uv.x), step(1.5, floor(v.uv.x)));
    return v;
}

Input Move(Input v)
{
    if (VertexOptions.z > 0)
        v = MoveSurf(v);
    v.position = FindPlace(v);
    v.normal = NormalScale * float3(dot(Place[0].xyz, v.normal), dot(Place[1].xyz, v.normal), dot(Place[2].xyz, v.normal));
    return v;
}

Output Vertex(Input v)
{
    return FindVertex(Move(v), 0);
}

Output VertexWithLights(Input v)
{
    v = Move(v);
    return FindVertex(v, FindPointLight(v.position, v.normal) * (1 - MaterialColor.w));
}

sampler2D Texture : register(s0);
sampler2D Extra : register(s1);       // Bump, Detail, Gloss albo Mirror: gra używa naraz tylko jednej
sampler2D Shadows : register(s2);
sampler2D Reflection : register(s3);  // scena odbita w wodzie
samplerCUBE Environment : register(s4);
sampler2D Lightmap : register(s5);    // gotowe światło sceny
sampler2D CloudShadows : register(s6);
float4 GlossWeights : register(c0);
float3 GlossColor : register(c1);
float DetailScale : register(c2);
float Opacity : register(c3);         // krycie części, zmienia je animacja
float4 Motion : register(c4);         // obrót tekstury (cosinus, sinus), a po nim przesunięcie
float3 SunSide : register(c5);        // kierunek do słońca, ten sam co ToSun
float2 MirrorStrength : register(c6); // DielMirror i MetalMirror
float4 FogColor : register(c7);       // w = 1: część znika we mgle
float3 PartColor : register(c8);      // to samo co MaterialColor i Ambient, dla gotowego światła
float3 PartAmbient : register(c9);
float4 CloudPlace : register(c10);    // powiększenie i przesunięcie chmur na mapie cienia

float2 Move(float2 uv)
{
    return float2(uv.x * Motion.x - uv.y * Motion.y, uv.x * Motion.y + uv.y * Motion.x) + Motion.zw;
}

// Miękki cień: środek i osiem punktów wokół niego. H5-Render: docs/engine/09b-material-setup.md §3, VA 00896500
static const float3 ShadowOffsets[9] =
{
    float3(0, 0, 0), float3(0.001, 0, 0), float3(-0.001, 0, 0), float3(0, 0.001, 0), float3(0, -0.001, 0),
    float3(0.000707, 0.000707, 0), float3(-0.000707, 0.000707, 0), float3(0.000707, -0.000707, 0), float3(-0.000707, -0.000707, 0)
};

// Poza mapą nie ma cienia. Kolor na niej to przezroczystość, a krycie to wysokość tego, co rzuca cień.
float4 ReadShadow(float2 place)
{
    return lerp(float4(1, 1, 1, 0), tex2Dlod(Shadows, float4(place, 0, 0)), all(abs(place - 0.5) < 0.5) ? 1 : 0);
}

// Chmury mnożą kolor mapy cienia, a jej wysokości nie zmieniają. Ich obraz leży na mapie na krzyż: pierwsza współrzędna biegnie wzdłuż V.
// H5-Render: docs/engine/10b-device-code.md, VA 00A46910 (PS36, VS7); docs/pseudocode/shadows.md §1, VA 00C463BA
float3 ReadTransparency(float2 place)
{
    return ReadShadow(place).rgb * tex2D(CloudShadows, place.yx * CloudPlace.xy + CloudPlace.zw).rgb;
}

float FindBlocked(Pixel p)
{
    float sum = 0;
    for (int i = 0; i < 9; i++)
        sum += step(5.0 / 1024, ReadShadow(p.shadow.xy + ShadowOffsets[i].xy).a - p.shadow.z);
    return sum / 9;
}

float3 Pick(Pixel p, float3 shade, float3 lit)
{
    return lerp(lerp(shade, lit, ReadTransparency(p.shadow.xy)), shade, FindBlocked(p));
}

float4 Shine(Pixel p, float4 t)
{
    return float4(Pick(p, saturate(4 * p.shade.rgb * t.rgb), saturate(4 * p.lit * t.rgb)), t.a * p.shade.a * Opacity);
}

float4 FindPlain(Pixel p)
{
    return Shine(p, tex2D(Texture, Move(p.uv)));
}

float4 FindBump(Pixel p)
{
    return Shine(p, tex2D(Texture, Move(p.uv)) * tex2D(Extra, p.uv2));
}

float4 FindDetail(Pixel p)
{
    return 2 * tex2D(Extra, p.uv * DetailScale) * FindPlain(p);
}

float4 FindGloss(Pixel p)
{
    float a = pow(max(dot(normalize(p.normal), normalize(p.halfway)), 0.0001), 8);
    float k = dot(GlossWeights.xyz, float3(a, a * a, a * a * a * a));
    float4 t = tex2D(Texture, Move(p.uv));
    float3 shade = saturate(4 * p.shade.rgb * t.rgb);
    float3 lit = saturate(4 * p.lit * t.rgb) + k * tex2D(Extra, Move(p.uv)).rgb * GlossColor;
    // Cień i słońce są tu zamienione miejscami względem Pick. Tak liczą oba programy z gry.
    float3 color = lerp(lit, lerp(lit, shade, ReadTransparency(p.shadow.xy)), FindBlocked(p));
    return float4(color * saturate(4 * (p.shade.r + p.shade.g + p.shade.b)), t.a * p.shade.a * Opacity);
}

// Odbicie otoczenia. H5-Render: docs/pseudocode/shaders.md §5, programy VS42, PS44 (osobny przebieg) i VS43, PS13 (przezroczysty)
float4 FindMirror(Pixel p)
{
    float3 normal = normalize(p.normal);
    float3 toEye = normalize(p.halfway - SunSide);
    float side = dot(normal, toEye);
    float4 seen = texCUBE(Environment, 2 * side * normal - toEye) * tex2D(Extra, Move(p.uv));
    return float4(seen.rgb, saturate((MirrorStrength.x * pow(1 - saturate(side), 4) + MirrorStrength.y) * Opacity * seen.a));
}

float4 FindTransparentMirror(Pixel p)
{
    float4 color = FindPlain(p);
    float4 seen = FindMirror(p);
    return float4(lerp(color.rgb, seen.rgb, seen.a), lerp(color.a, 1, seen.a));
}

// H5-Render: docs/pseudocode/water-sky.md §7, VA 00897C30. Mgły wojny tu nie ma.
float4 FindClouds(Pixel p)
{
    return tex2D(Texture, Move(p.uv)) * Opacity;
}

// H5-Render: docs/pseudocode/water-sky.md §7, VA 00896C00
float4 FindSky(Pixel p)
{
    float4 t = tex2D(Texture, Move(p.uv));
    return float4(t.rgb, t.a * Opacity);
}

// Woda M_WATER z drugą warstwą koloru. H5-Render: docs/pseudocode/water-sky.md §5, VA 00896750
float4 FindLayeredWater(Pixel p)
{
    float4 t = tex2D(Texture, Move(p.uv));
    float4 b = tex2D(Extra, p.uv2);
    return float4(lerp(t.rgb, b.rgb, b.a), t.a * p.shade.a * Opacity);
}

// Tafla z odbiciem. O jego udziale decyduje krycie tekstury. H5-Render: docs/pseudocode/water-sky.md §4, VA 008988B0
float4 FindReflectingWater(Pixel p)
{
    float4 t = tex2D(Texture, Move(p.uv));
    float3 n = tex2D(Extra, Move(p.uv)).rgb * 2 - 1;
    float2 place = 0.5 + 0.5 * p.screen.xy / p.screen.z;
    float3 seen = tex2D(Reflection, place * (n.z + 0.1 * n.xy)).rgb;
    return float4(lerp(t.rgb, seen, t.a), p.shade.a * MirrorStrength.x * Opacity);
}

// Przejście między warstwami gruntu. H5-Render: docs/pseudocode/water-sky.md §9, VA 00896A70
float4 FindTerrain(Pixel p)
{
    float4 t = tex2D(Texture, Move(p.uv));
    return float4(Shine(p, t).rgb * tex2D(Extra, p.uv2).rgb, saturate(4 * (t.a + 2 * p.shade.a - 1.375)) * Opacity);
}

// Gotowe światło zamiast zwykłego tła. H5-Render: docs/pseudocode/lighting.md §9 (UV2), docs/pseudocode/shaders.md §4 (PS17, PS18, PS63)
Pixel AddLightmap(Pixel p)
{
    // Plik ma współrzędne s16, które program dzieli przez 2048, a tutaj potrzebne jest s16 / 65536 + 0,5.
    float3 light = tex2D(Lightmap, p.uv2 / 32 + 0.5).rgb * PartColor - PartAmbient;
    p.lit += light;
    p.shade.rgb += light;
    return p;
}

float4 FindLightmapped(Pixel p)
{
    p = AddLightmap(p);
    p.shade.rgb = p.lit; // Cienie są już w obrazie, więc mapa cienia nic tu nie zmienia.
    // Krycie zanikającej części jest tylko w kolorze, więc część zasłania tło od początku i rozjaśnia się od czerni.
    // H5-Render: docs/pseudocode/materials.md („Jak wygląda część w trakcie zanikania”), program PS17
    float4 t = tex2D(Texture, Move(p.uv));
    return float4(Shine(p, t).rgb, t.a);
}

// Podgląd bez tekstur: jednolity kolor, a z tekstury zostaje samo krycie, więc dziury są tam, gdzie w grze. To nie jest wzór z gry.
// Odcień jest taki, żeby w świetle gry powierzchnia była jasnoszara, a nie biała.
static const float3 BarePaint = 0.55;

float4 FindBare(Pixel p)
{
    return Shine(p, float4(BarePaint, tex2D(Texture, Move(p.uv)).a));
}

float4 FindBareLightmapped(Pixel p)
{
    p = AddLightmap(p);
    p.shade.rgb = p.lit;
    return float4(Shine(p, float4(BarePaint, 1)).rgb, tex2D(Texture, Move(p.uv)).a);
}

float4 FindBareTerrain(Pixel p)
{
    float4 t = tex2D(Texture, Move(p.uv));
    return float4(Shine(p, float4(BarePaint, 1)).rgb, saturate(4 * (t.a + 2 * p.shade.a - 1.375)) * Opacity);
}

// Mgła zmienia sam kolor. H5-Render: docs/pseudocode/materials.md (mieszanie i mgła), VA 009ADE70
float4 AddFog(Pixel p, float4 color)
{
    return float4(lerp(color.rgb, FogColor.rgb, FogColor.w * (1 - saturate(p.seen))), color.a);
}

float4 Plain(Pixel p) : COLOR0 { return AddFog(p, FindPlain(p)); }
float4 Bump(Pixel p) : COLOR0 { return AddFog(p, FindBump(p)); }
float4 Detail(Pixel p) : COLOR0 { return AddFog(p, FindDetail(p)); }
float4 Gloss(Pixel p) : COLOR0 { return AddFog(p, FindGloss(p)); }
float4 Mirror(Pixel p) : COLOR0 { return AddFog(p, FindMirror(p)); }
float4 TransparentMirror(Pixel p) : COLOR0 { return AddFog(p, FindTransparentMirror(p)); }
float4 Clouds(Pixel p) : COLOR0 { return AddFog(p, FindClouds(p)); }
float4 LayeredWater(Pixel p) : COLOR0 { return AddFog(p, FindLayeredWater(p)); }
float4 ReflectingWater(Pixel p) : COLOR0 { return AddFog(p, FindReflectingWater(p)); }
float4 Terrain(Pixel p) : COLOR0 { return AddFog(p, FindTerrain(p)); }
float4 Lightmapped(Pixel p) : COLOR0 { return AddFog(p, FindLightmapped(p)); }
float4 LightmappedDetail(Pixel p) : COLOR0 { return AddFog(p, FindDetail(AddLightmap(p))); }
float4 LightmappedGloss(Pixel p) : COLOR0 { return AddFog(p, FindGloss(AddLightmap(p))); }
float4 Bare(Pixel p) : COLOR0 { return AddFog(p, FindBare(p)); }
float4 BareLightmapped(Pixel p) : COLOR0 { return AddFog(p, FindBareLightmapped(p)); }
float4 BareTerrain(Pixel p) : COLOR0 { return AddFog(p, FindBareTerrain(p)); }

// Mgły tu nie ma. H5-Render: docs/pseudocode/water-sky.md §7
float4 Sky(Pixel p) : COLOR0 { return FindSky(p); }
// Obrys to kilka coraz grubszych powłok wokół obiektu, każda prawie przezroczysta. H5-Render: docs/engine/13a-effect-functions.md, VA 009B1210
float OutlineShift : register(c55);
float4 OutlineColor : register(c0);

struct OutlineCorner
{
    float4 position : POSITION;
    float2 uv : TEXCOORD0;
};

OutlineCorner OutlineVertex(Input v)
{
    OutlineCorner o;
    v = Move(v);
    float4 p = float4(v.position + v.normal * OutlineShift, 1);
    o.position = float4(dot(ViewProjection[0], p), dot(ViewProjection[1], p), dot(ViewProjection[2], p), dot(ViewProjection[3], p));
    o.uv = v.uv;
    return o;
}

float4 Outline(float2 uv : TEXCOORD0) : COLOR0
{
    clip(tex2D(Texture, Move(uv)).a - 0.47); // Ten sam próg co w teście przezroczystości.
    return OutlineColor;
}

// Mapa cienia. Wyższy punkt leży na niej bliżej. H5-Render: docs/pseudocode/shadows.md §5, programy VS13, PS39, PS38
float ShadowPoint : register(c56);    // odwrotność boku mapy cienia

struct ShadowCorner
{
    float4 position : POSITION;
    float2 uv : TEXCOORD0;
    float height : TEXCOORD1;
};

ShadowCorner FindShadowCorner(float3 position, float2 uv)
{
    ShadowCorner o;
    float3 place = FindShadowPlace(position);
    // Pół punktu przesunięcia, bo w Direct3D 9 środek punktu obrazu leży na jego rogu.
    o.position = float4(place.x * 2 - 1 - ShadowPoint, 1 - place.y * 2 + ShadowPoint, saturate(0.5 - 0.1 * position.z * ShadowHeightScale), 1);
    o.uv = uv;
    o.height = place.z;
    return o;
}

ShadowCorner ShadowVertex(Input v)
{
    return FindShadowCorner(FindPlace(v), v.uv);
}

ShadowCorner SpriteShadowVertex(float3 position : POSITION, float2 uv : TEXCOORD0)
{
    return FindShadowCorner(position, uv);
}

float4 ShadowHeight(ShadowCorner p) : COLOR0
{
    return float4(1, 1, 1, p.height);
}

float4 ShadowShape(ShadowCorner p) : COLOR0
{
    return float4(0, 0, 0, tex2D(Texture, Move(p.uv)).a);
}

// Cząsteczki efektów. H5-Render: docs/pseudocode/particle-shading.md
struct SpriteCorner
{
    float4 position : POSITION;
    float2 uv : TEXCOORD0;
    float4 color : COLOR0;
    float seen : TEXCOORD1;
};

float4 PictureColor : register(c0);   // kolor dymu w świetle sceny

SpriteCorner SpriteVertex(float3 position : POSITION, float2 uv : TEXCOORD0, float4 color : COLOR0)
{
    SpriteCorner o;
    float4 p = float4(position, 1);
    o.position = float4(dot(ViewProjection[0], p), dot(ViewProjection[1], p), dot(ViewProjection[2], p), dot(ViewProjection[3], p));
    o.uv = uv;
    o.color = color;
    o.seen = FindSeen(o.position.w, position.z);
    return o;
}

// We mgle cząsteczka znika, a nie zmienia koloru. H5-Render: docs/pseudocode/particle-shading.md §2
float4 Sprite(float2 uv : TEXCOORD0, float4 color : COLOR0, float seen : TEXCOORD1) : COLOR0
{
    float4 t = tex2D(Texture, uv);
    return float4(saturate(t.rgb * PictureColor.rgb) * color.rgb, t.a) * color.a * saturate(seen);
}
