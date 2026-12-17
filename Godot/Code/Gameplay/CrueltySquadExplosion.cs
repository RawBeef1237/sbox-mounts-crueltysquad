using System;

namespace CrueltySquad;

/// <summary>What an explosion looks and sounds like, shared by the rocket and its bomblets.</summary>
public sealed class CrueltySquadExplosionKit
{
	/// <summary>Explosion1.png, the puff the game's flashes and smoke trails are made of.</summary>
	public Texture Puff { get; init; }

	/// <summary>missile_explosion.wav.</summary>
	public SoundEvent Sound { get; init; }

	/// <summary>missile_flying_loop.wav, on the rocket and bomblets while they fly.</summary>
	public SoundEvent FlyingSound { get; init; }

	/// <summary>The bomblet (Explosive_Grenade_Impact.tscn's Gas_Grenade mesh).</summary>
	public Model BombletModel { get; init; }
}

/// <summary>
/// An explosion (Explosion.gd without gas): everything that can be hurt within the radius and in clear sight of the
/// centre takes the damage once, the player a quarter of it (outside punishment mode), loose objects are thrown, and
/// there's a quick green flash (Explosion_Green1.tscn: 58 Explosion1.png puffs flying out at about 9 m/s) with a bang.
/// </summary>
public static class CrueltySquadExplosion
{
	const float Inch = 39.3701f;

	public static void Spawn( Scene scene, Vector3 at, float damage, float radius, CrueltySquadExplosionKit kit, GameObject attacker, float pitch = 1 )
	{
		if ( scene is null )
			return;

		Flash( scene, at, radius, kit );

		if ( kit?.Sound is not null )
		{
			var handle = Sound.Play( kit.Sound, at );
			if ( handle.IsValid() )
				handle.Pitch = pitch;
		}

		Hurt( scene, at, damage, radius, attacker );
	}

	static void Hurt( Scene scene, Vector3 at, float damage, float radius, GameObject attacker )
	{
		var hit = new HashSet<Component.IDamageable>();
		var pushed = new HashSet<Rigidbody>();

		foreach ( var go in scene.FindInPhysics( new Sphere( at, radius * Inch ) ).ToList() )
		{
			if ( !go.IsValid() )
				continue;

			var target = go.Components.GetInAncestorsOrSelf<Component.IDamageable>();
			var targetObject = (target as Component)?.GameObject ?? go;
			var centre = targetObject.WorldPosition + Vector3.Up * 24;

			// do_damage(): a ray from the centre; anything solid in between that can't be hurt shields it.
			if ( !InSight( scene, at, centre, targetObject.Root ) )
				continue;

			if ( target is not null && hit.Add( target ) && target is not CrueltySquadBreakable )
			{
				var amount = target is CrueltySquadNpc or CrueltySquadGasProp or CrueltySquadCancerBall ? damage : damage * 0.25f;
				var info = new DamageInfo
				{
					Damage = amount,
					Position = centre,
					Origin = at,
					Attacker = attacker.IsValid() ? attacker : null,
				};
				info.Tags?.Add( "explosion" );
				try
				{
					target.OnDamage( info );
				}
				catch ( Exception e )
				{
					Log.Warning( $"Cruelty Squad: explosion on {targetObject.Name}: {e.Message}" );
				}
			}

			// velocity -= collision_n * damage / mass: loose things are flung away (capped, the game's 100 m/s is a lot).
			if ( go.Components.GetInAncestorsOrSelf<Rigidbody>() is { } body && body.MotionEnabled && pushed.Add( body ) )
			{
				var away = (body.WorldPosition - at).Normal;
				if ( away.IsNearlyZero() )
					away = Vector3.Up;
				var falloff = 1 - Math.Clamp( body.WorldPosition.Distance( at ) / (radius * Inch), 0, 1 ) * 0.5f;
				body.Velocity += (away + Vector3.Up * 0.3f).Normal * Math.Min( damage * 0.15f, 15 ) * falloff * Inch;
			}
		}
	}

	static bool InSight( Scene scene, Vector3 from, Vector3 to, GameObject target )
	{
		var tr = scene.Trace.Ray( from, to )
			.IgnoreGameObjectHierarchy( target )
			.WithoutTags( "player", "npc", "debris", "trigger", "water", "ragdoll", "cancer" )
			.Run();
		return !tr.Hit;
	}

