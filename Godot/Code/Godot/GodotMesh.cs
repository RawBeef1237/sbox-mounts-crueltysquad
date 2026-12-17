using System;
using System.Buffers.Binary;

namespace CrueltySquad.Godot;

/// <summary>One drawable surface of a mesh, as triangles in Godot space (metres, Y up).</summary>
public sealed class MeshSurface
{
	public GdVector3[] Positions { get; set; } = [];
	public GdVector3[] Normals { get; set; }
	public GdVector2[] Uv { get; set; }
	public GdVector2[] Uv2 { get; set; }
	public GdColor[] Colors { get; set; }

	/// <summary>Skinning: four bone (skin bind) indices and four weights per vertex, or null for rigid meshes.</summary>
	public int[] Bones { get; set; }
	public float[] Weights { get; set; }

	/// <summary>Triangle list, Godot winding (clockwise front faces).</summary>
	public int[] Indices { get; set; } = [];

	public GdResourceRef Material { get; set; }
	public string Name { get; set; }
}

/// <summary>Decodes Godot 3 meshes: <c>ArrayMesh</c> surfaces and the built-in primitive meshes.</summary>
public static class GodotMesh
{
	// VisualServer array format bits (Godot 3.5)
	const int FormatVertex = 1 << 0;
	const int FormatNormal = 1 << 1;
	const int FormatTangent = 1 << 2;
	const int FormatColor = 1 << 3;
	const int FormatUv = 1 << 4;
	const int FormatUv2 = 1 << 5;
	const int FormatBones = 1 << 6;
	const int FormatWeights = 1 << 7;
	const int FormatIndex = 1 << 8;
	const int CompressVertex = 1 << 9;
	const int CompressNormal = 1 << 10;
	const int CompressTangent = 1 << 11;
	const int CompressColor = 1 << 12;
	const int CompressUv = 1 << 13;
	const int CompressUv2 = 1 << 14;
	const int CompressWeights = 1 << 16;
	const int Flag2DVertices = 1 << 18;
	const int Flag16BitBones = 1 << 19;
	const int FlagOctahedral = 1 << 20;

	public static bool IsPrimitiveMesh( string type ) =>
		type is "CubeMesh" or "QuadMesh" or "PlaneMesh" or "SphereMesh" or "CylinderMesh" or "PrismMesh" or "CapsuleMesh";

	/// <summary>Surfaces of any supported mesh resource.</summary>
	public static List<MeshSurface> Read( GdResource mesh )
	{
		if ( mesh is null )
			return [];

		if ( IsPrimitiveMesh( mesh.Type ) )
			return [Primitives.Build( mesh )];

		return ReadArrayMesh( mesh );
	}

	public static List<MeshSurface> ReadArrayMesh( GdResource mesh )
	{
		var surfaces = new List<MeshSurface>();

		for ( var i = 0; ; i++ )
		{
			if ( mesh[$"surfaces/{i}"] is not Dictionary<object, object> surface )
				break;

			var decoded = DecodeSurface( surface );
			if ( decoded is not null )
				surfaces.Add( decoded );
		}

		// Some files keep every surface in one "surfaces" array instead.
		if ( surfaces.Count == 0 && mesh["surfaces"] is List<object> list )
		{
			foreach ( var item in list )
			{
				if ( item is Dictionary<object, object> surface && DecodeSurface( surface ) is { } decoded )
					surfaces.Add( decoded );
			}
		}

		return surfaces;
	}

	static object Get( Dictionary<object, object> d, string key ) => d.TryGetValue( key, out var v ) ? v : null;

	static int GetInt( Dictionary<object, object> d, string key ) => Get( d, key ) switch
	{
		int i => i,
		long l => (int)l,
		float f => (int)f,
		_ => 0,
	};

	static MeshSurface DecodeSurface( Dictionary<object, object> d )
	{
		var primitive = Get( d, "primitive" ) is null ? 4 : GetInt( d, "primitive" );
		MeshSurface surface;

		if ( Get( d, "array_data" ) is byte[] vertexData )
			surface = DecodePacked( d, vertexData );
		else if ( Get( d, "arrays" ) is List<object> arrays )
			surface = DecodeArrays( arrays );
		else
			return null;

		surface.Material = Get( d, "material" ) as GdResourceRef;
		surface.Name = Get( d, "name" ) as string;
		surface.Indices = Triangulate( primitive, surface.Indices, surface.Positions.Length );

		return surface.Indices.Length == 0 ? null : surface;
	}

