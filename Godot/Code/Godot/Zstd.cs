using System;
using System.Buffers.Binary;

namespace CrueltySquad.Godot;

/// <summary>
/// A small Zstandard decoder (RFC 8878): single-threaded, no dictionaries. Enough for the frames Godot writes
/// into compressed resource files.
/// </summary>
public static class Zstd
{
	const uint FrameMagic = 0xFD2FB528;

	/// <summary>Decodes all frames in <paramref name="input"/> into <paramref name="output"/>; returns bytes written.</summary>
	public static int Decompress( ReadOnlySpan<byte> input, Span<byte> output )
	{
		var ip = 0;
		var op = 0;

		while ( ip + 4 <= input.Length )
		{
			var magic = BinaryPrimitives.ReadUInt32LittleEndian( input[ip..] );

			if ( (magic & 0xFFFFFFF0) == 0x184D2A50 )
			{
				// Skippable frame
				var size = (int)BinaryPrimitives.ReadUInt32LittleEndian( input[(ip + 4)..] );
				ip += 8 + size;
				continue;
			}

			if ( magic != FrameMagic )
				throw new InvalidDataException( "Not a Zstandard frame" );

			ip += 4;
			op += new FrameDecoder().Decode( input, ref ip, output, op );
		}

		return op;
	}

	sealed class FrameDecoder
	{
		// State carried between the blocks of one frame.
		HuffmanTable _huffman;
		FseTable _llTable, _ofTable, _mlTable;
		readonly int[] _rep = [1, 4, 8];
		byte[] _literals = new byte[1 << 17];

		public int Decode( ReadOnlySpan<byte> input, ref int ip, Span<byte> output, int outputStart )
		{
			var descriptor = input[ip++];
			var fcsFlag = descriptor >> 6;
			var singleSegment = (descriptor & 0x20) != 0;
			var hasChecksum = (descriptor & 0x04) != 0;
			var dictIdFlag = descriptor & 0x03;

			if ( (descriptor & 0x08) != 0 )
				throw new InvalidDataException( "Reserved Zstandard frame bit set" );

			if ( !singleSegment )
				ip++; // window descriptor; the whole output is our window

			var dictIdSize = dictIdFlag switch { 0 => 0, 1 => 1, 2 => 2, _ => 4 };
			if ( dictIdSize > 0 )
			{
				var dictId = 0u;
				for ( var i = 0; i < dictIdSize; i++ ) dictId |= (uint)input[ip + i] << (8 * i);
				if ( dictId != 0 ) throw new NotSupportedException( "Zstandard dictionaries are not supported" );
				ip += dictIdSize;
			}

			ip += fcsFlag switch { 0 => singleSegment ? 1 : 0, 1 => 2, 2 => 4, _ => 8 }; // frame content size

			var op = outputStart;

			while ( true )
			{
				var header = input[ip] | input[ip + 1] << 8 | input[ip + 2] << 16;
				ip += 3;

				var last = (header & 1) != 0;
				var type = (header >> 1) & 3;
				var size = header >> 3;

				switch ( type )
				{
					case 0: // raw
						input.Slice( ip, size ).CopyTo( output[op..] );
						ip += size;
						op += size;
						break;
					case 1: // RLE
						output.Slice( op, size ).Fill( input[ip] );
						ip += 1;
						op += size;
						break;
					case 2:
						op = DecodeCompressedBlock( input.Slice( ip, size ), output, op );
						ip += size;
						break;
					default:
						throw new InvalidDataException( "Reserved Zstandard block type" );
				}

				if ( last )
					break;
			}

			if ( hasChecksum )
				ip += 4;

			return op - outputStart;
		}

