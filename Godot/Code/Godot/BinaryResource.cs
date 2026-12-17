using System;
using System.Buffers.Binary;
using System.Text;

namespace CrueltySquad.Godot;

/// <summary>
/// A Godot 3 binary resource file (<c>RSRC</c>, or <c>RSCC</c> when compressed): the format behind
/// imported .sample, .oggstr, .mesh, .scn and binary .material files.
/// </summary>
public sealed class BinaryResource : IGodotResourceFile
{
	public string MainType { get; private set; }
	public int EngineMajor { get; private set; }
	public int EngineMinor { get; private set; }
	public int FormatVersion { get; private set; }

	/// <summary>External dependencies, referenced by index from <see cref="GdResourceRef"/>s.</summary>
	public List<(string Type, string Path)> External { get; } = [];

	/// <summary>Resources in file order. The last one is the main resource.</summary>
	public List<GdResource> Resources { get; } = [];

	public GdResource Main => Resources.Count > 0 ? Resources[^1] : null;

	readonly Dictionary<int, GdResource> _byLocalId = [];

	/// <summary>Finds an internal resource by reference, or null for external or unknown references.</summary>
	public GdResource Resolve( GdResourceRef reference ) =>
		reference is { External: false } && _byLocalId.TryGetValue( reference.LocalId, out var resource ) ? resource : null;

	public static bool IsBinaryResource( ReadOnlySpan<byte> data ) =>
		data.Length >= 4 && data[0] == 'R' && data[1] == 'S' && (data[2] == 'R' && data[3] == 'C' || data[2] == 'C' && data[3] == 'C');

	public static BinaryResource Read( byte[] data )
	{
		if ( !IsBinaryResource( data ) )
			throw new InvalidDataException( "Not a Godot binary resource" );

		// Uncompressed files keep the "RSRC" magic in the offset space; compressed ones start right after it.
		var compressed = data[2] == 'C';
		var reader = compressed
			? new Reader( GodotCompression.DecompressFile( data, 4 ), 0 )
			: new Reader( data, 4 );

		var resource = new BinaryResource();
		resource.Parse( reader );
		return resource;
	}

	void Parse( Reader r )
	{
		if ( r.U32() != 0 )
			throw new NotSupportedException( "Big-endian Godot resources are not supported" );

		r.Real64 = r.U32() != 0;
		EngineMajor = (int)r.U32();
		EngineMinor = (int)r.U32();
		FormatVersion = (int)r.U32();

		if ( EngineMajor > 3 )
			throw new NotSupportedException( $"Godot {EngineMajor}.x resources are not supported" );

		MainType = r.UnicodeString();
		r.Position += 8 + 14 * 4; // import md5 + reserved

		var stringCount = r.U32();
		r.Strings = new string[stringCount];
		for ( var i = 0; i < stringCount; i++ )
			r.Strings[i] = r.UnicodeString();

		var externalCount = r.U32();
		for ( var i = 0; i < externalCount; i++ )
		{
			var type = r.UnicodeString();
			var path = r.UnicodeString();
			External.Add( (type, GodotPath.Normalize( path )) );
		}

		var internalCount = r.U32();
		var entries = new (string Path, long Offset)[internalCount];
		for ( var i = 0; i < internalCount; i++ )
			entries[i] = (r.UnicodeString(), (long)r.U64());

		r.FormatVersion = FormatVersion;
		r.External = External;

		foreach ( var (path, offset) in entries )
		{
			r.Position = checked((int)offset);

			var resource = new GdResource { Type = r.UnicodeString(), LocalId = LocalId( path ) };
			var propertyCount = r.U32();

			for ( var p = 0; p < propertyCount; p++ )
			{
				var name = r.StringRef();
				resource.Properties[name] = r.Variant();
			}

			Resources.Add( resource );
			if ( resource.LocalId >= 0 )
				_byLocalId[resource.LocalId] = resource;
		}
	}

	static int LocalId( string path ) =>
		path.StartsWith( "local://", StringComparison.Ordinal ) && int.TryParse( path.AsSpan( 8 ), out var id ) ? id : -1;

	/// <summary>Little-endian cursor over a resource buffer that decodes Godot 3's binary variant encoding.</summary>
	sealed class Reader( byte[] data, int position )
	{
		readonly byte[] _data = data;
		public int Position = position;
		public bool Real64;
		public int FormatVersion;
		public string[] Strings = [];
		public List<(string Type, string Path)> External = [];

		ReadOnlySpan<byte> Take( int count )
		{
			if ( count < 0 || Position + count > _data.Length )
				throw new InvalidDataException( $"Read past end of resource ({count} bytes at {Position} of {_data.Length})" );

			var span = _data.AsSpan( Position, count );
			Position += count;
			return span;
		}

		public uint U32() => BinaryPrimitives.ReadUInt32LittleEndian( Take( 4 ) );
		public ulong U64() => BinaryPrimitives.ReadUInt64LittleEndian( Take( 8 ) );
		public int I32() => (int)U32();
		public float F32() => BinaryPrimitives.ReadSingleLittleEndian( Take( 4 ) );
		public double F64() => BinaryPrimitives.ReadDoubleLittleEndian( Take( 8 ) );
		public float Real() => Real64 ? (float)F64() : F32();

