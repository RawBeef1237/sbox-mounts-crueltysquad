using System;
using System.Collections.Generic;
using CrueltySquad.Godot;

namespace CrueltySquad;

/// <summary>
/// The flower's acid ball (Acid_Ball.tscn on Acid_Ball.gd). set_velocity() turns it from the aim by up to 0.5 rad up and
/// up to 0.25 rad either side; then every physics tick it moves along its facing at 10 m/s, each world axis scaled by
/// its velocity vector, which starts (1, 1, 1) and only loses 5 a second off y (2 in water). So it doesn't fall the
/// usual way: it keeps its speed across the ground, and what it had going up shrinks to nothing in a fifth of a second
/// and turns over. Its mesh grows by 0.01 a tick. It hits the world and players, not other NPCs: a player (anything
/// that can be hurt) gets an Acid.tscn stuck on it where it landed (<see cref="CrueltySquadAcid"/>); the world just
/// takes it.
/// </summary>
public sealed partial class CrueltySquadAcidBall : Component
{
	const float Inch = SboxSpace.InchesPerMetre;
	const float Radius = 0.126976f;
	const float Tick = 1f / 30;

	public GameObject Thrower { get; set; }
	public Texture SplashTexture { get; set; }

	Vector3 _direction;
	Vector3 _velocity = Vector3.One;
	float _scale = 1;
	float _time;
	TimeSince _age;
	ModelRenderer _renderer;

	public static CrueltySquadAcidBall Throw( Scene scene, Vector3 from, Rotation aim, GameObject thrower, Model model, Texture splash )
	{
		var go = scene.CreateObject( true );
		go.Name = "acid ball";
		go.NetworkMode = NetworkMode.Never;
		go.WorldPosition = from;

		// rotation.x += rand(0, 0.5); rotation.y += rand(-0.25, 0.25) (rotation.z turns it about its own facing only).
		var angles = aim.Angles();
		angles.pitch -= Random.Shared.Float( 0, 0.5f ) * 180f / MathF.PI;
		angles.yaw += Random.Shared.Float( -0.25f, 0.25f ) * 180f / MathF.PI;
		var facing = Rotation.From( angles );
		go.WorldRotation = facing;

		var ball = go.AddComponent<CrueltySquadAcidBall>();
		ball.Thrower = thrower;
		ball.SplashTexture = splash;
		ball._direction = facing.Forward;
		ball._age = 0;
		if ( model is not null )
		{
			ball._renderer = go.AddComponent<ModelRenderer>();
			ball._renderer.Model = model;
			ball._renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		}
		return ball;
	}

	protected override void OnFixedUpdate()
	{
		var dt = Time.Delta;
		if ( _age > 15 )
		{
			GameObject.Destroy();
			return;
		}

		// move_and_collide(transform.basis.z * -10 * delta * velocity): each axis by its own factor; only up/down changes.
		var step = new Vector3( _direction.x * _velocity.x, _direction.y * _velocity.y, _direction.z * _velocity.z ) * 10 * Inch * dt;
		var from = WorldPosition;
		var trace = Scene.Trace.Sphere( Radius * Inch, from, from + step )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "water", "debris", "npc" );
		if ( Thrower.IsValid() )
			trace = trace.IgnoreGameObjectHierarchy( Thrower.Root );
		var tr = trace.Run();

		if ( tr.Hit && tr.GameObject.IsValid() )
		{
			// collider.has_method('damage'): Acid.tscn on it, where it hit.
			if ( tr.GameObject.Components.GetInAncestorsOrSelf<Component.IDamageable>() is Component damageable )
				CrueltySquadAcid.Stick( damageable.GameObject, tr.HitPosition, Thrower, SplashTexture );
			GameObject.Destroy();
			return;
		}

		WorldPosition = from + step;

		// velocity.y -= gravity * delta (5; 2 in water), and the mesh grows 0.01 a tick.
		var water = Scene.Trace.Ray( WorldPosition, WorldPosition + Vector3.Up ).WithTag( "water" ).HitTriggers().Run().Hit;
		_velocity = _velocity.WithZ( _velocity.z - (water ? 2 : 5) * dt );
		_time += dt;
		_scale += 0.01f * dt / Tick;
		if ( _renderer.IsValid() )
			_renderer.LocalScale = _scale;
	}
}

