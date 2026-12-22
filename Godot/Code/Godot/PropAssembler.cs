using System;

namespace CrueltySquad.Godot;

/// <summary>One mesh surface of a prop, already transformed into the prop's space (Godot units and axes).</summary>
public sealed class PropPart
{
	public MaterialInfo Material { get; init; }
	public GdVector3[] Positions { get; init; }
	public GdVector3[] Normals { get; init; }
	public GdVector2[] Uv { get; init; }
	public GdColor[] Colors { get; init; }

	/// <summary>Triangles in Godot winding (clockwise front faces).</summary>
	public int[] Indices { get; init; }

	/// <summary>Node path the part came from, for debugging.</summary>
	public string Source { get; init; }

	/// <summary>For a billboard material's mesh, its node's origin in prop space, which it turns about to face the camera.</summary>
	public GdVector3? BillboardCenter { get; init; }
}

public enum PropColliderKind { Hull, Sphere, Capsule, Mesh }

/// <summary>A collision shape in prop space.</summary>
public sealed class PropCollider
{
	public PropColliderKind Kind { get; init; }

	/// <summary>Hull points, or mesh vertices (three per triangle).</summary>
	public GdVector3[] Points { get; init; }

	public GdVector3 Center { get; init; }
	public GdVector3 End { get; init; }
	public float Radius { get; init; }
}

/// <summary>Everything needed to build a prop model from a Godot scene.</summary>
public sealed class PropGeometry
{
	public List<PropPart> Parts { get; } = [];
	public List<PropCollider> Colliders { get; } = [];
	public List<string> Warnings { get; } = [];

	public int VertexCount => Parts.Sum( p => p.Positions.Length );
}

/// <summary>
/// The properties a scene sets on nodes inside a scene it places (Godot's editable children), by the node's path in that
/// scene; their resources resolve in the outer scene's file.
/// </summary>
public sealed class SceneOverrides( IGodotResourceFile file, string filePath )
{
	public Dictionary<string, SceneNode> Nodes { get; } = [];

	/// <summary>The material the outer scene puts on a mesh's surface, or null where it leaves it.</summary>
	internal MaterialInfo Material( GodotResources resources, string nodePath, int surface ) =>
		Nodes.TryGetValue( nodePath, out var node ) && (node["material_override"] ?? node[$"material/{surface}"]) is GdResourceRef material
			? PropAssembler.ResolveMaterial( resources, file, filePath, material )
			: null;
}

/// <summary>
/// Turns a prop scene (<c>Entities/Props/Toilet.tscn</c>) into geometry: walks its nodes with their transforms,
/// collects visible <c>MeshInstance</c> surfaces with their materials, and the collision shapes of its bodies.
/// Instanced child scenes are followed a few levels deep.
/// </summary>
public static class PropAssembler
{
	const int MaxInstanceDepth = 4;

	public static PropGeometry Assemble( GodotResources resources, string scenePath ) => Assemble( resources, scenePath, null );

	/// <param name="overrides">What a level placing the scene changes on the nodes inside it (its editable children), or null.</param>
	public static PropGeometry Assemble( GodotResources resources, string scenePath, SceneOverrides overrides )
	{
		var geometry = new PropGeometry();

		if ( resources.Load( scenePath ) is not TextResource scene )
		{
			geometry.Warnings.Add( $"{scenePath}: not a text scene" );
			return geometry;
		}

		AddScene( resources, scene, scenePath, GdMath.Identity, geometry, 0, isInstance: false, overrides );
		return geometry;
	}

