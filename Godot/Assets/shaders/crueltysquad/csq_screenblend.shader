// Cruelty Squad glass that subtracts from or multiplies what's behind it, as Godot's "sub" and "mul" blend modes do
// (glass1 takes green out of the scene, tinting it magenta). s&box has no subtractive blend, so this reads the frame-buffer
// copy behind the pixel and draws the result itself, unlit and unfogged, replacing what's behind.
// BlendKind: 0 subtract (scene - colour × alpha), 1 multiply (scene × colour).
import sbox.surface.v1;

[Features( FeatureSet.Sbox ), VertexLayout( VertexLayout.Standard ), Translucent, TwoSided, ShaderFlag( "translucent" ), ShaderFlag( "bWantsFBCopyTexture" )]
public struct CrueltySquadScreenBlendSurface : ISurface
{
	[Engine( EngineResource.FrameBufferCopy )] Texture2D CsqFrameBufferCopy;
	[Sampler( Filter.Point, Address.Clamp )] SamplerState CsqPointClamp;
	[Sampler( Filter.Point, Address.Wrap )] SamplerState CsqPointWrap;

	typealias Varyings = NoVaryings;

	[Group( "Color" ), Opacity] Texture2D Color;
	[Group( "Color" ), Color] float4 Tint = float4( 1, 1, 1, 1 );
	[Group( "Rendering" ), Range( 0, 1 )] int BlendKind = 0;

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float4 color = i.Sample( Color, i.Uv, CsqPointWrap ) * Tint;
		float3 behind = CsqFrameBufferCopy.SampleLevel( CsqPointClamp, i.ScreenUv * i.FrameBufferUvScale, 0 ).rgb;

		float3 result = BlendKind == 0 ? max( behind - color.rgb * color.a, 0.0 ) : behind * color.rgb;

		o.Albedo = 0;
		o.Emission = result;
		o.Opacity = 1;
		o.Metalness = 0;
		o.Roughness = 1;
		o.Unlit = true;
		o.Specular = false;
		o.Fog = false;
	}
}
