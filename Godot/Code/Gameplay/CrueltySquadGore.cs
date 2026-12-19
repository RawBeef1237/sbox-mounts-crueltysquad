using System;

namespace CrueltySquad;

/// <summary>Blood: the spray a hit on flesh throws (weapon.gd's damage_particle) and the splats gibs leave.</summary>
public static class CrueltySquadGore
{
	const float Inch = 39.3701f;
	const int MaxDecals = 300;
	static readonly Queue<GameObject> Decals = new();
	static Texture _white;

	/// <summary>
	/// weapon.gd's damage_particle() on flesh: Blood_Particle.tscn and Blood_Particle3.tscn at the hit, both turned at
	/// random (<see cref="Burst"/> and <see cref="Jet"/>). <paramref name="away"/> isn't the game's: its blood goes
	/// wherever the random turn sends it.
	/// </summary>
	public static void Spray( Scene scene, Vector3 at, Vector3 away )
	{
		Burst( scene, at );
		Jet( scene, at );
	}

	/// <summary>What a bored head throws out each tick: one of the two, at random (Enemy_Torso.gd).</summary>
	public static void Spurt( Scene scene, Vector3 at )
	{
		if ( Random.Shared.Next( 2 ) == 0 )
			Jet( scene, at );
		else
			Burst( scene, at );
	}

	static Texture _fleck;

	/// <summary>
	/// Blood_Particle.tscn: 100 flecks of blood.png (unshaded, psx.shader) from a ball 0.17 m across, thrown every way at
	/// about 6.1 m/s, gone in 0.12 s (less up to 30%); gravity 10. The node's 0.123 scale shrinks where they start and how
	/// fast they go, but not the flecks: ParticlesMaterial sets each one's size to its own scale, 0.21 m (less up to 32%).
	/// They're quads turned every which way rather than facing the camera, so most are seen edge-on: shards.
	/// </summary>
	public static void Burst( Scene scene, Vector3 at )
	{
		if ( scene is null )
			return;
		var random = Random.Shared;

		var go = scene.CreateObject( true );
		go.Name = "blood burst";
		go.NetworkMode = NetworkMode.Never;
		go.WorldPosition = at;

		var effect = go.AddComponent<ParticleEffect>();
		effect.MaxParticles = 100;
		effect.Force = true;
		effect.ForceDirection = Vector3.Down * 10 * Inch;
		effect.Collision = false;
		effect.ApplyColor = false;
		effect.ApplyRotation = true;

		var renderer = go.AddComponent<ParticleSpriteRenderer>();
		_fleck ??= Texture.Load( $"mount://crueltysquad/{CrueltySquadMount.BloodFleckTexturePath}" );
		_white ??= Texture.White;
		renderer.Sprite = Sprite.FromTexture( _fleck is { IsValid: true } ? _fleck : _white );
		renderer.TextureFilter = Sandbox.Rendering.FilterMode.Point;
		renderer.Lighting = false;

		for ( var i = 0; i < 100; i++ )
		{
			effect.Lifetime = 0.12f * (1 - random.Float( 0, 0.3f ));
			var p = effect.Emit( at + Vector3.Random * 1.37f * 0.123f * Inch, 0 );
			if ( p is null )
				break;
			p.Velocity = Vector3.Random.Normal * 49.68f * 0.123f * Inch;
			// A turned quad, seen from wherever: as wide, and foreshortened the other way by its tilt.
			var size = 0.21f * (1 - random.Float( 0, 0.32f )) * Inch;
			p.Size = new Vector3( size, size * MathF.Abs( MathF.Cos( random.Float( 0, MathF.PI / 2 ) ) ), 1 );
			p.Angles = new Angles( 0, 0, random.Float( -180, 180 ) );
			p.Color = Color.White;
			p.Alpha = 1;
		}

		go.AddComponent<CrueltySquadDebris>().Lifetime = 0.5f;
	}

