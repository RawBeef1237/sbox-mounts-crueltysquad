// Cruelty Squad translucent surfaces (water, glass, the exit): like csq_generic, but blended. Back faces are culled as
// in Godot unless DoubleSided is on (the material's cull_disabled, e.g. water), so the exit is clear from inside.
// BlendKind picks the blend: 0 alpha (water, the exit), 1 additive (Godot's additive light effects), 2 multiply (the
// game's glass: Godot's subtract and multiply modes, with Tint set to the factor the scene behind is multiplied by).
import sbox.surface.v1;

[Features( FeatureSet.Sbox ), VertexLayout( VertexLayout.Standard ), Translucent, ShaderFlag( "translucent" )]
public struct CrueltySquadTranslucentSurface : ISurface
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
	// Opacity from the colour instead of alpha, as the game's water does: saturate( (r + g) × AlphaFromColor ); 0 is off.
	[Group( "Color" )] float AlphaFromColor = 0;
	[Group( "Rendering" )] bool Unshaded;
	[Group( "Rendering" ), Feature, TwoSided] bool DoubleSided;
	[Group( "Rendering" ), Feature, Options( "Alpha | Additive | Multiply" ), Range( 0, 2 ), BlendMap( BlendMode.Alpha, BlendMode.Additive, BlendMode.Multiply )] int BlendKind;
	[Group( "Emission" ), Color] float3 EmissionColor = float3( 0, 0, 0 );
	// Godot's dithered distance fade (the exit, the laser dot): from DitherFade.x to DitherFade.y (world units of view
	// depth) the surface goes from gone to whole, through a 4×4 Bayer pattern. Off while y <= x.
	[Group( "Rendering" )] float2 DitherFade = float2( 0, 0 );

	// The game's dither: the pixel stays where the fade reaches its cell's threshold.
	float CsqDitherLimit( float2 pixel )
	{
		static const float limits[16] = { 0.0625, 0.5625, 0.1875, 0.6875, 0.8125, 0.3125, 0.9375, 0.4375,
			0.25, 0.75, 0.125, 0.625, 1.0, 0.5, 0.875, 0.375 };
		uint2 cell = uint2( pixel ) % 4;
		return limits[cell.x + cell.y * 4];
	}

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
		o.Opacity = AlphaFromColor > 0 ? saturate( ( color.r + color.g ) * AlphaFromColor ) : color.a;
		o.Metalness = 0;
		o.Roughness = 1;
		o.Unlit = Unshaded;
		o.Emission = EmissionColor;

		if ( DitherFade.y > DitherFade.x )
		{
			float depth = dot( i.Position - i.Camera, i.CameraDirection );
			float fade = saturate( smoothstep( DitherFade.x, DitherFade.y, depth ) );
			if ( fade < CsqDitherLimit( i.ScreenPosition.xy ) )
				o.Coverage = 0;
		}

		if ( BlendKind == 2 )
		{
			// What's behind is multiplied by this colour: unlit, and fogged the way multiplying overlays are.
			o.Unlit = true;
			o.Emission = 0;
			o.Opacity = 1;
			o.Specular = false;
			o.OverlayMode = 5;
		}
	}
}
