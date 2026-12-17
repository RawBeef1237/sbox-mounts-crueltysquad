using System;
using System.Buffers.Binary;

namespace CrueltySquad.Godot;

/// <summary>
/// Godot's block-compressed file container (<c>FileAccessCompressed</c>), used by <c>RSCC</c> resources.
/// </summary>
public static class GodotCompression
{
	public enum Mode
	{
		FastLz = 0,
		Deflate = 1,
		Zstd = 2,
		Gzip = 3,
	}

	/// <summary>Reads the compression mode of a compressed file without decompressing it.</summary>
	public static Mode PeekMode( byte[] file, int headerOffset ) =>
		(Mode)BinaryPrimitives.ReadUInt32LittleEndian( file.AsSpan( headerOffset ) );

	/// <summary>
	/// Decompresses a whole container. <paramref name="headerOffset"/> points just past the 4-byte magic.
	/// </summary>
	public static byte[] DecompressFile( byte[] file, int headerOffset )
	{
		var span = file.AsSpan();
		var pos = headerOffset;

		var mode = (Mode)BinaryPrimitives.ReadUInt32LittleEndian( span[pos..] ); pos += 4;
		var blockSize = (int)BinaryPrimitives.ReadUInt32LittleEndian( span[pos..] ); pos += 4;
		var total = (int)BinaryPrimitives.ReadUInt32LittleEndian( span[pos..] ); pos += 4;

		if ( blockSize <= 0 || total < 0 )
			throw new InvalidDataException( "Bad compressed file header" );

		var blockCount = total / blockSize + 1;
		var sizes = new int[blockCount];
		for ( var i = 0; i < blockCount; i++, pos += 4 )
			sizes[i] = (int)BinaryPrimitives.ReadUInt32LittleEndian( span[pos..] );

		var output = new byte[total];
		var written = 0;

		for ( var i = 0; i < blockCount && written < total; i++ )
		{
			var expected = Math.Min( blockSize, total - written );
			var block = span.Slice( pos, sizes[i] );
			pos += sizes[i];

			var produced = DecompressBlock( mode, block, output.AsSpan( written, expected ) );
			if ( produced != expected )
				throw new InvalidDataException( $"Compressed block {i} produced {produced} bytes, expected {expected}" );

			written += produced;
		}

		return output;
	}

	static int DecompressBlock( Mode mode, ReadOnlySpan<byte> input, Span<byte> output ) => mode switch
	{
		Mode.FastLz => FastLz.Decompress( input, output ),
		Mode.Zstd => Zstd.Decompress( input, output ),
		_ => throw new NotSupportedException( $"Godot compression mode {mode} is not supported yet" ),
	};
}

/// <summary>FastLZ decompressor (levels 1 and 2), as used by Godot's <c>MODE_FASTLZ</c>.</summary>
public static class FastLz
{
	public static int Decompress( ReadOnlySpan<byte> input, Span<byte> output )
	{
		if ( input.Length == 0 )
			return 0;

		var level = (input[0] >> 5) + 1;
		var ip = 0;
		var op = 0;
		int ctrl = input[ip++] & 31;

		while ( true )
		{
			if ( ctrl >= 32 )
			{
				var length = (ctrl >> 5) - 1;
				var offset = (ctrl & 31) << 8;
				var reference = op - offset - 1;

				if ( level == 1 )
				{
					if ( length == 6 )
						length += input[ip++];

					reference -= input[ip++];
				}
				else
				{
					if ( length == 6 )
					{
						int code;
						do
						{
							code = input[ip++];
							length += code;
						}
						while ( code == 255 );
					}

					int distance = input[ip++];
					reference -= distance;

					if ( distance == 255 && offset == 31 << 8 )
					{
						offset = input[ip++] << 8;
						offset += input[ip++];
						reference = op - offset - 8191 - 1;
					}
				}

				length += 3;

				if ( reference < 0 || op + length > output.Length )
					throw new InvalidDataException( "Corrupt FastLZ data" );

				// Byte-by-byte: matches may overlap the bytes they produce.
				for ( var i = 0; i < length; i++ )
					output[op++] = output[reference++];
			}
			else
			{
				var count = ctrl + 1;
				if ( ip + count > input.Length || op + count > output.Length )
					throw new InvalidDataException( "Corrupt FastLZ data" );

				input.Slice( ip, count ).CopyTo( output[op..] );
				ip += count;
				op += count;
			}

			if ( ip >= input.Length )
				break;

			ctrl = input[ip++];
		}

		return op;
	}
}