	/// <summary>The interleaved, possibly compressed vertex buffer Godot 3 stores in <c>array_data</c>.</summary>
	static MeshSurface DecodePacked( Dictionary<object, object> d, byte[] data )
	{
		var format = GetInt( d, "format" );
		var vertexCount = GetInt( d, "vertex_count" );
		var octahedral = (format & FlagOctahedral) != 0;
		var compactNormalTangent = (format & (FormatNormal | FormatTangent | CompressNormal | CompressTangent))
			== (FormatNormal | FormatTangent | CompressNormal | CompressTangent);

		// Attribute sizes, in VisualServer order.
		var vertexSize = (format & Flag2DVertices) != 0
			? ((format & CompressVertex) != 0 ? 4 : 8)
			: ((format & CompressVertex) != 0 ? 8 : 12);

		var normalSize = (format & FormatNormal) == 0 ? 0
			: octahedral ? (compactNormalTangent ? 2 : 4)
			: (format & CompressNormal) != 0 ? 4 : 12;

		var tangentSize = (format & FormatTangent) == 0 ? 0
			: octahedral ? (compactNormalTangent ? 2 : 4)
			: (format & CompressTangent) != 0 ? 4 : 16;

		var colorSize = (format & FormatColor) == 0 ? 0 : (format & CompressColor) != 0 ? 4 : 16;
		var uvSize = (format & FormatUv) == 0 ? 0 : (format & CompressUv) != 0 ? 4 : 8;
		var uv2Size = (format & FormatUv2) == 0 ? 0 : (format & CompressUv2) != 0 ? 4 : 8;
		var bonesSize = (format & FormatBones) == 0 ? 0 : (format & Flag16BitBones) != 0 ? 8 : 4;
		var weightsSize = (format & FormatWeights) == 0 ? 0 : (format & CompressWeights) != 0 ? 8 : 16;

		var stride = vertexSize + normalSize + tangentSize + colorSize + uvSize + uv2Size + bonesSize + weightsSize;

		if ( stride == 0 || vertexCount <= 0 || stride * vertexCount != data.Length )
			throw new InvalidDataException( $"Unexpected vertex layout: format {format}, {vertexCount} vertices, stride {stride}, {data.Length} bytes" );

		var surface = new MeshSurface
		{
			Positions = new GdVector3[vertexCount],
			Normals = normalSize > 0 ? new GdVector3[vertexCount] : null,
			Colors = colorSize > 0 ? new GdColor[vertexCount] : null,
			Uv = uvSize > 0 ? new GdVector2[vertexCount] : null,
			Uv2 = uv2Size > 0 ? new GdVector2[vertexCount] : null,
			Bones = bonesSize > 0 ? new int[vertexCount * 4] : null,
			Weights = weightsSize > 0 ? new float[vertexCount * 4] : null,
		};

		var span = data.AsSpan();

		for ( var v = 0; v < vertexCount; v++ )
		{
			var o = v * stride;

			// Position
			if ( (format & Flag2DVertices) != 0 )
				surface.Positions[v] = (format & CompressVertex) != 0 ? new GdVector3( H( span, o ), H( span, o + 2 ), 0 ) : new GdVector3( F( span, o ), F( span, o + 4 ), 0 );
			else
				surface.Positions[v] = (format & CompressVertex) != 0 ? new GdVector3( H( span, o ), H( span, o + 2 ), H( span, o + 4 ) ) : new GdVector3( F( span, o ), F( span, o + 4 ), F( span, o + 8 ) );
			o += vertexSize;

			// Normal
			if ( normalSize > 0 )
			{
				surface.Normals[v] = normalSize switch
				{
					2 => OctToNormal( (sbyte)span[o] / 127f, (sbyte)span[o + 1] / 127f ),
					4 when octahedral => OctToNormal( S16( span, o ) / 32767f, S16( span, o + 2 ) / 32767f ),
					4 => Normalize( new GdVector3( (sbyte)span[o] / 127f, (sbyte)span[o + 1] / 127f, (sbyte)span[o + 2] / 127f ) ),
					_ => new GdVector3( F( span, o ), F( span, o + 4 ), F( span, o + 8 ) ),
				};
				o += normalSize;
			}

			o += tangentSize; // recomputed downstream when needed

			if ( colorSize > 0 )
			{
				surface.Colors[v] = colorSize == 4
					? new GdColor( span[o] / 255f, span[o + 1] / 255f, span[o + 2] / 255f, span[o + 3] / 255f )
					: new GdColor( F( span, o ), F( span, o + 4 ), F( span, o + 8 ), F( span, o + 12 ) );
				o += colorSize;
			}

			if ( uvSize > 0 )
			{
				surface.Uv[v] = uvSize == 4 ? new GdVector2( H( span, o ), H( span, o + 2 ) ) : new GdVector2( F( span, o ), F( span, o + 4 ) );
				o += uvSize;
			}

			if ( uv2Size > 0 )
			{
				surface.Uv2[v] = uv2Size == 4 ? new GdVector2( H( span, o ), H( span, o + 2 ) ) : new GdVector2( F( span, o ), F( span, o + 4 ) );
				o += uv2Size;
			}

			if ( bonesSize > 0 )
			{
				for ( var k = 0; k < 4; k++ )
					surface.Bones[v * 4 + k] = bonesSize == 8 ? BinaryPrimitives.ReadUInt16LittleEndian( span[(o + k * 2)..] ) : span[o + k];
				o += bonesSize;
			}

			if ( weightsSize > 0 )
			{
				for ( var k = 0; k < 4; k++ )
					surface.Weights[v * 4 + k] = weightsSize == 8 ? BinaryPrimitives.ReadUInt16LittleEndian( span[(o + k * 2)..] ) / 65535f : F( span, o + k * 4 );
				o += weightsSize;
			}
		}

		// Indices
		var indexCount = GetInt( d, "index_count" );
		if ( (format & FormatIndex) != 0 && indexCount > 0 && Get( d, "array_index_data" ) is byte[] indexData )
		{
			var indexSize = indexData.Length / indexCount;
			if ( indexSize is not (2 or 4) )
				throw new InvalidDataException( $"Unexpected index size {indexData.Length}/{indexCount}" );

			var indices = new int[indexCount];
			for ( var i = 0; i < indexCount; i++ )
				indices[i] = indexSize == 2 ? BinaryPrimitives.ReadUInt16LittleEndian( indexData.AsSpan( i * 2 ) ) : (int)BinaryPrimitives.ReadUInt32LittleEndian( indexData.AsSpan( i * 4 ) );
			surface.Indices = indices;
		}
		else
		{
			surface.Indices = Enumerable.Range( 0, vertexCount ).ToArray();
		}

		return surface;
	}

