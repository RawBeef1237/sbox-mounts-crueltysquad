using System;
using System.Buffers.Binary;

namespace CrueltySquad.Godot;

/// <summary>Godot 3 <c>Image::Format</c> values.</summary>
public enum GodotImageFormat
{
	L8, LA8, R8, RG8, RGB8, RGBA8, RGBA4444, RGBA5551,
	RF, RGF, RGBF, RGBAF, RH, RGH, RGBH, RGBAH, RGBE9995,
	DXT1, DXT3, DXT5, RGTC_R, RGTC_RG,
	BPTC_RGBA, BPTC_RGBF, BPTC_RGBFU,
	PVRTC2, PVRTC2A, PVRTC4, PVRTC4A,
	ETC, ETC2_R11, ETC2_R11S, ETC2_RG11, ETC2_RG11S, ETC2_RGB8, ETC2_RGBA8, ETC2_RGB8A1,
}

/// <summary>Godot 3 texture flags stored in a .stex header.</summary>
[Flags]
public enum GodotTextureFlags : uint
{
	None = 0,
	Mipmaps = 1,
	Repeat = 2,
	Filter = 4,
	AnisotropicFilter = 8,
	ConvertToLinear = 16,
	MirroredRepeat = 32,
	VideoSurface = 2048,
}

/// <summary>
/// A decoded Godot 3 <c>.stex</c> (StreamTexture). Depending on how it was imported, the pixels come back as an
/// encoded image file (<see cref="EncodedImage"/>), GPU-ready block-compressed data with its mip chain
/// (<see cref="BlockCompressed"/>), or plain RGBA8 for the top level (<see cref="Rgba"/>).
/// </summary>
public sealed class StreamTexture
{
	const uint Magic = 0x54534447; // "GDST"

	const uint BitLossless = 1 << 20;
	const uint BitLossy = 1 << 21;
	const uint BitHasMipmaps = 1 << 23;

	public int Width { get; private init; }
	public int Height { get; private init; }

	/// <summary>Size the texture should be presented at, if the importer resized it.</summary>
	public int DisplayWidth { get; private init; }
	public int DisplayHeight { get; private init; }

	public GodotTextureFlags Flags { get; private init; }
	public GodotImageFormat Format { get; private init; }

	/// <summary>Should be sampled with linear filtering. Cruelty Squad turns this off for its pixelated look.</summary>
	public bool Filtered => Flags.HasFlag( GodotTextureFlags.Filter );
	public bool Repeats => Flags.HasFlag( GodotTextureFlags.Repeat ) || Flags.HasFlag( GodotTextureFlags.MirroredRepeat );

	/// <summary>A PNG or WebP file for the top mip, when the texture was stored lossless/lossy.</summary>
	public byte[] EncodedImage { get; private init; }

	/// <summary>DXT1/DXT3/DXT5 data with <see cref="MipCount"/> levels, when the size is block-aligned.</summary>
	public byte[] BlockCompressed { get; private init; }

	/// <summary>Top-level RGBA8 pixels, for every other format.</summary>
	public byte[] Rgba { get; private init; }

	public int MipCount { get; private init; } = 1;

