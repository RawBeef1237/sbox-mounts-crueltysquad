using System;
using System.Buffers.Binary;

namespace CrueltySquad.Godot;

public enum GodotSoundKind { Wav, Ogg, Mp3 }

/// <summary>
/// Audio pulled out of a Godot resource, ready for s&box: a RIFF WAV for <c>AudioStreamSample</c>,
/// the original Ogg/MP3 file for <c>AudioStreamOGGVorbis</c>/<c>AudioStreamMP3</c>.
/// </summary>
public sealed class GodotSound
{
	public GodotSoundKind Kind { get; init; }
	public byte[] Data { get; init; }
	public bool Loops { get; init; }

	/// <summary>Loop start in samples (WAV) or seconds (Ogg/MP3).</summary>
	public double LoopStart { get; init; }

	public int SampleRate { get; init; }
	public int Channels { get; init; }

	/// <summary>
	/// Reads a sound from a file in the pack: an imported resource (<c>.sample</c>, <c>.oggstr</c>, <c>.mp3str</c>)
	/// or a raw .wav/.ogg/.mp3 shipped without importing.
	/// </summary>
	public static GodotSound Read( string path, byte[] data )
	{
		if ( BinaryResource.IsBinaryResource( data ) )
			return FromResource( BinaryResource.Read( data ).Main );

		return GodotPath.Extension( path ) switch
		{
			"wav" => new GodotSound { Kind = GodotSoundKind.Wav, Data = data },
			"ogg" => new GodotSound { Kind = GodotSoundKind.Ogg, Data = data },
			"mp3" => new GodotSound { Kind = GodotSoundKind.Mp3, Data = data },
			_ => throw new NotSupportedException( $"Unknown audio file {path}" ),
		};
	}

	public static GodotSound FromResource( GdResource stream )
	{
		switch ( stream?.Type )
		{
			case "AudioStreamSample":
				return FromSample( stream );

			case "AudioStreamOGGVorbis":
				return new GodotSound
				{
					Kind = GodotSoundKind.Ogg,
					Data = stream.Get<byte[]>( "data" ) ?? throw new InvalidDataException( "Ogg stream has no data" ),
					Loops = stream.GetBool( "loop" ),
					LoopStart = stream.GetFloat( "loop_offset" ),
				};

			case "AudioStreamMP3":
				return new GodotSound
				{
					Kind = GodotSoundKind.Mp3,
					Data = stream.Get<byte[]>( "data" ) ?? throw new InvalidDataException( "MP3 stream has no data" ),
					Loops = stream.GetBool( "loop" ),
					LoopStart = stream.GetFloat( "loop_offset" ),
				};

			default:
				throw new NotSupportedException( $"Unsupported audio stream type {stream?.Type ?? "(none)"}" );
		}
	}

	static GodotSound FromSample( GdResource sample )
	{
		var data = sample.Get<byte[]>( "data" ) ?? [];
		var format = sample.GetInt( "format" ); // 0 = 8-bit, 1 = 16-bit, 2 = IMA ADPCM
		var stereo = sample.GetBool( "stereo" );
		var rate = sample.GetInt( "mix_rate", 44100 );
		var loopMode = sample.GetInt( "loop_mode" ); // 0 = off, 1 = forward, 2 = ping-pong, 3 = backward
		var loopBegin = sample.GetInt( "loop_begin" );
		var loopEnd = sample.GetInt( "loop_end" );
		var channels = stereo ? 2 : 1;

		var pcm = format switch
		{
			0 => Pcm8ToPcm16( data ),
			1 => data,
			2 => ImaAdpcm.Decode( data, channels ),
			_ => throw new NotSupportedException( $"Unknown AudioStreamSample format {format}" ),
		};

		var loops = loopMode != 0 && loopEnd > loopBegin;

		return new GodotSound
		{
			Kind = GodotSoundKind.Wav,
			Data = Wav.Build( pcm, channels, rate, loops ? (loopBegin, loopEnd) : null ),
			Loops = loops,
			LoopStart = loopBegin,
			SampleRate = rate,
			Channels = channels,
		};
	}