		public string UnicodeString()
		{
			var length = I32();
			return length <= 0 ? "" : Utf8( Take( length ) );
		}

		static string Utf8( ReadOnlySpan<byte> bytes )
		{
			var end = bytes.IndexOf( (byte)0 );
			return Encoding.UTF8.GetString( end >= 0 ? bytes[..end] : bytes );
		}

		/// <summary>A string-table reference, or an inline string when the high bit is set.</summary>
		public string StringRef()
		{
			var id = U32();
			if ( (id & 0x80000000) != 0 )
				return Utf8( Take( (int)(id & 0x7FFFFFFF) ) );

			return id < Strings.Length ? Strings[id] : throw new InvalidDataException( $"Bad string index {id}" );
		}

		GdVector2 Vec2() => new( Real(), Real() );
		GdVector3 Vec3() => new( Real(), Real(), Real() );

		public object Variant()
		{
			var type = U32();

			switch ( type )
			{
				case 1: return null; // nil
				case 2: return U32() != 0; // bool
				case 3: return I32(); // int
				case 4: return Real(); // real
				case 5: return UnicodeString(); // string
				case 10: return Vec2();
				case 11: return new GdRect2( Vec2(), Vec2() );
				case 12: return Vec3();
				case 13: return new GdPlane( Vec3(), Real() );
				case 14: return new GdQuat( Real(), Real(), Real(), Real() );
				case 15: return new GdAabb( Vec3(), Vec3() );
				case 16: return new GdBasis( Vec3(), Vec3(), Vec3() );
				case 17: return new GdTransform( new GdBasis( Vec3(), Vec3(), Vec3() ), Vec3() );
				case 18: return new GdTransform2D( Vec2(), Vec2(), Vec2() );
				case 20: return new GdColor( Real(), Real(), Real(), Real() );
				case 22: return NodePath();
				case 23: return U32(); // rid
				case 24: return Object();
				case 26: // dictionary
				{
					var count = (int)(U32() & 0x7FFFFFFF);
					var dict = new Dictionary<object, object>( count );
					for ( var i = 0; i < count; i++ )
					{
						var key = Variant() ?? "";
						dict[key] = Variant();
					}
					return dict;
				}
				case 30: // array
				{
					var count = (int)(U32() & 0x7FFFFFFF);
					var list = new List<object>( count );
					for ( var i = 0; i < count; i++ )
						list.Add( Variant() );
					return list;
				}
				case 31: // PoolByteArray, padded to 4 bytes
				{
					var count = I32();
					var bytes = Take( count ).ToArray();
					Position += (4 - count % 4) % 4;
					return bytes;
				}
				case 32: // PoolIntArray
				{
					var values = new int[I32()];
					for ( var i = 0; i < values.Length; i++ ) values[i] = I32();
					return values;
				}
				case 33: // PoolRealArray
				{
					var values = new float[I32()];
					for ( var i = 0; i < values.Length; i++ ) values[i] = Real();
					return values;
				}
				case 34: // PoolStringArray
				{
					var values = new string[I32()];
					for ( var i = 0; i < values.Length; i++ ) values[i] = UnicodeString();
					return values;
				}
				case 35: // PoolVector3Array
				{
					var values = new GdVector3[I32()];
					for ( var i = 0; i < values.Length; i++ ) values[i] = Vec3();
					return values;
				}
				case 36: // PoolColorArray
				{
					var values = new GdColor[I32()];
					for ( var i = 0; i < values.Length; i++ ) values[i] = new GdColor( Real(), Real(), Real(), Real() );
					return values;
				}
				case 37: // PoolVector2Array
				{
					var values = new GdVector2[I32()];
					for ( var i = 0; i < values.Length; i++ ) values[i] = Vec2();
					return values;
				}
				case 40: return (long)U64();
				case 41: return F64();
				default:
					throw new InvalidDataException( $"Unknown variant type {type} at {Position - 4}" );
			}
		}

		GdNodePath NodePath()
		{
			var nameCount = BinaryPrimitives.ReadUInt16LittleEndian( Take( 2 ) );
			int subCount = BinaryPrimitives.ReadUInt16LittleEndian( Take( 2 ) );
			var absolute = (subCount & 0x8000) != 0;
			subCount &= 0x7FFF;

			if ( FormatVersion < 3 )
				subCount++; // older files store the property as an extra subname

			var names = new string[nameCount];
			for ( var i = 0; i < names.Length; i++ ) names[i] = StringRef();

			var subNames = new string[subCount];
			for ( var i = 0; i < subNames.Length; i++ ) subNames[i] = StringRef();

			return new GdNodePath( names, subNames, absolute );
		}

		GdResourceRef Object()
		{
			switch ( U32() )
			{
				case 0: return null; // empty
				case 1: // external, inline path
				{
					var type = UnicodeString();
					var path = UnicodeString();
					return GdResourceRef.Extern( path, type );
				}
				case 2: return GdResourceRef.Local( I32() ); // internal
				case 3: // external, by index
				{
					var index = I32();
					return index >= 0 && index < External.Count
						? GdResourceRef.Extern( External[index].Path, External[index].Type )
						: throw new InvalidDataException( $"Bad external resource index {index}" );
				}
				default:
					throw new InvalidDataException( $"Unknown object encoding at {Position - 4}" );
			}
		}
	}
}
