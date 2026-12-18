using System;

namespace CrueltySquad;

/// <summary>
/// A breakable level brush (Scripts/Destructible.gd and its kin: glass, vents, crates). It has 100 health like in the
/// game; when that runs out it plays the game's break sound, throws out a few chunks in its own material and is removed.
/// Armored ones (Destructible_Armored.gd) only take piercing damage in the game (the Lux's light); here explosions break them too.
/// </summary>
public sealed class CrueltySquadBreakable : Component, Component.IDamageable
{
	[Property] public float Health { get; set; } = 100;

	/// <summary>Tells damage dealers this has health (0 would mean it has none to hurt).</summary>
	public float MaxHealth => 100;
	[Property] public bool Armored { get; set; }
	[Property] public SoundEvent BreakSound { get; set; }

	/// <summary>Material the debris chunks are drawn with: the brush's own.</summary>
	[Property] public Material DebrisMaterial { get; set; }

	bool _broken;

	bool _loggedHit;

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( !_loggedHit )
		{
			_loggedHit = true;
			Log.Info( $"Cruelty Squad: {GameObject.Name} took {damage.Damage:0.#} damage ({Health:0} health left before it)" );
		}

		if ( _broken || damage.Damage <= 0 )
			return;

		if ( Armored && !(damage.IsExplosion || damage.Tags.Has( "explosion" ) || damage.Tags.Has( "blast" ) || damage.Tags.Has( "piercing" )) )
			return;

		Health -= damage.Damage;
		if ( Health <= 0 )
			Break( damage.Position, (damage.Position - damage.Origin).Normal );
	}

	/// <summary>Break it now, as if hit at <paramref name="at"/> travelling along <paramref name="direction"/>.</summary>
	public void Break( Vector3 at, Vector3 direction )
	{
		if ( _broken )
			return;
		_broken = true;

		if ( at == Vector3.Zero )
			at = WorldPosition;

		if ( BreakSound is not null )
			Sound.Play( BreakSound, at );

		try
		{
			SpawnDebris( at, direction );
		}
		catch ( Exception e )
		{
			Log.Warning( $"Cruelty Squad: {GameObject.Name} debris: {e.Message}" );
		}

		GameObject.Destroy();
	}

	void SpawnDebris( Vector3 at, Vector3 direction )
	{
		var box = Model.Load( "models/dev/box.vmdl" );
		if ( box is null || box.IsError )
			return;

		var bounds = GetComponent<Collider>()?.GetWorldBounds() ?? new BBox( WorldPosition - 8, WorldPosition + 8 );
		var size = Math.Clamp( MathF.Min( bounds.Size.x, MathF.Min( bounds.Size.y, bounds.Size.z ) ), 2, 6 );
		if ( !direction.IsNearlyZero() )
			direction = direction.Normal;

		for ( var n = 0; n < 8; n++ )
		{
			var chunk = new GameObject( true, "debris" );
			chunk.WorldPosition = bounds.RandomPointInside;
			chunk.WorldRotation = Rotation.Random;
			chunk.WorldScale = size / 50f; // the dev box is 50 units across

			var renderer = chunk.AddComponent<ModelRenderer>();
			renderer.Model = box;
			if ( DebrisMaterial is not null )
				renderer.MaterialOverride = DebrisMaterial;

			chunk.AddComponent<ModelCollider>().Model = box;
			var body = chunk.AddComponent<Rigidbody>();
			body.Velocity = direction * Random.Shared.Float( 100, 250 ) + Vector3.Random * 120 + Vector3.Up * 60;
			body.AngularVelocity = Vector3.Random * 10;

			chunk.Tags.Add( "debris" );
			chunk.AddComponent<CrueltySquadDebris>().Lifetime = Random.Shared.Float( 2.5f, 4f );
		}
	}
}

/// <summary>Removes its GameObject after <see cref="Lifetime"/> seconds (debris from a broken brush).</summary>
public sealed partial class CrueltySquadDebris : Component
{
	[Property] public float Lifetime { get; set; } = 3;

	TimeSince _born;

	protected override void OnStart() => _born = 0;

	protected override void OnUpdate()
	{
		if ( _born > Lifetime )
			GameObject.Destroy();
	}
}
