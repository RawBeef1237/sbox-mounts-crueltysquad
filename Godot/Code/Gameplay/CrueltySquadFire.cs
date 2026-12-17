using System;
using System.Collections.Generic;
using System.Linq;

namespace CrueltySquad;

/// <summary>
/// The RPO-80's fire (Fire.tscn on Fire.gd). Each ball leaves the muzzle at 40 m/s plus the shooter's own speed; every
/// physics tick (30 a second) it falls 4 m/s² worth, keeps 98% of its speed and grows its flames by a tenth, and once
/// under 6 m/s it's gone. Whatever it touches it sets alight (CrueltySquadBurn) and is gone too: a body that isn't
/// burning yet catches, and a wall or floor gets a fire of its own. The player's fire passes through players, an
/// enemy's through enemies.
/// </summary>
public sealed partial class CrueltySquadFire : Component
{
	const float Inch = 39.3701f;
	const float Tick = 1 / 30f;

	/// <summary>Its SphereShape, 0.17 m round.</summary>
	const float Radius = 0.17f;

	public GameObject Attacker { get; set; }
	public GameObject Weapon { get; set; }
	public bool ByPlayer { get; set; }
	public Texture FlameTexture { get; set; }
	public SoundEvent CrackleSound { get; set; }

	Vector3 _velocity;
	float _scale = 0.1f;
	ParticleEffect _flames;
	float _emit;
	readonly List<(Particle Particle, Vector3 Offset, float Size, float Born)> _flamesOut = [];
	float _age;

	public static void Shoot( Scene scene, Vector3 from, Vector3 velocity, GameObject attacker, GameObject weapon, bool byPlayer, Texture flameTexture, SoundEvent crackle )
	{
		var go = scene.CreateObject( true );
		go.Name = "fire";
		go.NetworkMode = NetworkMode.Never;
		go.WorldPosition = from;

		var fire = go.AddComponent<CrueltySquadFire>();
		fire.Attacker = attacker;
		fire.Weapon = weapon;
		fire.ByPlayer = byPlayer;
		fire.FlameTexture = flameTexture;
		fire.CrackleSound = crackle;
		fire._velocity = velocity;
		fire._flames = CrueltySquadBurn.CreateFlames( go, flameTexture, 8, force: false );
		// The Particles start with the ball: its first flame is there as it leaves the gun.
		fire.EmitOne();
	}

	/// <summary>
	/// Its Particles (local_coords, so they move with it): a flame from a 0.24 ball, as big as the node's scale
	/// (which grows), rising at 1.815 (scaled) and shrinking to a quarter over its second of life.
	/// </summary>
	void EmitOne()
	{
		if ( !_flames.IsValid() )
			return;
		_flames.Lifetime = 1;
		var p = _flames.Emit( WorldPosition, 0 );
		if ( p is null )
			return;
		p.Velocity = Vector3.Zero;
		p.Color = new Color( 1, 0.447059f, 0 );
		p.Alpha = 1;
		_flamesOut.Add( (p, Vector3.Random * 0.24f * Inch, Random.Shared.Float( 0, 1 ), _age) );
	}

	protected override void OnUpdate()
	{
		// Keep its flames on it: where it is, spread and sized by its scale now.
		var position = WorldPosition;
		for ( var i = _flamesOut.Count - 1; i >= 0; i-- )
		{
			var (p, offset, size, born) = _flamesOut[i];
			var t = _age - born;
			if ( t >= 1 )
			{
				_flamesOut.RemoveAt( i );
				continue;
			}
			p.Position = position + offset * _scale + Vector3.Up * (0.5f * 1.815f * t * t) * _scale * Inch;
			p.Velocity = Vector3.Zero;
			// scale_curve: 1 down to 0.24 over the particle's life.
			p.Size = Vector3.One * size * _scale * MathX.Lerp( 1, 0.236594f, t ) * Inch;
		}
	}

	protected override void OnFixedUpdate()
	{
		var dt = Time.Delta;
		var position = WorldPosition;
		var to = position + _velocity * dt;
		_age += dt;

		var trace = Scene.Trace.Sphere( Radius * Inch, position, to )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "water", "debris", ByPlayer ? "player" : "npc" );
		if ( Attacker.IsValid() )
			trace = trace.IgnoreGameObjectHierarchy( Attacker.Root );
		var tr = trace.Run();

