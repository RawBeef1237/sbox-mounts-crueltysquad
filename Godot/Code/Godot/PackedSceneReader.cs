using System;

namespace CrueltySquad.Godot;

/// <summary>
/// Reads the nodes of a binary scene: a <c>PackedScene</c> resource's <c>_bundled</c> dictionary (Godot 3
/// SceneState, version 2), as imported .glb and .scn files store them. The nodes come out in the same form as a text
/// scene's (<see cref="SceneNode"/>), so the same code can walk both.
/// </summary>
public static class PackedSceneReader
{
	const int NameIndexBits = 18;
	const int FlagIdIsPath = 1 << 30;
	const int FlagMask = (1 << 24) - 1;
	const int TypeInstanced = 0x7FFFFFFF;
	const int FlagInstanceIsPlaceholder = 1 << 30;

	/// <summary>The nodes of a scene file, text or binary; empty if it has none.</summary>
	public static List<SceneNode> Nodes( IGodotResourceFile file ) => file switch
	{
		TextResource text => text.Nodes,
		{ Main: { Type: "PackedScene" } scene } => Read( scene ),
		_ => [],
	};

	public static List<SceneNode> Read( GdResource packedScene )
	{
		var nodes = new List<SceneNode>();
		if ( packedScene["_bundled"] is not Dictionary<object, object> bundled )
			return nodes;

		var names = Get( bundled, "names" ) as string[] ?? [];
		var variants = Get( bundled, "variants" ) as List<object> ?? [];
		var data = Get( bundled, "nodes" ) as int[] ?? [];
		var nodeCount = Get( bundled, "node_count" ) is int n ? n : 0;
		var nodePaths = Get( bundled, "node_paths" ) as List<object> ?? [];

		string Name( int i ) => i >= 0 && i < names.Length ? names[i] : null;
		object Variant( int i ) => i >= 0 && i < variants.Count ? variants[i] : null;

		var paths = new string[nodeCount];
		var o = 0;

		for ( var i = 0; i < nodeCount && o < data.Length; i++ )
		{
			var parent = data[o++];
			o++; // owner
			var type = data[o++];
			var nameIndex = data[o++];
			var instance = data[o++];

			var name = Name( nameIndex & ((1 << NameIndexBits) - 1) ) ?? $"node{i}";

			string parentPath;
			if ( parent < 0 )
				parentPath = null;
			else if ( (parent & FlagIdIsPath) != 0 )
				parentPath = NormalizePath( (parent & FlagMask) < nodePaths.Count ? nodePaths[parent & FlagMask]?.ToString() : null );
			else
				parentPath = parent < i ? paths[parent] : ".";

			GdResourceRef instanceRef = null;
			if ( instance >= 0 && (instance & FlagInstanceIsPlaceholder) == 0 )
				instanceRef = Variant( instance & FlagMask ) as GdResourceRef;

			var node = new SceneNode
			{
				Name = name,
				Type = type == TypeInstanced || type < 0 ? null : Name( type ),
				Parent = parentPath,
				Instance = instanceRef,
			};

			var propCount = data[o++];
			for ( var p = 0; p < propCount && o + 1 < data.Length; p++ )
			{
				var key = Name( data[o++] );
				var value = Variant( data[o++] );
				if ( key is not null )
					node.Properties[key] = value;
			}

			var groupCount = data[o++];
			o += groupCount;

			paths[i] = node.Path;
			nodes.Add( node );
		}

		return nodes;
	}

	/// <summary>A node path relative to the root ("A/B"), in the form <see cref="SceneNode.Parent"/> uses.</summary>
	static string NormalizePath( string path ) => string.IsNullOrEmpty( path ) || path == "." ? "." : path.TrimStart( '.', '/' );

	static object Get( Dictionary<object, object> d, string key ) => d.TryGetValue( key, out var v ) ? v : null;
}
