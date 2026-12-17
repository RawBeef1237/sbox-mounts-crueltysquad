using System;

namespace CrueltySquad;

/// <summary>
/// The game's spinning brushes (Scripts/Rotator_Y.gd, the Env_Rotation_Y entity): they start at a random angle and turn
/// about their vertical axis at rotation_speed radians a second.
/// </summary>
public sealed partial class CrueltySquadRotator : Component
{
	/// <summary>Degrees per second; negative turns clockwise seen from above, as the game's rotation.y -= speed does.</summary>
	[Property] public float Speed { get; set; } = -57.2958f;

	protected override void OnStart()
	{
		LocalRotation = Rotation.FromYaw( Random.Shared.Float( 0, 360 ) ) * LocalRotation;
	}

	protected override void OnUpdate()
	{
		LocalRotation = Rotation.FromYaw( Speed * Time.Delta ) * LocalRotation;
	}
}
