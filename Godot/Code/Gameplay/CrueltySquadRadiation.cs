using System;

namespace CrueltySquad;

/// <summary>
/// The Bolt ACR's radiation (weapon.gd's radiator()). Each burst hurts everything in its beam, shows the beam's
/// shimmering cone, and leaves six clouds of Entities/Bullets/Radiation.tscn, which the game never removes: whoever stands
/// in one, the shooter included, takes 0.4 every physics tick (12 a second).
/// </summary>
public static class CrueltySquadRadiation
{
	const float Inch = 39.3701f;

	/// <summary>The game keeps every cloud; past this many the oldest go.</summary>
	const int MaxClouds = 150;
	static readonly Queue<GameObject> Clouds = new();

	static Material _cloudMaterial, _coneMaterial;
	static Model _sphere, _cone;

	/// <summary>
	/// Godot's subtractive blend, as a multiply (s&box has no subtractive blend, and reading the screen behind a runtime
	/// mesh came out stretched or black): taking c × a off what's behind is close to multiplying it by 1 - c × a. The
	/// clouds' spheres take (1, 0.475, 0.357) × 0.086, the beam's cone takes half.
	/// </summary>
	static Material Multiply( string name, Color subtract ) => MultiplyBy( name, new Color( 1 - subtract.r * subtract.a, 1 - subtract.g * subtract.a, 1 - subtract.b * subtract.a ) );

	internal static Material MultiplyBy( string name, Color factor )
	{
		var material = Material.Create( name, "shaders/crueltysquad/csq_translucent.shader" );
		if ( material is null )
			return null;
		material.Set( "Color", Texture.White );
		material.Set( "Tint", new Vector4( factor.r, factor.g, factor.b, 1 ) );
		material.Set( "Unshaded", true );
		// csq_translucent's BlendKind feature: 2 multiply. Culled at the back, as Godot's particles are.
		material.SetFeature( "BlendKind", 2 );
		material.Set( "BlendKind", 2 );
		material.SetFeature( "DoubleSided", 0 );
		return material;
	}

	/// <summary>
	/// The game's material is lit (and transmits red), so what it takes off is the light on it, several times its albedo:
	/// in the game the clouds strip most of the red and blue out of what's behind, leaving it green. Matched by eye to the
	/// game, per puff (overlapping puffs stack, as they do in the game).
	/// </summary>
	static Material CloudMaterial => _cloudMaterial ??= MultiplyBy( "crueltysquad/radiation_cloud", new Color( 0.5f, 0.88f, 0.55f ) );
	static Material ConeMaterial => _coneMaterial ??= Multiply( "crueltysquad/radiation_beam", new Color( 1, 1, 1, 0.5f ) );

	/// <summary>Godot's SphereMesh with 4 radial segments and 4 rings, radius 1 m.</summary>
	internal static Model Sphere => _sphere ??= BuildSphere();

	/// <summary>Radiation_Area's CylinderMesh: 7 m long along +X, radius 1 m at the gun end and 1.811 m at the far end, 12 sides.</summary>
	static Model Cone => _cone ??= BuildCone();