	/// <summary>Older layout: one array per attribute (Mesh.ARRAY_VERTEX ... ARRAY_INDEX).</summary>
	static MeshSurface DecodeArrays( List<object> arrays )
	{
		object At( int i ) => i < arrays.Count ? arrays[i] : null;

		var positions = At( 0 ) as GdVector3[] ?? [];
		return new MeshSurface
		{
			Positions = positions,
			Normals = At( 1 ) as GdVector3[],
			Colors = At( 3 ) as GdColor[],
			Uv = At( 4 ) as GdVector2[],
			Uv2 = At( 5 ) as GdVector2[],
			Bones = At( 6 ) as int[] ?? (At( 6 ) as float[])?.Select( f => (int)f ).ToArray(),
			Weights = At( 7 ) as float[],
			Indices = At( 8 ) as int[] ?? Enumerable.Range( 0, positions.Length ).ToArray(),
		};
	}

	/// <summary>Turns strips and fans into a triangle list; drops points and lines.</summary>
	static int[] Triangulate( int primitive, int[] indices, int vertexCount )
	{
		switch ( primitive )
		{
			case 4: // triangles
				return indices.Length % 3 == 0 ? indices : indices[..(indices.Length / 3 * 3)];
			case 5: // strip
			{
				var list = new List<int>();
				for ( var i = 2; i < indices.Length; i++ )
				{
					if ( i % 2 == 0 ) list.AddRange( [indices[i - 2], indices[i - 1], indices[i]] );
					else list.AddRange( [indices[i - 1], indices[i - 2], indices[i]] );
				}
				return list.ToArray();
			}
			case 6: // fan
			{
				var list = new List<int>();
				for ( var i = 2; i < indices.Length; i++ ) list.AddRange( [indices[0], indices[i - 1], indices[i]] );
				return list.ToArray();
			}
			default:
				return [];
		}
	}

	static float F( ReadOnlySpan<byte> s, int o ) => BinaryPrimitives.ReadSingleLittleEndian( s[o..] );
	static float H( ReadOnlySpan<byte> s, int o ) => (float)BinaryPrimitives.ReadHalfLittleEndian( s[o..] );
	static short S16( ReadOnlySpan<byte> s, int o ) => BinaryPrimitives.ReadInt16LittleEndian( s[o..] );