/// <summary>
/// Acid.tscn, stuck to whatever an acid ball hit: its 0.27 m Area does damage(1) to what can be hurt inside it every
/// physics tick (in effect the thing it's on), for as long as its one-shot Particles run, 4.25 s at speed scale 2: about
/// 2.1 s. The particles are Explosion1.png drawn additively, 736 of them over that time, falling from a 0.11 m ball
/// with no speed of their own (gravity, sped up twice over), and growing from 0.15 of 0.88 m to all of it as they go.
/// </summary>
public sealed partial class CrueltySquadAcid : Component
{
	const float Inch = SboxSpace.InchesPerMetre;
	const float Tick = 1f / 30;
	const float Duration = 4.25f / 2;
	const int Amount = 736;

	public GameObject Attacker { get; set; }

	float _tick;
	float _emit;
	TimeSince _age;
	ParticleEffect _particles;
	readonly List<(Particle Particle, float Born, float Life, float Size)> _out = [];

	public static void Stick( GameObject target, Vector3 at, GameObject attacker, Texture texture )
	{
		var go = new GameObject( true, "acid" );
		go.NetworkMode = NetworkMode.Never;
		go.SetParent( target, false );
		go.WorldPosition = at;

		var acid = go.AddComponent<CrueltySquadAcid>();
		acid.Attacker = attacker;
		acid._age = 0;

		// The particles are in world space (local_coords off): their own object, left where the acid was.
		var drip = new GameObject( true, "acid drip" ) { NetworkMode = NetworkMode.Never, WorldPosition = at };
		acid._particles = CrueltySquadBurn.CreateFlames( drip, texture, Amount, force: true );
		if ( acid._particles.IsValid() )
		{
			// ParticlesMaterial's default gravity, at speed scale 2.
			acid._particles.ForceDirection = Vector3.Down * 9.8f * 4 * Inch;
			drip.AddComponent<CrueltySquadExpire>().Lifetime = Duration * 2 + 0.5f;
		}
	}

	protected override void OnFixedUpdate()
	{
		var dt = Time.Delta;
		if ( _age > Duration )
		{
			GameObject.Destroy();
			return;
		}

		// damage(1) to what's in the Area, every physics tick.
		_tick += dt;
		while ( _tick >= Tick )
		{
			_tick -= Tick;
			var info = new DamageInfo { Damage = 1, Position = WorldPosition, Origin = WorldPosition, Attacker = Attacker };
			info.Tags?.Add( "acid" );
			GameObject.Parent?.Components.GetInAncestorsOrSelf<Component.IDamageable>()?.OnDamage( info );
		}

		Emit( dt );
	}

	void Emit( float dt )
	{
		if ( !_particles.IsValid() )
			return;
		_emit += Amount / Duration * dt;
		var where = WorldPosition;
		while ( _emit >= 1 )
		{
			_emit -= 1;
			// lifetime_randomness 0.49: up to half of it gone.
			var life = Duration * (1 - Random.Shared.Float( 0, 0.49f ));
			_particles.Lifetime = life;
			var p = _particles.Emit( where + Vector3.Random * 0.11f * Inch, 0 );
			if ( p is null )
				continue;
			p.Velocity = Vector3.Zero;
			p.Color = Color.White;
			p.Alpha = 1;
			p.Size = Vector3.One * 0.88f * 0.152336f * Inch;
			_out.Add( (p, Time.Now, life, 0.88f * (1 + Random.Shared.Float( -0.2f, 0.2f ))) );
		}
	}

	protected override void OnUpdate()
	{
		// scale_curve: 0.152 to 1 over each particle's life (lifetime_randomness 0.49 shortens some).
		var now = Time.Now;
		for ( var i = _out.Count - 1; i >= 0; i-- )
		{
			var (p, born, life, size) = _out[i];
			var t = (now - born) / life;
			if ( t >= 1 )
			{
				_out.RemoveAt( i );
				continue;
			}
			p.Size = Vector3.One * size * MathX.Lerp( 0.152336f, 1, t ) * Inch;
		}
	}
}
