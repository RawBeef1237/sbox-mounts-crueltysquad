using System;

namespace CrueltySquad;

/// <summary>
/// A toxic gas cloud (Entities/Bullets/Poison_Gas.tscn on Explosion.gd with gas on): 58 dark green Explosion1.png puffs
/// drift out from a 1.55 m sphere and swell over about four seconds, with poison_mist.wav. For as long as the puffs last
/// and three seconds after, everything that can be hurt within 3.12 m takes 2 damage a tick (60 a second), which kills
/// most people standing in it.
/// </summary>
public sealed partial class CrueltySquadGas : Component
{
	const float Inch = 39.3701f;
	const float Radius = 3.11955f;
	const float PuffTime = 4.03f;
	const float LingerTime = 3;
	const float DamagePerTick = 2;

	/// <summary>The game's Color(0, 0.34, 0) glows brighter through its tonemapping than it does added here; lifted to match.</summary>
	static readonly Color Green = new( 0.02f, 0.5f, 0.02f );

	/// <summary>Who the cloud's damage is credited to (whoever burst the toilet), if anyone.</summary>
	[Property] public GameObject Attacker { get; set; }

	/// <summary>The body it came out of, which it leaves alone (it's about to burst anyway).</summary>
	[Property] public GameObject Ignore { get; set; }

	TimeSince _born;
	readonly List<(Particle Particle, float Size, float Life)> _puffs = [];
	readonly HashSet<Component.IDamageable> _hit = [];

	/// <summary>Release a cloud of gas at <paramref name="at"/>.</summary>
	public static void Spawn( Scene scene, Vector3 at, Texture puff, SoundEvent sound, GameObject attacker = null, GameObject ignore = null )
	{
		if ( scene is null )
			return;

		var go = scene.CreateObject( true );
		go.Name = "toxic gas";
		go.NetworkMode = NetworkMode.Never;
		go.WorldPosition = at;

		var effect = go.AddComponent<ParticleEffect>();
		effect.MaxParticles = 64;
		effect.Lifetime = PuffTime + 0.5f;
		effect.Collision = false;
		effect.ApplyColor = false;

		// params_blend_mode = 1 (add) and unshaded: the puffs glow green over what's behind them.
		var renderer = go.AddComponent<ParticleSpriteRenderer>();
		// Built straight from the loaded texture: the Texture setter goes back to the image by its file path, which only
		// exists inside the mount, and draws nothing.
		renderer.Sprite = Sprite.FromTexture( puff ?? Texture.White );
		renderer.TextureFilter = Sandbox.Rendering.FilterMode.Point;
		renderer.Additive = true;
		renderer.Lighting = false;

		var gas = go.AddComponent<CrueltySquadGas>();
		gas._born = 0;
		gas.Attacker = attacker;
		gas.Ignore = ignore;
		gas.Emit( effect );

		if ( sound is not null )
			Sound.Play( sound, at );

		Log.Info( $"Cruelty Squad: toxic gas released at {at} ({gas._puffs.Count} puffs, texture {(puff is null ? "missing" : "ok")})" );
	}

	void Emit( ParticleEffect effect )
	{
		var random = Random.Shared;
		for ( var i = 0; i < 58; i++ )
		{
			// emission_sphere_radius 1.55, initial_velocity 0.59 in any direction, damping 0.41, no gravity.
			var p = effect.Emit( WorldPosition + Vector3.Random * 1.55f * Inch, 0 );
			if ( p is null )
				break;
			p.Velocity = Vector3.Random.Normal * 0.59f * Inch;
			p.Color = Green;
			p.Alpha = 1;

			// randomness 1: each puff lives somewhere up to its full 4 s; scale 3.44 m, swelling from 0.4 to 1.88 times.
			var life = PuffTime * random.Float( 0.5f, 1 );
			var size = 3.44f * Inch * 0.5f;
			p.Size = Vector3.One * size * 0.4f;
			_puffs.Add( (p, size, life) );
		}
	}

