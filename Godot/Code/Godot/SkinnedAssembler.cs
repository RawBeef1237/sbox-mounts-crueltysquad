using System;

namespace CrueltySquad.Godot;

/// <summary>A bone of an assembled skinned model, in scene space (Godot units and axes).</summary>
public sealed class SkinBone
{
	public string Name { get; init; }

	/// <summary>Index of the parent bone in <see cref="SkinnedGeometry.Bones"/>, or -1 for a root.</summary>
	public int Parent { get; init; }

	/// <summary>Rest transform relative to the parent bone (for roots: relative to the scene root).</summary>
	public GdTransform Rest { get; init; }

	/// <summary>Rest transform in scene space.</summary>
	public GdTransform Global { get; init; }
}

/// <summary>A mesh surface posed at rest in scene space, with up to four bone influences per vertex.</summary>
public sealed class SkinnedPart
{
	public PropPart Part { get; init; }

	/// <summary>Four indices into <see cref="SkinnedGeometry.Bones"/> per vertex.</summary>
	public int[] Bones { get; init; }

	/// <summary>Four weights per vertex, summing to one.</summary>
	public float[] Weights { get; init; }

	/// <summary>Name of the MeshInstance it came from (weapons pick their own meshes by it).</summary>
	public string Node { get; init; }

	/// <summary>Whether the mesh (and every node above it) is visible in the scene as saved.</summary>
	public bool Visible { get; init; } = true;

	/// <summary>For a rigid mesh: the bone it rides on (its BoneAttachment's), else -1.</summary>
	public int AttachBone { get; init; } = -1;

	/// <summary>
	/// For a rigid mesh: its parent node at rest in scene space, as its vertices are (a pivot the game spins it about:
	/// the Bolt ACR's cylinder sits under a Position3D it turns).
	/// </summary>
	public GdTransform? ParentTransform { get; init; }
}

/// <summary>Keyframes of one bone, relative to its rest pose as Godot 3 stores them.</summary>
public sealed class BoneTrack
{
	public float[] Times { get; init; }
	public GdVector3[] Positions { get; init; }
	public GdQuat[] Rotations { get; init; }
	public GdVector3[] Scales { get; init; }

	/// <summary>The track's local transform (relative to rest) at <paramref name="time"/>, interpolated linearly.</summary>
	public GdTransform Sample( float time )
	{
		var count = Times.Length;
		if ( count == 0 )
			return GdMath.Identity;
		if ( count == 1 || time <= Times[0] )
			return GdMath.TransformFrom( Positions[0], Rotations[0], Scales[0] );
		if ( time >= Times[count - 1] )
			return GdMath.TransformFrom( Positions[count - 1], Rotations[count - 1], Scales[count - 1] );

		var next = 1;
		while ( next < count - 1 && Times[next] < time )
			next++;

		var prev = next - 1;
		var span = Times[next] - Times[prev];
		var t = span > 0 ? (time - Times[prev]) / span : 0;

		return GdMath.TransformFrom(
			GdMath.Lerp( Positions[prev], Positions[next], t ),
			GdMath.Slerp( Rotations[prev], Rotations[next], t ),
			GdMath.Lerp( Scales[prev], Scales[next], t ) );
	}
}

public sealed class SkinnedAnimation
{
	public string Name { get; init; }
	public float Length { get; init; }
	public bool Loop { get; init; }

	/// <summary>Tracks by bone index.</summary>
	public Dictionary<int, BoneTrack> Tracks { get; } = [];
}

/// <summary>Everything needed to build an animated model from a Godot scene.</summary>
public sealed class SkinnedGeometry
{
	public List<SkinBone> Bones { get; } = [];
	public List<SkinnedPart> Parts { get; } = [];
	public List<SkinnedAnimation> Animations { get; } = [];
	public List<string> Warnings { get; } = [];
}

/// <summary>
/// Turns an animated scene (an imported .glb such as the player's weapon rig) into skinned geometry: its skeletons'
/// bones, every visible mesh posed at rest with its bone weights (skinned meshes through their Skin, meshes under a
/// BoneAttachment rigidly on that bone, the rest on a root bone), and the AnimationPlayer's bone transform tracks.
/// </summary>
public static class SkinnedAssembler
{
	/// <summary>Name of the bone added at index 0, which loose meshes ride on.</summary>
	public const string RootBone = "csq_root";