		if ( tr.Hit && tr.GameObject.IsValid() )
		{
			Catch( tr.GameObject, tr.HitPosition );
			GameObject.Destroy();
			return;
		}

		WorldPosition = to;

		// velocity.y -= 4 × delta; velocity *= 0.98; p.scale += 0.1, per physics tick.
		var ticks = dt / Tick;
		_velocity += Vector3.Down * 4 * Inch * dt;
		_velocity *= MathF.Pow( 0.98f, ticks );
		_scale += 0.1f * ticks;
		if ( _velocity.Length < 6 * Inch )
		{
			GameObject.Destroy();
			return;
		}

		// 8 flames a second (amount 8 over a 1 s life).
		_emit += 8 * dt;
		while ( _emit >= 1 )
		{
			_emit -= 1;
			EmitOne();
		}
	}

	void Catch( GameObject hit, Vector3 at )
	{
		var root = hit.Root;
		if ( hit.Components.GetInAncestorsOrSelf<CrueltySquadNpc>() is { } npc )
		{
			npc.Ignite( Attacker, Weapon );
			return;
		}

		// Global.player: no check for being alight already, so every ball that lands sticks another fire on.
		if ( root.Components.GetInDescendantsOrSelf<PlayerController>().IsValid() )
		{
			CrueltySquadBurn.Attach( root, root.WorldPosition + Vector3.Up * 0.5f * Inch, 2, Attacker, Weapon, FlameTexture, CrackleSound, playerFire: false );
			return;
		}

		// Anyone else's NPCs burn as the game's enemies do: once, with a fire on the body.
		if ( CrueltySquadBurn.IsOtherNpc( root ) )
		{
			CrueltySquadBurn.IgniteOther( root, Attacker, Weapon, FlameTexture, CrackleSound );
			return;
		}

		CrueltySquadBurn.Attach( hit, at, 1, Attacker, Weapon, FlameTexture, CrackleSound, playerFire: false );
	}
}

/// <summary>
/// Fire_Child.tscn: a fire that's caught on something. It burns for 200 physics ticks (6.7 s) and every 25th tick
/// hurts what it's on: 20.6 to an enemy (whose cries turn to firedeath2.wav), 5 to anything else that can be hurt.
/// It spreads to bodies that walk into it (its Area: a 1 m ball 0.81 m up, stretched twice as tall on a body), an
/// enemy only if it isn't burning already, the player once per fire. It crackles (fire1.wav) as it lights, and
/// its flames are 5 Fire.tres billboards at a time, each up to about 2 m across and gone in 0.27 s.
/// </summary>
public sealed partial class CrueltySquadBurn : Component
{
	const float Inch = 39.3701f;
	const float Tick = 1 / 30f;
	const int Lifetime = 200;
	const int MaxBurns = 150;

	/// <summary>On the damage this fire does, with Sandbox's fire and burn, so it's known for its own.</summary>
	public const string Tag = "csq_burn";

	public static DamageInfo Damage( float amount, Vector3 at, GameObject attacker, GameObject weapon )
	{
		var info = new DamageInfo { Damage = amount, Position = at, Origin = at, Attacker = attacker, Weapon = weapon };
		info.Tags?.Add( "fire" );
		info.Tags?.Add( "burn" );
		info.Tags?.Add( Tag );
		return info;
	}

	/// <summary>An NPC that isn't one of the game's: Sandbox's (BaseNpc) or another mount's.</summary>
	public static bool IsOtherNpc( GameObject root )
	{
		if ( !root.IsValid() || root.Components.Get<CrueltySquadNpc>( FindMode.EverythingInSelfAndDescendants ).IsValid() )
			return false;
		if ( root.Components.Get<PlayerController>( FindMode.EverythingInSelfAndDescendants ).IsValid() )
			return false;
		if ( root.Components.Get<Sandbox.Npcs.BaseNpc>( FindMode.EverythingInSelfAndDescendants ).IsValid() || root.Tags.Has( "npc" ) )
			return true;
		foreach ( var component in root.Components.GetAll<Component>( FindMode.EverythingInSelfAndDescendants ) )
		{
			var name = component.GetType().Name;
			if ( name.Contains( "Npc", StringComparison.OrdinalIgnoreCase ) || name.Contains( "Monster", StringComparison.OrdinalIgnoreCase ) )
				return true;
		}
		return false;
	}

