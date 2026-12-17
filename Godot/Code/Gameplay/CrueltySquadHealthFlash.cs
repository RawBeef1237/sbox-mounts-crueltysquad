using System;

namespace CrueltySquad;

/// <summary>
/// The green flash when the player takes health (Player.gd's add_health): it sets the screen shader's health_green to 0.5,
/// which PaletteLimiter.shader adds to the green and takes off the red, and eases it back to 0 by a tenth each physics
/// tick (30 a second). Drawn here as a green wash over the view.
/// </summary>
public sealed partial class CrueltySquadHealthFlash : Component
{
	float _amount;

	/// <summary>Flashes the local view (the camera's), as the game does when health is absorbed.</summary>
	public static void Flash( Scene scene, float amount = 0.5f )
	{
		var camera = scene?.Camera;
		if ( !camera.IsValid() )
			return;
		var flash = camera.GameObject.GetOrAddComponent<CrueltySquadHealthFlash>();
		flash._amount = MathF.Max( flash._amount, amount );
	}

	protected override void OnUpdate()
	{
		if ( _amount < 0.004f )
		{
			_amount = 0;
			return;
		}

		var camera = GetComponent<CameraComponent>();
		if ( camera.IsValid() )
			camera.Hud.DrawRect( new Rect( 0, 0, Screen.Width, Screen.Height ), new Color( 0, 1, 0, Math.Clamp( _amount, 0, 1 ) ) );

		// lerp(health_green, 0, 0.1) at 30 ticks a second
		_amount *= MathF.Pow( 0.9f, Time.Delta * 30 );
	}
}