	protected override void OnUpdate()
	{
		var age = _born.Relative;
		for ( var i = _puffs.Count - 1; i >= 0; i-- )
		{
			var (p, size, life) = _puffs[i];
			if ( p is null || age >= life )
			{
				p?.Kill();
				_puffs.RemoveAt( i );
				continue;
			}

			var t = age / life;
			p.Size = Vector3.One * size * MathX.Lerp( 0.4f, 1.88f, t );
			p.Velocity *= MathF.Max( 0, 1 - 0.41f * Time.Delta );

			// The game's puffs just vanish (alpha scissor); fading the last part out reads better with additive sprites.
			var fade = Math.Clamp( (1 - t) * 4, 0, 1 );
			p.Color = Green * fade;
			p.Alpha = 1;
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( _born > PuffTime + LingerTime )
		{
			GameObject.Destroy();
			return;
		}

		// The game hurts each body it overlaps every physics tick (60 a second); scale to this tick's length.
		var amount = DamagePerTick * Time.Delta * 60;
		var centre = WorldPosition;

		_hit.Clear();
		foreach ( var go in Scene.FindInPhysics( new Sphere( centre, Radius * Inch ) ) )
		{
			if ( !go.IsValid() || go.Tags.Has( "debris" ) )
				continue;

			var target = go.Components.GetInAncestorsOrSelf<Component.IDamageable>();
			if ( target is null || target is CrueltySquadBreakable || !_hit.Add( target ) )
				continue;

			var targetObject = (target as Component)?.GameObject ?? go;
			if ( Ignore.IsValid() && targetObject.Root == Ignore.Root )
				continue;

			// The game quarters damage to the player (outside punishment mode); enemies take it whole.
			var scaled = target is CrueltySquadNpc or CrueltySquadGasProp ? amount : amount * 0.25f;

			var info = new DamageInfo
			{
				Damage = scaled,
				Position = targetObject.WorldPosition,
				Origin = centre,
				Attacker = Attacker.IsValid() ? Attacker : null,
			};
			info.Tags?.Add( "poison" );

			try
			{
				target.OnDamage( info );
			}
			catch ( Exception e )
			{
				Log.Warning( $"Cruelty Squad: gas on {targetObject.Name}: {e.Message}" );
			}
		}
	}
}

/// <summary>
/// A physics object that bursts into toxic gas (Kinematic_Physics_Object.gd with gas on: the toilet): shooting it or
/// hitting anything at more than 4 m/s breaks it and leaves a cloud of gas where it was.
/// </summary>
public sealed partial class CrueltySquadGasProp : Component, Component.IDamageable, Component.ICollisionListener
{
	const float Inch = 39.3701f;

	[Property] public Texture GasTexture { get; set; }
	[Property] public SoundEvent GasSound { get; set; }

	/// <summary>Tells damage dealers this can be hurt.</summary>
	public float MaxHealth => 1;
	public float Health => _burst ? 0 : 1;

	bool _burst;
	TimeSince _born;
	float _lastSpeed;

	protected override void OnStart() => _born = 0;

	protected override void OnFixedUpdate()
	{
		// The speed it was going before the impact (by the time the contact is reported it may have bounced).
		_lastSpeed = GetComponent<Rigidbody>()?.Velocity.Length ?? 0;
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		// damage(): any hit at all lets the gas out.
		Burst( damage.Attacker );
	}

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		// Settling onto the floor when the level loads isn't a throw.
		if ( _born < 1 )
			return;

		var speed = MathF.Max( _lastSpeed, GetComponent<Rigidbody>()?.Velocity.Length ?? 0 );
		if ( speed > 4 * Inch )
			Burst( null );
	}

	public void Burst( GameObject cause )
	{
		if ( _burst )
			return;
		_burst = true;

		var at = GetComponent<Collider>()?.GetWorldBounds().Center ?? WorldPosition;
		CrueltySquadGas.Spawn( Scene, at, GasTexture, GasSound, cause.IsValid() ? cause.Root : null );
		GameObject.Destroy();
	}
}
