using System;

namespace CrueltySquad;

/// <summary>
/// A spent casing (Entities/Physics_Objects/*shell.tscn on Scripts/Kinematic_Physics_Object.gd): thrown from the
/// ejection port, it falls at the game's gravity (22 m/s²), tumbles while it moves, bounces off what it hits at 60%
/// speed with a clink, and comes to rest lying at a random angle once it has been out about 3⅓ seconds.
/// </summary>
public sealed partial class CrueltySquadShell : Component
{
	const float Inch = 39.3701f;
	const float Gravity = 22 * Inch;

	/// <summary>The game never removes them; past this many the oldest go.</summary>
	const int MaxShells = 200;
	static readonly Queue<GameObject> Shells = new();

	[Property] public Vector3 Velocity { get; set; }
	[Property] public SoundEvent ImpactSound { get; set; }

	int _ticks = Random.Shared.Next( 0, 11 );
	bool _finished;
	float _spin;
	Rotation _rest = Rotation.FromYaw( Random.Shared.Float( -180, 180 ) ) * Rotation.FromRoll( Random.Shared.Float( -180, 180 ) );

	public static void Spawn( Model model, SoundEvent sound, Vector3 position, Vector3 velocity, Scene scene )
	{
		if ( model is null || scene is null )
			return;

		var go = scene.CreateObject( true );
		go.Name = "shell";
		go.NetworkMode = NetworkMode.Never;
		go.WorldPosition = position;
		go.WorldRotation = Rotation.LookAt( velocity.Normal ) * Rotation.FromRoll( Random.Shared.Float( -180, 180 ) );
		go.AddComponent<ModelRenderer>().Model = model;
		var shell = go.AddComponent<CrueltySquadShell>();
		shell.Velocity = velocity;
		shell.ImpactSound = sound;

		Shells.Enqueue( go );
		while ( Shells.Count > MaxShells )
		{
			var oldest = Shells.Dequeue();
			if ( oldest.IsValid() )
				oldest.Destroy();
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( _finished )
			return;

		var dt = Time.Delta;
		_ticks++;

		var velocity = Velocity;
		var from = WorldPosition;
		var to = from + velocity * dt;
		var tr = Scene.Trace.Ray( from, to ).WithoutTags( "player", "trigger", "ladder", "water" ).Run();

		// Tumble end over end while moving; settle at a random lie once it stops.
		var horizontal = velocity.WithZ( 0 ).Length / Inch;
		if ( horizontal > 0.4f )
		{
			_spin -= velocity.Length / Inch * 60 * dt * 180f / MathF.PI;
			WorldRotation = Rotation.FromYaw( WorldRotation.Yaw() ) * Rotation.FromPitch( _spin );
		}
		else
		{
			WorldRotation = _rest;
		}

		if ( tr.Hit )
		{
			var speed = velocity.Length / Inch;
			if ( speed > 2 && ImpactSound is not null )
			{
				var handle = Sound.Play( ImpactSound, tr.HitPosition );
				if ( handle.IsValid() )
				{
					handle.Pitch = Math.Clamp( 0.8f + Random.Shared.Float( 0, 0.2f ), 0.8f, 1.2f );
					handle.Volume = MathF.Pow( 10, (speed * 0.1f - 1) / 20 );
				}
			}

			WorldPosition = tr.HitPosition + tr.Normal * 0.1f;
			velocity = Vector3.Reflect( velocity, tr.Normal ) * 0.6f;

			// After ~200 ticks a landing is final.
			if ( _ticks >= 200 )
			{
				_finished = true;
				WorldRotation = _rest;
				return;
			}
		}
		else
		{
			WorldPosition = to;
		}

		velocity.z -= Gravity * dt;
		Velocity = velocity;

		// Fell out of the world.
		if ( _ticks > 60 * 30 )
			GameObject.Destroy();
	}
}
