using CrueltySquad.Godot;

namespace CrueltySquad;

/// <summary>Loads a Godot .stex (or a raw PNG/JPG/WebP in the pack) as an s&box texture.</summary>
sealed class GodotTextureLoader( GodotAsset asset ) : ResourceLoader<CrueltySquadMount>
{
	public GodotAsset Asset { get; } = asset;

	protected override object Load() => Host.GetTexture( Asset.Name );
}

static class GodotTextures
{
	/// <summary>Creates a texture from the pack file holding a texture asset.</summary>
	public static Texture Create( string name, GodotAsset asset, byte[] data ) => Create( name, asset, data, out _ );

	/// <summary>
	/// Creates a texture from the pack file holding a texture asset, with the mip levels Godot 3 gives it: none unless
	/// its import flags ask for mipmaps (most of the game's textures don't, and stay sharp and grainy far off), and then
	/// generated for PNG and raw textures but only those stored for block-compressed ones (Godot can't generate them,
	/// and ignores the flag). <paramref name="filtered"/> is its filter flag: smooth (linear) sampling instead of the
	/// game's usual nearest texel.
	/// </summary>
	public static Texture Create( string name, GodotAsset asset, byte[] data, out bool filtered )
	{
		filtered = false;
		if ( data is null )
			return null;

		if ( !asset.DataPath.EndsWith( ".stex", System.StringComparison.OrdinalIgnoreCase ) )
			return FromImageFile( name, data, true );

		var texture = StreamTexture.Read( data );
		filtered = texture.Filtered;
		var mipmaps = texture.Flags.HasFlag( GodotTextureFlags.Mipmaps );

		if ( texture.EncodedImage is not null )
			return FromImageFile( name, texture.EncodedImage, mipmaps );

		if ( texture.BlockCompressed is not null )
		{
			var format = texture.Format switch
			{
				GodotImageFormat.DXT1 => ImageFormat.DXT1,
				GodotImageFormat.DXT3 => ImageFormat.DXT3,
				_ => ImageFormat.DXT5,
			};
			var levels = mipmaps ? texture.MipCount : 1;
			var bytes = texture.BlockCompressed;
			if ( levels < texture.MipCount )
			{
				// The top level alone: 4×4 blocks of 8 bytes (DXT1) or 16.
				var top = ((texture.Width + 3) / 4) * ((texture.Height + 3) / 4) * (format == ImageFormat.DXT1 ? 8 : 16);
				bytes = System.MemoryExtensions.AsSpan( bytes, 0, System.Math.Min( top, bytes.Length ) ).ToArray();
			}
			return new Texture2DBuilder()
				.WithName( name )
				.WithFormat( format )
				.WithSize( texture.Width, texture.Height )
				.WithData( bytes )
				.WithMips( levels )
				.WithStaticUsage()
				.Finish();
		}

		var builder = Texture.Create( texture.Width, texture.Height )
			.WithName( name )
			.WithData( texture.Rgba );
		return (mipmaps ? builder.WithMips() : builder).Finish();
	}

	static Texture FromImageFile( string name, byte[] data, bool mipmaps )
	{
		using var bitmap = Bitmap.CreateFromBytes( data );
		if ( bitmap is null )
			return null;
		if ( mipmaps )
			return bitmap.ToTexture();

		var pixels = bitmap.GetPixels32();
		var rgba = new byte[pixels.Length * 4];
		for ( var i = 0; i < pixels.Length; i++ )
		{
			rgba[i * 4] = pixels[i].r;
			rgba[i * 4 + 1] = pixels[i].g;
			rgba[i * 4 + 2] = pixels[i].b;
			rgba[i * 4 + 3] = pixels[i].a;
		}
		return Texture.Create( bitmap.Width, bitmap.Height )
			.WithName( name )
			.WithData( rgba )
			.Finish();
	}
}
