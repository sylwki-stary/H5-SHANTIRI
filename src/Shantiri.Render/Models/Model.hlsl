// Wzory koloru modeli. H5-Render: docs/pseudocode/shaders.md §4, docs/pseudocode/lighting.md §3 i §4.
// Mapy cienia jeszcze nie ma, więc nic nie rzuca cienia i zostaje kolor "w słońcu".

float4 ViewProjection[4] : register(c0);
float3 Eye : register(c4);
float3 ToSun : register(c5);
float3 Ambient : register(c6);
float3 Light : register(c7);          // nadwyżka ponad Ambient, tak jak trzy następne
float3 Shade : register(c8);
float3 IncidentShadow : register(c9);
float3 Back : register(c10);          // światło na ścianie odwróconej od słońca
float4 MaterialColor : register(c11); // w = 1: materiał świeci sam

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
    float4 lit : TEXCOORD2;           // w: przygaszenie połysku
    float3 normal : TEXCOORD3;
    float3 halfway : TEXCOORD4;
};

struct Output
{
    float4 position : POSITION;
    Pixel pixel;
};

Output Vertex(Input v)
{
    Output o;
    float4 p = float4(v.position, 1);
    o.position = float4(dot(ViewProjection[0], p), dot(ViewProjection[1], p), dot(ViewProjection[2], p), dot(ViewProjection[3], p));
    o.pixel.uv = v.uv;
    o.pixel.uv2 = v.uv2;

    float d = dot(v.normal, ToSun);
    float3 lit = saturate(Ambient + Light * max(d, 0) + Back * max(-d, 0));
    float3 shadow = saturate(Ambient + IncidentShadow * max(d, 0) + Shade * max(-d, 0));
    // 0.25 to tekstura bez zmian, bo wynik jest mnożony przez 4.
    lit = lerp(lit, 0.25, MaterialColor.w) * v.color.rgb;
    shadow = lerp(shadow, 0.25, MaterialColor.w) * v.color.rgb;
    o.pixel.lit = float4(lit * MaterialColor.rgb, saturate(4 * (shadow.r + shadow.g + shadow.b)));
    o.pixel.normal = v.normal;
    o.pixel.halfway = normalize(Eye - v.position) + ToSun;
    return o;
}

sampler2D Texture : register(s0);
sampler2D Extra : register(s1);       // Bump, Detail albo Gloss: gra używa naraz tylko jednej
float4 GlossWeights : register(c0);
float3 GlossColor : register(c1);
float DetailScale : register(c2);
float Opacity : register(c3);         // krycie części, zmienia je animacja

float4 Plain(Pixel p) : COLOR0
{
    float4 t = tex2D(Texture, p.uv);
    return float4(saturate(4 * p.lit.rgb * t.rgb), t.a * Opacity);
}

float4 Bump(Pixel p) : COLOR0
{
    float4 t = tex2D(Texture, p.uv) * tex2D(Extra, p.uv2);
    return float4(saturate(4 * p.lit.rgb * t.rgb), t.a * Opacity);
}

float4 Detail(Pixel p) : COLOR0
{
    return 2 * tex2D(Extra, p.uv * DetailScale) * Plain(p);
}

float4 Gloss(Pixel p) : COLOR0
{
    float a = pow(max(dot(normalize(p.normal), normalize(p.halfway)), 0.0001), 8);
    float k = dot(GlossWeights.xyz, float3(a, a * a, a * a * a * a));
    float4 color = Plain(p);
    return float4((color.rgb + k * tex2D(Extra, p.uv).rgb * GlossColor) * p.lit.w, color.a);
}