	public static StreamTexture Read( byte[] data )
	{
		var span = data.AsSpan();
		if ( span.Length < 20 || BinaryPrimitives.ReadUInt32LittleEndian( span ) != Magic )
			throw new InvalidDataException( "Not a Godot 3 .stex" );

		int width = BinaryPrimitives.ReadUInt16LittleEndian( span[4..] );
		int customWidth = BinaryPrimitives.ReadUInt16LittleEndian( span[6..] );
		int height = BinaryPrimitives.ReadUInt16LittleEndian( span[8..] );
		int customHeight = BinaryPrimitives.ReadUInt16LittleEndian( span[10..] );
		var flags = (GodotTextureFlags)BinaryPrimitives.ReadUInt32LittleEndian( span[12..] );
		var formatBits = BinaryPrimitives.ReadUInt32LittleEndian( span[16..] );
		var format = (GodotImageFormat)(formatBits & 0xFFFFF);
		var body = span[20..];

		var displayWidth = customWidth != 0 ? customWidth : width;
		var displayHeight = customHeight != 0 ? customHeight : height;

		if ( (formatBits & (BitLossless | BitLossy)) != 0 )
		{
			// u32 mip count, then per mip: u32 size + ("PNG " | "WEBP") + file. Only the top mip is needed.
			var mipCount = BinaryPrimitives.ReadUInt32LittleEndian( body );
			if ( mipCount == 0 )
				throw new InvalidDataException( "Encoded .stex has no images" );

			var size = (int)BinaryPrimitives.ReadUInt32LittleEndian( body[4..] );
			var image = body.Slice( 8, size );

			if ( image.Length >= 4 && (image.StartsWith( "PNG "u8 ) || image.StartsWith( "WEBP"u8 )) )
				image = image[4..];

			return new StreamTexture
			{
				Width = width, Height = height, DisplayWidth = displayWidth, DisplayHeight = displayHeight,
				Flags = flags, Format = format, EncodedImage = image.ToArray(),
			};
		}

		var hasMips = (formatBits & BitHasMipmaps) != 0;
		var levels = hasMips ? ImageLayout.LevelCount( width, height ) : 1;
		var levelsPresent = ImageLayout.LevelsThatFit( format, width, height, levels, body.Length );

		if ( levelsPresent == 0 )
			throw new InvalidDataException( $"{format} .stex is too short for {width}x{height}" );

		var blockAligned = width % 4 == 0 && height % 4 == 0;

		if ( format is GodotImageFormat.DXT1 or GodotImageFormat.DXT3 or GodotImageFormat.DXT5 && blockAligned )
		{
			// Upload as-is, but only the mips whose sizes are block-aligned (s&box/D3D need whole blocks per level).
			var uploadLevels = 1;
			while ( uploadLevels < levelsPresent && (width >> uploadLevels) % 4 == 0 && (height >> uploadLevels) % 4 == 0 && (width >> uploadLevels) > 0 && (height >> uploadLevels) > 0 )
				uploadLevels++;

			var bytes = ImageLayout.ChainSize( format, width, height, uploadLevels );

			return new StreamTexture
			{
				Width = width, Height = height, DisplayWidth = displayWidth, DisplayHeight = displayHeight,
				Flags = flags, Format = format, BlockCompressed = body[..bytes].ToArray(), MipCount = uploadLevels,
			};
		}

		return new StreamTexture
		{
			Width = width, Height = height, DisplayWidth = displayWidth, DisplayHeight = displayHeight,
			Flags = flags, Format = format, Rgba = PixelConverter.ToRgba8( format, width, height, body ),
		};
	}
}

/// <summary>Sizes of Godot image data, matching <c>Image::_get_dst_image_size</c>.</summary>
public static class ImageLayout
{
	/// <summary>Number of mip levels in a full chain down to 1x1.</summary>
	public static int LevelCount( int width, int height )
	{
		var levels = 1;
		while ( width > 1 || height > 1 )
		{
			width = Math.Max( 1, width >> 1 );
			height = Math.Max( 1, height >> 1 );
			levels++;
		}
		return levels;
	}

	/// <summary>Bytes in one level, or -1 for formats this mount doesn't understand.</summary>
	public static int LevelSize( GodotImageFormat format, int width, int height )
	{
		var (block, numerator, denominator) = Layout( format );
		if ( block == 0 )
			return -1;

		var bw = (width + block - 1) / block * block;
		var bh = (height + block - 1) / block * block;
		return bw * bh * numerator / denominator;
	}

	public static int ChainSize( GodotImageFormat format, int width, int height, int levels )
	{
		var total = 0;
		for ( var i = 0; i < levels; i++ )
			total += LevelSize( format, Math.Max( 1, width >> i ), Math.Max( 1, height >> i ) );
		return total;
	}

	public static int LevelsThatFit( GodotImageFormat format, int width, int height, int levels, int available )
	{
		var total = 0;
		for ( var i = 0; i < levels; i++ )
		{
			var size = LevelSize( format, Math.Max( 1, width >> i ), Math.Max( 1, height >> i ) );
			if ( size < 0 || total + size > available )
				return i;
			total += size;
		}
		return levels;
	}

	// (block size in pixels, bytes per pixel as a fraction)
	static (int Block, int Numerator, int Denominator) Layout( GodotImageFormat format ) => format switch
	{
		GodotImageFormat.L8 or GodotImageFormat.R8 => (1, 1, 1),
		GodotImageFormat.LA8 or GodotImageFormat.RG8 or GodotImageFormat.RGBA4444 or GodotImageFormat.RGBA5551 or GodotImageFormat.RH => (1, 2, 1),
		GodotImageFormat.RGB8 => (1, 3, 1),
		GodotImageFormat.RGBA8 or GodotImageFormat.RF or GodotImageFormat.RGH or GodotImageFormat.RGBE9995 => (1, 4, 1),
		GodotImageFormat.RGBH => (1, 6, 1),
		GodotImageFormat.RGF or GodotImageFormat.RGBAH => (1, 8, 1),
		GodotImageFormat.RGBF => (1, 12, 1),
		GodotImageFormat.RGBAF => (1, 16, 1),
		GodotImageFormat.DXT1 or GodotImageFormat.RGTC_R => (4, 1, 2),
		GodotImageFormat.DXT3 or GodotImageFormat.DXT5 or GodotImageFormat.RGTC_RG => (4, 1, 1),
		_ => (0, 0, 1),
	};
}

