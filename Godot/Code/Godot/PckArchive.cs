using System;
using System.Text;

namespace CrueltySquad.Godot;

/// <summary>
/// One file stored inside a Godot .pck. <see cref="Path"/> has no <c>res://</c> prefix.
/// </summary>
public sealed record PckEntry( string Path, long Offset, long Size );

/// <summary>
/// Reads Godot 3 resource packs (pack format version 1), either a standalone .pck
/// or a pack appended to the end of an exported executable.
/// </summary>
public sealed class PckArchive : IDisposable
{
	const uint Magic = 0x43504447; // "GDPC"

	readonly Stream _stream;
	readonly object _lock = new();
	readonly Dictionary<string, PckEntry> _entries = new( StringComparer.OrdinalIgnoreCase );

	public int FormatVersion { get; }
	public int EngineMajor { get; }
	public int EngineMinor { get; }
	public int EnginePatch { get; }

	/// <summary>Byte offset of the pack inside its file; non-zero for packs embedded in an executable.</summary>
	public long PackStart { get; }

	public IReadOnlyCollection<PckEntry> Entries => _entries.Values;

	public PckArchive( Stream stream )
	{
		_stream = stream ?? throw new ArgumentNullException( nameof( stream ) );

		using var br = new BinaryReader( stream, Encoding.UTF8, leaveOpen: true );

		PackStart = FindPackStart( br );
		stream.Position = PackStart + 4;

		FormatVersion = br.ReadInt32();
		if ( FormatVersion != 1 )
			throw new InvalidDataException( $"Unsupported PCK format version {FormatVersion} (only Godot 3 packs are supported)" );

		EngineMajor = br.ReadInt32();
		EngineMinor = br.ReadInt32();
		EnginePatch = br.ReadInt32();

		stream.Position += 16 * 4; // reserved

		var count = br.ReadInt32();
		if ( count < 0 || count > 1_000_000 )
			throw new InvalidDataException( $"Implausible PCK file count {count}" );

		for ( var i = 0; i < count; i++ )
		{
			var length = br.ReadInt32();
			var path = GodotPath.Normalize( Encoding.UTF8.GetString( br.ReadBytes( length ) ).TrimEnd( '\0' ) );
			var offset = br.ReadInt64();
			var size = br.ReadInt64();
			stream.Position += 16; // md5

			_entries[path] = new PckEntry( path, PackStart + offset, size );
		}
	}

	static long FindPackStart( BinaryReader br )
	{
		var stream = br.BaseStream;

		stream.Position = 0;
		if ( stream.Length >= 4 && br.ReadUInt32() == Magic )
			return 0;

		// Embedded pack: [exe][pack][u64 pack size]["GDPC"]
		if ( stream.Length >= 12 )
		{
			stream.Position = stream.Length - 4;
			if ( br.ReadUInt32() == Magic )
			{
				stream.Position = stream.Length - 12;
				var size = br.ReadInt64();
				var start = stream.Length - 12 - size;

				if ( start >= 0 )
				{
					stream.Position = start;
					if ( br.ReadUInt32() == Magic )
						return start;
				}
			}
		}

		throw new InvalidDataException( "No Godot pack found" );
	}

	public bool Contains( string path ) => _entries.ContainsKey( GodotPath.Normalize( path ) );

	public PckEntry Find( string path ) => _entries.TryGetValue( GodotPath.Normalize( path ), out var entry ) ? entry : null;

	/// <summary>Reads a whole file, or null if the pack doesn't contain it.</summary>
	public byte[] Read( string path ) => Find( path ) is { } entry ? Read( entry ) : null;

	public byte[] Read( PckEntry entry, int maxLength = -1 )
	{
		var length = (int)Math.Min( entry.Size, maxLength >= 0 ? maxLength : int.MaxValue );
		var data = new byte[length];

		lock ( _lock )
		{
			_stream.Position = entry.Offset;
			_stream.ReadExactly( data, 0, length );
		}

		return data;
	}

	/// <summary>Reads part of a file.</summary>
	public byte[] Read( PckEntry entry, long offset, int length )
	{
		if ( offset < 0 || length < 0 || offset + length > entry.Size )
			throw new ArgumentOutOfRangeException( nameof( offset ), $"{entry.Path} is {entry.Size} bytes; {length} at {offset} is outside it." );
		var data = new byte[length];

		lock ( _lock )
		{
			_stream.Position = entry.Offset + offset;
			_stream.ReadExactly( data, 0, length );
		}

		return data;
	}

	/// <summary>Reads a file as UTF-8 text, or null if the pack doesn't contain it.</summary>
	public string ReadText( string path ) => Read( path ) is { } data ? Encoding.UTF8.GetString( data ) : null;

	public void Dispose() => _stream.Dispose();
}
