using System;
using System.Runtime.InteropServices;
using CrueltySquad.Godot;

namespace CrueltySquad;

/// <summary>
/// Builds animated s&box models from assembled Godot skinned geometry: bones in model space, skinned meshes with up to
/// four weights per vertex, and each animation sampled into frames of bone transforms relative to their parents.
/// </summary>
static class SkinnedModels
{
	/// <summary>Frames per second the Godot animations are sampled at (the game imports at 15; this keeps them smooth).</summary>
	public const float FrameRate = 30;

	/// <param name="include">Which parts to draw (the weapon rig keeps every weapon; each view model picks its own).</param>
	/// <param name="animations">Which animations to add, or null for all.</param>
	/// <param name="looping">Which animations loop.</param>
	public static Model Build( CrueltySquadMount host, string name, SkinnedGeometry geometry, Func<SkinnedPart, bool> include,
		ISet<string> animations = null, Func<string, bool> looping = null, Func<SkinnedPart, MaterialInfo, Material> material = null,
		Func<SkinnedPart, string> bodyGroup = null )
	{
		var builder = Model.Builder.WithName( name );

		// Bones, in model space as the official mounts pass them.
		for ( var i = 0; i < geometry.Bones.Count; i++ )
		{
			var bone = geometry.Bones[i];
			var t = PropModels.ToSbox( bone.Global );
			builder.AddBone( bone.Name, t.Position, t.Rotation, bone.Parent >= 0 ? geometry.Bones[bone.Parent].Name : null );
		}

		var any = false;
		var groups = new HashSet<string>();
		foreach ( var part in geometry.Parts )
		{
			if ( !include( part ) )
				continue;

			var partMaterial = (material ?? ((_, info) => host.GetMaterial( info )))( part, part.Part.Material );
			if ( BuildMesh( host, part, material ?? ((_, info) => host.GetMaterial( info )) ) is { } mesh )
			{
				// A part in a body group is its choice 0; choice 1 (added below) is nothing, to hide it.
				if ( bodyGroup?.Invoke( part ) is { } group )
				{
					builder.AddMesh( mesh, 0, group, 0 );
					if ( groups.Add( group ) )
						builder.AddMesh( EmptyMesh( partMaterial ), 0, group, 1 );
				}
				else
				{
					builder.AddMesh( mesh );
				}
				any = true;
			}
		}

		if ( !any )
			return null;

		foreach ( var animation in geometry.Animations )
		{
			if ( animations is not null && !animations.Contains( animation.Name ) )
				continue;

			var frames = Math.Max( 1, (int)MathF.Ceiling( animation.Length * FrameRate ) + 1 );
			var anim = builder.AddAnimation( animation.Name, FrameRate ).WithLooping( looping?.Invoke( animation.Name ) ?? false );
			var transforms = new Transform[geometry.Bones.Count];

			for ( var f = 0; f < frames; f++ )
			{
				var time = Math.Min( f / FrameRate, animation.Length );
				for ( var b = 0; b < geometry.Bones.Count; b++ )
				{
					var bone = geometry.Bones[b];

					// Godot 3 poses are relative to the rest: local = rest × pose.
					var local = animation.Tracks.TryGetValue( b, out var track ) ? GdMath.Multiply( bone.Rest, track.Sample( time ) ) : bone.Rest;
					var t = PropModels.ToSbox( local );
					transforms[b] = new Transform( t.Position, t.Rotation );
				}

				anim.AddFrame( transforms );
			}
		}

		return builder.Create();
	}