	static GdVector3 OctToNormal( float x, float y )
	{
		x = Math.Clamp( x, -1f, 1f );
		y = Math.Clamp( y, -1f, 1f );
		var z = 1f - (MathF.Abs( x ) + MathF.Abs( y ));
		var t = MathF.Max( -z, 0f );
		x += x >= 0 ? -t : t;
		y += y >= 0 ? -t : t;
		return Normalize( new GdVector3( x, y, z ) );
	}

	internal static GdVector3 Normalize( GdVector3 v )
	{
		var length = MathF.Sqrt( v.X * v.X + v.Y * v.Y + v.Z * v.Z );
		return length > 1e-8f ? new GdVector3( v.X / length, v.Y / length, v.Z / length ) : new GdVector3( 0, 1, 0 );
	}

	/// <summary>Geometry for Godot's built-in primitive meshes, matching their default UV layouts closely enough for props.</summary>
	static class Primitives
	{
		public static MeshSurface Build( GdResource mesh )
		{
			var b = new Builder();

			switch ( mesh.Type )
			{
				case "CubeMesh":
				{
					var size = mesh.Get( "size", new GdVector3( 2, 2, 2 ) );
					Box( b, size.X / 2, size.Y / 2, size.Z / 2 );
					break;
				}
				case "QuadMesh":
				{
					var size = mesh.Get( "size", new GdVector2( 1, 1 ) );
					var x = size.X / 2; var y = size.Y / 2;
					b.Quad( new( -x, -y, 0 ), new( x, -y, 0 ), new( x, y, 0 ), new( -x, y, 0 ), new( 0, 0, 1 ) );
					break;
				}
				case "PlaneMesh":
				{
					var size = mesh.Get( "size", new GdVector2( 2, 2 ) );
					var x = size.X / 2; var z = size.Y / 2;
					b.Quad( new( -x, 0, z ), new( x, 0, z ), new( x, 0, -z ), new( -x, 0, -z ), new( 0, 1, 0 ) );
					break;
				}
				case "PrismMesh":
				{
					var size = mesh.Get( "size", new GdVector3( 2, 2, 2 ) );
					Prism( b, size.X / 2, size.Y / 2, size.Z / 2, mesh.GetFloat( "left_to_right", 0.5f ) );
					break;
				}
				case "SphereMesh":
				{
					var radius = mesh.GetFloat( "radius", 1 );
					var height = mesh.GetFloat( "height", 2 );
					Sphere( b, radius, height / 2, Math.Max( 4, mesh.GetInt( "radial_segments", 64 ) ), Math.Max( 2, mesh.GetInt( "rings", 32 ) ) );
					break;
				}
				case "CylinderMesh":
				{
					Cylinder( b, mesh.GetFloat( "top_radius", 1 ), mesh.GetFloat( "bottom_radius", 1 ), mesh.GetFloat( "height", 2 ) / 2,
						Math.Max( 3, mesh.GetInt( "radial_segments", 64 ) ) );
					break;
				}
				case "CapsuleMesh":
				{
					// Godot 3 capsules lie along Z: a cylinder of mid_height with hemispheres on the ends.
					var radius = mesh.GetFloat( "radius", 1 );
					var mid = mesh.GetFloat( "mid_height", 1 ) / 2;
					Capsule( b, radius, mid, Math.Max( 4, mesh.GetInt( "radial_segments", 64 ) ), Math.Max( 2, mesh.GetInt( "rings", 8 ) ) );
					break;
				}
			}

			var surface = b.ToSurface();
			surface.Material = mesh.Get<GdResourceRef>( "material" );
			return surface;
		}

		static void Box( Builder b, float x, float y, float z )
		{
			b.Quad( new( -x, -y, z ), new( x, -y, z ), new( x, y, z ), new( -x, y, z ), new( 0, 0, 1 ) );
			b.Quad( new( x, -y, -z ), new( -x, -y, -z ), new( -x, y, -z ), new( x, y, -z ), new( 0, 0, -1 ) );
			b.Quad( new( x, -y, z ), new( x, -y, -z ), new( x, y, -z ), new( x, y, z ), new( 1, 0, 0 ) );
			b.Quad( new( -x, -y, -z ), new( -x, -y, z ), new( -x, y, z ), new( -x, y, -z ), new( -1, 0, 0 ) );
			b.Quad( new( -x, y, z ), new( x, y, z ), new( x, y, -z ), new( -x, y, -z ), new( 0, 1, 0 ) );
			b.Quad( new( -x, -y, -z ), new( x, -y, -z ), new( x, -y, z ), new( -x, -y, z ), new( 0, -1, 0 ) );
		}