	/// <summary>on_fire for someone else's NPC: once caught it stays caught; a Fire_Child goes on it, half a metre up, twice as tall.</summary>
	public static void IgniteOther( GameObject root, GameObject attacker, GameObject weapon, Texture texture, SoundEvent crackle )
	{
		if ( !root.IsValid() || root.Components.Get<CrueltySquadOnFire>() is not null )
			return;
		var mark = root.AddComponent<CrueltySquadOnFire>();
		mark.Flags |= ComponentFlags.NotSaved | ComponentFlags.NotNetworked;
		var burn = Attach( root, root.WorldPosition + Vector3.Up * 0.5f * Inch, 2, attacker, weapon, texture, crackle, playerFire: false );
		if ( burn.IsValid() )
			burn.OnNpc = true;
	}

	/// <summary>On a body (an NPC that isn't the game's): it does the 20.6 an enemy takes, not the 5.</summary>
	public bool OnNpc { get; set; }
	static readonly LinkedList<CrueltySquadBurn> _burns = new();

	public GameObject Attacker { get; set; }
	public GameObject Weapon { get; set; }
	public float ScaleY { get; set; } = 1;
	public bool PlayerFire { get; set; }
	public Texture FlameTexture { get; set; }
	public SoundEvent CrackleSound { get; set; }

	int _ticks;
	float _tickTime, _emit;
	ParticleEffect _flames;
	LinkedListNode<CrueltySquadBurn> _node;

	public static CrueltySquadBurn Attach( GameObject on, Vector3 at, float scaleY, GameObject attacker, GameObject weapon, Texture texture, SoundEvent crackle, bool playerFire )
	{
		if ( !on.IsValid() )
			return null;
		var go = new GameObject( on, true, "fire" );
		go.NetworkMode = NetworkMode.Never;
		go.WorldPosition = at;
		go.WorldRotation = Rotation.Identity;

		var burn = go.AddComponent<CrueltySquadBurn>();
		burn.Attacker = attacker;
		burn.Weapon = weapon;
		burn.ScaleY = scaleY;
		burn.PlayerFire = playerFire;
		burn.FlameTexture = texture;
		burn.CrackleSound = crackle;
		return burn;
	}

	protected override void OnStart()
	{
		_node = _burns.AddLast( this );
		while ( _burns.Count > MaxBurns )
		{
			var oldest = _burns.First.Value;
			_burns.RemoveFirst();
			if ( oldest.IsValid() )
				oldest.GameObject.Destroy();
		}

		_flames = CreateFlames( GameObject, FlameTexture, 12 );
		if ( CrackleSound is not null )
		{
			var handle = Sound.Play( CrackleSound, WorldPosition );
			// AudioStreamRandomPitch, random_pitch 1.56.
			if ( handle.IsValid() )
				handle.Pitch = MathF.Pow( 1.56f, Random.Shared.Float( -1, 1 ) );
		}
	}

	protected override void OnDestroy()
	{
		if ( _node?.List is not null )
			_burns.Remove( _node );
	}

	protected override void OnFixedUpdate()
	{
		var dt = Time.Delta;

		// Particles: amount 5 over a 0.27 s life, scaled (2.05, 2.29) by the node, twice as tall on a body.
		_emit += 5 / 0.27f * dt;
		while ( _emit >= 1 && _flames.IsValid() )
		{
			_emit -= 1;
			EmitFlame( _flames, WorldPosition, 2.05f, 2.29f * ScaleY, Vector3.Zero, 0.27f );
		}

		_tickTime += dt;
		while ( _tickTime >= Tick )
		{
			_tickTime -= Tick;
			_ticks++;
			if ( _ticks > Lifetime )
			{
				GameObject.Destroy();
				return;
			}
			Spread();
			if ( _ticks % 25 == 0 )
				Hurt();
		}
	}

	void Hurt()
	{
		var parent = GameObject.Parent;
		if ( !parent.IsValid() )
			return;

		if ( parent.Components.GetInAncestorsOrSelf<CrueltySquadNpc>() is { } npc )
		{
			npc.BurnDamage( 20.6f, Attacker, Weapon, WorldPosition );
			return;
		}

		// parent.soul.damage(20.6) on a body; parent.damage(5) on anything else that can be hurt.
		var info = Damage( OnNpc ? 20.6f : 5, WorldPosition, Attacker, Weapon );
		if ( OnNpc )
		{
			parent.Root.RunEvent<Component.IDamageable>( d => d.OnDamage( info ), FindMode.EnabledInSelfAndDescendants );
			return;
		}
		var damageable = parent.Components.GetInAncestorsOrSelf<Component.IDamageable>();
		damageable?.OnDamage( info );
	}

