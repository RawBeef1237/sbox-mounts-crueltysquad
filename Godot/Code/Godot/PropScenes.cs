using System;

namespace CrueltySquad.Godot;

/// <summary>Picks the entity scenes that make sensible spawnable props.</summary>
public static class PropScenes
{
	// Folders whose scenes are characters, effects or gameplay helpers rather than objects.
	static readonly string[] ExcludedFolders =
	[
		"Entities/Enemies/", "Entities/Bullets/", "Entities/Particles/", "Entities/Decals/", "Entities/Bodies/",
		"Entities/Creatures/", "Entities/UI/", "Entities/Spawners/", "Entities/Test_Bullshit/",
	];

	static readonly string[] ExcludedScenes =
	[
		"Entities/Player.tscn", "Entities/Playercamera.tscn", "Entities/UI.tscn", "Entities/UI2.tscn",
		"Entities/Laser_Dot.tscn", "Entities/Laser_Dot2.tscn", "Entities/Weapon.tscn", "Entities/Shader_Screen.tscn",
	];

	/// <summary>Entity scenes with at least one mesh and no skeleton.</summary>
	public static List<string> Find( PckArchive pack )
	{
		var scenes = new List<string>();

		foreach ( var entry in pack.Entries )
		{
			var path = entry.Path;
			if ( !path.StartsWith( "Entities/", StringComparison.OrdinalIgnoreCase ) || !path.EndsWith( ".tscn", StringComparison.OrdinalIgnoreCase ) )
				continue;

			if ( ExcludedFolders.Any( f => path.StartsWith( f, StringComparison.OrdinalIgnoreCase ) ) )
				continue;

			if ( ExcludedScenes.Any( s => path.Equals( s, StringComparison.OrdinalIgnoreCase ) ) )
				continue;

			var text = pack.ReadText( path );
			if ( text is null || !text.Contains( "type=\"MeshInstance\"" ) || text.Contains( "type=\"Skeleton\"" ) )
				continue;

			scenes.Add( path );
		}

		scenes.Sort( StringComparer.OrdinalIgnoreCase );
		return scenes;
	}
}

/// <summary>
/// Godot to s&box space: Godot is Y-up, -Z forward, metres; s&box is Z-up, +X forward, +Y left, inches.
/// The mapping is a pure rotation (no mirroring), so triangle facing is preserved; only the winding
/// convention differs (Godot fronts are clockwise, s&box's counter-clockwise).
/// </summary>
public static class SboxSpace
{
	public const float InchesPerMetre = 39.3701f;

	public static (float X, float Y, float Z) Position( GdVector3 v ) => (-v.Z * InchesPerMetre, -v.X * InchesPerMetre, v.Y * InchesPerMetre);

	public static (float X, float Y, float Z) Direction( GdVector3 v ) => (-v.Z, -v.X, v.Y);
}
