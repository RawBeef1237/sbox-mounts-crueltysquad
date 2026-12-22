// Cruelty Squad surfaces: albedo sampled with point filtering (the game's pixelated look), tinted by the Godot
// material's albedo colour, drawn two-sided. The mount switches on the UseAlphaTest feature for cut-out materials;
// Unshaded and EmissionColor cover Godot's unshaded and emission settings; Roughness and Metalness its PBR values, which
// let the polished floors pick up the renderer's screen-space reflections as they do the game's.
import sbox.surface.v1;

[Features( FeatureSet.Sbox ), VertexLayout( VertexLayout.Standard ), TwoSided]
public struct CrueltySquadSurface : ISurface
{
	[Sampler( Filter.Point, Address.Wrap )] SamplerState CsqPointWrap;
	[Sampler( Filter.Anisotropic, Address.Wrap )] SamplerState CsqSmoothWrap;

	typealias Varyings = NoVaryings;

	[Group( "Color" ), Opacity] Texture2D Color;
	[Group( "Color" ), Color] float4 Tint = float4( 1, 1, 1, 1 );
	[Group( "Color" )] bool Filtered = false;   // the Godot texture's filter flag: smooth and mipmapped, not point sampled
	[Group( "Color" )] float2 UvScroll = float2( 0, 0 ); // uv per second, for the game's TIME-scrolled textures (the exit)

	// The game's water wobble: uv scaled by (1 + x·cos(uv.y·freq + phase + t·speed), 1 + y·sin(uv.x·freq + phase + t·speed)).
	// Ripple is (x, y, freq, speed); zero amplitudes leave the uv alone.
	[Group( "Color" )] float4 Ripple = float4( 0, 0, 0, 0 );
	[Group( "Color" )] float RipplePhase = 0;

	[Group( "Rendering" ), Feature, AlphaTest] bool UseAlphaTest;
	[Group( "Rendering" ), Range( 0.01, 0.99 ), ShowIf( "UseAlphaTest != 0" )] float AlphaCutoff = 0.5;
	[Group( "Rendering" )] bool Unshaded;
	[Group( "Rendering" ), Range( 0, 1 )] float Roughness = 1;   // Godot roughness: the game's marble floors are 0-0.1 and reflect
	[Group( "Rendering" ), Range( 0, 1 )] float Metalness = 0;   // Godot metallic

	[Group( "Emission" ), Color] float3 EmissionColor = float3( 0, 0, 0 );
	[Group( "Emission" )] Texture2D EmissionTexture;            // added to the colour, times the energy (0: no texture)
	[Group( "Emission" )] float EmissionTextureEnergy = 0;
	[Group( "Emission" )] bool EmissionFiltered = false;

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
		o.Metalness = Metalness;
		o.Roughness = Roughness;
		o.Unlit = Unshaded;
		o.Emission = EmissionColor;
		if ( EmissionTextureEnergy > 0 )
		{
			float3 glow = EmissionFiltered ? i.Sample( EmissionTexture, CsqUv( i ), CsqSmoothWrap ).rgb : i.Sample( EmissionTexture, CsqUv( i ), CsqPointWrap ).rgb;
			o.Emission += glow * EmissionTextureEnergy;
		}
	}

	// The share of a probe's light the darkness has turned off: the ambient, and the sun's lambert on each face of the
	// ambient cube, weighted as the cube is read (by the normal squared).
	float3 DarkOff( float3 n )
	{
		float3 facing = max( n < 0 ? -CsqDarkSunDir : CsqDarkSunDir, float3( 0, 0, 0 ) );
		return CsqDarkAmbient + CsqDarkSun * dot( n * n, facing );
	}

	// Lit as the standard model lights it, with the darkness's share taken off the probes' light.
	public float4 Shade<L : ISurfaceLighting>( SurfaceInput<Varyings> i, L lighting, inout SurfaceOutput o )
	{
		// A surface with its own Shade is handed a fresh output: Evaluate isn't run for it in the forward pass.
		Evaluate( i, o );
		o = lighting.ApplyDecals( o );

		float3 color;
		if ( o.Unlit )
		{
			color = o.Albedo + o.Emission;
		}
		else
		{
			SurfaceLight light = lighting.LightMaterial( o );
			light.IndirectDiffuse = max( light.IndirectDiffuse - DarkOff( o.Normal ), float3( 0, 0, 0 ) );
			color = light.Color( o );
		}

		if ( o.Fog && lighting.FogEnabled() )
			color = lighting.Fog( color );
		color = lighting.VolumetricFog( color );
		return float4( color, o.Opacity );
	}
}
