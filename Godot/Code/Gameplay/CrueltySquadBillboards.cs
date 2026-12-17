namespace CrueltySquad;

/// <summary>
/// Turns a prop's billboard meshes to face the camera every frame, as Godot's billboard materials do (the trees'
/// leaves): each takes the camera's rotation, so it lies flat to the view.
/// </summary>
public sealed partial class CrueltySquadBillboards : Component
{
	[Property] public List<GameObject> Billboards { get; set; } = [];

	protected override void OnUpdate()
	{
		var camera = Scene.Camera;
		if ( !camera.IsValid() )
			return;

		var rotation = camera.WorldRotation;
		foreach ( var billboard in Billboards )
		{
			if ( billboard.IsValid() )
				billboard.WorldRotation = rotation;
		}
	}
}