	static void Flash( Scene scene, Vector3 at, float radius, CrueltySquadExplosionKit kit )
	{
		var go = scene.CreateObject( true );
		go.Name = "explosion";
		go.NetworkMode = NetworkMode.Never;
		go.WorldPosition = at;

		var effect = go.AddComponent<ParticleEffect>();
		effect.MaxParticles = 64;
		effect.Lifetime = 0.3f;
		effect.Collision = false;
		effect.ApplyColor = false;

		var renderer = go.AddComponent<ParticleSpriteRenderer>();
		renderer.Sprite = Sprite.FromTexture( kit?.Puff ?? Texture.White );
		renderer.Additive = true;
		renderer.Lighting = false;
		renderer.TextureFilter = Sandbox.Rendering.FilterMode.Point;

		// Explosion_Green1: emission sphere 0.82 m, 9.19 m/s ±93%, scale 3.44, albedo (0, 0.65, 0) added.
		var r = Random.Shared;
		var scale = Math.Clamp( radius / 2.48f, 0.3f, 1.5f );
		for ( var i = 0; i < 58; i++ )
		{
			var p = effect.Emit( at + Vector3.Random * 0.82f * scale * Inch, 0 );
			if ( p is null )
				break;
			p.Velocity = Vector3.Random.Normal * 9.19f * r.Float( 0.07f, 1 ) * scale * Inch;
			p.Size = Vector3.One * 3.44f * 0.5f * scale * Inch * r.Float( 0.5f, 1 );
			p.Color = new Color( 0.004f, 0.65f, 0 );
			p.Alpha = 1;
		}

		// The green light the game's explosions throw for a moment.
		var light = go.AddComponent<PointLight>();
		light.LightColor = new Color( 0.2f, 1f, 0.1f ) * 3;
		light.Radius = radius * 4 * Inch;
		light.Shadows = false;

		go.AddComponent<CrueltySquadExpire>().Lifetime = 0.35f;
	}

	/// <summary>A puff of the rocket's green smoke trail (Smoke_1.tscn): small, swelling and fading over a couple of seconds.</summary>
	public static void Smoke( Scene scene, ParticleEffect trail, Vector3 at )
	{
		if ( !trail.IsValid() )
			return;
		var p = trail.Emit( at + Vector3.Random * 2, 0 );
		if ( p is null )
			return;
		p.Velocity = Vector3.Random * 8;
		p.Size = Vector3.One * Random.Shared.Float( 5, 9 );
		p.Color = new Color( 0.043f, 0.443f, 0 );
		p.Alpha = 1;
	}
}

/// <summary>Removes its object after a while.</summary>
public sealed partial class CrueltySquadExpire : Component
{
	[Property] public float Lifetime { get; set; } = 1;
	TimeSince _born;

	protected override void OnStart() => _born = 0;

	protected override void OnUpdate()
	{
		if ( _born > Lifetime )
			GameObject.Destroy();
	}
}

/// <summary>
/// The anti-armour device's rocket (Missile_Kinematic.tscn on MissileKinematic.gd): it flies straight at 30 m/s trailing
/// green smoke and a green light, with missile_flying_loop.wav. Whatever it hits, it explodes (Explosion.tscn: 100
/// damage within 2.48 m) and throws four bomblets out at 45°, 10 to 30 m/s each, that burst the same way where they land.
/// </summary>
public sealed partial class CrueltySquadRocket : Component
{
	const float Inch = 39.3701f;
	const float Speed = 30;
	const float Radius = 0.06f;

	public CrueltySquadExplosionKit Kit { get; set; }
	public GameObject Attacker { get; set; }

	Vector3 _velocity;
	ParticleEffect _trail;
	SoundHandle _loop;
	TimeSince _born, _lastSmoke;
	bool _exploded;

	public static void Fire( Scene scene, Vector3 from, Vector3 direction, CrueltySquadExplosionKit kit, GameObject attacker )
	{
		var go = scene.CreateObject( true );
		go.Name = "rocket";
		go.NetworkMode = NetworkMode.Never;
		go.WorldPosition = from;
		go.WorldRotation = Rotation.LookAt( direction );

		var rocket = go.AddComponent<CrueltySquadRocket>();
		rocket.Kit = kit;
		rocket.Attacker = attacker;
		rocket._velocity = direction.Normal * Speed * Inch;
		rocket._born = 0;
	}

	protected override void OnStart()
	{
		_trail = GameObject.AddComponent<ParticleEffect>();
		_trail.MaxParticles = 400;
		_trail.Lifetime = 2;
		_trail.Collision = false;
		_trail.ApplyColor = false;
		_trail.LocalSpace = 0;
		var renderer = GameObject.AddComponent<ParticleSpriteRenderer>();
		renderer.Sprite = Sprite.FromTexture( Kit?.Puff ?? Texture.White );
		renderer.Additive = true;
		renderer.Lighting = false;
		renderer.TextureFilter = Sandbox.Rendering.FilterMode.Point;

		var light = GameObject.AddComponent<PointLight>();
		light.LightColor = new Color( 0.17f, 1f, 0 );
		light.Radius = 4 * Inch;
		light.Shadows = false;

		if ( Kit?.FlyingSound is not null )
			_loop = Sound.Play( Kit.FlyingSound, WorldPosition );
	}

