#ifndef CSQ_SHADING_HLSL
#define CSQ_SHADING_HLSL

// The standard shading model (ShadingModelStandard::Shade) with control over the scene's indirect light, for the ways
// Cruelty Squad's Godot materials take it:
//
//  - Level surfaces (csq_lightmapped) carry their whole diffuse light in the baked lightmap, so indirect diffuse is
//    dropped; their reflections (indirect specular: sky, cube maps, screen-space) are kept, as Godot draws a metallic
//    marble floor as a mirror of the sky and, where the level has screen-space reflections, of the screen (Godot blends
//    those in by the surface's metallic: specular = mix(sky, ssr * metallic, ssr.a)).
//  - The PSX characters and arms (realpsx.shader) are ambient_light_disabled: lit by lamps and the sun only, with no
//    ambient light or reflections. Cruelty Squad levels set CsqLevelAmbient to the ambient their probes carry, which is
//    taken back off, and CsqPsxNoReflections; elsewhere (Quake, Half-Life maps) both are 0 and nothing changes.

// Screen-space reflections read the normal and roughness the opaque pass writes for each pixel (sbox/forward_normals).
// The shader compiler only arranges that write for shaders it sees calling ShadingModelStandard::Shade, so keep them here
// ourselves, or the marble floors get no screen-space reflections.
#include "sbox/forward_normals.slangh"

float3 CsqLevelAmbient < Attribute( "CsqLevelAmbient" ); Default3( 0.0, 0.0, 0.0 ); >;
float CsqPsxNoReflections < Attribute( "CsqPsxNoReflections" ); Default( 0.0 ); >;

// Night_Cycle's darkness (Paradise, under the street): the share of the baked ambient light and sun the level has turned
// off, in linear light, and the direction towards the sun. The sun casts no shadows there, so its share of a probe is its
// lambert on each of the ambient cube's faces, weighted as the cube is read (by the normal squared).
float3 CsqDarkAmbient < Attribute( "CsqDarkAmbient" ); Default3( 0.0, 0.0, 0.0 ); >;
float3 CsqDarkSun < Attribute( "CsqDarkSun" ); Default3( 0.0, 0.0, 0.0 ); >;
float3 CsqDarkSunDir < Attribute( "CsqDarkSunDir" ); Default3( 0.0, 0.0, 1.0 ); >;

float3 CsqDarkSunCube( float3 n )
{
	float3 facing = max( n < 0 ? -CsqDarkSunDir : CsqDarkSunDir, float3( 0, 0, 0 ) );
	return CsqDarkSun * dot( n * n, facing );
}

// Godot only traces screen-space reflections in levels whose environment turns them on (ss_reflections_enabled, about
// half of them); elsewhere shiny surfaces reflect the sky alone. Cruelty Squad levels without them set this to 1.
float CsqNoScreenReflections < Attribute( "CsqNoScreenReflections" ); Default( 0.0 ); >;

float4 CsqShade( PixelInput i, Material m, float3 ambientOff, float indirectDiffuse, float indirectSpecular )
{
	m.WorldPositionWithOffset = i.vPositionWithOffsetWs;
	m.WorldPosition = i.vPositionWithOffsetWs + g_vHighPrecisionLightingOffsetWs.xyz;
	m.ScreenPosition = i.vPositionSs;
	m.GeometricNormal = i.vNormalWs.xyz;
	if ( !i.face )
		m.GeometricNormal = -m.GeometricNormal;
	if ( dot( m.Normal, m.GeometricNormal ) < 0.0 )
		m.Normal = -m.Normal;

	if ( !DepthNormals::WantsDepthNormals() )
		Decals::Apply( m.WorldPosition, m );

	AdjustAlphaToCoverage( m );

	if ( DepthNormals::WantsDepthNormals() )
		return DepthNormals::Output( m.Normal, m.Roughness, m.Opacity );

	ForwardNormalsKeep( m.Normal, m.Roughness );

	LightingTerms_t lightingTerms = InitLightingTerms();
	CombinerInput combinerInput = ShadingModelStandard::MaterialToCombinerInput( m );
	ComputeDirectLighting( lightingTerms, combinerInput );
	if ( CsqNoScreenReflections > 0.5 )
		s_bScreenReflectionsDropped = true;
	CalculateIndirectLighting( lightingTerms, combinerInput );

	float3 off = max( ambientOff, CsqDarkAmbient ) + CsqDarkSunCube( m.Normal );
	lightingTerms.vIndirectDiffuse = max( lightingTerms.vIndirectDiffuse - off, float3( 0, 0, 0 ) ) * indirectDiffuse;
	lightingTerms.vIndirectSpecular *= indirectSpecular;

	float3 vDiffuseAO = CalculateDiffuseAmbientOcclusion( combinerInput, lightingTerms );
	lightingTerms.vIndirectDiffuse *= vDiffuseAO;
	lightingTerms.vDiffuse *= lerp( float3( 1.0, 1.0, 1.0 ), vDiffuseAO, combinerInput.flAmbientOcclusionDirectDiffuse );
	float3 vSpecularAO = CalculateSpecularAmbientOcclusion( combinerInput, lightingTerms );
	lightingTerms.vIndirectSpecular *= vSpecularAO;
	lightingTerms.vSpecular *= lerp( float3( 1.0, 1.0, 1.0 ), vSpecularAO, combinerInput.flAmbientOcclusionDirectSpecular );

	float3 vDiffuse = ( lightingTerms.vDiffuse + lightingTerms.vIndirectDiffuse ) * combinerInput.vDiffuseColor + combinerInput.vEmissive;
	float3 vSpecular = lightingTerms.vSpecular + lightingTerms.vIndirectSpecular;
	#ifdef SURFACE_LIGHT_HOOK
		vDiffuse += SurfaceLightTotal();
	#endif
	float4 color = float4( vDiffuse + vSpecular, m.Opacity );

	if ( g_bWireframeMode )
		return g_vWireframeColor;
	if ( ToolsVis::WantsToolsVis() )
		return ShadingModelStandard::DoToolsVis( color, m, lightingTerms );
	if ( g_bFogEnabled )
		color.rgb = Fog::Apply( m.WorldPosition, m.ScreenPosition.xy, color.rgb );
	return color;
}

#endif
