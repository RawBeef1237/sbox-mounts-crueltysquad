using System;
using System.Runtime.InteropServices;
using CrueltySquad.Godot;

namespace CrueltySquad;

/// <summary>
/// A level's baked lighting in s&box form (see <see cref="LevelLightBaker"/>): lightmap textures for the static brushes,
/// and a light probe volume for models. Baked once per level and kept for the session, so loading it again is quick.
/// </summary>
sealed class LevelLightmaps
{
	static readonly Dictionary<string, LevelLightmaps> Cache = new( StringComparer.OrdinalIgnoreCase );
	static readonly object CacheLock = new();

	public LevelLighting Lighting { get; private init; }
	public Texture[] Pages { get; private init; }
	public Texture Probes { get; private init; }
	public string Key { get; private init; }
	public int BakedHour { get; private init; }

	/// <summary>The level as assembled for the bake: its parts are what the lightmaps are keyed by.</summary>
	public LevelDescription Level { get; private init; }

	/// <summary>False if the bake failed: the level then keeps its real-time lights.</summary>
	public bool Baked => Lighting is not null && Pages is { Length: > 0 };

	/// <summary>The hour the night cycle goes by (the game reads the computer's clock), fixed when a level is baked.</summary>
	public static int Hour => _hour;
	static int _hour = 12;

	/// <summary>A level and its baked lighting, assembling and baking it the first time it's asked for (again if the hour has changed).</summary>
	public static LevelLightmaps Get( string scenePath, Func<LevelDescription> assemble )
	{
		lock ( CacheLock )
		{
			if ( Cache.TryGetValue( scenePath, out var cached ) && cached.BakedHour == DateTime.Now.Hour )
				return cached;
		}
		_hour = DateTime.Now.Hour;

		var level = assemble();
		LevelLightmaps entry;
		try
		{
			RealTimeSince timer = 0;
			LevelLightBaker.ParallelFor = ( from, to, body ) => Sandbox.Utility.Parallel.For( from, to, body );
			var lighting = LevelLightBaker.Bake( level, Hour );
			entry = new LevelLightmaps
			{
				Level = level,
				Lighting = lighting,
				Key = scenePath.Replace( '/', '_' ).Replace( ".tscn", "" ) + $"_h{Hour}",
				Pages = lighting.Pages.Select( p => PageTexture( p, lighting.PageSize ) ).ToArray(),
				Probes = ProbeTexture( lighting ),
				BakedHour = Hour,
			};
			Log.Info( $"Cruelty Squad: baked lighting for {scenePath} in {timer * 1000:0} ms: {lighting.Stats}" );
		}
		catch ( Exception e )
		{
			Log.Warning( $"Cruelty Squad: couldn't bake lighting for {scenePath}, using real-time lights: {e}" );
			entry = new LevelLightmaps { Level = level, Key = scenePath, BakedHour = Hour };
		}

		lock ( CacheLock )
		{
			Cache[scenePath] = entry;
		}
		return entry;
	}

	static Texture PageTexture( float[] rgb, int size )
	{
		var bytes = new byte[size * size * 8];
		for ( var i = 0; i < size * size; i++ )
		{
			WriteHalf( bytes, i * 8, rgb[i * 3] );
			WriteHalf( bytes, i * 8 + 2, rgb[i * 3 + 1] );
			WriteHalf( bytes, i * 8 + 4, rgb[i * 3 + 2] );
			WriteHalf( bytes, i * 8 + 6, 1 );
		}
		return Texture.Create( size, size, ImageFormat.RGBA16161616F ).WithData( bytes ).Finish();
	}

	/// <summary>The probe grid as LightProbeVolume wants it: six z-stacked blocks, one per face (+X, +Y, +Z, -X, -Y, -Z).</summary>
	static Texture ProbeTexture( LevelLighting lighting )
	{
		int nx = lighting.GridX, ny = lighting.GridY, nz = lighting.GridZ, count = nx * ny * nz;
		var bytes = new byte[count * 6 * 8];
		for ( var face = 0; face < 6; face++ )
			for ( var probe = 0; probe < count; probe++ )
			{
				var o = (face * count + probe) * 8;
				var s = probe * 18 + face * 3;
				WriteHalf( bytes, o, lighting.Probes[s] );
				WriteHalf( bytes, o + 2, lighting.Probes[s + 1] );
				WriteHalf( bytes, o + 4, lighting.Probes[s + 2] );
				WriteHalf( bytes, o + 6, 1 );
			}
		return Texture.CreateVolume( nx, ny, nz * 6, ImageFormat.RGBA16161616F ).WithData( bytes ).Finish();
	}

