using System;
using System.Collections.Generic;
using CrueltySquad.Godot;

namespace CrueltySquad;

/// <summary>
/// The Abscess Ironworks Lux's round (Light_Bullet.tscn on MissileKinematic.gd, piercing): a glowing white, unlit ball that
/// swells from a speck to 0.8 m across within a couple of ticks (its mesh's scale lerps to one by 0.8 a tick) and flies
/// straight at its velocity. Each body in its way that can be hurt takes 150 (piercing: through armour, and armoured
/// breakables give) and it goes on through; on the eleventh it's gone. Anything else stops it, with BigHole.tscn left
/// where it hit.
/// </summary>
public sealed partial class CrueltySquadLightBullet : Component
{
	const float Inch = SboxSpace.InchesPerMetre;
	const float Radius = 0.112412f;
	const float Damage = 150;
	const int MaxHits = 10;
	const float Tick = 1f / 30;
	const float Size = 0.8f;

	public GameObject Attacker { get; set; }
	public GameObject Weapon { get; set; }
	public bool ByPlayer { get; set; }
	public DecalDefinition HoleDecal { get; set; }

	Vector3 _velocity;
	int _hits;
	float _scale = 0.008f;
	TimeSince _age;
	ModelRenderer _renderer;
	float _modelSize = 1;
	readonly List<GameObject> _passed = [];

	static Material s_material;

	// The first few rounds of a session say what became of them in the log (CrueltySquad: light ...).
	static int s_logged;
	bool _log;
	int _ticks;

	void Note( string what )
	{
		if ( _log )
			Log.Info( $"Cruelty Squad: light #{GetHashCode() % 1000} {what} (tick {_ticks}, at {WorldPosition}, scale {(_renderer.IsValid() ? _renderer.LocalScale.x : -1):0.###})" );
	}

	/// <summary>Fires a round from <paramref name="from"/> at <paramref name="velocity"/> (s&box units a second).</summary>
	public static CrueltySquadLightBullet Fire( Scene scene, Vector3 from, Vector3 velocity, GameObject attacker, GameObject weapon, bool byPlayer, DecalDefinition hole )
	{
		var go = scene.CreateObject( true );
		go.Name = "light";
		go.NetworkMode = NetworkMode.Never;
		go.WorldPosition = from;
		go.WorldRotation = Rotation.LookAt( velocity );

		var bullet = go.AddComponent<CrueltySquadLightBullet>();
		bullet.Attacker = attacker;
		bullet.Weapon = weapon;
		bullet.ByPlayer = byPlayer;
		bullet.HoleDecal = hole;
		bullet._velocity = velocity;
		bullet._age = 0;

		// albedoTex = Pixel.png (one white pixel), unshaded, on a 0.4 m sphere.
		var model = Model.Sphere;
		var renderer = go.AddComponent<ModelRenderer>();
		renderer.Model = model;
		renderer.MaterialOverride = Material();
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		bullet._renderer = renderer;
		bullet._modelSize = MathF.Max( model.Bounds.Size.x, 0.001f );
		bullet.Grow( 0 );
		if ( s_logged < 4 )
		{
			s_logged++;
			bullet._log = true;
			Log.Info( $"Cruelty Squad: light fired from {from} at {velocity.Length / Inch:0.#} m/s; sphere {(model is null ? "missing" : model.IsError ? "error" : model.ResourcePath)} bounds {model?.Bounds.Size}, material {(renderer.MaterialOverride is null ? "missing" : "ok")}, attacker {attacker?.Name}" );
		}
		return bullet;
	}

	static Material Material()
	{
		if ( s_material is not null )
			return s_material;
		s_material = Sandbox.Material.Create( "csq_light_bullet", "shaders/crueltysquad/csq_translucent.shader" );
		if ( s_material is null )
			return null;
		s_material.Set( "Color", Texture.White );
		s_material.Set( "Tint", new Vector4( 1, 1, 1, 1 ) );
		s_material.Set( "Unshaded", true );
		// Pure white in the game, where nothing dims it. s&box's tone mapping greys plain white down, so it's lit past
		// white: it stays white, and the camera's bloom gives it its glow.
		s_material.Set( "EmissionColor", new Vector3( 3, 3, 3 ) );
		return s_material;
	}

	void Grow( int ticks )
	{
		for ( var i = 0; i < ticks; i++ )
			_scale += (1 - _scale) * 0.8f;
		if ( _renderer.IsValid() )
			_renderer.LocalScale = Vector3.One * (Size * Inch * _scale / _modelSize);
	}

	protected override void OnFixedUpdate()
	{
		var dt = Time.Delta;
		Grow( Math.Max( 1, (int)MathF.Round( dt / Tick ) ) );
		_ticks++;
		if ( _ticks == 3 )
			Note( "flying" );

		// The game's has no end of its own; one that flies off into the sky is let go after a while.
		if ( _age > 20 )
		{
			Note( "timed out" );
			GameObject.Destroy();
			return;
		}

		var from = WorldPosition;
		var to = from + _velocity * dt;
		var trace = Scene.Trace.Sphere( Radius * Inch, from, to )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "water", "debris", ByPlayer ? "player" : "npc" );
		if ( Attacker.IsValid() )
			trace = trace.IgnoreGameObjectHierarchy( Attacker.Root );
		foreach ( var passed in _passed )
			if ( passed.IsValid() )
				trace = trace.IgnoreGameObjectHierarchy( passed );
		var tr = trace.Run();

		if ( !tr.Hit || !tr.GameObject.IsValid() )
		{
			WorldPosition = to;
			return;
		}

		WorldPosition = tr.EndPosition;
		var damageable = tr.GameObject.Components.GetInAncestorsOrSelf<IDamageable>();

		// collisions += 1; past ten it's gone (the hit still counts).
		_hits++;
		if ( damageable is null )
		{
			Note( $"stopped by {tr.GameObject.Name} [{string.Join( ",", tr.GameObject.Tags.TryGetAll() )}]" );
			Hole( tr );
			GameObject.Destroy();
			return;
		}

		var info = new DamageInfo
		{
			Damage = Damage,
			Position = tr.HitPosition,
			Origin = from,
			Attacker = Attacker,
			Weapon = Weapon,
			Hitbox = tr.Hitbox,
		};
		info.Tags?.Add( "piercing" );
		info.Tags?.Add( "bullet" );
		damageable.OnDamage( info );
		Note( $"went through {tr.GameObject.Name}" );

		// Piercing: on through whoever it hit.
		_passed.Add( (damageable as Component)?.GameObject.Root ?? tr.GameObject.Root );
		if ( _hits > MaxHits )
			GameObject.Destroy();
	}

	/// <summary>decal(): BigHole.tscn in level geometry where it stopped, facing out of the surface.</summary>
	void Hole( SceneTraceResult tr )
	{
		if ( HoleDecal is null )
			return;
		var go = new GameObject( true, "light hole" );
		go.NetworkMode = NetworkMode.Never;
		go.WorldPosition = tr.HitPosition + tr.Normal * 0.5f;
		go.WorldRotation = Rotation.LookAt( -tr.Normal ) * Rotation.FromRoll( Random.Shared.Float( 0, 360 ) );
		var decal = go.AddComponent<Decal>();
		decal.Decals = [HoleDecal];
		decal.Depth = 4;
		if ( tr.GameObject.IsValid() && !tr.GameObject.Tags.Has( "debris" ) )
			go.SetParent( tr.GameObject, true );
	}
}