	public static SkinnedGeometry Assemble( GodotResources resources, string scenePath )
	{
		var geometry = new SkinnedGeometry();
		var nodes = SceneFlattener.Flatten( resources, scenePath );
		if ( nodes.Count == 0 )
		{
			geometry.Warnings.Add( $"{scenePath}: no scene nodes" );
			return geometry;
		}

		geometry.Bones.Add( new SkinBone { Name = RootBone, Parent = -1, Rest = GdMath.Identity, Global = GdMath.Identity } );

		var byPath = nodes.ToDictionary( n => n.Path );
		var world = new Dictionary<string, GdTransform>();
		var hidden = new HashSet<string>();

		foreach ( var node in nodes )
		{
			var parentWorld = node.Parent is not null && world.TryGetValue( node.Parent, out var pw ) ? pw : GdMath.Identity;
			var local = node.Parent is not null && node["transform"] is GdTransform t ? t : GdMath.Identity;
			world[node.Path] = GdMath.Multiply( parentWorld, local );

			if ( node["visible"] is false || (node.Parent is not null && hidden.Contains( node.Parent )) )
				hidden.Add( node.Path );
		}

		// Skeletons: (skeleton path, bone name) -> model bone, and skeleton bone index -> model bone.
		var boneByName = new Dictionary<(string, string), int>();
		var boneByIndex = new Dictionary<(string, int), int>();
		var skeletonSpace = new Dictionary<int, GdTransform>();

		foreach ( var skeleton in nodes.Where( n => n.Type == "Skeleton" ) )
			AddSkeleton( skeleton, world[skeleton.Path], geometry, boneByName, boneByIndex, skeletonSpace );

		foreach ( var node in nodes )
		{
			// Hidden meshes are kept: the weapon rig hides every weapon but the one in hand, and callers pick.
			if ( node.Type != "MeshInstance" )
				continue;

			try
			{
				AddMesh( resources, node, byPath, world, hidden, geometry, boneByName, boneByIndex, skeletonSpace );
			}
			catch ( Exception e )
			{
				geometry.Warnings.Add( $"{node.Path}: {e.Message}" );
			}
		}

		foreach ( var player in nodes.Where( n => n.Type == "AnimationPlayer" ) )
			AddAnimations( resources, player, byPath, geometry, boneByName );

		return geometry;
	}

	static void AddSkeleton( FlatNode skeleton, GdTransform skeletonWorld, SkinnedGeometry geometry,
		Dictionary<(string, string), int> boneByName, Dictionary<(string, int), int> boneByIndex, Dictionary<int, GdTransform> skeletonSpace )
	{
		var globals = new List<GdTransform>();

		for ( var i = 0; ; i++ )
		{
			if ( skeleton[$"bones/{i}/name"] is not string name )
				break;

			// Text scenes give whole numbers as longs, binary ones as ints.
			var parent = skeleton[$"bones/{i}/parent"] switch { int p => p, long l => (int)l, _ => -1 };
			var rest = skeleton[$"bones/{i}/rest"] is GdTransform r ? r : GdMath.Identity;

			var parentGlobal = parent >= 0 && parent < globals.Count ? globals[parent] : GdMath.Identity;
			var skeletonGlobal = GdMath.Multiply( parentGlobal, rest );
			globals.Add( skeletonGlobal );

			var modelParent = parent >= 0 && boneByIndex.TryGetValue( (skeleton.Path, parent), out var mp ) ? mp : 0;
			var unique = geometry.Bones.Any( b => b.Name == name ) ? $"{skeleton.Name}_{name}" : name;

			// Roots hang off the model's root bone, so the skeleton node's own transform goes into their rest.
			var modelRest = parent >= 0 ? rest : GdMath.Multiply( skeletonWorld, rest );

			var index = geometry.Bones.Count;
			geometry.Bones.Add( new SkinBone
			{
				Name = unique,
				Parent = modelParent,
				Rest = modelRest,
				Global = GdMath.Multiply( skeletonWorld, skeletonGlobal ),
			} );

			boneByName[(skeleton.Path, name)] = index;
			boneByIndex[(skeleton.Path, i)] = index;
			skeletonSpace[index] = skeletonGlobal;
		}
	}

