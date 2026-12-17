using System;

namespace CrueltySquad;

/// <summary>
/// One tendril of tumour a DNA scrambler hit grows out of its victim (Cancerball.tscn on Cancerball.gd): a chain of
/// fleshy balls, each 0.4 m on from the last and veering up to half a radian on every axis, one a tick, eleven at most,
/// stopping short where the next would sink into a wall. The balls are solid (a 0.38 m sphere), and each grows to
/// between 1.4 and 2.6 times its 0.34 m mesh by its place in the chain. Hurting any ball unravels the whole tendril
/// from its tip, a ball a tick, every third one bursting into a gib with a cry.
/// </summary>
public sealed partial class CrueltySquadCancer : Component
{
	const float Inch = 39.3701f;
	const float Tick = 1 / 60f;
	const int MaxBalls = 11;
	const float Step = 0.4f;
	const float BodyRadius = 0.38f;
	const float WallRadius = 0.26f;

	[Property] public Model BallModel { get; set; }
	[Property] public SoundEvent BallSound { get; set; }

	/// <summary>Cancerball.gd's gib list: chest, leg, arm and head.</summary>
	[Property] public List<Model> Gibs { get; set; } = [];
	[Property] public SoundEvent SlapSound { get; set; }

	readonly List<GameObject> _balls = [];
	string _stoppedBy;
	static int _logged;
	Vector3 _dir;
	bool _growing = true, _unravelling;
	float _accumulator;

	/// <summary>Enemy_Torso.gd's cancer(): six tendrils out of <paramref name="at"/> in every direction.</summary>
	public static void Burst( Scene scene, Vector3 at, Model ball, SoundEvent sound, List<Model> gibs, SoundEvent slap )
	{
		for ( var i = 0; i < 6; i++ )
			Spawn( scene, at, ball, sound, gibs, slap );
	}

	/// <summary>Grow a tendril out of <paramref name="at"/> in a random direction.</summary>
	public static void Spawn( Scene scene, Vector3 at, Model ball, SoundEvent sound, List<Model> gibs, SoundEvent slap )
	{
		if ( scene is null || ball is null )
			return;

		var go = scene.CreateObject( true );
		go.Name = "cancer";
		go.NetworkMode = NetworkMode.Never;
		go.WorldPosition = at;

		var cancer = go.AddComponent<CrueltySquadCancer>();
		cancer.BallModel = ball;
		cancer.BallSound = sound;
		cancer.Gibs = gibs ?? [];
		cancer.SlapSound = slap;

		// Enemy_Torso.gd's cancer(): Vector3.UP * 0.4 turned by a random angle about each of three axes.
		var r = Random.Shared;
		cancer._dir = (Rotation.FromAxis( Vector3.Up, r.Float( -180, 180 ) ) * Rotation.FromAxis( Vector3.Left, r.Float( -180, 180 ) )
			* Rotation.FromAxis( Vector3.Forward, r.Float( -180, 180 ) ) * Vector3.Up) * Step;
	}

	protected override void OnStart()
	{
		Grow();
	}

	protected override void OnFixedUpdate()
	{
		_accumulator += Time.Delta;
		var ticks = 0;
		while ( _accumulator >= Tick && ticks < 4 )
		{
			_accumulator -= Tick;
			ticks++;

			if ( _unravelling )
				Unravel();
			else if ( _growing )
				Grow();
		}
	}

	void Grow()
	{
		if ( !_growing )
			return;

		var count = _balls.Count + 1;
		var position = WorldPosition;
		if ( _balls.Count > 0 )
		{
			// Each ball veers the direction a little before passing it on.
			var r = Random.Shared;
			_dir = Rotation.FromAxis( Vector3.Up, r.Float( -0.5f, 0.5f ).RadianToDegree() ) * _dir;
			_dir = Rotation.FromAxis( Vector3.Forward, r.Float( -0.5f, 0.5f ).RadianToDegree() ) * _dir;
			_dir = Rotation.FromAxis( Vector3.Left, r.Float( -0.5f, 0.5f ).RadianToDegree() ) * _dir;
			var last = _balls[^1].WorldPosition;
			position = last + _dir * Inch;

			// _on_Cancerball_body_entered(): a ball that touches the level is gone at once, and the tendril stops there.
			if ( InWall( last, position, out var wall ) )
			{
				_stoppedBy = wall;
				Stop();
				return;
			}
		}

		// v = cos(count) * 0.6 + 2 on each ball after the first, by its parent's place in the chain.
		var scale = count == 1 ? 1 : MathF.Cos( count - 1 ) * 0.6f + 2;
		_balls.Add( MakeBall( position, scale ) );

		if ( BallSound is not null )
		{
			var handle = Sound.Play( BallSound, position );
			if ( handle.IsValid() )
				handle.Pitch = Random.Shared.Float( 1 / 2.18f, 2.18f );
		}

		if ( count >= MaxBalls )
			Stop();
	}