/// <summary>Converts the top level of Godot image data to RGBA8.</summary>
public static class PixelConverter
{
	public static byte[] ToRgba8( GodotImageFormat format, int width, int height, ReadOnlySpan<byte> src )
	{
		switch ( format )
		{
			case GodotImageFormat.DXT1:
			case GodotImageFormat.DXT3:
			case GodotImageFormat.DXT5:
			case GodotImageFormat.RGTC_R:
			case GodotImageFormat.RGTC_RG:
				return BlockDecoder.Decode( format, width, height, src );
		}

		var pixels = width * height;
		var dst = new byte[pixels * 4];

		for ( var i = 0; i < pixels; i++ )
		{
			byte r, g, b, a = 255;

			switch ( format )
			{
				case GodotImageFormat.L8: r = g = b = src[i]; break;
				case GodotImageFormat.LA8: r = g = b = src[i * 2]; a = src[i * 2 + 1]; break;
				case GodotImageFormat.R8: r = src[i]; g = b = 0; break;
				case GodotImageFormat.RG8: r = src[i * 2]; g = src[i * 2 + 1]; b = 0; break;
				case GodotImageFormat.RGB8: r = src[i * 3]; g = src[i * 3 + 1]; b = src[i * 3 + 2]; break;
				case GodotImageFormat.RGBA8: r = src[i * 4]; g = src[i * 4 + 1]; b = src[i * 4 + 2]; a = src[i * 4 + 3]; break;
				case GodotImageFormat.RGBA4444:
				{
					var v = BinaryPrimitives.ReadUInt16LittleEndian( src[(i * 2)..] );
					r = (byte)((v >> 12 & 0xF) * 17); g = (byte)((v >> 8 & 0xF) * 17); b = (byte)((v >> 4 & 0xF) * 17); a = (byte)((v & 0xF) * 17);
					break;
				}
				case GodotImageFormat.RGBA5551:
				{
					var v = BinaryPrimitives.ReadUInt16LittleEndian( src[(i * 2)..] );
					r = Expand5( v >> 11 ); g = Expand5( v >> 6 ); b = Expand5( v >> 1 ); a = (byte)((v & 1) * 255);
					break;
				}
				case GodotImageFormat.RGBE9995:
				{
					var v = BinaryPrimitives.ReadUInt32LittleEndian( src[(i * 4)..] );
					var scale = MathF.Pow( 2, (int)(v >> 27) - 15 - 9 );
					r = Unit( (v & 0x1FF) * scale ); g = Unit( (v >> 9 & 0x1FF) * scale ); b = Unit( (v >> 18 & 0x1FF) * scale );
					break;
				}
				case GodotImageFormat.RF:
					r = Unit( BinaryPrimitives.ReadSingleLittleEndian( src[(i * 4)..] ) ); g = b = 0; break;
				case GodotImageFormat.RGF:
					r = Unit( F( src, i * 8 ) ); g = Unit( F( src, i * 8 + 4 ) ); b = 0; break;
				case GodotImageFormat.RGBF:
					r = Unit( F( src, i * 12 ) ); g = Unit( F( src, i * 12 + 4 ) ); b = Unit( F( src, i * 12 + 8 ) ); break;
				case GodotImageFormat.RGBAF:
					r = Unit( F( src, i * 16 ) ); g = Unit( F( src, i * 16 + 4 ) ); b = Unit( F( src, i * 16 + 8 ) ); a = Unit( F( src, i * 16 + 12 ) ); break;
				case GodotImageFormat.RH:
					r = Unit( H( src, i * 2 ) ); g = b = 0; break;
				case GodotImageFormat.RGH:
					r = Unit( H( src, i * 4 ) ); g = Unit( H( src, i * 4 + 2 ) ); b = 0; break;
				case GodotImageFormat.RGBH:
					r = Unit( H( src, i * 6 ) ); g = Unit( H( src, i * 6 + 2 ) ); b = Unit( H( src, i * 6 + 4 ) ); break;
				case GodotImageFormat.RGBAH:
					r = Unit( H( src, i * 8 ) ); g = Unit( H( src, i * 8 + 2 ) ); b = Unit( H( src, i * 8 + 4 ) ); a = Unit( H( src, i * 8 + 6 ) ); break;
				default:
					throw new NotSupportedException( $"Image format {format} is not supported" );
			}

			dst[i * 4] = r;
			dst[i * 4 + 1] = g;
			dst[i * 4 + 2] = b;
			dst[i * 4 + 3] = a;
		}

		return dst;
	}

	static float F( ReadOnlySpan<byte> s, int o ) => BinaryPrimitives.ReadSingleLittleEndian( s[o..] );
	static float H( ReadOnlySpan<byte> s, int o ) => (float)BinaryPrimitives.ReadHalfLittleEndian( s[o..] );
	static byte Expand5( int v ) => (byte)((v & 31) * 255 / 31);
	static byte Unit( float v ) => (byte)Math.Clamp( (int)MathF.Round( v * 255f ), 0, 255 );
}
