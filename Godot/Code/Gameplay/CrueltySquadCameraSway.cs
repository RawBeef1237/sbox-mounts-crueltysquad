using System;

namespace CrueltySquad;

/// <summary>
/// How the game's camera moves under the gun (Player.gd's _physics_process and move(), 30 ticks a second). The camera
/// and the gun are siblings under Rotation_Helper, so the camera moving is what makes the gun seem to sway: the gun
/// itself stays put.
/// <list type="bullet">
/// <item>Roll (with its Camera Sway setting): rotate_towards -= speed (m/s) × strafe input × 0.01, clamped to ±4° then
/// scaled by 0.9; the camera's roll eases a fifth of the way towards it.</item>
/// <item>Forward: move_towards_z -= speed × forward input × 0.01, clamped to ±0.01745 m (deg2rad(1), as metres) then
/// scaled by 0.9; the camera eases a fifth of the way towards it, so walking forward the gun drops back by up to 1.7 cm.</item>
/// <item>Height: clamp(0.025 + vertical speed × 0.01, 0.02, 0.025), eased a fifth of the way, so falling the camera
/// sinks up to 5 mm and the gun rides up.</item>
/// </list>
/// The steps run as fractions of a tick every frame, so they move smoothly at any frame rate.
/// </summary>
public sealed class CrueltySquadCameraSway
{
	const float Tick = 1 / 30f;
	const float Inch = 39.3701f;
	static readonly float MaxRoll = 4f.DegreeToRadian();
	static readonly float MaxForward = 1f.DegreeToRadian();

	float _rollTowards, _roll, _forwardTowards, _forward, _height = 0.025f;
	RealTimeSince _lastStep;

	/// <summary>The camera's roll in degrees (s&box: + leans right).</summary>
	public float Roll { get; private set; }

	/// <summary>How far the camera has moved from where the gun is, in inches: along the view, and up.</summary>
	public float Forward { get; private set; }
	public float Up { get; private set; }

	/// <summary>Advance by the time since the last call. <paramref name="move"/> is s&box's AnalogMove (+X forward, +Y left).</summary>
	public void Step( Vector3 velocity, Vector3 move )
	{
		var delta = Math.Clamp( (float)_lastStep, 0, 0.25f );
		_lastStep = 0;
		var ticks = delta / Tick;
		var ease = 1 - MathF.Pow( 0.8f, ticks );
		var speed = velocity.Length / Inch;

		// cmd.right_move is +1 strafing right; s&box's AnalogMove.y is +1 left.
		var rightMove = -Math.Clamp( move.y, -1, 1 );
		_rollTowards -= speed * rightMove * 0.01f * ticks;
		_rollTowards = Math.Clamp( _rollTowards, -MaxRoll, MaxRoll );
		_rollTowards *= MathF.Pow( 0.9f, ticks );
		_roll = MathX.Lerp( _roll, _rollTowards, ease );

		// Godot's z runs backwards: the camera goes to -z (ahead) as you walk forward.
		var forwardMove = Math.Clamp( move.x, -1, 1 );
		_forwardTowards -= speed * forwardMove * 0.01f * ticks;
		_forwardTowards = Math.Clamp( _forwardTowards, -MaxForward, MaxForward );
		_forwardTowards *= MathF.Pow( 0.9f, ticks );
		_forward = MathX.Lerp( _forward, _forwardTowards, ease );

		var height = Math.Clamp( 0.025f + velocity.z / Inch * 0.01f, 0.02f, 0.025f );
		_height = MathX.Lerp( _height, height, ease );

		// Godot's roll is negative leaning right.
		Roll = -_roll.RadianToDegree();
		Forward = -_forward * Inch;
		Up = (_height - 0.025f) * Inch;
	}

	/// <summary>Back to rest, for when the gun is put away and brought out again.</summary>
	public void Reset()
	{
		_rollTowards = _roll = _forwardTowards = _forward = 0;
		_height = 0.025f;
		Roll = Forward = Up = 0;
		_lastStep = 0;
	}
}
