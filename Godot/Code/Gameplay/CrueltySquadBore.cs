using System;
using System.Collections.Generic;
using System.Linq;

namespace CrueltySquad;

/// <summary>
/// The Cerebral Bore's bore (New_Bore.tscn on Grenade.gd: homing, stay_active). It leaves at 30 m/s and always falls at
/// 5 m/s²; it bounces off what it hits at 40% speed and goes through bodies. The first head to come within 2.24 m of
/// it (its Area) becomes its target, and every physics tick (30 a second) its velocity eases 5% of the way towards 30 m/s
/// straight at that head. Once a head is within its Bore_Area, it burrows in (<see cref="CrueltySquadNpc.Bore"/>) and
/// is gone. It whirs (boreflying.wav) while it's moving at 3 m/s or more, over missile_flying_loop.wav.
/// </summary>
public sealed partial class CrueltySquadBore : Component
{
	const float Inch = 39.3701f;
	const float Speed = 30;
	const float Gravity = 5;
	const float TurnRate = 0.05f;
	const float SeekRadius = 2.238f;

	/// <summary>Bore_Area (0.285 m) touching the head's own hitbox, about a quarter of a metre round.</summary>
	const float DrillRadius = 0.285f + 0.24f;

	/// <summary>Its collision shape, a drill bit about 0.03 m round.</summary>
	const float Radius = 0.03f;

	/// <summary>The game keeps a bore that's found nothing forever; keep this many at most.</summary>
	const int MaxBores = 40;
	static readonly List<CrueltySquadBore> _live = [];

	public GameObject Attacker { get; set; }
	public GameObject Weapon { get; set; }
	public SoundEvent FlyingSound { get; set; }
	public SoundEvent WhirSound { get; set; }
	public SoundEvent DrillSound { get; set; }

	Vector3 _velocity;
	CrueltySquadNpc _target;
	SoundHandle _loop, _whir;
	TimeSince _born;

	public static void Fire( Scene scene, Vector3 from, Vector3 direction, Model model, SoundEvent flying, SoundEvent whir, SoundEvent drill, GameObject attacker, GameObject weapon )
	{
		var go = scene.CreateObject( true );
		go.Name = "bore";
		go.NetworkMode = NetworkMode.Never;
		go.WorldPosition = from;
		go.WorldRotation = Rotation.LookAt( direction );
		if ( model is not null )
			go.AddComponent<ModelRenderer>().Model = model;

		var bore = go.AddComponent<CrueltySquadBore>();
		bore.Attacker = attacker;
		bore.Weapon = weapon;
		bore.FlyingSound = flying;
		bore.WhirSound = whir;
		bore.DrillSound = drill;
		bore._velocity = direction.Normal * Speed * Inch;
		bore._born = 0;
	}

	protected override void OnStart()
	{
		_live.RemoveAll( b => !b.IsValid() );
		_live.Add( this );
		while ( _live.Count > MaxBores )
		{
			var oldest = _live[0];
			_live.RemoveAt( 0 );
			if ( oldest.IsValid() )
				oldest.GameObject.Destroy();
		}

		if ( FlyingSound is not null )
			_loop = Sound.Play( FlyingSound, WorldPosition );
		if ( WhirSound is not null )
			_whir = Sound.Play( WhirSound, WorldPosition );
	}

	protected override void OnDestroy()
	{
		_live.Remove( this );
		if ( _loop.IsValid() )
			_loop.Stop();
		if ( _whir.IsValid() )
			_whir.Stop();
	}

	protected override void OnUpdate()
	{
		if ( _loop.IsValid() )
			_loop.Position = WorldPosition;
		if ( _whir.IsValid() )
			_whir.Position = WorldPosition;
	}