	/// <summary>
	/// Blood_Particle3.tscn: a thin jet of red pixels (0.077 m quads at scale 0.34: 2.6 cm, lit) squirted one random way, 1.5° of
	/// spread, at 13.7 m/s (54.3, less up to 6%, at its 0.123 scale and 2.05 speed), falling at 38.8 m/s² (9.237, felt
	/// 2.05² as hard). One shot of 1105 of them, let out over its 0.29 s, each living up to that long
	/// (lifetime_randomness 1).
	/// </summary>
	public static void Jet( Scene scene, Vector3 at )
	{
		if ( scene is null )
			return;

		var go = scene.CreateObject( true );
		go.Name = "blood jet";
		go.NetworkMode = NetworkMode.Never;
		go.WorldPosition = at;

		var effect = go.AddComponent<ParticleEffect>();
		effect.MaxParticles = 1105;
		effect.Force = true;
		effect.ForceDirection = Vector3.Down * 9.237f * 2.05f * 2.05f * Inch;
		effect.Collision = false;
		effect.ApplyColor = false;

		var renderer = go.AddComponent<ParticleSpriteRenderer>();
		_white ??= Texture.White;
		renderer.Sprite = Sprite.FromTexture( _white );
		renderer.TextureFilter = Sandbox.Rendering.FilterMode.Point;
		renderer.Lighting = true;

		var jet = go.AddComponent<CrueltySquadBloodJet>();
		jet.Effect = effect;
		jet.Direction = Vector3.Random.Normal;
		go.AddComponent<CrueltySquadDebris>().Lifetime = 0.7f;
	}

	/// <summary>
	/// Blood thrown from a wound onto what's behind and below it: a splatter on the first surface within 2.5 m along the
	/// shot, and now and then one on the floor beneath.
	/// </summary>
	public static void Splatter( Scene scene, Vector3 at, Vector3 direction, GameObject victim )
	{
		if ( scene is null )
			return;

		void Try( Vector3 dir, float metres )
		{
			var tr = scene.Trace.Ray( at, at + dir * metres * Inch ).IgnoreGameObjectHierarchy( victim?.Root )
				.WithoutTags( "npc", "player", "debris", "trigger", "water" ).Run();
			if ( tr.Hit )
				Splat( scene, tr.HitPosition, tr.Normal, tr.GameObject, small: true );
		}

		if ( !direction.IsNearlyZero() )
			Try( (direction.Normal + Vector3.Random * 0.15f).Normal, 2.5f );
		if ( Random.Shared.Float() < 0.5f )
			Try( (Vector3.Down + Vector3.Random * 0.3f).Normal, 2.5f );
	}

	/// <summary>FleshDecal1.tscn: a blood3.png splat on the surface at <paramref name="at"/> (or a smaller blood.png splatter).</summary>
	public static void Splat( Scene scene, Vector3 at, Vector3 normal, GameObject surface = null, bool small = false )
	{
		var definition = GameResource.Load<DecalDefinition>( $"mount://crueltysquad/{(small ? CrueltySquadMount.BloodSplatterDecal : CrueltySquadMount.BloodDecal)}" );
		if ( definition is null || scene is null )
			return;

		var go = scene.CreateObject( true );
		go.Name = "blood splat";
		go.NetworkMode = NetworkMode.Never;
		go.WorldPosition = at + normal * 0.5f;
		go.WorldRotation = Rotation.LookAt( -normal ) * Rotation.FromRoll( Random.Shared.Float( 0, 360 ) );
		var decal = go.AddComponent<Decal>();
		decal.Decals = [definition];
		decal.Depth = 8;
		if ( surface.IsValid() && !surface.Tags.Has( "debris" ) )
			go.SetParent( surface, true );

		Decals.Enqueue( go );
		while ( Decals.Count > MaxDecals )
		{
			var oldest = Decals.Dequeue();
			if ( oldest.IsValid() )
				oldest.Destroy();
		}
	}
}

/// <summary>
/// A flying gib or organ (Kinematic_Physics_Object.gd with flesh on): it drips blood (Blood_Particle2) while it
/// flies, slaps on what it hits and, landing hard (over 5 m/s), leaves a blood splat there.
/// </summary>
public sealed partial class CrueltySquadGib : Component, Component.ICollisionListener
{
	const float Inch = 39.3701f;
	const int MaxGibs = 150;
	static readonly Queue<GameObject> Gibs = new();

	[Property] public SoundEvent SlapSound { get; set; }

	ParticleEffect _drip;
	TimeSince _born;
	TimeUntil _nextDrip;