	static void AddMesh( GodotResources resources, FlatNode node,
		Dictionary<string, FlatNode> byPath, Dictionary<string, GdTransform> world, HashSet<string> hidden, SkinnedGeometry geometry,
		Dictionary<(string, string), int> boneByName, Dictionary<(string, int), int> boneByIndex, Dictionary<int, GdTransform> skeletonSpace )
	{
		if ( node["mesh"] is not GdResourceRef meshRef )
			return;

		var (meshContext, _) = node.ContextFor( "mesh" );
		var (mesh, meshFile) = resources.Resolve( meshContext, meshRef );
		if ( mesh is null )
			return;

		var surfaces = GodotMesh.Read( mesh );

		// Skinned: the skeleton the instance points at (default "..", its parent), with its Skin's binds.
		var skeletonPath = ResolvePath( node.Path, node["skeleton"] is GdNodePath sp ? sp.ToString() : ".." );
		var skeleton = skeletonPath is not null && byPath.TryGetValue( skeletonPath, out var s ) && s.Type == "Skeleton" ? s : null;
		GdResource skin = null;
		if ( node["skin"] is GdResourceRef skinRef )
			skin = resources.Resolve( node.ContextFor( "skin" ).File, skinRef ).Resource;

		// Rigid: the nearest BoneAttachment above.
		var (attachBone, attachPath) = FindAttachment( node, byPath, boneByName );

		for ( var si = 0; si < surfaces.Count; si++ )
		{
			var surface = surfaces[si];
			var count = surface.Positions.Length;
			var positions = new GdVector3[count];
			var normals = surface.Normals is null ? null : new GdVector3[count];
			var bones = new int[count * 4];
			var weights = new float[count * 4];

			var skinned = skeleton is not null && surface.Bones is not null && surface.Weights is not null;

			if ( skinned )
			{
				var skeletonWorld = world[skeleton.Path];
				var binds = BindMatrices( skin, skeleton.Path, boneByName, boneByIndex, skeletonSpace, out var bindBones );

				for ( var v = 0; v < count; v++ )
				{
					var p = new GdVector3();
					var n = new GdVector3();
					var total = 0f;

					for ( var k = 0; k < 4; k++ )
					{
						var w = surface.Weights[v * 4 + k];
						var b = surface.Bones[v * 4 + k];
						bones[v * 4 + k] = b < bindBones.Length ? bindBones[b] : 0;
						weights[v * 4 + k] = w;
						if ( w <= 0 || b >= binds.Length )
							continue;

						total += w;
						p = GdMath.Add( p, GdMath.Scale( GdMath.Apply( binds[b], surface.Positions[v] ), w ) );
						if ( normals is not null )
							n = GdMath.Add( n, GdMath.Scale( GdMath.Rotate( binds[b].Basis, surface.Normals[v] ), w ) );
					}

					if ( total <= 0 )
					{
						p = surface.Positions[v];
						n = normals is not null ? surface.Normals[v] : n;
						bones[v * 4] = 0;
						weights[v * 4] = 1;
						total = 1;
					}
					else
					{
						p = GdMath.Scale( p, 1 / total );
						for ( var k = 0; k < 4; k++ )
							weights[v * 4 + k] /= total;
					}

					positions[v] = GdMath.Apply( skeletonWorld, p );
					if ( normals is not null )
						normals[v] = GdMath.ApplyNormal( skeletonWorld, n );
				}
			}
			else
			{
				// Meshes under a BoneAttachment follow the bone's rest, not the attachment's saved transform.
				var transform = attachPath is null ? world[node.Path]
					: GdMath.Multiply( geometry.Bones[attachBone].Global, GdMath.Multiply( GdMath.Inverse( world[attachPath] ), world[node.Path] ) );
				for ( var v = 0; v < count; v++ )
				{
					positions[v] = GdMath.Apply( transform, surface.Positions[v] );
					if ( normals is not null )
						normals[v] = GdMath.ApplyNormal( transform, surface.Normals[v] );
					bones[v * 4] = attachBone;
					weights[v * 4] = 1;
				}
			}

			var indices = surface.Indices;
			if ( !skinned && GdMath.IsMirrored( world[node.Path].Basis ) )
			{
				// Copied by hand: s&box doesn't allow Array.Clone.
				var flipped = new int[indices.Length];
				for ( var i = 0; i < indices.Length; i++ )
					flipped[i] = indices[i];
				for ( var i = 0; i + 2 < flipped.Length; i += 3 )
					(flipped[i + 1], flipped[i + 2]) = (flipped[i + 2], flipped[i + 1]);
				indices = flipped;
			}

			geometry.Parts.Add( new SkinnedPart
			{
				Part = new PropPart
				{
					Material = SurfaceMaterial( resources, node, meshRef, meshFile, surface, si ),
					Positions = positions,
					Normals = normals,
					Uv = surface.Uv,
					Colors = surface.Colors,
					Indices = indices,
					Source = node.Path,
				},
				Bones = bones,
				Weights = weights,
				Node = node.Name,
				Visible = !hidden.Contains( node.Path ),
				AttachBone = skinned ? -1 : attachPath is null ? -1 : attachBone,
				ParentTransform = skinned || node.Parent is null || !world.ContainsKey( node.Parent ) ? null
					: attachPath is null ? world[node.Parent]
					: GdMath.Multiply( geometry.Bones[attachBone].Global, GdMath.Multiply( GdMath.Inverse( world[attachPath] ), world[node.Parent] ) ),
			} );
		}
	}

