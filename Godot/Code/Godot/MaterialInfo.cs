using System.Text.RegularExpressions;
using System;

namespace CrueltySquad.Godot;

/// <summary>
/// The parts of a Godot material that carry over to s&box: albedo texture and colour, transparency,
/// shading and UV transform. Built from <c>SpatialMaterial</c> or a best-effort read of a <c>ShaderMaterial</c>.
/// </summary>
public sealed class MaterialInfo
{
	/// <summary>Identifies the source material, for caching (file path plus sub-resource id).</summary>
	public string Key { get; init; }

	/// <summary>Game path of the albedo texture (<c>Textures/Props/toilet.png</c>), or null.</summary>
	public string AlbedoTexture { get; set; }
	public GdColor AlbedoColor { get; set; } = new( 1, 1, 1, 1 );

	public bool Unshaded { get; set; }

	/// <summary>A shader's dithered distance fade (distance_fade_min/max, in metres): gone up close, whole past the max.</summary>
	public float DitherFadeMin { get; set; }
	public float DitherFadeMax { get; set; }
	public bool Transparent { get; set; }

	/// <summary>Godot blend mode: 0 mix, 1 add, 2 subtract, 3 multiply. Anything but mix draws translucent.</summary>
	public int BlendMode { get; set; }
	public bool AlphaScissor { get; set; }
	public float AlphaScissorThreshold { get; set; } = 0.5f;
	public bool DoubleSided { get; set; }
	public bool VertexColorAsAlbedo { get; set; }

	public GdVector3 UvScale { get; set; } = new( 1, 1, 1 );
	public GdVector3 UvOffset { get; set; }

	/// <summary>UV moved per second, from a shader that scrolls its UV by <c>TIME</c> (the level exit).</summary>
	public GdVector2 UvScroll { get; set; }

	/// <summary>The water shaders' uv wobble (see csq_generic's Ripple): amplitudes, frequency across the uv, speed, phase.</summary>
	public GdVector2 RippleAmplitude { get; set; }
	public float RippleFrequency { get; set; }
	public float RippleSpeed { get; set; }
	public float RipplePhase { get; set; }

	/// <summary>Opacity taken from the colour, <c>ALPHA = (ALBEDO.g + ALBEDO.r) * n</c> (the game's water); 0 when unused.</summary>
	public float AlphaFromColor { get; set; }

	/// <summary>
	/// uv1_triplanar: textured from its position in its own space along each axis, not by its UVs. The scale and offset
	/// are per axis then, so <see cref="UvScale"/> and <see cref="UvOffset"/> stay out of it (PropAssembler makes the UVs).
	/// </summary>
	public bool Triplanar { get; set; }
	public GdVector3 TriplanarScale { get; set; } = new( 1, 1, 1 );
	public GdVector3 TriplanarOffset { get; set; }

	public bool EmissionEnabled { get; set; }
	public GdColor Emission { get; set; }
	public float EmissionEnergy { get; set; } = 1;

	/// <summary>Godot's roughness and metallic (defaults 1 and 0): the game's polished marble and wood floors are smooth and metallic, so they reflect.</summary>
	public float Roughness { get; set; } = 1;
	public float Metallic { get; set; }

	/// <summary>Godot's billboard mode (params_billboard_mode): 0 none, 1 face the camera (the trees' leaves), 2 turn about Y only.</summary>
	public int BillboardMode { get; set; }

	/// <summary>realpsx.shader's snapRes: the vertex grid in cells per metre (50 on characters, 200 on guns), if it uses it.</summary>
	public float? SnapResolution { get; set; }

	/// <summary>params_billboard_keep_scale: a billboard keeps its node's scale.</summary>
	public bool BillboardKeepScale { get; set; }
	public string EmissionTexture { get; set; }

	/// <summary>
	/// An AnimatedTexture albedo (the level's TV static, Maps/textures/base/noise.tres): its frames in order and how
	/// many a second; <see cref="AlbedoTexture"/> is the first. Null when the texture doesn't animate.
	/// </summary>
	public string[] AnimationFrames { get; set; }
	public float AnimationFps { get; set; }

	/// <summary>The fallback when a surface has no material at all.</summary>
	public static MaterialInfo Default { get; } = new() { Key = "default" };

	/// <summary>True when the material needs a blended (not opaque or cut-out) surface.</summary>
	public bool IsTranslucent => (Transparent && !AlphaScissor) || BlendMode != 0;