	public static void Spawn( Model model, Vector3 at, Vector3 velocity, SoundEvent slap, Scene scene )
	{
		if ( model is null || model.IsError || scene is null )
			return;

		var go = scene.CreateObject( true );
		go.Name = "gib";
		go.NetworkMode = NetworkMode.Never;
		go.Tags.Add( "debris" );
		go.WorldPosition = at + Vector3.Random * 6;
		go.WorldRotation = Rotation.Random;
		go.AddComponent<ModelRenderer>().Model = model;
		go.AddComponent<ModelCollider>().Model = model;
		var body = go.AddComponent<Rigidbody>();
		body.Velocity = velocity;
		body.AngularVelocity = Vector3.Random * 12;
		go.AddComponent<CrueltySquadGib>().SlapSound = slap;

		Gibs.Enqueue( go );
		while ( Gibs.Count > MaxGibs )
		{
			var oldest = Gibs.Dequeue();
			if ( oldest.IsValid() )
				oldest.Destroy();
		}
	}

	protected override void OnStart()
	{
		_born = 0;
		_drip = AddComponent<ParticleEffect>();
		_drip.MaxParticles = 120;
		_drip.Lifetime = 1.04f;
		_drip.Force = true;
		_drip.ForceDirection = Vector3.Down * 8.4f * Inch;
		_drip.ApplyColor = false;
		var renderer = AddComponent<ParticleSpriteRenderer>();
		// The Texture setter goes back to the image by its file path, which a texture made in the mount (or White) has
		// none of: it draws nothing. A sprite made straight from the texture does.
		renderer.Sprite = Sprite.FromTexture( Texture.White );
		renderer.TextureFilter = Sandbox.Rendering.FilterMode.Point;
	}

	protected override void OnUpdate()
	{
		// Drip for the first few seconds.
		if ( !_drip.IsValid() || _born > 4 || !_nextDrip )
			return;
		_nextDrip = 0.03f;
		var p = _drip.Emit( WorldPosition + Vector3.Random * 3, 0 );
		if ( p is null )
			return;
		p.Size = Vector3.One * Random.Shared.Float( 0.2f, 0.6f );
		p.Color = new Color( 0.6f, 0, 0 );
		p.Alpha = 1;
	}

	public void OnCollisionStart( Collision collision )
	{
		var speed = collision.Contact.Speed.Length / Inch;
		if ( speed > 2 && SlapSound is not null )
			Sound.Play( SlapSound, collision.Contact.Point );
		if ( speed > 5 )
			CrueltySquadGore.Splat( Scene, collision.Contact.Point, collision.Contact.Normal * -1, collision.Other.GameObject );
	}

	public void OnCollisionUpdate( Collision collision ) { }
	public void OnCollisionStop( CollisionStop collision ) { }
}

/// <summary>Lets Blood_Particle3's 1105 pixels out evenly over its 0.29 s, as a one-shot Particles does.</summary>
public sealed partial class CrueltySquadBloodJet : Component
{
	const float Inch = 39.3701f;
	const float Life = 0.6f / 2.05f;
	const int Amount = 1105;

	public ParticleEffect Effect { get; set; }
	public Vector3 Direction { get; set; }

	float _time;
	int _out;

	protected override void OnUpdate()
	{
		if ( !Effect.IsValid() || _out >= Amount )
			return;
		_time += Time.Delta;
		var due = Math.Min( Amount, (int)(Amount * _time / Life) );
		var random = Random.Shared;
		for ( ; _out < due; _out++ )
		{
			Effect.Lifetime = Life * (1 - random.Float( 0, 1 ));
			var p = Effect.Emit( WorldPosition + Vector3.Random * 0.12f * 0.123f * Inch, 0 );
			if ( p is null )
				break;
			p.Velocity = (Direction + Vector3.Random * 0.026f).Normal * 54.3f * 0.123f * 2.05f * (1 - random.Float( 0, 0.06f )) * Inch;
			// billboard_keep_scale: the particle's own scale, which ParticlesMaterial sets without the node's 0.123.
			p.Size = Vector3.One * 0.077f * 0.34f * Inch;
			p.Color = new Color( 1, 0, 0 );
			p.Alpha = 1;
		}
	}
}