	/// <summary>A mesh instance's material for one surface, each reference resolved in the file that set it.</summary>
	static MaterialInfo SurfaceMaterial( GodotResources resources, FlatNode node, GdResourceRef meshRef, IGodotResourceFile meshFile, MeshSurface surface, int index )
	{
		foreach ( var key in new[] { "material_override", $"material/{index}" } )
		{
			if ( node[key] is GdResourceRef reference )
			{
				var (file, path) = node.ContextFor( key );
				return PropAssembler.SurfaceMaterial( resources, file, path, new SceneNode { Name = node.Name, Properties = { [key] = reference } }, meshRef, meshFile, surface, index );
			}
		}

		var (meshContext, meshContextPath) = node.ContextFor( "mesh" );
		return PropAssembler.SurfaceMaterial( resources, meshContext, meshContextPath, new SceneNode { Name = node.Name }, meshRef, meshFile, surface, index );
	}

	/// <summary>
	/// Per skin bind: the matrix taking a vertex from mesh space to skeleton space at rest (bone rest global × bind
	/// pose), and the model bone it follows. Without a Skin the vertex bone indices are skeleton bones, bound at rest.
	/// </summary>
	static GdTransform[] BindMatrices( GdResource skin, string skeletonPath,
		Dictionary<(string, string), int> boneByName, Dictionary<(string, int), int> boneByIndex, Dictionary<int, GdTransform> skeletonSpace,
		out int[] bindBones )
	{
		var result = new List<GdTransform>();
		var bonesOut = new List<int>();

		if ( skin is not null )
		{
			for ( var i = 0; ; i++ )
			{
				if ( skin[$"bind/{i}/pose"] is not GdTransform pose )
					break;

				var modelBone = 0;
				var index = skin[$"bind/{i}/bone"] switch { int bi => bi, long bl => (int)bl, _ => -1 };
				if ( index >= 0 && boneByIndex.TryGetValue( (skeletonPath, index), out var byIndex ) )
					modelBone = byIndex;
				else if ( skin[$"bind/{i}/name"] is string name && boneByName.TryGetValue( (skeletonPath, name), out var byName ) )
					modelBone = byName;

				var rest = skeletonSpace.TryGetValue( modelBone, out var g ) ? g : GdMath.Identity;
				result.Add( GdMath.Multiply( rest, pose ) );
				bonesOut.Add( modelBone );
			}
		}
		else
		{
			// Without a Skin, vertex bone indices are skeleton bones and the mesh is already at rest.
			foreach ( var ((_, index), modelBone) in boneByIndex.Where( kv => kv.Key.Item1 == skeletonPath ).OrderBy( kv => kv.Key.Item2 ) )
			{
				while ( result.Count < index ) { result.Add( GdMath.Identity ); bonesOut.Add( 0 ); }
				result.Add( GdMath.Identity );
				bonesOut.Add( modelBone );
			}
		}

		bindBones = bonesOut.ToArray();
		return result.ToArray();
	}