		static void Prism( Builder b, float x, float y, float z, float apex )
		{
			var top = -x + apex * 2 * x;
			GdVector3 l0 = new( -x, -y, z ), r0 = new( x, -y, z ), t0 = new( top, y, z );
			GdVector3 l1 = new( -x, -y, -z ), r1 = new( x, -y, -z ), t1 = new( top, y, -z );
			b.Triangle( l0, r0, t0, new( 0, 0, 1 ) );
			b.Triangle( r1, l1, t1, new( 0, 0, -1 ) );
			b.Quad( l1, l0, t0, t1, Normalize( new( -(y * 2), top + x, 0 ) ) );
			b.Quad( r0, r1, t1, t0, Normalize( new( y * 2, x - top, 0 ) ) );
			b.Quad( l1, r1, r0, l0, new( 0, -1, 0 ) );
		}

		static void Sphere( Builder b, float radius, float halfHeight, int segments, int rings )
		{
			for ( var r = 0; r < rings; r++ )
			{
				var v0 = (float)r / rings; var v1 = (float)(r + 1) / rings;
				var a0 = MathF.PI * v0; var a1 = MathF.PI * v1;
				for ( var s = 0; s < segments; s++ )
				{
					var u0 = (float)s / segments; var u1 = (float)(s + 1) / segments;
					GdVector3 P( float a, float u ) => new( MathF.Sin( a ) * MathF.Sin( u * MathF.Tau ) * radius, MathF.Cos( a ) * halfHeight, MathF.Sin( a ) * MathF.Cos( u * MathF.Tau ) * radius );
					b.QuadSmooth( P( a0, u0 ), P( a0, u1 ), P( a1, u1 ), P( a1, u0 ), new( u0, v0 ), new( u1, v0 ), new( u1, v1 ), new( u0, v1 ), radius, halfHeight );
				}
			}
		}

		static void Cylinder( Builder b, float top, float bottom, float halfHeight, int segments )
		{
			for ( var s = 0; s < segments; s++ )
			{
				var u0 = (float)s / segments; var u1 = (float)(s + 1) / segments;
				GdVector3 Ring( float r, float y, float u ) => new( MathF.Sin( u * MathF.Tau ) * r, y, MathF.Cos( u * MathF.Tau ) * r );
				GdVector3 N( float u ) => Normalize( new( MathF.Sin( u * MathF.Tau ), (bottom - top) / (2 * halfHeight), MathF.Cos( u * MathF.Tau ) ) );

				b.Add( Ring( top, halfHeight, u0 ), N( u0 ), new( u0, 0 ) );
				b.Add( Ring( top, halfHeight, u1 ), N( u1 ), new( u1, 0 ) );
				b.Add( Ring( bottom, -halfHeight, u1 ), N( u1 ), new( u1, 1 ) );
				b.Add( Ring( bottom, -halfHeight, u0 ), N( u0 ), new( u0, 1 ) );
				b.CloseQuad();

				if ( top > 0 ) b.Triangle( new( 0, halfHeight, 0 ), Ring( top, halfHeight, u0 ), Ring( top, halfHeight, u1 ), new( 0, 1, 0 ) );
				if ( bottom > 0 ) b.Triangle( new( 0, -halfHeight, 0 ), Ring( bottom, -halfHeight, u1 ), Ring( bottom, -halfHeight, u0 ), new( 0, -1, 0 ) );
			}
		}