		int DecodeCompressedBlock( ReadOnlySpan<byte> block, Span<byte> output, int op )
		{
			var pos = 0;
			var literalCount = DecodeLiterals( block, ref pos );
			var literals = _literals.AsSpan( 0, literalCount );

			// Number of sequences
			int sequenceCount = block[pos++];
			if ( sequenceCount >= 128 )
			{
				if ( sequenceCount < 255 )
					sequenceCount = ((sequenceCount - 128) << 8) + block[pos++];
				else
				{
					sequenceCount = block[pos] + (block[pos + 1] << 8) + 0x7F00;
					pos += 2;
				}
			}

			if ( sequenceCount == 0 )
			{
				literals.CopyTo( output[op..] );
				return op + literals.Length;
			}

			var modes = block[pos++];
			_llTable = ReadSequenceTable( block, ref pos, (modes >> 6) & 3, _llTable, Predefined.LiteralLengths, 6, 35 );
			_ofTable = ReadSequenceTable( block, ref pos, (modes >> 4) & 3, _ofTable, Predefined.Offsets, 5, 31 );
			_mlTable = ReadSequenceTable( block, ref pos, (modes >> 2) & 3, _mlTable, Predefined.MatchLengths, 6, 52 );

			var bits = new BackwardBits( block[pos..] );
			var llState = bits.Read( _llTable.Log );
			var ofState = bits.Read( _ofTable.Log );
			var mlState = bits.Read( _mlTable.Log );

			var literalPos = 0;

			for ( var s = 0; s < sequenceCount; s++ )
			{
				var ofCode = _ofTable.Symbols[ofState];
				var mlCode = _mlTable.Symbols[mlState];
				var llCode = _llTable.Symbols[llState];

				var offsetValue = (1u << ofCode) + (uint)bits.Read( ofCode );
				var matchLength = Predefined.MatchBase[mlCode] + bits.Read( Predefined.MatchBits[mlCode] );
				var literalLength = Predefined.LiteralBase[llCode] + bits.Read( Predefined.LiteralBits[llCode] );

				int offset;
				if ( offsetValue > 3 )
				{
					offset = (int)(offsetValue - 3);
					_rep[2] = _rep[1];
					_rep[1] = _rep[0];
					_rep[0] = offset;
				}
				else
				{
					var index = (int)offsetValue - 1 + (literalLength == 0 ? 1 : 0);
					if ( index == 0 )
						offset = _rep[0];
					else
					{
						offset = index == 3 ? _rep[0] - 1 : _rep[index];
						if ( index != 1 ) _rep[2] = _rep[1];
						_rep[1] = _rep[0];
						_rep[0] = offset;
					}
				}

				if ( s + 1 < sequenceCount )
				{
					llState = _llTable.Next( llState, ref bits );
					mlState = _mlTable.Next( mlState, ref bits );
					ofState = _ofTable.Next( ofState, ref bits );
				}

				literals.Slice( literalPos, literalLength ).CopyTo( output[op..] );
				literalPos += literalLength;
				op += literalLength;

				var from = op - offset;
				if ( from < 0 || offset <= 0 )
					throw new InvalidDataException( "Zstandard match offset out of range" );

				for ( var i = 0; i < matchLength; i++ )
					output[op++] = output[from++];
			}

			literals[literalPos..].CopyTo( output[op..] );
			return op + literals.Length - literalPos;
		}

		int DecodeLiterals( ReadOnlySpan<byte> block, ref int pos )
		{
			var b0 = block[pos];
			var type = b0 & 3;
			var sizeFormat = (b0 >> 2) & 3;

			if ( type is 0 or 1 )
			{
				int size;
				switch ( sizeFormat )
				{
					case 0:
					case 2: size = b0 >> 3; pos += 1; break;
					case 1: size = (b0 >> 4) + (block[pos + 1] << 4); pos += 2; break;
					default: size = (b0 >> 4) + (block[pos + 1] << 4) + (block[pos + 2] << 12); pos += 3; break;
				}

				EnsureLiterals( size );
				if ( type == 0 )
				{
					block.Slice( pos, size ).CopyTo( _literals );
					pos += size;
				}
				else
				{
					_literals.AsSpan( 0, size ).Fill( block[pos] );
					pos += 1;
				}
				return size;
			}

			int regenerated, compressed, streams, headerSize;
			switch ( sizeFormat )
			{
				case 0:
				case 1:
				{
					var v = b0 | block[pos + 1] << 8 | block[pos + 2] << 16;
					regenerated = (v >> 4) & 0x3FF;
					compressed = (v >> 14) & 0x3FF;
					streams = sizeFormat == 0 ? 1 : 4;
					headerSize = 3;
					break;
				}
				case 2:
				{
					var v = BinaryPrimitives.ReadUInt32LittleEndian( block[pos..] );
					regenerated = (int)((v >> 4) & 0x3FFF);
					compressed = (int)(v >> 18);
					streams = 4;
					headerSize = 4;
					break;
				}
				default:
				{
					var v = BinaryPrimitives.ReadUInt32LittleEndian( block[pos..] );
					regenerated = (int)((v >> 4) & 0x3FFFF);
					compressed = (int)(v >> 22) | block[pos + 4] << 10;
					streams = 4;
					headerSize = 5;
					break;
				}
			}

			pos += headerSize;
			var data = block.Slice( pos, compressed );
			pos += compressed;

			if ( type == 2 )
			{
				var treeSize = HuffmanTable.Read( data, out _huffman );
				data = data[treeSize..];
			}
			else if ( _huffman is null )
			{
				throw new InvalidDataException( "Treeless Zstandard literals without a previous table" );
			}

			EnsureLiterals( regenerated );
			var output = _literals.AsSpan( 0, regenerated );

			if ( streams == 1 )
			{
				_huffman.DecodeStream( data, output );
			}
			else
			{
				int s1 = BinaryPrimitives.ReadUInt16LittleEndian( data );
				int s2 = BinaryPrimitives.ReadUInt16LittleEndian( data[2..] );
				int s3 = BinaryPrimitives.ReadUInt16LittleEndian( data[4..] );
				var streamData = data[6..];
				var chunk = (regenerated + 3) / 4;

				_huffman.DecodeStream( streamData[..s1], output[..chunk] );
				_huffman.DecodeStream( streamData.Slice( s1, s2 ), output.Slice( chunk, chunk ) );
				_huffman.DecodeStream( streamData.Slice( s1 + s2, s3 ), output.Slice( chunk * 2, chunk ) );
				_huffman.DecodeStream( streamData[(s1 + s2 + s3)..], output[(chunk * 3)..] );
			}

			return regenerated;
		}

