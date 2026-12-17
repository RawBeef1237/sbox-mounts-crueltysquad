using System;
using System.Buffers.Binary;

namespace CrueltySquad.Godot;

/// <summary>
/// Software decoder for BC1-BC5 (DXT1/3/5, RGTC). Used for textures whose size isn't a multiple of four
/// and so can't be uploaded compressed.
/// </summary>
public static class BlockDecoder
{
	public static byte[] Decode( GodotImageFormat format, int width, int height, ReadOnlySpan<byte> src )
	{
		var blockBytes = format is GodotImageFormat.DXT1 or GodotImageFormat.RGTC_R ? 8 : 16;
		var blocksX = (width + 3) / 4;
		var blocksY = (height + 3) / 4;

		if ( src.Length < blocksX * blocksY * blockBytes )
			throw new InvalidDataException( $"{format} data too short for {width}x{height}" );

		var dst = new byte[width * height * 4];
		Span<byte> block = stackalloc byte[64]; // 4x4 RGBA
		Span<byte> channel = stackalloc byte[16];

		for ( var by = 0; by < blocksY; by++ )
		{
			for ( var bx = 0; bx < blocksX; bx++ )
			{
				var data = src.Slice( (by * blocksX + bx) * blockBytes, blockBytes );

				switch ( format )
				{
					case GodotImageFormat.DXT1:
						DecodeColor( data, block, allowPunchThrough: true );
						break;
					case GodotImageFormat.DXT3:
						DecodeColor( data[8..], block, allowPunchThrough: false );
						for ( var i = 0; i < 16; i++ )
							block[i * 4 + 3] = (byte)((data[i / 2] >> (i % 2 * 4) & 0xF) * 17);
						break;
					case GodotImageFormat.DXT5:
						DecodeColor( data[8..], block, allowPunchThrough: false );
						DecodeChannel( data, channel );
						for ( var i = 0; i < 16; i++ ) block[i * 4 + 3] = channel[i];
						break;
					case GodotImageFormat.RGTC_R:
						DecodeChannel( data, channel );
						for ( var i = 0; i < 16; i++ ) { block[i * 4] = channel[i]; block[i * 4 + 1] = 0; block[i * 4 + 2] = 0; block[i * 4 + 3] = 255; }
						break;
					case GodotImageFormat.RGTC_RG:
						DecodeChannel( data, channel );
						for ( var i = 0; i < 16; i++ ) block[i * 4] = channel[i];
						DecodeChannel( data[8..], channel );
						for ( var i = 0; i < 16; i++ ) { block[i * 4 + 1] = channel[i]; block[i * 4 + 2] = 0; block[i * 4 + 3] = 255; }
						break;
					default:
						throw new NotSupportedException( $"{format} is not a block format" );
				}

				for ( var y = 0; y < 4; y++ )
				{
					var py = by * 4 + y;
					if ( py >= height ) break;

					for ( var x = 0; x < 4; x++ )
					{
						var px = bx * 4 + x;
						if ( px >= width ) break;

						block.Slice( (y * 4 + x) * 4, 4 ).CopyTo( dst.AsSpan( (py * width + px) * 4 ) );
					}
				}
			}
		}

		return dst;
	}

	static void DecodeColor( ReadOnlySpan<byte> data, Span<byte> block, bool allowPunchThrough )
	{
		var c0 = BinaryPrimitives.ReadUInt16LittleEndian( data );
		var c1 = BinaryPrimitives.ReadUInt16LittleEndian( data[2..] );
		var indices = BinaryPrimitives.ReadUInt32LittleEndian( data[4..] );

		Span<int> palette = stackalloc int[16];
		Unpack565( c0, palette[..4] );
		Unpack565( c1, palette[4..8] );

		for ( var c = 0; c < 3; c++ )
		{
			if ( c0 > c1 || !allowPunchThrough )
			{
				palette[8 + c] = (2 * palette[c] + palette[4 + c]) / 3;
				palette[12 + c] = (palette[c] + 2 * palette[4 + c]) / 3;
			}
			else
			{
				palette[8 + c] = (palette[c] + palette[4 + c]) / 2;
				palette[12 + c] = 0;
			}
		}

		palette[11] = 255;
		palette[15] = c0 > c1 || !allowPunchThrough ? 255 : 0;

		for ( var i = 0; i < 16; i++ )
		{
			var index = (int)(indices >> (i * 2) & 3);
			for ( var c = 0; c < 4; c++ )
				block[i * 4 + c] = (byte)palette[index * 4 + c];
		}
	}

	static void Unpack565( ushort v, Span<int> rgba )
	{
		rgba[0] = (v >> 11 & 31) * 255 / 31;
		rgba[1] = (v >> 5 & 63) * 255 / 63;
		rgba[2] = (v & 31) * 255 / 31;
		rgba[3] = 255;
	}

	/// <summary>The 8-byte interpolated single-channel block shared by BC3 alpha, BC4 and BC5.</summary>
	static void DecodeChannel( ReadOnlySpan<byte> data, Span<byte> output )
	{
		int a0 = data[0], a1 = data[1];
		Span<int> values = stackalloc int[8];
		values[0] = a0;
		values[1] = a1;

		if ( a0 > a1 )
		{
			for ( var i = 1; i < 7; i++ )
				values[i + 1] = ((7 - i) * a0 + i * a1) / 7;
		}
		else
		{
			for ( var i = 1; i < 5; i++ )
				values[i + 1] = ((5 - i) * a0 + i * a1) / 5;
			values[6] = 0;
			values[7] = 255;
		}

		ulong bits = 0;
		for ( var i = 0; i < 6; i++ )
			bits |= (ulong)data[2 + i] << (8 * i);

		for ( var i = 0; i < 16; i++ )
			output[i] = (byte)values[(int)(bits >> (3 * i) & 7)];
	}
}