	static void WriteHalf( byte[] bytes, int offset, float value ) =>
		BitConverter.TryWriteBytes( bytes.AsSpan( offset, 2 ), (Half)MathF.Min( value, 60000 ) );

	/// <summary>The volume that lights the level's models (NPCs, props, guns), from the baked grid.</summary>
	public void AddProbeVolume( GameObject world )
	{
		if ( !Baked || Probes is null || !Probes.IsValid )
			return;
		const float k = SboxSpace.InchesPerMetre;
		var min = new Vector3( Lighting.GridMin.X, Lighting.GridMin.Y, Lighting.GridMin.Z ) * k;
		var max = new Vector3( Lighting.GridMax.X, Lighting.GridMax.Y, Lighting.GridMax.Z ) * k;
		var centre = (min + max) / 2;

		var go = new GameObject( false, "baked model lighting" ) { Parent = world, WorldPosition = centre };
		var volume = go.AddComponent<LightProbeVolume>();
		volume.Bounds = new BBox( min - centre, max - centre );
		volume.Texture = Probes;
		go.Enabled = true;
	}

	/// <summary>
	/// A static brush part's meshes with its lightmap: one mesh per lightmap page it sits on, each corner its own vertex
	/// (the lightmap coordinates are per triangle). Null if the part has no lightmap.
	/// </summary>
	public List<Mesh> Meshes( CrueltySquadMount host, PropPart part, List<Vector3> hullPoints, Vector3 origin )
	{
		if ( !Baked || !Lighting.Charts.TryGetValue( part, out var chart ) )
			return null;

		var info = part.Material;
		var meshes = new List<Mesh>();
		foreach ( var page in chart.Pages.Distinct() )
		{
			if ( page < 0 || page >= Pages.Length )
				continue;

			var vertices = new List<LightmapVertex>();
			for ( var t = 0; t < chart.Pages.Length; t++ )
			{
				if ( chart.Pages[t] != page )
					continue;
				// Godot fronts are clockwise, s&box's counter-clockwise.
				foreach ( var k in (ReadOnlySpan<int>)[0, 2, 1] )
				{
					var corner = t * 3 + k;
					var index = part.Indices[corner];
					var position = PropModels.ToSbox( part.Positions[index] ) - origin;
					var normal = part.Normals is { } normals ? PropModels.ToSboxDirection( normals[index] ) : Vector3.Up;
					var uv = part.Uv is { } uvs
						? new Vector2( uvs[index].X * info.UvScale.X + info.UvOffset.X, uvs[index].Y * info.UvScale.Y + info.UvOffset.Y )
						: Vector2.Zero;
					var lm = chart.Uv[corner];
					vertices.Add( new LightmapVertex { Position = position, Normal = normal, Tangent = Vector3.Zero, TexCoord = uv, LightmapCoord = new Vector4( lm.X, lm.Y, 0, 1 ) } );
					hullPoints.Add( position );
				}
			}
			if ( vertices.Count < 3 )
				continue;

			var mesh = new Mesh( host.GetLightmappedMaterial( info, Pages[page], $"{Key}/{page}", Level.Environment?.ScreenSpaceReflections ?? false ) );
			mesh.CreateVertexBuffer( vertices.Count, vertices );
			mesh.CreateIndexBuffer( vertices.Count, Enumerable.Range( 0, vertices.Count ).ToList() );
			mesh.Bounds = BBox.FromPoints( vertices.Select( v => v.Position ) );
			meshes.Add( mesh );
		}
		return meshes;
	}
}

[StructLayout( LayoutKind.Sequential )]
struct LightmapVertex
{
	[VertexLayout.Position] public Vector3 Position;
	[VertexLayout.Normal] public Vector3 Normal;
	[VertexLayout.Tangent] public Vector3 Tangent;
	[VertexLayout.TexCoord( 0 )] public Vector2 TexCoord;
	[VertexLayout.Color] public Vector4 LightmapCoord;   // xy: the lightmap uv (csq_lightmapped reads it as its Varyings)
}