		void EnsureLiterals( int size )
		{
			if ( _literals.Length < size )
				_literals = new byte[size];
		}

		static FseTable ReadSequenceTable( ReadOnlySpan<byte> block, ref int pos, int mode, FseTable previous, short[] predefined, int predefinedLog, int maxSymbol )
		{
			switch ( mode )
			{
				case 0:
					return FseTable.Build( predefined, predefinedLog );
				case 1:
					return FseTable.Rle( block[pos++] );
				case 2:
				{
					var counts = new short[maxSymbol + 1];
					pos += FseTable.ReadCounts( block[pos..], counts, maxSymbol, out var log, out _ );
					return FseTable.Build( counts, log );
				}
				default:
					return previous ?? throw new InvalidDataException( "Repeat Zstandard table without a previous one" );
			}
		}
	}

	/// <summary>Reads a backward bitstream: starts after the final 1 bit, then reads towards the first byte.</summary>
	ref struct BackwardBits
	{
		readonly ReadOnlySpan<byte> _data;
		int _pos;

		public BackwardBits( ReadOnlySpan<byte> data )
		{
			_data = data;
			if ( data.Length == 0 || data[^1] == 0 )
				throw new InvalidDataException( "Bad Zstandard bitstream end marker" );

			var last = data[^1];
			var marker = 7;
			while ( (last >> marker & 1) == 0 ) marker--;
			_pos = (data.Length - 1) * 8 + marker;
		}

		/// <summary>True once more bits have been read than the stream holds.</summary>
		public readonly bool Overflowed => _pos < 0;

		public int Read( int count )
		{
			if ( count == 0 ) return 0;
			var value = Peek( count );
			_pos -= count;
			return value;
		}

		public readonly int Peek( int count )
		{
			var start = _pos - count;
			if ( start >= 0 )
				return (int)(GetBits( start, count ));

			var available = count + start;
			return available <= 0 ? 0 : (int)(GetBits( 0, available ) << -start);
		}

		public void Skip( int count ) => _pos -= count;

		readonly ulong GetBits( int start, int count )
		{
			var byteIndex = start >> 3;
			ulong word = 0;
			for ( var i = 0; i < 8 && byteIndex + i < _data.Length; i++ )
				word |= (ulong)_data[byteIndex + i] << (8 * i);

			return (word >> (start & 7)) & ((1UL << count) - 1);
		}
	}

	sealed class FseTable
	{
		public int Log;
		public byte[] Symbols;
		public byte[] Bits;
		public int[] Base;

		public int Next( int state, ref BackwardBits bits ) => Base[state] + bits.Read( Bits[state] );

		public static FseTable Rle( byte symbol ) => new() { Log = 0, Symbols = [symbol], Bits = [0], Base = [0] };

