using CrueltySquad.Godot;

namespace CrueltySquad;

/// <summary>Builds a spawnable model from a Cruelty Squad entity scene (meshes, materials and collision).</summary>
sealed class GodotPropLoader( string scenePath ) : ResourceLoader<CrueltySquadMount>
{
	public string ScenePath { get; } = scenePath;

	protected override object Load() => Host.GetPropModel( ScenePath, Path );
}