	static (int Bone, string Path) FindAttachment( FlatNode node, Dictionary<string, FlatNode> byPath, Dictionary<(string, string), int> boneByName )
	{
		var path = node.Parent;
		while ( path is not null && byPath.TryGetValue( path, out var parent ) )
		{
			if ( parent.Type == "BoneAttachment" && parent["bone_name"] is string boneName && parent.Parent is not null
				&& boneByName.TryGetValue( (parent.Parent, boneName), out var bone ) )
				return (bone, path);

			path = parent.Parent;
		}

		return (0, null);
	}

	static void AddAnimations( GodotResources resources, FlatNode player, Dictionary<string, FlatNode> byPath,
		SkinnedGeometry geometry, Dictionary<(string, string), int> boneByName )
	{
		var rootPath = ResolvePath( player.Path, player["root_node"] is GdNodePath rp ? rp.ToString() : ".." ) ?? ".";

		foreach ( var (key, value) in player.Node.Properties )
		{
			if ( !key.StartsWith( "anims/" ) || value is not GdResourceRef animRef )
				continue;

			var animation = resources.Resolve( player.ContextFor( key ).File, animRef ).Resource;
			if ( animation is null )
				continue;

			var result = new SkinnedAnimation
			{
				Name = key["anims/".Length..],
				Length = animation["length"] is float length ? length : 1,
				Loop = animation["loop"] is true,
			};

			for ( var i = 0; ; i++ )
			{
				if ( animation[$"tracks/{i}/type"] is not string type )
					break;
				if ( type != "transform" || animation[$"tracks/{i}/path"] is not GdNodePath trackPath || trackPath.SubNames.Length == 0 )
					continue;

				var nodePath = ResolvePath( rootPath, string.Join( "/", trackPath.Names ) );
				if ( nodePath is null || !boneByName.TryGetValue( (nodePath, trackPath.SubNames[0]), out var bone ) )
					continue;

				if ( animation[$"tracks/{i}/keys"] is not float[] keys || keys.Length < 12 )
					continue;

				var count = keys.Length / 12;
				var track = new BoneTrack
				{
					Times = new float[count],
					Positions = new GdVector3[count],
					Rotations = new GdQuat[count],
					Scales = new GdVector3[count],
				};

				for ( var k = 0; k < count; k++ )
				{
					var o = k * 12;
					track.Times[k] = keys[o];
					track.Positions[k] = new GdVector3( keys[o + 2], keys[o + 3], keys[o + 4] );
					track.Rotations[k] = new GdQuat( keys[o + 5], keys[o + 6], keys[o + 7], keys[o + 8] );
					track.Scales[k] = new GdVector3( keys[o + 9], keys[o + 10], keys[o + 11] );
				}

				result.Tracks[bone] = track;
			}

			if ( result.Tracks.Count > 0 )
				geometry.Animations.Add( result );
		}
	}

	/// <summary>
	/// Resolves a node path written on the node at <paramref name="from"/> into a path from the scene root
	/// ("." or "A/B"); ".." is the node's parent, as in Godot node paths.
	/// </summary>
	static string ResolvePath( string from, string relative )
	{
		if ( string.IsNullOrEmpty( relative ) || relative == "." )
			return from;

		var parts = from == "." ? new List<string>() : from.Split( '/' ).ToList();
		foreach ( var part in relative.Split( '/' ) )
		{
			if ( part == "." || part.Length == 0 )
				continue;
			if ( part == ".." )
			{
				if ( parts.Count == 0 )
					return null;
				parts.RemoveAt( parts.Count - 1 );
			}
			else
				parts.Add( part );
		}

		return parts.Count == 0 ? "." : string.Join( "/", parts );
	}
}
