namespace CrueltySquad;

/// <summary>
/// Slowly turns the level's sky around the vertical axis, like the game's sky_rotator script does.
/// Put it on the GameObject holding the SkyBox2D: the sky shader looks up the sky through that object's rotation.
/// </summary>
public sealed partial class CrueltySquadSkyRotator : Component
{
	/// <summary>Degrees per second. The game's default is 0.05 radians per second (about 2.9 degrees).</summary>
	[Property] public float Speed { get; set; } = 2.865f;

	/// <summary>Turn around the horizontal axis instead of the vertical one (the script's "z" option).</summary>
	[Property] public bool AroundHorizontalAxis { get; set; }

	protected override void OnUpdate()
	{
		if ( Speed == 0 )
			return;

		var step = Speed * Time.Delta;
		WorldRotation *= AroundHorizontalAxis ? Rotation.FromRoll( step ) : Rotation.FromYaw( step );
	}
}
