using System;
using CrueltySquad.Godot;

namespace CrueltySquad;

public sealed partial class CrueltySquadMount
{
	public const string ShellSound = "sounds/crueltysquad/shell.sound";
	public const string BulletHitSound = "sounds/crueltysquad/bullet_hit.sound";
	public const string BulletHoleDecal = "decals/crueltysquad/bullethole.decal";
	public const string BulletHolePrefab = "prefabs/crueltysquad/bullethole.prefab";

	/// <summary>The casing scenes weapon.gd's SHELLS list uses.</summary>
	public static readonly string[] ShellScenes =
	[
		"Entities/Physics_Objects/Generic_Shell.tscn",
		"Entities/Physics_Objects/Shell.tscn",
		"Entities/Physics_Objects/20_mm_shell.tscn",
		"Entities/Physics_Objects/DNA_shell.tscn",
	];

	/// <summary>The rocket's bomblet (Explosive_Grenade_Impact.tscn, the Gas_Grenade mesh).</summary>
	public const string BombletScene = "Entities/Bullets/Explosive_Grenade_Impact.tscn";
	public const string BombletModelPath = "weapons/rl/bomblet.vmdl";

	/// <summary>Acid_Ball.tscn: the flower's acid ball (acidball.obj in acidball.png).</summary>
	public const string AcidBallScene = "Entities/Bullets/Acid_Ball.tscn";
	public const string AcidBallModelPath = "npcs/flower/acid_ball.vmdl";

	CrueltySquadExplosionKit _explosionKit;

	/// <summary>The rocket launcher's explosion: Explosion1.png flashes, missile_explosion.wav, the flying loop, the bomblet.</summary>
	public CrueltySquadExplosionKit ExplosionKit => _explosionKit ??= new CrueltySquadExplosionKit
	{
		Puff = GasTexture,
		// Explosion.tscn's Sound: unit_size 20, max_db 2.
		Sound = GetSoundEvent( "Sfx/WeaponsPickups/Rocket launcher/missile_explosion.wav", MathF.Pow( 10, 2f / 20 ), 1, 200 * SboxSpace.InchesPerMetre, 20 * SboxSpace.InchesPerMetre ),
		// Missile_Kinematic.tscn's Sound: unit_size 8.2, max_db 1.96.
		FlyingSound = GetSoundEvent( "Sfx/WeaponsPickups/Rocket launcher/missile_flying_loop.wav", MathF.Pow( 10, 1.956f / 20 ), 1, 80 * SboxSpace.InchesPerMetre, 8.2f * SboxSpace.InchesPerMetre ),
		BombletModel = Model.Load( $"mount://{Ident}/{BombletModelPath}" ),
	};

	public static string ShellModelPath( string scene ) => $"weapons/shells/{System.IO.Path.GetFileNameWithoutExtension( scene ).ToLowerInvariant()}.vmdl";

	public Model GetShellModel( string scene, string name )
	{
		var geometry = PropAssembler.Assemble( GodotFiles, scene );
		foreach ( var warning in geometry.Warnings )
			Log.Warning( $"Cruelty Squad: {warning}" );

		// Only drawn: casings move by their own traces, not physics.
		geometry.Colliders.Clear();
		return geometry.Parts.Count > 0 ? PropModels.Build( this, name, geometry, movable: true ) : null;
	}

	Vector3? _shellPosition;

	/// <summary>Player_Weapon/ShellPosition in Entities/Weapon.tscn, in the view model's space: where casings fly out.</summary>
	public Vector3 ShellPosition
	{
		get
		{
			lock ( _cacheLock )
			{
				if ( _shellPosition is { } cached )
					return cached;
			}

			var position = Vector3.Zero;
			try
			{
				var nodes = SceneFlattener.Flatten( GodotFiles, "Entities/Weapon.tscn" );
				var world = new Dictionary<string, GdTransform>();
				foreach ( var node in nodes )
				{
					var parent = node.Parent is not null && world.TryGetValue( node.Parent, out var pw ) ? pw : GdMath.Identity;
					var local = node.Parent is not null && node["transform"] is GdTransform t ? t : GdMath.Identity;
					world[node.Path] = GdMath.Multiply( parent, local );
				}

				if ( world.TryGetValue( "Player_Weapon/ShellPosition", out var shell ) )
					position = PropModels.ToSbox( shell.Origin );
			}
			catch ( Exception e )
			{
				Log.Warning( $"Cruelty Squad: shell position: {e.Message}" );
			}

			lock ( _cacheLock )
				_shellPosition = position;
			return position;
		}
	}
}

sealed class ShellModelLoader( string scene ) : ResourceLoader<CrueltySquadMount>
{
	protected override object Load() => Host.GetShellModel( scene, Path );
}

/// <summary>
/// The game's bullet hole (Entities/Decals/Decal.tscn): Textures/Decals/bullethole.png on a 12.6 cm square, as a decal.
/// </summary>
sealed class BulletHoleDecalLoader : ResourceLoader<CrueltySquadMount>
{
	protected override object Load() => new DecalDefinition
	{
		ColorTexture = Host.GetTexture( "Textures/Decals/bullethole.png" ),
		ColorMix = 1,
		Width = 0.126f * 39.3701f,
		Height = 0.126f * 39.3701f,
	};
}

/// <summary>What a bullet leaves on Cruelty Squad surfaces: the game's bullet hole, kept until the decal limit pushes it out.</summary>
sealed class BulletHolePrefabLoader : ResourceLoader<CrueltySquadMount>
{
	PrefabFile _prefab;

	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			var root = new GameObject( true, "crueltysquad-bullethole" );
			root.Scene.Enabled = false;
			root.NetworkMode = NetworkMode.Never;

			var effect = root.AddComponent<TemporaryEffect>();
			effect.DestroyAfterSeconds = 1;
			effect.WaitForChildEffects = true;

			var decal = new GameObject( root, true, "Decal" ).AddComponent<Decal>();
			var definition = GameResource.Load<DecalDefinition>( $"mount://{Host.Ident}/{CrueltySquadMount.BulletHoleDecal}" );
			decal.Decals = definition is null ? [] : [definition];
			decal.Transient = true;
			decal.Depth = 8;
		}

		_prefab = builder.Create() ?? throw new InvalidOperationException( $"{Path}: could not create the prefab." );
		return _prefab;
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( _prefab );
		_prefab = null;
		base.Shutdown();
	}
}