	protected override void OnUpdate()
	{
		if ( _loop.IsValid() )
			_loop.Position = WorldPosition;

		if ( !_exploded && _lastSmoke > 1 / 60f )
		{
			_lastSmoke = 0;
			CrueltySquadExplosion.Smoke( Scene, _trail, WorldPosition );
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( _exploded )
			return;

		var from = WorldPosition;
		var to = from + _velocity * Time.Delta;
		var tr = Scene.Trace.Sphere( Radius * Inch, from, to )
			.IgnoreGameObjectHierarchy( GameObject )
			.IgnoreGameObjectHierarchy( Attacker?.Root )
			.WithoutTags( "trigger", "water", "debris" )
			.Run();

		if ( tr.Hit )
		{
			Explode( tr.EndPosition + tr.Normal * 4, tr.Normal );
			return;
		}

		WorldPosition = to;
		if ( _born > 20 )
			Explode( to, Vector3.Up );
	}

	void Explode( Vector3 at, Vector3 normal )
	{
		_exploded = true;
		if ( _loop.IsValid() )
			_loop.Stop();

		CrueltySquadExplosion.Spawn( Scene, at, 100, 2.48f, Kit, Attacker );

		// Four bomblets, a quarter turn apart from a random start, out and up at 45°, from a metre above the blast.
		var r = Random.Shared;
		var start = r.Float( 0, 180 );
		for ( var i = 0; i < 4; i++ )
		{
			var yaw = start + 90 * (i + 1);
			var dir = (Rotation.FromYaw( yaw ) * new Vector3( 1, 0, 1 )).Normal;
			CrueltySquadBomblet.Throw( Scene, at + Vector3.Up * Inch, dir * r.Float( 10, 30 ) * Inch, Kit, Attacker );
		}

		// The smoke stays a moment to finish fading; the rocket itself is gone.
		Components.Get<PointLight>()?.Destroy();
		GameObject.AddComponent<CrueltySquadExpire>().Lifetime = 2.2f;
	}
}

/// <summary>
/// One of the rocket's bomblets (Explosive_Grenade_Impact.tscn on Grenade.gd: detonate_on_impact, shrapnel): it arcs
/// under the game's gravity (22 m/s²) and explodes like the rocket (Explosion.tscn) the moment it touches anything.
/// </summary>
public sealed partial class CrueltySquadBomblet : Component
{
	const float Inch = 39.3701f;
	const float Gravity = 22;

	public CrueltySquadExplosionKit Kit { get; set; }
	public GameObject Attacker { get; set; }

	Vector3 _velocity;
	TimeSince _born;
	bool _done;

	public static void Throw( Scene scene, Vector3 from, Vector3 velocity, CrueltySquadExplosionKit kit, GameObject attacker )
	{
		var go = scene.CreateObject( true );
		go.Name = "bomblet";
		go.NetworkMode = NetworkMode.Never;
		go.WorldPosition = from;
		go.WorldRotation = Rotation.LookAt( velocity );

		if ( kit?.BombletModel is { } model )
			go.AddComponent<ModelRenderer>().Model = model;

		var bomblet = go.AddComponent<CrueltySquadBomblet>();
		bomblet.Kit = kit;
		bomblet.Attacker = attacker;
		bomblet._velocity = velocity;
		bomblet._born = 0;
	}

	protected override void OnFixedUpdate()
	{
		if ( _done )
			return;

		var dt = Time.Delta;
		_velocity.z -= Gravity * Inch * dt;
		var from = WorldPosition;
		var to = from + _velocity * dt;

		// Thrown from inside the blast it came from: give it a moment before it can hit the thing the rocket hit.
		var tr = Scene.Trace.Sphere( 3, from, to )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "water", "debris", "player" )
			.Run();

		if ( tr.Hit && !tr.StartedSolid )
		{
			_done = true;
			CrueltySquadExplosion.Spawn( Scene, tr.EndPosition + tr.Normal * 4, 100, 2.48f, Kit, Attacker );
			GameObject.Destroy();
			return;
		}

		WorldPosition = to;
		WorldRotation = Rotation.LookAt( _velocity );
		if ( _born > 10 )
			GameObject.Destroy();
	}
}