	/// <summary>Everything in the 7 m beam (Radiation_Area) takes 50, whatever's in the way. Returns how many were hurt.</summary>
	public static int Beam( Scene scene, Ray aim, GameObject attacker, Component weapon )
	{
		var start = aim.Position + aim.Forward * 0.67f * Inch;
		var end = aim.Position + aim.Forward * 7.67f * Inch;

		var hurt = new HashSet<Component.IDamageable>();
		// An Area: everything in it, walls or no walls.
		foreach ( var go in scene.Trace.Sphere( 0.53f * Inch, start, end ).RunAll().Select( t => t.GameObject ) )
		{
			if ( !go.IsValid() || go.Tags.Has( "debris" ) )
				continue;
			if ( attacker.IsValid() && go.Root == attacker.Root )
				continue;

			var target = go.Components.GetInAncestorsOrSelf<Component.IDamageable>();
			if ( target is null || !hurt.Add( target ) )
				continue;

			var targetObject = (target as Component)?.GameObject ?? go;
			var info = new DamageInfo
			{
				Damage = 50,
				Position = targetObject.WorldPosition,
				Origin = aim.Position,
				Attacker = attacker.IsValid() ? attacker : null,
				Weapon = weapon.IsValid() ? weapon.GameObject : null,
			};

			try
			{
				target.OnDamage( info );
			}
			catch ( Exception e )
			{
				Log.Warning( $"Cruelty Squad: radiation beam on {targetObject.Name}: {e.Message}" );
			}
		}

		// The cone (Radiation_Area/MeshInstance) shows full size and shrinks away.
		var cone = new GameObject( true, "radiation beam" )
		{
			WorldPosition = aim.Position + aim.Forward * 0.65f * Inch + Vector3.Down * 6,
			WorldRotation = Rotation.LookAt( aim.Forward ),
		};
		var renderer = cone.AddComponent<ModelRenderer>();
		renderer.Model = Cone;
		renderer.MaterialOverride = ConeMaterial;
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		cone.AddComponent<CrueltySquadRadiationBeam>();

		return hurt.Count;
	}

	/// <summary>One lingering radiation cloud (Radiation.tscn).</summary>
	public static void Cloud( Scene scene, Vector3 at, GameObject attacker, Component weapon )
	{
		var go = new GameObject( true, "radiation" ) { WorldPosition = at };
		var cloud = go.AddComponent<CrueltySquadRadiationCloud>();
		cloud.Attacker = attacker;
		cloud.Weapon = weapon.IsValid() ? weapon.GameObject : null;

		Clouds.Enqueue( go );
		while ( Clouds.Count > MaxClouds )
		{
			var oldest = Clouds.Dequeue();
			if ( oldest.IsValid() )
				oldest.Destroy();
		}
	}

	internal static Material CloudSphereMaterial => CloudMaterial;

	static Model BuildSphere()
	{
		const int radial = 4, rings = 4;
		var r = 1 * Inch;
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
			}
		return Build( "crueltysquad/radiation_sphere", vertices, indices, CloudMaterial );
	}

	static Model BuildCone()
	{
		const int sides = 12;
		var near = 1 * Inch;
		var far = 1.811f * Inch;
		var length = 7 * Inch;
		var vertices = new List<SimpleVertex>();
		var indices = new List<int>();
		for ( var i = 0; i <= sides; i++ )
		{
			var a = i * MathF.PI * 2 / sides;
			var dir = new Vector3( 0, MathF.Cos( a ), MathF.Sin( a ) );
			vertices.Add( new SimpleVertex( dir * near, dir, Vector3.Zero, new Vector2( (float)i / sides, 0 ) ) );
			vertices.Add( new SimpleVertex( Vector3.Forward * length + dir * far, dir, Vector3.Zero, new Vector2( (float)i / sides, 1 ) ) );
		}
		for ( var i = 0; i < sides; i++ )
		{
			int a = i * 2, b = a + 1, c = a + 2, d = a + 3;
			indices.AddRange( [a, c, b, b, c, d] );
		}
		return Build( "crueltysquad/radiation_cone", vertices, indices, ConeMaterial );
	}

	static Model Build( string name, List<SimpleVertex> vertices, List<int> indices, Material material )
	{
		var mesh = new Mesh( material );
		mesh.CreateVertexBuffer( vertices.Count, SimpleVertex.Layout, vertices );
		mesh.CreateIndexBuffer( indices.Count, indices );
		mesh.Bounds = BBox.FromPoints( vertices.Select( v => v.position ) );
		return Model.Builder.WithName( name ).AddMesh( mesh ).Create();
	}
}

/// <summary>The beam's cone: scale.x and scale.z = lerp(scale, 0, 0.5) every physics tick (30 a second).</summary>
public sealed partial class CrueltySquadRadiationBeam : Component
{
	float _width = 1;

	protected override void OnUpdate()
	{
		_width *= MathF.Pow( 0.5f, Time.Delta * 30 );
		if ( _width < 0.02f )
		{
			GameObject.Destroy();
			return;
		}
		LocalScale = new Vector3( 1, _width, _width );
	}
}

