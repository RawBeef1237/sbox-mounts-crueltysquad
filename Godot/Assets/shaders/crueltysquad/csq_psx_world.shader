// Cruelty Squad's PSX look (Shaders/realpsx.shader) for characters: after animating, vertices snap to a coarse grid in
// view space, as the game does, so they jitter as you move and look about and as they move and animate; and textures
// map affinely (straight across the screen, not corrected for depth). Point sampled, lit, drawn two-sided. The
// first-person arms use csq_psx.shader, which snaps in the model's own space instead.
//
// Written the way the GoldSrc mount writes its model shader (its own vertex and pixel stages, lit by the standard
// shading model), not as a surface shader: that's what picks up the light probe volumes the Quake and Half-Life maps
// light their models with, so the characters aren't left dark there.
#define DEFAULT_SNAP 50.0
#include "sbox/pass.slangh"

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );
#include "sbox/common_features.slangh"
#include "sbox/shared.slangh"

#define CUSTOM_MATERIAL_INPUTS

struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
	float3 vAffine : TEXCOORD14;   // uv × depth, and depth: divided per pixel, this undoes perspective correction
};

float SnapResolution < Default( DEFAULT_SNAP ); Range( 0, 1000 ); UiGroup( "PSX" ); >;   // grid cells per metre (realpsx's snapRes); 0 is off
float Affine < Default( 1.0 ); Range( 0, 1 ); UiGroup( "PSX" ); >;                      // 1: affine texturing, 0: ordinary

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "sbox/vertex.slangh"

// realpsx: VERTEX = MODELVIEW * VERTEX; VERTEX = floor(VERTEX * snapRes) / snapRes. In view space (inches), on the
// animated position: the camera's right, up and forward axes, about the camera.
[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput i = ProcessVertex( v );

	if ( SnapResolution > 0 )
	{
		float cells = SnapResolution / 39.3701;
		float3 forward = normalize( g_vCameraDirWs );
		float3 up = normalize( g_vCameraUpDirWs );
		float3 right = normalize( cross( forward, up ) );
		up = cross( right, forward );

		float3 rel = i.vPositionWs - g_vCameraPositionWs;
		float3 view = float3( dot( rel, right ), dot( rel, up ), dot( rel, forward ) );
		view = floor( view * cells ) / cells;
		i.vPositionWs = g_vCameraPositionWs + right * view.x + up * view.y + forward * view.z;
		i.vPositionPs = Position3WsToPs( i.vPositionWs );
	}

	float depth = max( length( i.vPositionWs - g_vCameraPositionWs ), 0.01 );
	i.vAffine = float3( i.vTextureCoords.xy * depth, depth );
	return FinalizeVertex( i );
}

#endif

#if ( PROGRAM == VFX_PROGRAM_PS )
#include "sbox/pixel.slangh"
#include "csq_shading.hlsl" // shared lighting: sky and screen-space reflections, ambient

SamplerState g_sCsqPointWrap < Filter( POINT ); AddressU( WRAP ); AddressV( WRAP ); >;
SamplerState g_sCsqSmoothWrap < Filter( ANISOTROPIC ); MaxAniso( 8 ); AddressU( WRAP ); AddressV( WRAP ); >;
CreateInputTexture2D( Color, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1.00, 1.00, 1.00, 1.00 ) );
Texture2D g_tColor < Channel( RGBA, Box( Color ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
float4 Tint < Default4( 1.0, 1.0, 1.0, 1.0 ); UiType( Color ); UiGroup( "Color" ); >;
float3 EmissionColor < Default3( 0.0, 0.0, 0.0 ); UiType( Color ); UiGroup( "Emission" ); >;
float Unshaded < Default( 0.0 ); Range( 0, 1 ); UiGroup( "Rendering" ); >;      // 1: Godot's unshaded, drawn at full colour
float AlphaCutoff < Default( 0.0 ); Range( 0, 1 ); UiGroup( "Rendering" ); >;   // above 0: cut out below this alpha
float NoAmbient < Default( 0.0 ); Range( 0, 1 ); UiGroup( "Rendering" ); >;     // 1: realpsx's ambient_light_disabled
float Filtered < Default( 0.0 ); Range( 0, 1 ); UiGroup( "Color" ); >;         // 1: the Godot texture's filter flag: smooth, mipmapped

RenderState( CullMode, NONE );

// Keep the pixel shader in depth and shadow passes, so cut-out textures clip there too.
BoolAttribute( alphatest, true );

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	Material m = Material::From( i );

	float2 affine = i.vAffine.xy / max( i.vAffine.z, 0.0001 );
	float2 uv = lerp( i.vTextureCoords.xy, affine, Affine );
	float4 color = ( Filtered > 0.5 ? Tex2DS( g_tColor, g_sCsqSmoothWrap, uv ) : Tex2DS( g_tColor, g_sCsqPointWrap, uv ) ) * Tint;
	if ( AlphaCutoff > 0 )
		clip( color.a - AlphaCutoff );

	// Drawn two-sided: a back face is lit from the side it's seen from.
	float3 normal = normalize( i.vNormalWs );
	if ( !i.face )
		normal = -normal;

	m.Albedo = color.rgb;
	m.Normal = normal;
	m.TextureCoords = uv;
	m.Roughness = 1;
	m.Metalness = 0;
	m.AmbientOcclusion = 1;
	m.TintMask = 1;
	m.Opacity = 1;
	m.Emission = EmissionColor;
	m.Transmission = 0;

	if ( Unshaded > 0.5 )
	{
		m.Emission += m.Albedo;
		m.Albedo = 0;
	}

	// realpsx is ambient_light_disabled: no ambient light or reflections in Cruelty Squad levels (see csq_shading).
	return CsqShade( i, m, CsqLevelAmbient * NoAmbient, 1, 1 - CsqPsxNoReflections * NoAmbient );
}

#endif
