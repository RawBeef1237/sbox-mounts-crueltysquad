namespace CrueltySquad.Godot;

/// <summary>
/// Which physical surface a Cruelty Squad material is, judged from its texture's name and folder: glass, metal, wood,
/// dirt, grass, flesh, fabric, tile, water, or (stone, plaster, brick and anything unknown) the default. The names are
/// the engine's own surfaces (core/surfaces), which carry the bullet impacts, decals and collision sounds.
/// </summary>
public static class MaterialSurfaces
{
	public const string Default = "default";

	// Checked in order: the first group with a matching word wins ("metal_door" is metal, "wood_door" is wood).
	static readonly (string Surface, string[] Words)[] Groups =
	[
		("water", ["water"]),
		("glass", ["glass", "window", "bubble", "screen"]),
		("flesh", ["flesh", "meat", "guts", "muscle", "nerves", "ribcage", "bugs", "frog"]),
		("metal", ["steel", "metal", "grate", "airduct", "chainlink", "fence", "locker", "manhole", "elevator", "container",
			"pipe", "hatch", "oven", "switch", "heliport", "cabindoor", "light1"]),
		("wood", ["wood", "plank", "cupboard", "books", "ladder", "swamptree", "whitedoor", "door", "crate", "painting"]),
		("grass", ["grass"]),
		("dirt", ["dirt", "swampground", "moss", "mud", "sand", "slime"]),
		("fabric", ["carpet", "rug", "clothes", "fabric"]),
		("ceramic", ["tile", "bathroom", "mosaic", "marble", "chessboard", "diamond", "ceramic"]),
	];

	/// <summary>The engine surface name for a material.</summary>
	public static string For( MaterialInfo material )
	{
		var name = (material?.AlbedoTexture ?? material?.Key ?? "").ToLowerInvariant();
		if ( name.Length == 0 )
			return Default;

		// Only the file and its folder (Maps/textures/<folder>/<file>) say what it is.
		var slash = name.LastIndexOf( '/' );
		var folderStart = slash > 0 ? name.LastIndexOf( '/', slash - 1 ) : -1;
		var tail = folderStart >= 0 ? name[(folderStart + 1)..] : name;

		foreach ( var (surface, words) in Groups )
		{
			foreach ( var word in words )
			{
				if ( tail.Contains( word ) )
					return surface;
			}
		}

		return Default;
	}

	/// <summary>The surface most of some geometry is made of, weighted by triangle count.</summary>
	public static string Dominant( IEnumerable<PropPart> parts )
	{
		var counts = new Dictionary<string, int>();
		foreach ( var part in parts )
		{
			var surface = For( part.Material );
			counts[surface] = counts.GetValueOrDefault( surface ) + part.Indices.Length / 3;
		}

		return counts.Count == 0 ? Default : counts.MaxBy( kv => kv.Value ).Key;
	}

	public static readonly string[] All = ["default", "water", "glass", "flesh", "metal", "wood", "grass", "dirt", "fabric", "ceramic"];
}