	protected override void OnFixedUpdate()
	{
		var dt = Time.Delta;
		var position = WorldPosition;

		// Area: the first head that comes near is the one it goes for (a fresh one if that head's gone).
		if ( !_target.IsValid() || !_target.CanBeBored )
		{
			_target = null;
			var nearest = SeekRadius * Inch;
			foreach ( var npc in Scene.GetAllComponents<CrueltySquadNpc>() )
			{
				if ( !npc.CanBeBored || npc.GameObject.Root == Attacker?.Root )
					continue;
				var d = npc.HeadCentre.Distance( position );
				if ( d <= nearest )
				{
					nearest = d;
					_target = npc;
				}
			}
		}

		// Bore_Area: into any head it touches.
		foreach ( var npc in Scene.GetAllComponents<CrueltySquadNpc>() )
		{
			if ( !npc.CanBeBored || npc.GameObject.Root == Attacker?.Root || npc.HeadCentre.Distance( position ) > DrillRadius * Inch )
				continue;
			npc.Bore( DrillSound, Attacker, Weapon );
			GameObject.Destroy();
			return;
		}

		// velocity = lerp(velocity, homing_speed × direction to the head, homing_turn_rate), once per game tick.
		if ( _target.IsValid() )
		{
			var want = (_target.HeadCentre - position).Normal * Speed * Inch;
			_velocity = Vector3.Lerp( _velocity, want, 1 - MathF.Pow( 1 - TurnRate, dt * 30 ) );
		}
		_velocity.z -= Gravity * Inch * dt;

		var to = position + _velocity * dt;
		var tr = Scene.Trace.Sphere( Radius * Inch, position, to )
			.IgnoreGameObjectHierarchy( GameObject )
			.IgnoreGameObjectHierarchy( Attacker?.Root )
			.WithoutTags( "trigger", "water", "debris", "npc", "player" )
			.Run();

		if ( tr.Hit && !tr.StartedSolid )
		{
			// velocity.bounce(normal) × 0.4: it stays live however often it bounces.
			WorldPosition = tr.EndPosition + tr.Normal * 0.1f;
			_velocity = Vector3.Reflect( _velocity, tr.Normal ) * 0.4f;
		}
		else
			WorldPosition = to;

		if ( _velocity.Length > 1 )
			WorldRotation = Rotation.LookAt( _velocity );

		// Boresound stops below 3 m/s and starts again above it.
		var whirring = _velocity.Length >= 3 * Inch;
		if ( !whirring && _whir.IsValid() )
		{
			_whir.Stop();
			_whir = default;
		}
		else if ( whirring && !_whir.IsValid() && WhirSound is not null )
			_whir = Sound.Play( WhirSound, WorldPosition );

		if ( _born > 120 )
			GameObject.Destroy();
	}

	/// <summary>A sphere 0.103 m in radius (SphereMesh, 0.21 m high).</summary>
	public static Model BuildModel( Material material, string name ) =>
		Model.Builder.WithName( name ).AddMesh( SphereMesh( material, 0.103f, 12, 8, true ) ).Create();

	/// <summary>A UV sphere of <paramref name="radius"/> metres, wound to face out (or both ways).</summary>
	public static Mesh SphereMesh( Material material, float radius, int radial, int rings, bool bothSides )
	{
		var r = radius * Inch;
		var vertices = new List<SimpleVertex>();
		var indices = new List<int>();
		for ( var j = 0; j <= rings; j++ )
		{
			var v = (float)j / rings;
			var theta = v * MathF.PI;
			for ( var i = 0; i <= radial; i++ )
			{
				var u = (float)i / radial;
				var phi = u * MathF.PI * 2;
				var n = new Vector3( MathF.Sin( theta ) * MathF.Cos( phi ), MathF.Sin( theta ) * MathF.Sin( phi ), MathF.Cos( theta ) );
				vertices.Add( new SimpleVertex( n * r, n, Vector3.Zero, new Vector2( u, v ) ) );
			}
		}
		for ( var j = 0; j < rings; j++ )
			for ( var i = 0; i < radial; i++ )
			{
				int a = j * (radial + 1) + i, b = a + radial + 1;
				indices.AddRange( [a, b, a + 1, a + 1, b, b + 1] );
				if ( bothSides )
					indices.AddRange( [a, a + 1, b, a + 1, b + 1, b] );
			}

		var mesh = new Mesh( material );
		mesh.CreateVertexBuffer( vertices.Count, SimpleVertex.Layout, vertices );
		mesh.CreateIndexBuffer( indices.Count, indices );
		mesh.Bounds = BBox.FromPoints( vertices.Select( x => x.position ) );
		return mesh;
	}
}