	public static MaterialInfo From( GdResource material, string key, GodotResources resources, IGodotResourceFile file = null )
	{
		var info = new MaterialInfo { Key = key };
		if ( material is null )
			return info;

		switch ( material.Type )
		{
			case "SpatialMaterial":
			case "ORMSpatialMaterial":
				info.AlbedoTexture = TexturePath( material["albedo_texture"] );
				if ( info.AlbedoTexture is null && material["albedo_texture"] is GdResourceRef { External: false } local
					&& file?.Resolve( local ) is { Type: "AnimatedTexture" } animated )
				{
					var count = Math.Clamp( animated.GetInt( "frames", 1 ), 1, 256 );
					var frames = Enumerable.Range( 0, count ).Select( i => TexturePath( animated[$"frame_{i}/texture"] ) ).Where( p => p is not null ).ToArray();
					if ( frames.Length > 0 )
					{
						info.AlbedoTexture = frames[0];
						info.AnimationFrames = frames.Length > 1 ? frames : null;
						info.AnimationFps = animated.GetFloat( "fps", 4 );
					}
				}
				info.AlbedoColor = material.Get( "albedo_color", new GdColor( 1, 1, 1, 1 ) );
				info.Unshaded = material.GetBool( "flags_unshaded" );
				info.Transparent = material.GetBool( "flags_transparent" );
				info.BlendMode = material.GetInt( "params_blend_mode" );
				info.AlphaScissor = material.GetBool( "params_use_alpha_scissor" );
				info.AlphaScissorThreshold = material.GetFloat( "params_alpha_scissor_threshold", 0.5f );
				info.DoubleSided = material.GetInt( "params_cull_mode" ) == 2;
				info.VertexColorAsAlbedo = material.GetBool( "vertex_color_use_as_albedo" );
				info.UvScale = material.Get( "uv1_scale", new GdVector3( 1, 1, 1 ) );
				info.UvOffset = material.Get( "uv1_offset", new GdVector3() );
				info.Triplanar = material.GetBool( "uv1_triplanar" );
				if ( info.Triplanar )
				{
					(info.TriplanarScale, info.TriplanarOffset) = (info.UvScale, info.UvOffset);
					(info.UvScale, info.UvOffset) = (new GdVector3( 1, 1, 1 ), new GdVector3());
				}
				info.EmissionEnabled = material.GetBool( "emission_enabled" );
				info.Emission = material.Get( "emission", new GdColor( 0, 0, 0, 1 ) );
				info.EmissionEnergy = material.GetFloat( "emission_energy", 1 );
				// Added to the emission colour; a texture that multiplies it (emission_operator 1) isn't used by the game.
				if ( material.GetInt( "emission_operator" ) == 0 )
					info.EmissionTexture = TexturePath( material["emission_texture"] );
				info.Roughness = material.GetFloat( "roughness", 1 );
				info.Metallic = material.GetFloat( "metallic", 0 );
				info.BillboardMode = material.GetInt( "params_billboard_mode" );
				info.BillboardKeepScale = material.GetBool( "params_billboard_keep_scale" );
				break;

			case "ShaderMaterial":
				FromShaderMaterial( material, info, resources, file );
				break;
		}

		return info;
	}

	/// <summary>
	/// Shader materials have arbitrary parameters. Take the first texture parameter as albedo (preferring
	/// albedo-like names) and a colour parameter as tint, and read the render mode from the shader code.
	/// </summary>
	static void FromShaderMaterial( GdResource material, MaterialInfo info, GodotResources resources, IGodotResourceFile file )
	{
		string texture = null;
		var textureScore = -1;
		GdColor? tint = null;

		foreach ( var (name, value) in material.Properties )
		{
			if ( !name.StartsWith( "shader_param/", StringComparison.Ordinal ) )
				continue;

			var param = name[13..].ToLowerInvariant();

			if ( TexturePath( value ) is { } path )
			{
				var score = param.Contains( "albedo" ) || param.Contains( "diffuse" ) || param.Contains( "main" ) ? 2
					: param.Contains( "tex" ) && !param.Contains( "normal" ) && !param.Contains( "noise" ) ? 1 : 0;

				if ( score > textureScore )
				{
					texture = path;
					textureScore = score;
				}
			}
			else if ( value is GdColor color && (param.Contains( "albedo" ) || param.Contains( "color" ) || param.Contains( "tint" )) )
			{
				tint ??= color;
			}
		}

		info.AlbedoTexture = texture;
		if ( tint is { } t ) info.AlbedoColor = t;

		// The shader is either a .shader file or a Shader sub-resource with its code inline.
		string code = null;
		if ( material["shader"] is GdResourceRef { External: true } shaderRef )
			code = resources?.LoadText( shaderRef.Path );
		else if ( material["shader"] is GdResourceRef shaderLocal && file?.Resolve( shaderLocal ) is { } shader )
			code = shader["code"] as string;

		if ( code is not null )
		{
			ReadRenderMode( code, info );
			info.UvScroll = ReadUvScroll( code );

			// A SpatialMaterial converted to a shader keeps its uv1 transform as parameters.
			if ( material["shader_param/uv1_scale"] is GdVector3 uvScale ) info.UvScale = uvScale;
			if ( material["shader_param/uv1_offset"] is GdVector3 uvOffset ) info.UvOffset = uvOffset;

			if ( code.Contains( "snapRes", StringComparison.Ordinal ) )
			{
				var declared = Regex.Match( code, @"uniform\s+float\s+snapRes\s*=\s*([0-9.]+)" );
				info.SnapResolution = material["shader_param/snapRes"] switch
				{
					double d => (float)d,
					float f => f,
					long l => l,
					_ => declared.Success ? Number( declared.Groups[1].Value ) : 50,
				};
			}

			ReadRipple( code, info );

			// SpatialMaterial's pixel dither fade, baked into a shader (exit.tres, the laser dot): fade =
			// smoothstep(distance_fade_min, distance_fade_max, depth), discarded below a 4×4 Bayer threshold.
			if ( code.Contains( "distance_fade_max", StringComparison.Ordinal ) && code.Contains( "discard", StringComparison.Ordinal ) )
			{
				static float Param( object v ) => v switch { double d => (float)d, float f => f, long l => l, _ => 0 };
				info.DitherFadeMin = Param( material["shader_param/distance_fade_min"] );
				info.DitherFadeMax = Param( material["shader_param/distance_fade_max"] );
			}

			var fromColor = Regex.Match( code, @"ALPHA\s*=\s*\(\s*ALBEDO\.[rg]\s*\+\s*ALBEDO\.[rg]\s*\)\s*\*\s*([0-9.]+)" );
			if ( fromColor.Success )
				info.AlphaFromColor = Number( fromColor.Groups[1].Value );

			// Shaders that write ALPHA are see-through: the game's procedural glass, its water, and the exit, whose
			// texture has alpha.
			if ( code.Contains( "ALPHA" ) )
			{
				info.Transparent = true;
				if ( texture is null && tint is null )
					info.AlbedoColor = new GdColor( 1, 1, 1, 0.35f );
			}
		}
	}