	static void AddScene( GodotResources resources, IGodotResourceFile scene, string scenePath, GdTransform rootTransform, PropGeometry geometry, int depth, bool isInstance, SceneOverrides overrides = null )
	{
		var transforms = new Dictionary<string, GdTransform>();
		var hidden = new HashSet<string>();
		var bodyType = new Dictionary<string, string>();

		foreach ( var node in PackedSceneReader.Nodes( scene ) )
		{
			var path = node.Path;
			var parentPath = node.Parent;

			GdTransform world;
			if ( parentPath is null )
			{
				// The root's own transform is replaced by whoever instances the scene.
				world = rootTransform;
			}
			else
			{
				var parentWorld = transforms.TryGetValue( parentPath, out var pw ) ? pw : rootTransform;
				var local = node["transform"] is GdTransform t ? t : GdMath.Identity;
				world = GdMath.Multiply( parentWorld, local );
			}

			transforms[path] = world;

			var parentHidden = parentPath is not null && hidden.Contains( parentPath );
			if ( parentHidden || node["visible"] is false )
			{
				hidden.Add( path );
				continue;
			}

			// The nearest physics body above (or at) this node decides whether its shapes are solid.
			var inheritedBody = parentPath is not null && bodyType.TryGetValue( parentPath, out var b ) ? b : null;
			bodyType[path] = node.Type is "KinematicBody" or "RigidBody" or "StaticBody" or "Area" or "VehicleBody" ? node.Type : inheritedBody;

			if ( node.Instance is { External: true } instance )
			{
				if ( depth >= MaxInstanceDepth )
					continue;

				// Text scenes, and binary ones (imported .glb/.obj scenes, as the casings use).
				if ( resources.Load( instance.Path ) is { } child )
					AddScene( resources, child, instance.Path, world, geometry, depth + 1, isInstance: true );

				continue;
			}

			switch ( node.Type )
			{
				case "MeshInstance":
					AddMeshInstance( resources, scene, scenePath, node, world, geometry, overrides );
					break;

				case "CollisionShape":
					if ( bodyType[path] is "Area" || node["disabled"] is true )
						break;
					AddCollisionShape( resources, scene, node, world, geometry );
					break;
			}
		}
	}

	static float Length( float x, float y, float z ) => MathF.Sqrt( x * x + y * y + z * z );

