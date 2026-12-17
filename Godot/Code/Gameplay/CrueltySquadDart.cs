using System;

namespace CrueltySquad;

/// <summary>
/// The SNOOZEFEST's dart (tranquilizer_dart.tscn on Grenade.gd with tranq): it leaves at 90 m/s, always falls at
/// 22 m/s², points along its flight, and hums missile_flying_loop.wav. Whatever it touches ends it; a body it touches
/// gets tranquilize(true), and 2 s later it's out cold whether or not it had seen you.
/// </summary>
public sealed partial class CrueltySquadDart : Component
{
	const float Inch = 39.3701f;
	const float Speed = 90;
	const float Gravity = 22;

	/// <summary>Its convex shape, about a centimetre round.</summary>
	const float Radius = 0.01f;

	public GameObject Attacker { get; set; }
	public SoundEvent FlyingSound { get; set; }

	Vector3 _velocity;
	SoundHandle _loop;
	TimeSince _born;

	public static void Fire( Scene scene, Vector3 from, Vector3 direction, Model model, SoundEvent flying, GameObject attacker )
	{
		var go = scene.CreateObject( true );
		go.Name = "tranquilizer dart";
		go.NetworkMode = NetworkMode.Never;
		go.WorldPosition = from;
		go.WorldRotation = Rotation.LookAt( -direction );
		// flechette.obj three times over (the decal flechette is the same mesh, the same way round, at 1).
		go.WorldScale = 3;
		if ( model is not null )
			go.AddComponent<ModelRenderer>().Model = model;

		var dart = go.AddComponent<CrueltySquadDart>();
		dart.Attacker = attacker;
		dart.FlyingSound = flying;
		dart._velocity = direction.Normal * Speed * Inch;
		dart._born = 0;
	}

	protected override void OnStart()
	{
		if ( FlyingSound is not null )
			_loop = Sound.Play( FlyingSound, WorldPosition );
	}

	protected override void OnDestroy()
	{
		if ( _loop.IsValid() )
			_loop.Stop();
	}

	protected override void OnUpdate()
	{
		if ( _loop.IsValid() )
			_loop.Position = WorldPosition;
	}

	protected override void OnFixedUpdate()
	{
		var dt = Time.Delta;
		var position = WorldPosition;
		_velocity.z -= Gravity * Inch * dt;
		var to = position + _velocity * dt;

		var tr = Scene.Trace.Sphere( Radius * Inch, position, to )
			.UseHitboxes()
			.IgnoreGameObjectHierarchy( GameObject )
			.IgnoreGameObjectHierarchy( Attacker?.Root )
			.WithoutTags( "trigger", "water", "debris" )
			.Run();

		if ( tr.Hit )
		{
			if ( tr.GameObject?.Components.GetInAncestorsOrSelf<CrueltySquadNpc>() is { } npc )
				npc.Tranquilize();
			GameObject.Destroy();
			return;
		}

		WorldPosition = to;
		// $Position3D.look_at(origin - velocity): the tail leads the way back.
		if ( _velocity.Length > 1 )
			WorldRotation = Rotation.LookAt( -_velocity );

		if ( _born > 20 )
			GameObject.Destroy();
	}

	/// <summary>
	/// DART_mesh's Particles, puffed as it fires: 20 shine.png flecks out of the muzzle along the barrel at up to
	/// 4.72 m/s, slowing at 0.93 m/s², each up to 0.17 m across, gone in 0.4 s.
	/// </summary>
	public static void Puff( Scene scene, Vector3 at, Vector3 direction, Texture texture )
	{
		var go = scene.CreateObject( true );
		go.Name = "dart puff";
		go.NetworkMode = NetworkMode.Never;
		go.WorldPosition = at;

		var effect = go.AddComponent<ParticleEffect>();
		effect.MaxParticles = 20;
		effect.Lifetime = 0.4f;
		effect.Damping = 0.93f;
		effect.Collision = false;
		effect.ApplyColor = false;

		var renderer = go.AddComponent<ParticleSpriteRenderer>();
		// The Texture setter goes back to the image by its file path, which a texture made in the mount (or White) has
		// none of: it draws nothing. A sprite made straight from the texture does.
		renderer.Sprite = Sprite.FromTexture( texture ?? Texture.White );
		renderer.TextureFilter = Sandbox.Rendering.FilterMode.Point;
		renderer.Lighting = true;

		var random = Random.Shared;
		var dir = direction.Normal;
		for ( var i = 0; i < 20; i++ )
		{
			var p = effect.Emit( at, 0 );
			if ( p is null )
				break;
			p.Velocity = (dir + Vector3.Random * 0.03f).Normal * random.Float( 0, 4.72f ) * Inch;
			p.Size = Vector3.One * random.Float( 0, 0.17f ) * Inch;
			p.Alpha = 1;
		}

		go.AddComponent<CrueltySquadDebris>().Lifetime = 0.6f;
	}
}