		/// <summary>Reads a normalized-count table description; returns bytes consumed.</summary>
		public static int ReadCounts( ReadOnlySpan<byte> src, short[] counts, int maxSymbol, out int tableLog, out int lastSymbol )
		{
			var bitPos = 0;
			var bitStream = Peek32( src, bitPos );
			tableLog = (int)(bitStream & 0xF) + 5;
			bitPos += 4;

			var remaining = (1 << tableLog) + 1;
			var threshold = 1 << tableLog;
			var nbBits = tableLog + 1;
			var symbol = 0;
			var previousZero = false;

			while ( remaining > 1 && symbol <= maxSymbol )
			{
				if ( previousZero )
				{
					var n0 = symbol;
					while ( (Peek32( src, bitPos ) & 0xFFFF) == 0xFFFF )
					{
						n0 += 24;
						bitPos += 16;
					}
					while ( (Peek32( src, bitPos ) & 3) == 3 )
					{
						n0 += 3;
						bitPos += 2;
					}
					n0 += (int)(Peek32( src, bitPos ) & 3);
					bitPos += 2;

					if ( n0 > maxSymbol + 1 ) throw new InvalidDataException( "Bad Zstandard FSE table" );
					while ( symbol < n0 ) counts[symbol++] = 0;
					if ( symbol > maxSymbol ) break;
				}

				bitStream = Peek32( src, bitPos );
				var max = (2 * threshold - 1) - remaining;
				int count;

				if ( (bitStream & (uint)(threshold - 1)) < (uint)max )
				{
					count = (int)(bitStream & (uint)(threshold - 1));
					bitPos += nbBits - 1;
				}
				else
				{
					count = (int)(bitStream & (uint)(2 * threshold - 1));
					if ( count >= threshold ) count -= max;
					bitPos += nbBits;
				}

				count--;
				remaining -= Math.Abs( count );
				counts[symbol++] = (short)count;
				previousZero = count == 0;

				while ( remaining < threshold )
				{
					nbBits--;
					threshold >>= 1;
				}
			}

			if ( remaining != 1 )
				throw new InvalidDataException( "Bad Zstandard FSE table" );

			lastSymbol = symbol - 1;
			for ( var i = symbol; i < counts.Length; i++ ) counts[i] = 0;

			return (bitPos + 7) >> 3;
		}

		/// <summary>Up to 32 bits starting at an arbitrary bit offset, little-endian, zero past the end.</summary>
		static uint Peek32( ReadOnlySpan<byte> src, int bitPos )
		{
			var b = bitPos >> 3;
			ulong v = 0;
			for ( var i = 0; i < 5 && b + i < src.Length; i++ )
				v |= (ulong)src[b + i] << (8 * i);
			return (uint)(v >> (bitPos & 7));
		}

		public static FseTable Build( short[] counts, int tableLog )
		{
			var size = 1 << tableLog;
			var symbols = new byte[size];
			var next = new int[counts.Length];
			var high = size - 1;

			for ( var s = 0; s < counts.Length; s++ )
			{
				if ( counts[s] == -1 )
				{
					symbols[high--] = (byte)s;
					next[s] = 1;
				}
				else
				{
					next[s] = counts[s];
				}
			}

			var step = (size >> 1) + (size >> 3) + 3;
			var mask = size - 1;
			var position = 0;

			for ( var s = 0; s < counts.Length; s++ )
			{
				for ( var i = 0; i < counts[s]; i++ )
				{
					symbols[position] = (byte)s;
					do position = (position + step) & mask;
					while ( position > high );
				}
			}

			var bits = new byte[size];
			var bases = new int[size];

			for ( var u = 0; u < size; u++ )
			{
				var s = symbols[u];
				var nextState = next[s]++;
				var nb = tableLog - HighBit( nextState );
				bits[u] = (byte)nb;
				bases[u] = (nextState << nb) - size;
			}

			return new FseTable { Log = tableLog, Symbols = symbols, Bits = bits, Base = bases };
		}
	}

	sealed class HuffmanTable
	{
		int _maxBits;
		byte[] _symbols;
		byte[] _lengths;

