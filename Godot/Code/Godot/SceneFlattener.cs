namespace CrueltySquad.Godot;

/// <summary>A node of a flattened scene, with the file its resources resolve in.</summary>
public sealed class FlatNode
{
	public SceneNode Node { get; init; }
	public IGodotResourceFile File { get; init; }
	public string FilePath { get; init; }

	/// <summary>Properties set by an outer scene on an instanced node, with the file their references resolve in.</summary>
	public Dictionary<string, (IGodotResourceFile File, string Path)> OverrideFiles { get; } = [];

	public string Path => Node.Path;
	public string Parent => Node.Parent;
	public string Name => Node.Name;
	public string Type => Node.Type;
	public object this[string name] => Node[name];

	/// <summary>The file a property's resource reference resolves in.</summary>
	public (IGodotResourceFile File, string Path) ContextFor( string property ) =>
		OverrideFiles.TryGetValue( property, out var o ) ? o : (File, FilePath);
}

/// <summary>
/// Expands a scene's instanced child scenes in place, text or binary, so the whole tree can be walked at once:
/// an instanced scene's nodes appear under the instancing node with their paths prefixed, and the outer scene's
/// entries for nodes inside an instance (editable children) add to or override them.
/// </summary>
public static class SceneFlattener
{
	const int MaxDepth = 6;

	public static List<FlatNode> Flatten( GodotResources resources, string scenePath )
	{
		var result = new List<FlatNode>();
		var byPath = new Dictionary<string, FlatNode>();
		Add( resources, scenePath, null, null, result, byPath, 0 );
		return result;
	}

	/// <summary>Adds a scene's nodes under <paramref name="mountPath"/> (null for the top scene).</summary>
	static void Add( GodotResources resources, string scenePath, string mountPath, SceneNode mountNode,
		List<FlatNode> result, Dictionary<string, FlatNode> byPath, int depth )
	{
		var file = resources.Load( scenePath );
		var nodes = PackedSceneReader.Nodes( file );

		foreach ( var node in nodes )
		{
			// Where this node lands in the flattened tree.
			string parent;
			string name;
			if ( node.Parent is null )
			{
				if ( mountPath is not null )
				{
					// The instanced scene's root merges into the instancing node, which keeps its own name, parent and properties.
					if ( byPath.TryGetValue( mountPath, out var mount ) )
					{
						foreach ( var (k, v) in node.Properties )
						{
							if ( !mount.Node.Properties.ContainsKey( k ) )
							{
								mount.Node.Properties[k] = v;
								mount.OverrideFiles[k] = (file, scenePath);
							}
						}
					}
					continue;
				}

				parent = null;
				name = node.Name;
			}
			else
			{
				parent = mountPath is null ? node.Parent : node.Parent == "." ? mountPath : Join( mountPath, node.Parent );
				name = node.Name;
			}

			var path = parent is null ? "." : parent == "." ? name : $"{parent}/{name}";

			if ( byPath.TryGetValue( path, out var existing ) )
			{
				// An outer scene's entry for a node inside an instance: its properties win.
				foreach ( var (k, v) in node.Properties )
				{
					existing.Node.Properties[k] = v;
					existing.OverrideFiles[k] = (file, scenePath);
				}
				continue;
			}

			var type = node.Type;

			var flat = new FlatNode
			{
				Node = new SceneNode { Name = name, Type = type, Parent = parent, Instance = node.Instance },
				File = file,
				FilePath = scenePath,
			};
			foreach ( var (k, v) in node.Properties )
				flat.Node.Properties[k] = v;

			result.Add( flat );
			byPath[path] = flat;

			if ( node.Instance is { External: true } instance && depth < MaxDepth )
			{
				Add( resources, instance.Path, path, node, result, byPath, depth + 1 );

				// The instanced scene's root type, for a node whose type the outer scene left out.
				if ( flat.Node.Type is null )
				{
					var inner = PackedSceneReader.Nodes( resources.Load( instance.Path ) );
					if ( inner.Count > 0 && inner[0].Type is { } rootType )
						result[result.IndexOf( flat )] = byPath[path] = Retype( flat, rootType );
				}
			}
		}
	}

	static FlatNode Retype( FlatNode flat, string type )
	{
		var node = new SceneNode { Name = flat.Node.Name, Type = type, Parent = flat.Node.Parent, Instance = flat.Node.Instance };
		foreach ( var (k, v) in flat.Node.Properties )
			node.Properties[k] = v;

		var copy = new FlatNode { Node = node, File = flat.File, FilePath = flat.FilePath };
		foreach ( var (k, v) in flat.OverrideFiles )
			copy.OverrideFiles[k] = v;
		return copy;
	}

	static string Join( string a, string b ) => a == "." ? b : $"{a}/{b}";
}