	/// <summary>_on_Area_body_entered: what walks into the fire catches it.</summary>
	void Spread()
	{
		var center = WorldPosition + Vector3.Up * 0.813646f * ScaleY * Inch;
		bool Inside( Vector3 p )
		{
			var d = (p - center) / Inch;
			return d.x * d.x + d.y * d.y + (d.z / ScaleY) * (d.z / ScaleY) <= 1;
		}

		var parentRoot = GameObject.Parent?.Root;
		foreach ( var npc in Scene.GetAllComponents<CrueltySquadNpc>() )
		{
			if ( npc.OnFire || npc.IsDead || npc.GameObject.Root == parentRoot )
				continue;
			if ( Inside( npc.WorldPosition + Vector3.Up * 0.5f * Inch ) || Inside( npc.WorldPosition + Vector3.Up * 1.2f * Inch ) )
				npc.Ignite( Attacker, Weapon );
		}

		// Anyone else's NPCs.
		foreach ( var other in Scene.GetAllComponents<Sandbox.Npcs.BaseNpc>() )
		{
			var root = other.GameObject.Root;
			if ( root == parentRoot || root.Components.Get<CrueltySquadOnFire>() is not null )
				continue;
			if ( Inside( root.WorldPosition + Vector3.Up * 0.5f * Inch ) || Inside( root.WorldPosition + Vector3.Up * 1.2f * Inch ) )
				IgniteOther( root, Attacker, Weapon, FlameTexture, CrackleSound );
		}

		if ( PlayerFire )
			return;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			var root = player.GameObject.Root;
			if ( root == parentRoot )
				continue;
			if ( Inside( root.WorldPosition + Vector3.Up * 0.5f * Inch ) || Inside( root.WorldPosition + Vector3.Up * 1.2f * Inch ) )
			{
				PlayerFire = true;
				Attach( root, root.WorldPosition + Vector3.Up * 0.5f * Inch, 2, Attacker, Weapon, FlameTexture, CrackleSound, playerFire: true );
			}
		}
	}

	/// <summary>Fire.tres flames: Explosion1.png, unshaded, added on, tinted (1, 0.447, 0), facing the camera.</summary>
	internal static ParticleEffect CreateFlames( GameObject go, Texture texture, int max, bool force = true )
	{
		var holder = new GameObject( go, true, "flames" );
		holder.NetworkMode = NetworkMode.Never;
		var effect = holder.AddComponent<ParticleEffect>();
		effect.MaxParticles = max;
		effect.Collision = false;
		effect.ApplyColor = false;
		effect.Force = force;
		effect.ForceDirection = Vector3.Up * 1.815f * Inch;

		var renderer = holder.AddComponent<ParticleSpriteRenderer>();
		// The Texture setter goes back to the image by its file path, which a texture made in the mount (or White) has
		// none of: it draws nothing. A sprite made straight from the texture does.
		renderer.Sprite = Sprite.FromTexture( texture ?? Texture.White );
		renderer.TextureFilter = Sandbox.Rendering.FilterMode.Point;
		renderer.Additive = true;
		renderer.Lighting = false;
		renderer.Shadows = false;
		return effect;
	}

	/// <summary>
	/// One flame out of fire.tres: from a ball 0.24 across (by the node's scale), as big as the node's scale times a
	/// random amount, shrinking to a quarter by the end of its life.
	/// </summary>
	internal static void EmitFlame( ParticleEffect effect, Vector3 at, float scale, float scaleY, Vector3 velocity, float life )
	{
		var random = Random.Shared;
		var offset = Vector3.Random * 0.24f;
		offset = new Vector3( offset.x * scale, offset.y * scale, offset.z * scaleY ) * Inch;
		effect.Lifetime = life;
		var p = effect.Emit( at + offset, 0 );
		if ( p is null )
			return;
		p.Velocity = velocity;
		p.Size = Vector3.One * scale * random.Float( 0, 1 ) * 0.62f * Inch;
		p.Color = new Color( 1, 0.447059f, 0 );
		p.Alpha = 1;
	}
}

/// <summary>on_fire for an NPC that isn't one of the game's: it has caught once and won't catch again.</summary>
public sealed class CrueltySquadOnFire : Component
{
}