	static Mesh BuildMesh( CrueltySquadMount host, SkinnedPart skinned, Func<SkinnedPart, MaterialInfo, Material> material )
	{
		var part = skinned.Part;
		var count = part.Positions.Length;
		if ( count == 0 || part.Indices.Length < 3 )
			return null;

		var info = part.Material;
		var vertices = new SkinnedVertex[count];

		for ( var i = 0; i < count; i++ )
		{
			var uv = part.Uv is { } uvs
				? new Vector2( uvs[i].X * info.UvScale.X + info.UvOffset.X, uvs[i].Y * info.UvScale.Y + info.UvOffset.Y )
				: Vector2.Zero;

			vertices[i] = new SkinnedVertex
			{
				Position = PropModels.ToSbox( part.Positions[i] ),
				Normal = part.Normals is { } normals ? PropModels.ToSboxDirection( normals[i] ) : Vector3.Up,
				Tangent = Vector3.Zero,
				TexCoord = uv,
				BlendIndices = Indices( skinned.Bones, i ),
				BlendWeights = Weights( skinned.Weights, i ),
			};
		}

		// Godot fronts are clockwise, s&box's counter-clockwise.
		var indices = new int[part.Indices.Length / 3 * 3];
		for ( var t = 0; t + 2 < part.Indices.Length; t += 3 )
		{
			indices[t] = part.Indices[t];
			indices[t + 1] = part.Indices[t + 2];
			indices[t + 2] = part.Indices[t + 1];
		}

		var mesh = new Mesh( material( skinned, info ) );
		mesh.CreateVertexBuffer( count, SkinnedVertex.Layout, vertices.AsSpan() );
		mesh.CreateIndexBuffer( indices.Length, indices );
		mesh.Bounds = BBox.FromPoints( vertices.Select( v => v.Position ) );
		return mesh;
	}

	/// <summary>A single degenerate triangle: a body group choice that draws nothing.</summary>
	static Mesh EmptyMesh( Material material )
	{
		var vertices = new SkinnedVertex[3];
		for ( var i = 0; i < 3; i++ )
			vertices[i] = new SkinnedVertex { Normal = Vector3.Up, BlendWeights = new Color32( 255, 0, 0, 0 ) };

		var mesh = new Mesh( material );
		mesh.CreateVertexBuffer( 3, SkinnedVertex.Layout, vertices.AsSpan() );
		mesh.CreateIndexBuffer( 3, new int[] { 0, 1, 2 }.AsSpan() );
		mesh.Bounds = new BBox( Vector3.Zero, Vector3.One * 0.01f );
		return mesh;
	}

	static Color32 Indices( int[] bones, int v ) =>
		new( (byte)Math.Clamp( bones[v * 4], 0, 255 ), (byte)Math.Clamp( bones[v * 4 + 1], 0, 255 ),
			(byte)Math.Clamp( bones[v * 4 + 2], 0, 255 ), (byte)Math.Clamp( bones[v * 4 + 3], 0, 255 ) );

	/// <summary>Weights as bytes summing to exactly 255, the remainder on the heaviest influence.</summary>
	static Color32 Weights( float[] weights, int v )
	{
		Span<int> w = stackalloc int[4];
		var heaviest = 0;
		var total = 0;
		for ( var k = 0; k < 4; k++ )
		{
			w[k] = (int)MathF.Round( Math.Clamp( weights[v * 4 + k], 0, 1 ) * 255 );
			total += w[k];
			if ( weights[v * 4 + k] > weights[v * 4 + heaviest] ) heaviest = k;
		}

		w[heaviest] = Math.Clamp( w[heaviest] + 255 - total, 0, 255 );
		return new Color32( (byte)w[0], (byte)w[1], (byte)w[2], (byte)w[3] );
	}

	[StructLayout( LayoutKind.Sequential )]
	struct SkinnedVertex
	{
		public Vector3 Position;
		public Vector3 Normal;
		public Vector3 Tangent;
		public Vector2 TexCoord;
		public Color32 BlendIndices;
		public Color32 BlendWeights;

		public static readonly VertexAttribute[] Layout =
		[
			new( VertexAttributeType.Position, VertexAttributeFormat.Float32, 3 ),
			new( VertexAttributeType.Normal, VertexAttributeFormat.Float32, 3 ),
			new( VertexAttributeType.Tangent, VertexAttributeFormat.Float32, 3 ),
			new( VertexAttributeType.TexCoord, VertexAttributeFormat.Float32, 2 ),
			new( VertexAttributeType.BlendIndices, VertexAttributeFormat.UInt8, 4 ),
			new( VertexAttributeType.BlendWeights, VertexAttributeFormat.UInt8, 4 ),
		];
	}
}
