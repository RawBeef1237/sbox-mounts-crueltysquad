using System;

namespace CrueltySquad;

/// <summary>
/// A Cruelty Squad gun lying loose in the world (Gun_Pickup.tscn on Kinematic_Physics_Object.gd): it falls at the
/// game's gravity (22 m/s²), tumbles while it moves, bounces off what it hits at 60% speed and comes to rest on its side.
/// It moves itself rather than riding the physics engine, so gibs, gas bursts, corpses and bullets can't launch it or
/// carry it off. While someone holds it, it does nothing; when it's dropped again it picks up from the toss it was given.
/// </summary>
public sealed partial class CrueltySquadDroppedGun : Component
{
	const float Inch = 39.3701f;
	const float Gravity = 22 * Inch;

	[Property] public Vector3 Velocity { get; set; }

	bool _held = true, _resting;
	int _ticks;
	float _spin;
	Vector3 _spinAxis = Vector3.Up;
	TimeSince _droppedAt;
	Rigidbody _body;

	/// <summary>Throw it with <paramref name="velocity"/> (inches a second) from where it is.</summary>
	public void Toss( Vector3 velocity )
	{
		Velocity = velocity;
		_held = false;
		Start();
	}

	void Start()
	{
		_resting = false;
		_ticks = 0;
		_droppedAt = 0;
		_spinAxis = Vector3.Random.Normal;
		HoldStill();
	}

	/// <summary>Keep the physics engine from moving it: the body stays solid (to be shot and used) but keyframed.</summary>
	void HoldStill()
	{
		_body ??= GetComponent<Rigidbody>();
		if ( _body.IsValid() && _body.MotionEnabled )
			_body.MotionEnabled = false;
	}

	bool IsHeld => GameObject.Parent is not null && GameObject.Parent != Scene;

	protected override void OnFixedUpdate()
	{
		if ( IsProxy )
			return;

		if ( IsHeld )
		{
			_held = true;
			return;
		}

		if ( _held )
		{
			// Just put down (dropped by a player, or spawned): carry on from whatever toss the drop gave its body.
			_held = false;
			_body ??= GetComponent<Rigidbody>();
			if ( _body.IsValid() && Velocity.IsNearlyZero() )
				Velocity = _body.Velocity;
			Start();
		}

		HoldStill();
		if ( _resting )
			return;

		var dt = Time.Delta;
		_ticks++;

		var bounds = GetBounds();
		var centre = bounds.Center;
		var offset = centre - WorldPosition;
		var radius = Math.Clamp( MathF.Min( bounds.Size.x, MathF.Min( bounds.Size.y, bounds.Size.z ) ) * 0.5f, 1.5f, 5 );

		var velocity = Velocity;
		velocity.z -= Gravity * dt;
		var to = centre + velocity * dt;

		var tr = Scene.Trace.Sphere( radius, centre, to )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "player", "npc", "debris", "trigger", "ladder", "water", "ragdoll" )
			.Run();

		if ( tr.StartedSolid )
		{
			// Dropped inside something: lift it clear rather than shove it sideways.
			WorldPosition += Vector3.Up * radius;
			Velocity = Vector3.Zero;
			return;
		}

		if ( tr.Hit )
		{
			WorldPosition = tr.EndPosition - offset + tr.Normal * 0.1f;
			velocity = Vector3.Reflect( velocity, tr.Normal ) * 0.6f;

			// On ground that it barely bounces off, or once it's been out 200 ticks: it settles there.
			if ( tr.Normal.z > 0.7f && (velocity.Length < 1.5f * Inch || _droppedAt > 200 / 60f) )
			{
				Settle();
				return;
			}
		}
		else
		{
			WorldPosition = to - offset;
		}

		// Tumble while it's moving.
		var speed = velocity.Length / Inch;
		if ( speed > 0.5f )
		{
			_spin = speed * 60 * dt * 0.6f;
			WorldRotation = Rotation.FromAxis( _spinAxis, _spin ) * WorldRotation;
		}

		Velocity = velocity;

		// Fell out of the world.
		if ( _ticks > 60 * 30 )
			GameObject.Destroy();
	}

	void Settle()
	{
		_resting = true;
		Velocity = Vector3.Zero;

		// Lying on its side, pointing whichever way it ended up facing.
		var before = GetBounds();
		WorldRotation = Rotation.FromYaw( WorldRotation.Yaw() ) * Rotation.FromRoll( 90 );
		var after = GetBounds();
		WorldPosition += Vector3.Up * (before.Mins.z - after.Mins.z);
	}

	BBox GetBounds()
	{
		BBox? box = null;
		foreach ( var collider in Components.GetAll<Collider>( FindMode.EnabledInSelfAndDescendants ) )
		{
			var b = collider.GetWorldBounds();
			box = box is { } a ? a.AddBBox( b ) : b;
		}
		return box ?? new BBox( WorldPosition - 3, WorldPosition + 3 );
	}
}
