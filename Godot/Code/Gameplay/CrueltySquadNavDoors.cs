namespace CrueltySquad;

/// <summary>
/// Keeps the level's doors (tagged "door") off the navmesh, so a doorway stays walkable for any NPC that walks the navmesh
/// (s&box's, other mounts', the game's own) whether its door is open or shut: the mesh is made from the level's physics
/// as it is at the time, and a door shut then would wall its doorway off for good. If something built the navmesh before
/// this could say so, it's built again.
/// </summary>
public sealed partial class CrueltySquadNavDoors : Component
{
	public const string Tag = "door";

	bool _rebuild;

	protected override void OnAwake() => Exclude();

	protected override void OnStart()
	{
		Exclude();
		// Built already, with the doors in it: again without them.
		_rebuild = Scene.NavMesh.IsEnabled;
	}

	void Exclude()
	{
		if ( !Scene.NavMesh.ExcludedBodies.Has( Tag ) )
			Scene.NavMesh.ExcludedBodies.Add( Tag );
	}

	protected override void OnUpdate()
	{
		if ( !_rebuild || Scene.NavMesh.IsGenerating )
			return;
		_rebuild = false;
		Exclude();
		_ = Scene.NavMesh.Generate( Scene.PhysicsWorld );
	}
}