	internal static void AddMeshInstance( GodotResources resources, IGodotResourceFile scene, string scenePath, SceneNode node, GdTransform world, PropGeometry geometry,
		SceneOverrides overrides = null )
	{
		if ( node["mesh"] is not GdResourceRef meshRef )
			return;

		var (mesh, meshFile) = resources.Resolve( scene, meshRef );
		if ( mesh is null )
		{
			geometry.Warnings.Add( $"{node.Path}: mesh {meshRef.Path ?? $"local://{meshRef.LocalId}"} not found" );
			return;
		}

		List<MeshSurface> surfaces;
		try
		{
			surfaces = GodotMesh.Read( mesh );
		}
		catch ( Exception e )
		{
			geometry.Warnings.Add( $"{node.Path}: {e.Message}" );
			return;
		}

		var mirrored = GdMath.IsMirrored( world.Basis );

		for ( var s = 0; s < surfaces.Count; s++ )
		{
			var surface = surfaces[s];

			var material = overrides?.Material( resources, node.Path, s )
				?? SurfaceMaterial( resources, scene, scenePath, node, meshRef, meshFile, surface, s );
			if ( material.Triplanar )
				surface = ProjectUvs( surface, material );

			// A billboard ignores its node's rotation (and its scale, unless keep_scale): its mesh is kept upright in its
			// own axes around the node's origin, and the level turns it to the camera each frame.
			var billboard = material.BillboardMode != 0;
			var transform = world;
			if ( billboard )
			{
				var b = world.Basis;
				var scale = material.BillboardKeepScale
					? new GdVector3( Length( b.Row0.X, b.Row1.X, b.Row2.X ), Length( b.Row0.Y, b.Row1.Y, b.Row2.Y ), Length( b.Row0.Z, b.Row1.Z, b.Row2.Z ) )
					: new GdVector3( 1, 1, 1 );
				transform = new GdTransform( new GdBasis( new( scale.X, 0, 0 ), new( 0, scale.Y, 0 ), new( 0, 0, scale.Z ) ), world.Origin );
			}

			var positions = new GdVector3[surface.Positions.Length];
			for ( var i = 0; i < positions.Length; i++ )
				positions[i] = GdMath.Apply( transform, surface.Positions[i] );

			GdVector3[] normals = null;
			if ( surface.Normals is not null )
			{
				normals = new GdVector3[surface.Normals.Length];
				for ( var i = 0; i < normals.Length; i++ )
					normals[i] = GdMath.ApplyNormal( transform, surface.Normals[i] );
			}

			var indices = surface.Indices;
			if ( mirrored && !billboard )
			{
				var flipped = new int[indices.Length];
				for ( var i = 0; i + 2 < indices.Length; i += 3 )
				{
					flipped[i] = indices[i];
					flipped[i + 1] = indices[i + 2];
					flipped[i + 2] = indices[i + 1];
				}
				indices = flipped;
			}

			geometry.Parts.Add( new PropPart
			{
				Material = material,
				Positions = positions,
				Normals = normals,
				Uv = surface.Uv,
				Colors = surface.Colors,
				Indices = indices,
				Source = node.Path,
				BillboardCenter = material.BillboardMode != 0 ? world.Origin : null,
			} );
		}
	}

	/// <summary>
	/// UVs for a triplanar material, from the positions in the mesh's own space as SpatialMaterial's triplanar_texture()
	/// takes them. It blends the three projections by the normal; here each triangle takes the one it faces most, which is
	/// the same on flat-sided things like the casino's lettering. Triangles stop sharing vertices.
	/// </summary>
	static MeshSurface ProjectUvs( MeshSurface surface, MaterialInfo material )
	{
		var count = surface.Indices.Length / 3 * 3;
		var positions = new GdVector3[count];
		var normals = surface.Normals is null ? null : new GdVector3[count];
		var colors = surface.Colors is null ? null : new GdColor[count];
		var uvs = new GdVector2[count];
		var indices = new int[count];
		var (scale, offset) = (material.TriplanarScale, material.TriplanarOffset);

		for ( var t = 0; t < count; t += 3 )
		{
			for ( var i = t; i < t + 3; i++ )
			{
				var from = surface.Indices[i];
				indices[i] = i;
				positions[i] = surface.Positions[from];
				if ( normals is not null ) normals[i] = surface.Normals[from];
				if ( colors is not null ) colors[i] = surface.Colors[from];
			}

			var (a, b, c) = (positions[t], positions[t + 1], positions[t + 2]);
			var (ux, uy, uz) = (b.X - a.X, b.Y - a.Y, b.Z - a.Z);
			var (vx, vy, vz) = (c.X - a.X, c.Y - a.Y, c.Z - a.Z);
			var nx = MathF.Abs( uy * vz - uz * vy );
			var ny = MathF.Abs( uz * vx - ux * vz );
			var nz = MathF.Abs( ux * vy - uy * vx );

			for ( var i = t; i < t + 3; i++ )
			{
				var x = positions[i].X * scale.X + offset.X;
				var y = -(positions[i].Y * scale.Y + offset.Y);
				var z = positions[i].Z * scale.Z + offset.Z;
				uvs[i] = nz >= nx && nz >= ny ? new GdVector2( x, y ) : ny >= nx ? new GdVector2( x, z ) : new GdVector2( -z, y );
			}
		}

		return new MeshSurface { Positions = positions, Normals = normals, Colors = colors, Uv = uvs, Indices = indices, Material = surface.Material };
	}

	/// <summary>A mesh instance's material for one surface: material_override, then the instance's per-surface material, then the mesh's own.</summary>
	internal static MaterialInfo SurfaceMaterial( GodotResources resources, IGodotResourceFile scene, string scenePath, SceneNode node,
		GdResourceRef meshRef, IGodotResourceFile meshFile, MeshSurface surface, int index )
	{
		if ( node["material_override"] is GdResourceRef overrideMaterial )
			return ResolveMaterial( resources, scene, scenePath, overrideMaterial );
		if ( node[$"material/{index}"] is GdResourceRef surfaceMaterial )
			return ResolveMaterial( resources, scene, scenePath, surfaceMaterial );
		if ( surface.Material is not null )
			return ResolveMaterial( resources, meshFile, meshRef.External ? meshRef.Path : scenePath, surface.Material );
		return MaterialInfo.Default;
	}

	internal static MaterialInfo ResolveMaterial( GodotResources resources, IGodotResourceFile context, string contextPath, GdResourceRef reference )
	{
		var (material, file) = resources.Resolve( context, reference );
		var key = reference.External ? reference.Path : $"{contextPath}#{reference.LocalId}";
		return material is null ? MaterialInfo.Default : MaterialInfo.From( material, key, resources, file );
	}

	internal static void AddCollisionShape( GodotResources resources, IGodotResourceFile scene, SceneNode node, GdTransform world, PropGeometry geometry )
	{
		if ( node["shape"] is not GdResourceRef shapeRef )
			return;

		var (shape, _) = resources.Resolve( scene, shapeRef );
		if ( shape is null )
			return;

		var scale = GdMath.UniformScale( world.Basis );

		switch ( shape.Type )
		{
			case "BoxShape":
			{
				var e = shape.Get( "extents", new GdVector3( 1, 1, 1 ) );
				var points = new GdVector3[8];
				for ( var i = 0; i < 8; i++ )
					points[i] = GdMath.Apply( world, new GdVector3( (i & 1) != 0 ? e.X : -e.X, (i & 2) != 0 ? e.Y : -e.Y, (i & 4) != 0 ? e.Z : -e.Z ) );
				geometry.Colliders.Add( new PropCollider { Kind = PropColliderKind.Hull, Points = points } );
				break;
			}

			case "SphereShape":
				geometry.Colliders.Add( new PropCollider
				{
					Kind = PropColliderKind.Sphere,
					Center = world.Origin,
					Radius = shape.GetFloat( "radius", 1 ) * scale,
				} );
				break;

			case "CapsuleShape":
			{
				// Godot 3 capsules lie along local Z; height is the length between the hemisphere centres.
				var half = shape.GetFloat( "height", 1 ) / 2;
				geometry.Colliders.Add( new PropCollider
				{
					Kind = PropColliderKind.Capsule,
					Center = GdMath.Apply( world, new GdVector3( 0, 0, -half ) ),
					End = GdMath.Apply( world, new GdVector3( 0, 0, half ) ),
					Radius = shape.GetFloat( "radius", 1 ) * scale,
				} );
				break;
			}

			case "CylinderShape":
			{
				// Along local Y; approximated by a 12-sided hull.
				var radius = shape.GetFloat( "radius", 1 );
				var half = shape.GetFloat( "height", 2 ) / 2;
				var points = new GdVector3[24];
				for ( var i = 0; i < 12; i++ )
				{
					var a = MathF.Tau * i / 12;
					var x = MathF.Cos( a ) * radius;
					var z = MathF.Sin( a ) * radius;
					points[i] = GdMath.Apply( world, new GdVector3( x, half, z ) );
					points[i + 12] = GdMath.Apply( world, new GdVector3( x, -half, z ) );
				}
				geometry.Colliders.Add( new PropCollider { Kind = PropColliderKind.Hull, Points = points } );
				break;
			}

			case "ConvexPolygonShape":
			{
				if ( shape["points"] is GdVector3[] local && local.Length >= 4 )
				{
					var points = new GdVector3[local.Length];
					for ( var i = 0; i < local.Length; i++ ) points[i] = GdMath.Apply( world, local[i] );
					geometry.Colliders.Add( new PropCollider { Kind = PropColliderKind.Hull, Points = points } );
				}
				break;
			}

			case "ConcavePolygonShape":
			{
				if ( shape["data"] is GdVector3[] faces && faces.Length >= 3 )
				{
					var points = new GdVector3[faces.Length / 3 * 3];
					for ( var i = 0; i < points.Length; i++ ) points[i] = GdMath.Apply( world, faces[i] );
					geometry.Colliders.Add( new PropCollider { Kind = PropColliderKind.Mesh, Points = points } );
				}
				break;
			}

			default:
				geometry.Warnings.Add( $"{node.Path}: collision shape {shape.Type} not supported" );
				break;
		}
	}
}