	void Stop()
	{
		_growing = false;
		if ( _logged++ < 12 )
			Log.Info( $"Cruelty Squad: tumour tendril grew {_balls.Count} balls{(_stoppedBy is null ? "" : $", stopped by {_stoppedBy}")}" );
	}

	static readonly string[] Passable = ["npc", "player", "debris", "cancer", "trigger", "water", "ragdoll", "weapon"];

	/// <summary>
	/// The ball's Area (0.26 m) touching anything solid in the level on its way from the last ball: brushes and props,
	/// not people, other tumours, triggers, guns or loose bits.
	/// </summary>
	bool InWall( Vector3 from, Vector3 to, out string wall )
	{
		wall = null;
		var hits = Scene.Trace.Sphere( WallRadius * Inch, from, to )
			.IgnoreGameObjectHierarchy( GameObject.Root )
			.WithoutTags( Passable )
			.RunAll();

		foreach ( var tr in hits )
		{
			var go = tr.GameObject;
			if ( !tr.Hit || !go.IsValid() || tr.StartedSolid )
				continue;
			if ( go.Components.GetInAncestorsOrSelf<CrueltySquadNpc>() is not null
				|| go.Components.GetInAncestorsOrSelf<Sandbox.Npcs.BaseNpc>() is not null
				|| go.Components.GetInAncestorsOrSelf<PlayerController>() is not null
				|| go.Components.GetInAncestorsOrSelf<BaseInventoryItem>() is not null
				|| go.Components.GetInAncestorsOrSelf<CrueltySquadCancerBall>() is not null )
				continue;

			wall = go.Name;
			return true;
		}
		return false;
	}

	GameObject MakeBall( Vector3 position, float scale )
	{
		var ball = new GameObject( GameObject, true, "cancerball" );
		ball.NetworkMode = NetworkMode.Never;
		ball.WorldPosition = position;
		ball.WorldRotation = Rotation.Random;
		ball.Tags.Add( "cancer" );

		// The body stays a 0.38 m sphere; only the mesh swells.
		var collider = ball.AddComponent<SphereCollider>();
		collider.Radius = BodyRadius * Inch;
		collider.Static = true;

		var mesh = new GameObject( ball, true, "mesh" );
		mesh.LocalScale = scale;
		mesh.AddComponent<ModelRenderer>().Model = BallModel;

		ball.AddComponent<CrueltySquadCancerBall>().Tendril = this;
		return ball;
	}

	/// <summary>damage() on any ball: the tendril comes apart from its tip.</summary>
	public void Hurt()
	{
		_unravelling = true;
		_growing = false;
	}

	void Unravel()
	{
		if ( _balls.Count == 0 )
		{
			GameObject.Destroy();
			return;
		}

		var count = _balls.Count;
		var tip = _balls[^1];
		_balls.RemoveAt( count - 1 );

		if ( tip.IsValid() )
		{
			var at = tip.WorldPosition;
			if ( count % 3 == 0 && Gibs.Count > 0 )
			{
				var r = Random.Shared;
				var gib = Gibs[r.Int( 0, Gibs.Count - 1 )];
				var velocity = new Vector3( r.Float( -10, 10 ), r.Float( -10, 10 ), r.Float( -10, 10 ) ) * Inch;
				CrueltySquadGib.Spawn( gib, at, velocity, SlapSound, Scene );

				if ( BallSound is not null )
				{
					var handle = Sound.Play( BallSound, at );
					if ( handle.IsValid() )
						handle.Pitch = r.Float( 1 / 2.18f, 2.18f );
				}
			}

			CrueltySquadGore.Spray( Scene, at, Vector3.Random );
			tip.Destroy();
		}

		if ( _balls.Count == 0 )
			GameObject.Destroy();
	}
}

/// <summary>One ball of a tumour tendril: shooting it (25 health in the game, but any hit does it) unravels the tendril.</summary>
public sealed partial class CrueltySquadCancerBall : Component, Component.IDamageable
{
	[Property] public CrueltySquadCancer Tendril { get; set; }

	public float MaxHealth => 25;
	public float Health => 25;

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( Tendril.IsValid() )
			Tendril.Hurt();
	}
}