/// <summary>
/// One radiation cloud (Radiation.tscn): four subtractive spheres drifting in a 1.89 m sphere, each swelling to 1.9 m
/// and back over 3.27 s, and 0.4 damage every physics tick (30 a second) to anything within 2.8 m.
/// </summary>
public sealed partial class CrueltySquadRadiationCloud : Component
{
	const float Inch = 39.3701f;
	const float Lifetime = 3.27f;
	const float Radius = 2.79549f;

	[Property] public GameObject Attacker { get; set; }
	[Property] public GameObject Weapon { get; set; }

	sealed class Puff
	{
		public GameObject Object;
		public float Age;
		public Vector3 Offset, Velocity;
	}

	readonly List<Puff> _puffs = [];
	float _ticks;
	readonly HashSet<IDamageable> _hit = [];

	protected override void OnStart()
	{
		for ( var i = 0; i < 4; i++ )
		{
			var go = new GameObject( GameObject, true, "puff" ) { Flags = GameObjectFlags.NotSaved };
			var renderer = go.AddComponent<ModelRenderer>();
			renderer.Model = CrueltySquadRadiation.Sphere;
			renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
			// preprocess = 1 s with four puffs over 3.27 s: they're already staggered when the cloud appears.
			var puff = new Puff { Object = go, Age = (i / 4f) * Lifetime };
			Respawn( puff );
			_puffs.Add( puff );
		}
	}

	static void Respawn( Puff puff )
	{
		puff.Offset = Vector3.Random * 1.89f * Inch;
		puff.Velocity = Vector3.Random.Normal * 0.29f * Inch;
	}

	/// <summary>The particles' scale curve: 0, up to 1.906 at 53% of their life, back to 0, flat at each point.</summary>
	static float Scale( float t )
	{
		const float peakAt = 0.533679f, peak = 1.90578f;
		if ( t < peakAt )
		{
			var x = t / peakAt;
			return peak * x * x * (3 - 2 * x);
		}
		var y = (t - peakAt) / (1 - peakAt);
		return peak * (1 - y * y * (3 - 2 * y));
	}

	protected override void OnUpdate()
	{
		foreach ( var puff in _puffs )
		{
			puff.Age += Time.Delta;
			if ( puff.Age >= Lifetime )
			{
				puff.Age -= Lifetime;
				Respawn( puff );
			}
			if ( !puff.Object.IsValid() )
				continue;
			puff.Object.LocalPosition = puff.Offset + puff.Velocity * puff.Age;
			puff.Object.LocalScale = MathF.Max( Scale( puff.Age / Lifetime ), 0.001f );
		}

		if ( IsProxy )
			return;

		_ticks += Time.Delta * 30;
		while ( _ticks >= 1 )
		{
			_ticks -= 1;
			Hurt();
		}
	}

	void Hurt()
	{
		var centre = WorldPosition;
		_hit.Clear();
		foreach ( var go in Scene.FindInPhysics( new Sphere( centre, Radius * Inch ) ) )
		{
			if ( !go.IsValid() || go.Tags.Has( "debris" ) )
				continue;

			var target = go.Components.GetInAncestorsOrSelf<IDamageable>();
			if ( target is null || target is CrueltySquadBreakable || !_hit.Add( target ) )
				continue;

			var targetObject = (target as Component)?.GameObject ?? go;
			var info = new DamageInfo
			{
				Damage = 0.4f,
				Position = targetObject.WorldPosition,
				Origin = centre,
				Attacker = Attacker.IsValid() ? Attacker : null,
				Weapon = Weapon.IsValid() ? Weapon : null,
			};
			// No blood spray every tick, as with the gas.
			info.Tags?.Add( "poison" );

			try
			{
				target.OnDamage( info );
			}
			catch ( Exception e )
			{
				Log.Warning( $"Cruelty Squad: radiation on {targetObject.Name}: {e.Message}" );
			}
		}
	}
}
