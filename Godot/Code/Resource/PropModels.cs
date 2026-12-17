using System;
using CrueltySquad.Godot;

namespace CrueltySquad;

/// <summary>Builds s&box models from assembled Godot geometry, for props and level brushes alike.</summary>
static class PropModels
{
	/// <summary>
	/// Builds a model. Movable models (<paramref name="movable"/>) skip concave collision and fall back to a
	/// hull around the meshes when the scene had no solid shapes; static ones keep exactly the scene's collision.
	/// </summary>
	public static Model Build( CrueltySquadMount host, string name, PropGeometry geometry, bool movable ) =>
		Build( host, name, geometry, movable, Vector3.Zero );

	/// <summary>As <see cref="Build(CrueltySquadMount,string,PropGeometry,bool)"/>, with every point moved by -<paramref name="origin"/> (s&box units), so the model sits around that point.</summary>
	public static Model Build( CrueltySquadMount host, string name, PropGeometry geometry, bool movable, Vector3 origin ) =>
		Build( host, name, geometry, movable, origin, host.GetMaterial );

	/// <param name="material">How a part's material is made (the weapons use the PSX shader).</param>
	public static Model Build( CrueltySquadMount host, string name, PropGeometry geometry, bool movable, Vector3 origin, Func<MaterialInfo, Material> material ) =>
		Build( host, name, geometry, movable, origin, material, null );

	/// <param name="custom">Builds a part's meshes another way (the level's lightmapped brushes); null leaves it to the usual path.</param>
	public static Model Build( CrueltySquadMount host, string name, PropGeometry geometry, bool movable, Vector3 origin, Func<MaterialInfo, Material> material,
		Func<PropPart, List<Vector3>, List<Mesh>> custom )
	{
		if ( geometry.Parts.Count == 0 && geometry.Colliders.Count == 0 )
			return null;

		Vector3 P( GdVector3 v ) => ToSbox( v ) - origin;

		// The collision takes the engine surface of what the model is mostly made of, for impacts and collision sounds.
		var builder = Model.Builder.WithName( name ).WithSurface( MaterialSurfaces.Dominant( geometry.Parts ) );
		var hullPoints = new List<Vector3>();

		foreach ( var part in geometry.Parts )
		{
			if ( custom?.Invoke( part, hullPoints ) is { } meshes )
			{
				foreach ( var m in meshes )
					builder.AddMesh( m );
				continue;
			}

			var mesh = BuildMesh( host, part, hullPoints, origin, material );
			if ( mesh is not null )
				builder.AddMesh( mesh );
		}

		var solid = false;
		foreach ( var collider in geometry.Colliders )
		{
			switch ( collider.Kind )
			{
				case PropColliderKind.Hull when collider.Points.Length >= 4:
					builder.AddCollisionHull( collider.Points.Select( P ).ToList() );
					solid = true;
					break;

				case PropColliderKind.Sphere:
					builder.AddCollisionSphere( collider.Radius * SboxSpace.InchesPerMetre, P( collider.Center ) );
					solid = true;
					break;

				case PropColliderKind.Capsule:
					builder.AddCollisionCapsule( P( collider.Center ), P( collider.End ), collider.Radius * SboxSpace.InchesPerMetre );
					solid = true;
					break;

				case PropColliderKind.Mesh when !movable:
				{
					var vertices = collider.Points.Select( P ).ToList();
					var indices = new List<int>( vertices.Count );
					for ( var i = 0; i + 2 < vertices.Count; i += 3 )
					{
						indices.Add( i );
						indices.Add( i + 2 );
						indices.Add( i + 1 );
					}
					builder.AddCollisionMesh( vertices, indices );
					solid = true;
					break;
				}
			}
		}

		// Pickups and decorations often have only trigger areas; give them a hull so they can be picked up and thrown.
		if ( movable && !solid && hullPoints.Count >= 4 )
			builder.AddCollisionHull( hullPoints );

		return builder.Create();
	}

	static Mesh BuildMesh( CrueltySquadMount host, PropPart part, List<Vector3> hullPoints, Vector3 origin, Func<MaterialInfo, Material> material )
	{
		var count = part.Positions.Length;
		if ( count == 0 || part.Indices.Length < 3 )
			return null;

		var info = part.Material;
		var vertices = new List<SimpleVertex>( count );

		for ( var i = 0; i < count; i++ )
		{
			var position = ToSbox( part.Positions[i] ) - origin;
			var normal = part.Normals is { } normals ? ToSboxDirection( normals[i] ) : Vector3.Up;
			var uv = part.Uv is { } uvs
				? new Vector2( uvs[i].X * info.UvScale.X + info.UvOffset.X, uvs[i].Y * info.UvScale.Y + info.UvOffset.Y )
				: Vector2.Zero;

			vertices.Add( new SimpleVertex( position, normal, Vector3.Zero, uv ) );
			hullPoints.Add( position );
		}

		// Godot fronts are clockwise, s&box's counter-clockwise.
		var indices = new List<int>( part.Indices.Length );
		for ( var t = 0; t + 2 < part.Indices.Length; t += 3 )
		{
			indices.Add( part.Indices[t] );
			indices.Add( part.Indices[t + 2] );
			indices.Add( part.Indices[t + 1] );
		}

		var mesh = new Mesh( material( info ) );
		mesh.CreateVertexBuffer( vertices.Count, vertices );
		mesh.CreateIndexBuffer( indices.Count, indices );
		mesh.Bounds = BBox.FromPoints( vertices.Select( v => v.position ) );
		return mesh;
	}

	public static Vector3 ToSbox( GdVector3 v )
	{
		var (x, y, z) = SboxSpace.Position( v );
		return new Vector3( x, y, z );
	}

	public static Vector3 ToSboxDirection( GdVector3 v )
	{
		var (x, y, z) = SboxSpace.Direction( v );
		return new Vector3( x, y, z );
	}

	/// <summary>A Godot transform as an s&box one (position, rotation, uniform scale).</summary>
	public static Transform ToSbox( GdTransform t )
	{
		var b = t.Basis;
		GdVector3 Column( int i ) => i switch
		{
			0 => new( b.Row0.X, b.Row1.X, b.Row2.X ),
			1 => new( b.Row0.Y, b.Row1.Y, b.Row2.Y ),
			_ => new( b.Row0.Z, b.Row1.Z, b.Row2.Z ),
		};

		// s&box forward (+X) is Godot -Z, left (+Y) is Godot -X, up (+Z) is Godot +Y.
		var forward = ToSboxDirection( GdMath.Scale( Column( 2 ), -1 ) );
		var up = ToSboxDirection( Column( 1 ) );
		var scale = GdMath.UniformScale( b );

		var rotation = forward.Length > 1e-6f && up.Length > 1e-6f ? Rotation.LookAt( forward.Normal, up.Normal ) : Rotation.Identity;
		return new Transform( ToSbox( t.Origin ), rotation, scale );
	}
}
