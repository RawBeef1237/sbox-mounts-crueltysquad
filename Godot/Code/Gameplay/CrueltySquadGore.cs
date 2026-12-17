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
	/// Blood_Particle.tscn and Blood_Particle3.tscn: a quick puff of blood.png flecks and a fine red spray thrown off in
	/// a random direction, falling under gravity for up to 0.6 s.
	/// </summary>
	public static void Spray( Scene scene, Vector3 at, Vector3 away )
	{
		if ( scene is null )
			return;

		var go = scene.CreateObject( true );
		go.Name = "blood";
		go.NetworkMode = NetworkMode.Never;
		go.WorldPosition = at;

		var effect = go.AddComponent<ParticleEffect>();
		effect.MaxParticles = 200;
		effect.Lifetime = 0.6f;
		effect.Force = true;
		effect.ForceDirection = Vector3.Down * 9.2f * Inch;
		effect.Collision = false;
		effect.ApplyColor = false;

		var renderer = go.AddComponent<ParticleSpriteRenderer>();
		_white ??= Texture.White;
		// The Texture setter goes back to the image by its file path, which a texture made in the mount (or White) has
		// none of: it draws nothing. A sprite made straight from the texture does.
		renderer.Sprite = Sprite.FromTexture( _white );
		renderer.TextureFilter = Sandbox.Rendering.FilterMode.Point;
		renderer.Lighting = true;

		var random = Random.Shared;
		var spray = (away.IsNearlyZero() ? Vector3.Random : away.Normal + Vector3.Random * 0.6f).Normal;
		for ( var i = 0; i < 60; i++ )
		{
			var p = effect.Emit( at, 0 );
			if ( p is null )
				break;
			var dir = (spray + Vector3.Random * 0.35f).Normal;
			p.Velocity = dir * random.Float( 2, 9 ) * Inch;
			p.Size = Vector3.One * random.Float( 0.3f, 0.8f );
			p.Color = new Color( random.Float( 0.5f, 0.85f ), 0, 0 );
			p.Alpha = 1;
		}

		// The blood.png flecks: a burst in every direction, gone in a moment.
		for ( var i = 0; i < 14; i++ )
		{
			var p = effect.Emit( at, 0 );
			if ( p is null )
				break;
			p.Velocity = Vector3.Random.Normal * random.Float( 1, 4 ) * Inch;
			p.Size = Vector3.One * random.Float( 1, 2.2f );
			p.Color = new Color( 0.55f, 0, 0 );
			p.Alpha = 1;
		}

		go.AddComponent<CrueltySquadDebris>().Lifetime = 1;
	}

	/// <summary>
	/// What a bored head throws out each tick (Enemy_Torso.gd spawns one of these two, turned at random):
	/// Blood_Particle3.tscn, a thin jet of red pixels (1105 of them over 0.29 s, at about 13.7 m/s once its 0.123 scale
	/// and 2.05 speed are counted, with gravity felt 2.05² times as hard); or Blood_Particle.tscn, a burst of blood.png
	/// flecks from a 0.17 m ball at about 6 m/s, gone in 0.12 s.
	/// </summary>
	public static void Spurt( Scene scene, Vector3 at )
	{
		if ( scene is null )
			return;

		var random = Random.Shared;
		var jet = random.Next( 2 ) == 0;
		var go = scene.CreateObject( true );
		go.Name = "blood spurt";
		go.NetworkMode = NetworkMode.Never;
		go.WorldPosition = at;

		var gravity = Vector3.Down * (jet ? 9.237f * 2.05f * 2.05f : 10) * Inch;
		var effect = go.AddComponent<ParticleEffect>();
		effect.MaxParticles = 300;
		effect.Lifetime = jet ? 0.6f / 2.05f : 0.12f;
		effect.Force = true;
		effect.ForceDirection = gravity;
		effect.Collision = false;
		effect.ApplyColor = false;

		var renderer = go.AddComponent<ParticleSpriteRenderer>();
		_white ??= Texture.White;
		// The Texture setter goes back to the image by its file path, which a texture made in the mount (or White) has
		// none of: it draws nothing. A sprite made straight from the texture does.
		renderer.Sprite = Sprite.FromTexture( _white );
		renderer.TextureFilter = Sandbox.Rendering.FilterMode.Point;
		renderer.Lighting = false;

		if ( jet )
		{
			// Direction (0, 3.672, 2.902) with 1.5° of spread, turned every which way by the random rotation. The stream is
			// already flowing: each pixel starts somewhere along it, as if it had left a moment ago.
			var dir = Vector3.Random.Normal;
			var life = 0.6f / 2.05f;
			for ( var i = 0; i < 220; i++ )
			{
				var age = random.Float( 0, life * 0.8f );
				var v0 = (dir + Vector3.Random * 0.026f).Normal * 54.3f * 0.123f * 2.05f * random.Float( 0.94f, 1 ) * Inch;
				var p = effect.Emit( at + v0 * age + gravity * (0.5f * age * age), 0 );
				if ( p is null )
					break;
				p.Velocity = v0 + gravity * age;
				p.Size = Vector3.One * random.Float( 0.45f, 0.8f );
				p.Color = new Color( 1, 0, 0 );
				p.Alpha = 1;
			}
		}
		else
		{
			for ( var i = 0; i < 100; i++ )
			{
				var p = effect.Emit( at + Vector3.Random * 0.17f * Inch, 0 );
				if ( p is null )
					break;
				p.Velocity = Vector3.Random.Normal * 49.68f * 0.123f * Inch;
				p.Size = Vector3.One * 0.21f * 0.123f * random.Float( 0.68f, 1.32f ) * Inch;
				p.Color = new Color( random.Float( 0.45f, 0.65f ), 0, 0 );
				p.Alpha = 1;
			}
		}

		go.AddComponent<CrueltySquadDebris>().Lifetime = 0.5f;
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