	/// <summary>Godot stores 8-bit samples signed.</summary>
	static byte[] Pcm8ToPcm16( byte[] data )
	{
		var output = new byte[data.Length * 2];
		for ( var i = 0; i < data.Length; i++ )
			BinaryPrimitives.WriteInt16LittleEndian( output.AsSpan( i * 2 ), (short)((sbyte)data[i] << 8) );
		return output;
	}
}

/// <summary>
/// Godot's IMA-ADPCM layout: each channel is a 4-byte header (predictor, step index) followed by
/// low-nibble-first codes; stereo files interleave the two channel streams byte by byte.
/// </summary>
public static class ImaAdpcm
{
	static readonly int[] IndexTable = [-1, -1, -1, -1, 2, 4, 6, 8, -1, -1, -1, -1, 2, 4, 6, 8];

	static readonly int[] StepTable =
	[
		7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97, 107, 118,
		130, 143, 157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658, 724, 796, 876, 963, 1060,
		1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358, 5894, 6484,
		7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899, 15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767,
	];

	public static byte[] Decode( byte[] data, int channels )
	{
		var perChannel = data.Length / channels;
		if ( perChannel < 4 )
			return [];

		var frames = (perChannel - 4) * 2;
		var output = new byte[frames * channels * 2];

		for ( var ch = 0; ch < channels; ch++ )
		{
			byte At( int i ) => data[i * channels + ch];

			int predictor = (short)(At( 0 ) | At( 1 ) << 8);
			var stepIndex = Math.Clamp( (int)At( 2 ), 0, 88 );

			for ( var n = 0; n < frames; n++ )
			{
				var b = At( 4 + n / 2 );
				var nibble = n % 2 == 0 ? b & 0xF : b >> 4;
				var step = StepTable[stepIndex];

				var diff = step >> 3;
				if ( (nibble & 1) != 0 ) diff += step >> 2;
				if ( (nibble & 2) != 0 ) diff += step >> 1;
				if ( (nibble & 4) != 0 ) diff += step;
				if ( (nibble & 8) != 0 ) diff = -diff;

				predictor = Math.Clamp( predictor + diff, short.MinValue, short.MaxValue );
				stepIndex = Math.Clamp( stepIndex + IndexTable[nibble], 0, 88 );

				BinaryPrimitives.WriteInt16LittleEndian( output.AsSpan( (n * channels + ch) * 2 ), (short)predictor );
			}
		}

		return output;
	}
}

/// <summary>Writes 16-bit PCM WAV files, with a <c>smpl</c> chunk when the sound loops.</summary>
public static class Wav
{
	public static byte[] Build( byte[] pcm16, int channels, int rate, (int Start, int End)? loop )
	{
		var loopChunk = loop is null ? 0 : 8 + 36 + 24;
		var output = new byte[12 + 24 + loopChunk + 8 + pcm16.Length];
		var o = 0;

		void Tag( string tag ) { for ( var i = 0; i < 4; i++ ) output[o++] = (byte)tag[i]; }
		void U32( uint v ) { BinaryPrimitives.WriteUInt32LittleEndian( output.AsSpan( o ), v ); o += 4; }
		void U16( ushort v ) { BinaryPrimitives.WriteUInt16LittleEndian( output.AsSpan( o ), v ); o += 2; }

		Tag( "RIFF" ); U32( (uint)(output.Length - 8) ); Tag( "WAVE" );

		Tag( "fmt " ); U32( 16 );
		U16( 1 ); U16( (ushort)channels ); U32( (uint)rate );
		U32( (uint)(rate * channels * 2) ); U16( (ushort)(channels * 2) ); U16( 16 );

		if ( loop is { } l )
		{
			Tag( "smpl" ); U32( 36 + 24 );
			U32( 0 ); U32( 0 ); U32( (uint)(1_000_000_000L / Math.Max( 1, rate )) ); U32( 60 ); U32( 0 ); U32( 0 ); U32( 0 );
			U32( 1 ); U32( 0 );
			U32( 0 ); U32( 0 ); U32( (uint)l.Start ); U32( (uint)Math.Max( l.Start, l.End - 1 ) ); U32( 0 ); U32( 0 );
		}

		Tag( "data" ); U32( (uint)pcm16.Length );
		pcm16.CopyTo( output, o );

		return output;
	}
}