	/// <summary>
	/// A vertex shader's <c>UV = ... + vec2(-TIME*0.5, -TIME*0.5)</c> as UV per second. Only this simple linear scroll is
	/// read; wobbling and other TIME effects are left still.
	/// </summary>
	static GdVector2 ReadUvScroll( string code )
	{
		var m = Regex.Match( code, @"UV\s*=\s*UV[^;]*vec2\(\s*(-?)\s*TIME\s*\*\s*([0-9.]+)\s*,\s*(-?)\s*TIME\s*\*\s*([0-9.]+)\s*\)" );
		if ( !m.Success )
			return default;

		static float Part( Match m, int sign, int value ) =>
			(m.Groups[sign].Value == "-" ? -1 : 1) * float.Parse( m.Groups[value].Value, System.Globalization.CultureInfo.InvariantCulture );

		return new GdVector2( Part( m, 1, 2 ), Part( m, 3, 4 ) );
	}

	static float Number( string text ) => float.Parse( text, System.Globalization.CultureInfo.InvariantCulture );

	/// <summary>
	/// The water shaders' fragment uv wobble: <c>uv.x = cos(UV.y * 10.0 + TIME) * 0.01 + 1.0</c> and the matching
	/// <c>uv.y = sin(UV.x ...)</c> (water), or <c>cos(10.0 + TIME * 0.5) * 0.0025 + 1.0</c> (swamp water).
	/// </summary>
	static void ReadRipple( string code, MaterialInfo info )
	{
		const string Pattern = @"uv\.{0}\s*=\s*{1}\(\s*(?:UV\.{2}\s*\*\s*([0-9.]+)\s*\+\s*)?(?:([0-9.]+)\s*\+\s*)?TIME(?:\s*\*\s*([0-9.]+))?\s*\)\s*\*\s*([0-9.]+)\s*\+\s*1\.0";
		var x = Regex.Match( code, string.Format( Pattern, "x", "cos", "y" ) );
		var y = Regex.Match( code, string.Format( Pattern, "y", "sin", "x" ) );
		if ( !x.Success || !y.Success )
			return;

		static float Or( Group g, float fallback ) => g.Success ? Number( g.Value ) : fallback;

		info.RippleAmplitude = new GdVector2( Or( x.Groups[4], 0 ), Or( y.Groups[4], 0 ) );
		info.RippleFrequency = Or( x.Groups[1], 0 );
		info.RipplePhase = Or( x.Groups[2], 0 );
		info.RippleSpeed = Or( x.Groups[3], 1 );
	}

	static void ReadRenderMode( string code, MaterialInfo info )
	{
		var start = code.IndexOf( "render_mode", StringComparison.Ordinal );
		if ( start < 0 )
			return;

		var end = code.IndexOf( ';', start );
		var modes = end > start ? code[start..end] : code[start..];

		info.Unshaded |= modes.Contains( "unshaded" );
		info.DoubleSided |= modes.Contains( "cull_disabled" );
		if ( modes.Contains( "blend_add" ) ) info.BlendMode = 1;
		else if ( modes.Contains( "blend_sub" ) ) info.BlendMode = 2;
		else if ( modes.Contains( "blend_mul" ) ) info.BlendMode = 3;
	}

	static string TexturePath( object value ) => value switch
	{
		GdResourceRef { External: true, Path: { } path } when IsImage( path ) => path,
		_ => null,
	};

	static bool IsImage( string path ) => GodotPath.Extension( path ) is "png" or "jpg" or "jpeg" or "webp" or "bmp" or "tga" or "svg";
}