/// <summary>
/// The Riot Pacifier's gas grenade (Grenade.tscn on Grenade.gd, gas): fired at 60 m/s, it falls at the game's 22 m/s²,
/// bounces off what it hits at 40% speed (hitting a player bursts it at once), and once it's slowed below 5 m/s it lets
/// out a cloud of toxic gas (Poison_Gas.tscn) and throws four more grenades out at 45°, 30 m/s, that each let out
/// their own cloud when they slow down in turn. It lies where it stopped while its gas lasts.
/// </summary>
public sealed partial class CrueltySquadGasGrenade : Component
{
	const float Inch = 39.3701f;
	const float Gravity = 22;
	const float Radius = 3;

	public Model GrenadeModel { get; set; }
	public Texture GasPuff { get; set; }
	public SoundEvent GasSound { get; set; }
	public SoundEvent FlyingSound { get; set; }
	public GameObject Attacker { get; set; }

	/// <summary>One of the four thrown out by the first: these don't throw out any more.</summary>
	public bool Shrapnel { get; set; }

	Vector3 _velocity;
	SoundHandle _loop;
	TimeSince _born;
	Rotation _spin;
	bool _released;

	public static CrueltySquadGasGrenade Throw( Scene scene, Vector3 from, Vector3 velocity, Model model, Texture puff, SoundEvent gas, SoundEvent flying, GameObject attacker, bool shrapnel )
	{
		var go = scene.CreateObject( true );
		go.Name = "gas grenade";
		go.NetworkMode = NetworkMode.Never;
		go.WorldPosition = from;
		go.WorldRotation = Rotation.LookAt( velocity );
		if ( model is not null )
			go.AddComponent<ModelRenderer>().Model = model;

		var grenade = go.AddComponent<CrueltySquadGasGrenade>();
		grenade.GrenadeModel = model;
		grenade.GasPuff = puff;
		grenade.GasSound = gas;
		grenade.FlyingSound = flying;
		grenade.Attacker = attacker;
		grenade.Shrapnel = shrapnel;
		grenade._velocity = velocity;
		grenade._born = 0;
		grenade._spin = Rotation.FromAxis( Vector3.Random.Normal, Random.Shared.Float( 4, 12 ) );
		return grenade;
	}

	protected override void OnStart()
	{
		if ( FlyingSound is not null )
			_loop = Sound.Play( FlyingSound, WorldPosition );
	}

	protected override void OnUpdate()
	{
		if ( _loop.IsValid() )
			_loop.Position = WorldPosition;
	}

	protected override void OnDestroy()
	{
		if ( _loop.IsValid() )
			_loop.Stop();
	}

	protected override void OnFixedUpdate()
	{
		if ( _released )
		{
			// Poison_Gas lasts about seven seconds; the grenade goes with it.
			if ( _born > 8 )
				GameObject.Destroy();
			return;
		}

		var dt = Time.Delta;
		_velocity.z -= Gravity * Inch * dt;
		var from = WorldPosition;
		var to = from + _velocity * dt;

		// The one who fired it is out of its way (add_collision_exception_with), at least at first.
		var trace = Scene.Trace.Sphere( Radius, from, to )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "water", "debris" );
		if ( Attacker.IsValid() && _born < 1 )
			trace = trace.IgnoreGameObjectHierarchy( Attacker.Root );
		var tr = trace.Run();

		if ( tr.Hit && !tr.StartedSolid )
		{
			// Into a player (other than its own, early on): it goes off there and then.
			if ( !Shrapnel && tr.GameObject.IsValid() && tr.GameObject.Root.Components.Get<PlayerController>( FindMode.EverythingInSelfAndDescendants ) is not null )
			{
				WorldPosition = tr.EndPosition;
				Release();
				return;
			}

			WorldPosition = tr.EndPosition + tr.Normal * 0.1f;
			_velocity = Vector3.Reflect( _velocity, tr.Normal ) * 0.4f;
		}
		else
		{
			WorldPosition = to;
			WorldRotation = _spin * WorldRotation;
		}

		if ( _velocity.Length < 5 * Inch )
			Release();
		else if ( _born > 15 )
			GameObject.Destroy();
	}

	void Release()
	{
		_released = true;
		_velocity = Vector3.Zero;
		if ( _loop.IsValid() )
			_loop.Stop();

		CrueltySquadGas.Spawn( Scene, WorldPosition + Vector3.Up * 4, GasPuff, GasSound, Attacker );

		if ( Shrapnel )
			return;

		// Four more, a quarter turn apart from a random start, out and up at 45° at 30 m/s.
		var start = Random.Shared.Float( 0, 180 );
		for ( var i = 0; i < 4; i++ )
		{
			var dir = (Rotation.FromYaw( start + 90 * (i + 1) ) * new Vector3( 1, 0, 1 )).Normal;
			Throw( Scene, WorldPosition + Vector3.Up * 6, dir * 30 * Inch, GrenadeModel, GasPuff, GasSound, FlyingSound, Attacker, true );
		}
	}
}
