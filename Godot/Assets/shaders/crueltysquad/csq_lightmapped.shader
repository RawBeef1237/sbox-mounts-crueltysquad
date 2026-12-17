// Cruelty Squad level surfaces lit by the mount's own baked lightmaps (the game lights its levels in real time; the
// mount bakes its lamps, sun and ambient light when a level loads). Otherwise as csq_generic: albedo point sampled and
// tinted, scrolling and water-wobbling uvs, cut-out materials, emission, drawn two-sided.
//
// A surface shader, so the renderer writes its normal and roughness for screen-space reflections (the old-style shader
// it replaces got none, and the marble only reflected the sky). Shade lights it as the standard model does, except:
//  - the lightmap is the whole diffuse light from the level (as emission, and none on metal, which in Godot has no
//    diffuse: the marble floors and mirrored windows are metallic 1), so the scene's indirect diffuse is dropped;
//  - reflections are the sky's and, where the level's Godot environment has them (ScreenReflections), the screen's.
// Dynamic lights such as the flashlight still land on it.
import sbox.surface.v1;

// The lightmap coordinates ride in the mesh's vertex colour (xy), which surfaces read as Varyings (as vertex_color does),
// so the mesh keeps the standard layout.
public struct CrueltySquadLightmapVaryings
{
	public float4 Lightmap : COLOR0;
}

[Features( FeatureSet.Sbox ), VertexLayout( VertexLayout.Standard ), Stream( Stream.Color ), TwoSided]
public struct CrueltySquadLightmapped : ISurface
{
	[Sampler( Filter.Point, Address.Wrap )] SamplerState CsqPointWrap;
	[Sampler( Filter.Anisotropic, Address.Wrap )] SamplerState CsqSmoothWrap;
	[Sampler( Filter.Bilinear, Address.Clamp )] SamplerState CsqLightmapClamp;

	typealias Varyings = CrueltySquadLightmapVaryings;

	[Group( "Color" ), Opacity] Texture2D Color;
	[Group( "Color" ), Color] float4 Tint = float4( 1, 1, 1, 1 );
	[Group( "Color" )] bool Filtered = false;   // the Godot texture's filter flag: smooth and mipmapped, not point sampled
	[Group( "Color" )] float2 UvScroll = float2( 0, 0 ); // uv per second (the exit's scrolling texture)
	[Group( "Color" )] float4 Ripple = float4( 0, 0, 0, 0 ); // the water wobble: (x, y, freq, speed)
	[Group( "Color" )] float RipplePhase = 0;

	[Group( "Lighting" )] Texture2D LightmapTexture;          // linear light, at the vertex colour's xy
	[Group( "Lighting" )] bool ScreenReflections = true;      // the level's ss_reflections_enabled

	[Group( "Rendering" ), Feature, AlphaTest] bool UseAlphaTest;
	[Group( "Rendering" ), Range( 0.01, 0.99 ), ShowIf( "UseAlphaTest != 0" )] float AlphaCutoff = 0.5;
	[Group( "Rendering" ), Range( 0, 1 )] float SurfaceRoughness = 1;   // Godot roughness
	[Group( "Rendering" ), Range( 0, 1 )] float SurfaceMetalness = 0;   // Godot metallic

	[Group( "Emission" ), Color] float3 EmissionColor = float3( 0, 0, 0 );

	// Night_Cycle's darkness (Paradise, under the street): the share of the baked ambient light and sun the level has
	// turned off (linear light), and the direction towards the sun, which casts no shadows there.
	[Attribute( "CsqDarkAmbient" )] float3 CsqDarkAmbient = float3( 0, 0, 0 );
	[Attribute( "CsqDarkSun" )] float3 CsqDarkSun = float3( 0, 0, 0 );
	[Attribute( "CsqDarkSunDir" )] float3 CsqDarkSunDir = float3( 0, 0, 1 );

	float2 CsqUv( SurfaceInput<Varyings> i )
	{
		float2 uv = i.Uv + UvScroll * i.Time;
		float wave = RipplePhase + i.Time * Ripple.w;
		float2 scale = float2( 1 + Ripple.x * cos( i.Uv.y * Ripple.z + wave ), 1 + Ripple.y * sin( i.Uv.x * Ripple.z + wave ) );
		return uv * scale;
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float4 color = ( Filtered ? i.Sample( Color, CsqUv( i ), CsqSmoothWrap ) : i.Sample( Color, CsqUv( i ), CsqPointWrap ) ) * Tint;

		o.Albedo = color.rgb;
		o.Opacity = UseAlphaTest ? color.a : 1.0;
		o.AlphaTestReference = AlphaCutoff;
		o.Metalness = SurfaceMetalness;
		o.Roughness = SurfaceRoughness;
		o.Emission = EmissionColor;
	}

	float3 BakedLight( SurfaceInput<Varyings> i )
	{
		float3 baked = i.Sample( LightmapTexture, i.Varyings.Lightmap.xy, CsqLightmapClamp ).rgb;
		// Less the ambient and the sun's lambert the darkness has turned off.
		float3 off = CsqDarkAmbient + CsqDarkSun * saturate( dot( i.Normal, CsqDarkSunDir ) );
		return max( baked - off, float3( 0, 0, 0 ) );
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput<Varyings> i, L lighting, inout SurfaceOutput o )
	{
		// A surface with its own Shade is handed a fresh output: Evaluate isn't run for it in the forward pass.
		Evaluate( i, o );
		o = lighting.ApplyDecals( o );

		// The baked light on the albedo after the decals (the bullet holes), so they show in it too.
		o.Emission += o.Albedo * ( 1 - o.Metalness ) * BakedLight( i );

		SurfaceLight light = lighting.LightMaterial( o );
		light.IndirectDiffuse = 0;

		// Without the level's screen-space reflections, shiny surfaces reflect the environment (the sky) alone.
		if ( !ScreenReflections )
			light.IndirectSpecular = lighting.Environment( o.Normal, o.Roughness ) * light.SpecularColor;

		float3 color = light.Color( o );
		if ( lighting.FogEnabled() )
			color = lighting.Fog( color );
		return float4( color, o.Opacity );
	}
}