		static void Capsule( Builder b, float radius, float mid, int segments, int rings )
		{
			// Built along Y (top hemisphere, band, bottom hemisphere), then Y and Z are swapped.
			var start = b.Count;

			GdVector3 Around( float u ) => new( MathF.Sin( u * MathF.Tau ), 0, MathF.Cos( u * MathF.Tau ) );

			void Cap( float offset, float a0, float a1, float u0, float u1 )
			{
				GdVector3 N( float a, float u ) { var d = Around( u ); return new( MathF.Sin( a ) * d.X, MathF.Cos( a ), MathF.Sin( a ) * d.Z ); }
				GdVector3 P( float a, float u ) { var n = N( a, u ); return new( n.X * radius, n.Y * radius + offset, n.Z * radius ); }
				b.Add( P( a0, u0 ), N( a0, u0 ), new( u0, 0 ) );
				b.Add( P( a0, u1 ), N( a0, u1 ), new( u1, 0 ) );
				b.Add( P( a1, u1 ), N( a1, u1 ), new( u1, 1 ) );
				b.Add( P( a1, u0 ), N( a1, u0 ), new( u0, 1 ) );
				b.CloseQuad();
			}

			for ( var s = 0; s < segments; s++ )
			{
				var u0 = (float)s / segments; var u1 = (float)(s + 1) / segments;

				for ( var r = 0; r < rings; r++ )
				{
					Cap( mid, MathF.PI / 2 * r / rings, MathF.PI / 2 * (r + 1) / rings, u0, u1 );
					Cap( -mid, MathF.PI / 2 + MathF.PI / 2 * r / rings, MathF.PI / 2 + MathF.PI / 2 * (r + 1) / rings, u0, u1 );
				}

				var d0 = Around( u0 ); var d1 = Around( u1 );
				b.Add( new( d0.X * radius, mid, d0.Z * radius ), d0, new( u0, 0 ) );
				b.Add( new( d1.X * radius, mid, d1.Z * radius ), d1, new( u1, 0 ) );
				b.Add( new( d1.X * radius, -mid, d1.Z * radius ), d1, new( u1, 1 ) );
				b.Add( new( d0.X * radius, -mid, d0.Z * radius ), d0, new( u0, 1 ) );
				b.CloseQuad();
			}

			b.SwapYZ( start );
		}

		sealed class Builder
		{
			readonly List<GdVector3> _positions = [];
			readonly List<GdVector3> _normals = [];
			readonly List<GdVector2> _uvs = [];
			readonly List<int> _indices = [];

			public int Count => _positions.Count;

			public void Add( GdVector3 p, GdVector3 n, GdVector2 uv )
			{
				_positions.Add( p );
				_normals.Add( n );
				_uvs.Add( uv );
			}

			/// <summary>Quad from the last four added vertices, wound clockwise (Godot front face).</summary>
			public void CloseQuad()
			{
				var i = _positions.Count - 4;
				_indices.AddRange( [i, i + 1, i + 2, i, i + 2, i + 3] );
			}

			public void Quad( GdVector3 a, GdVector3 b, GdVector3 c, GdVector3 d, GdVector3 n )
			{
				Add( a, n, new( 0, 1 ) ); Add( b, n, new( 1, 1 ) ); Add( c, n, new( 1, 0 ) ); Add( d, n, new( 0, 0 ) );
				// The corners above run counter-clockwise seen from the front; Godot wants clockwise.
				var i = _positions.Count - 4;
				_indices.AddRange( [i, i + 2, i + 1, i, i + 3, i + 2] );
			}

			public void QuadSmooth( GdVector3 a, GdVector3 b, GdVector3 c, GdVector3 d, GdVector2 ua, GdVector2 ub, GdVector2 uc, GdVector2 ud, float radius, float halfHeight )
			{
				GdVector3 N( GdVector3 p ) => Normalize( new( p.X / Math.Max( radius, 1e-6f ), p.Y / Math.Max( halfHeight, 1e-6f ), p.Z / Math.Max( radius, 1e-6f ) ) );
				Add( a, N( a ), ua ); Add( b, N( b ), ub ); Add( c, N( c ), uc ); Add( d, N( d ), ud );
				CloseQuad();
			}

			public void Triangle( GdVector3 a, GdVector3 b, GdVector3 c, GdVector3 n )
			{
				Add( a, n, new( 0.5f, 0 ) ); Add( b, n, new( 1, 1 ) ); Add( c, n, new( 0, 1 ) );
				var i = _positions.Count - 3;
				_indices.AddRange( [i, i + 2, i + 1] );
			}

			public void SwapYZ( int from )
			{
				for ( var i = from; i < _positions.Count; i++ )
				{
					var p = _positions[i]; var n = _normals[i];
					_positions[i] = new( p.X, p.Z, p.Y );
					_normals[i] = new( n.X, n.Z, n.Y );
				}
				// Swapping two axes mirrors the geometry, so flip the winding back.
				for ( var i = 0; i + 2 < _indices.Count; i += 3 )
				{
					if ( _indices[i] < from ) continue;
					(_indices[i + 1], _indices[i + 2]) = (_indices[i + 2], _indices[i + 1]);
				}
			}

			public MeshSurface ToSurface() => new()
			{
				Positions = _positions.ToArray(),
				Normals = _normals.ToArray(),
				Uv = _uvs.ToArray(),
				Indices = _indices.ToArray(),
			};
		}
	}
}