		/// <summary>Reads a Huffman tree description; returns bytes consumed.</summary>
		public static int Read( ReadOnlySpan<byte> src, out HuffmanTable table )
		{
			var header = src[0];
			var weights = new byte[256];
			int weightCount;
			int consumed;

			if ( header >= 128 )
			{
				weightCount = header - 127;
				var bytes = (weightCount + 1) / 2;
				for ( var i = 0; i < weightCount; i++ )
				{
					var b = src[1 + i / 2];
					weights[i] = (byte)(i % 2 == 0 ? b >> 4 : b & 0xF);
				}
				consumed = 1 + bytes;
			}
			else
			{
				var compressed = src.Slice( 1, header );
				var counts = new short[256];
				var headerBytes = FseTable.ReadCounts( compressed, counts, 255, out var log, out _ );
				if ( log > 6 ) throw new InvalidDataException( "Huffman weight table log too large" );

				var fse = FseTable.Build( counts, log );
				var bits = new BackwardBits( compressed[headerBytes..] );
				int state1 = bits.Read( log ), state2 = bits.Read( log );
				weightCount = 0;

				while ( true )
				{
					weights[weightCount++] = fse.Symbols[state1];
					state1 = fse.Next( state1, ref bits );
					if ( bits.Overflowed )
					{
						weights[weightCount++] = fse.Symbols[state2];
						break;
					}

					weights[weightCount++] = fse.Symbols[state2];
					state2 = fse.Next( state2, ref bits );
					if ( bits.Overflowed )
					{
						weights[weightCount++] = fse.Symbols[state1];
						break;
					}

					if ( weightCount > 254 ) throw new InvalidDataException( "Too many Huffman weights" );
				}

				consumed = 1 + header;
			}

			// The last symbol's weight is implied: it completes the sum to a power of two.
			var total = 0;
			for ( var i = 0; i < weightCount; i++ )
				if ( weights[i] > 0 ) total += 1 << (weights[i] - 1);

			if ( total == 0 ) throw new InvalidDataException( "Empty Huffman table" );

			var maxBits = HighBit( total ) + 1;
			var rest = (1 << maxBits) - total;
			if ( (rest & (rest - 1)) != 0 ) throw new InvalidDataException( "Bad Huffman weights" );
			weights[weightCount++] = (byte)(HighBit( rest ) + 1);

			// Build the lookup table: entries for each weight are laid out lowest weight first.
			var rankCount = new int[maxBits + 2];
			for ( var i = 0; i < weightCount; i++ ) rankCount[weights[i]]++;

			var rankStart = new int[maxBits + 2];
			var next = 0;
			for ( var w = 1; w <= maxBits; w++ )
			{
				rankStart[w] = next;
				next += rankCount[w] << (w - 1);
			}

			var size = 1 << maxBits;
			var symbols = new byte[size];
			var lengths = new byte[size];

			for ( var s = 0; s < weightCount; s++ )
			{
				var w = weights[s];
				if ( w == 0 ) continue;

				var length = 1 << (w - 1);
				var start = rankStart[w];
				for ( var i = 0; i < length; i++ )
				{
					symbols[start + i] = (byte)s;
					lengths[start + i] = (byte)(maxBits + 1 - w);
				}
				rankStart[w] += length;
			}

			table = new HuffmanTable { _maxBits = maxBits, _symbols = symbols, _lengths = lengths };
			return consumed;
		}

		public void DecodeStream( ReadOnlySpan<byte> src, Span<byte> output )
		{
			var bits = new BackwardBits( src );
			for ( var i = 0; i < output.Length; i++ )
			{
				var index = bits.Peek( _maxBits );
				output[i] = _symbols[index];
				bits.Skip( _lengths[index] );
			}
		}
	}

	static int HighBit( int v )
	{
		var r = 0;
		while ( (v >>= 1) != 0 ) r++;
		return r;
	}

	static class Predefined
	{
		public static readonly short[] LiteralLengths =
			[4, 3, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 1, 1, 1, 2, 2, 2, 2, 2, 2, 2, 2, 2, 3, 2, 1, 1, 1, 1, 1, -1, -1, -1, -1];

		public static readonly short[] MatchLengths =
			[1, 4, 3, 2, 2, 2, 2, 2, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, -1, -1, -1, -1, -1, -1, -1];

		public static readonly short[] Offsets =
			[1, 1, 1, 1, 1, 1, 2, 2, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, -1, -1, -1, -1, -1];

		public static readonly int[] LiteralBase =
			[0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 18, 20, 22, 24, 28, 32, 40, 48, 64, 128, 256, 512, 1024, 2048, 4096, 8192, 16384, 32768, 65536];

		public static readonly int[] LiteralBits =
			[0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 3, 3, 4, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16];

		public static readonly int[] MatchBase =
		[
			3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34,
			35, 37, 39, 41, 43, 47, 51, 59, 67, 83, 99, 131, 259, 515, 1027, 2051, 4099, 8195, 16387, 32771, 65539,
		];

		public static readonly int[] MatchBits =
		[
			0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
			1, 1, 1, 1, 2, 2, 3, 3, 4, 4, 5, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16,
		];
	}
}
