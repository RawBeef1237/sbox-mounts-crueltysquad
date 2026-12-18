using System;
using CrueltySquad.Godot;

namespace CrueltySquad;

public sealed partial class CrueltySquadMount
{
	public const string BloodDecal = "decals/crueltysquad/blood.decal";
	public const string BloodSplatterDecal = "decals/crueltysquad/blood_splatter.decal";
	public const string FleshSlapSound = "sounds/crueltysquad/flesh_slap.sound";
	public const string DnaDecal = "decals/crueltysquad/dna.decal";
	public const string BigHoleDecal = "decals/crueltysquad/bighole.decal";
	public const string CancerBallModel = "npcs/cancerball.vmdl";
	public const string CancerBallScene = "Cancerball.tscn";

	/// <summary>
	/// What a body bursts into (EnemyHandler.gd's GIBS: chest, two legs, two arms, head) and the organs it may drop
	/// (DROPS, with DROP_CHANCE in percent).
	/// </summary>
	public static readonly (string Scene, float Chance)[] Gibs =
	[
		("Entities/Physics_Objects/Chest_Gib.tscn", 100),
		("Entities/Physics_Objects/Leg_Gib.tscn", 100),
		("Entities/Physics_Objects/Leg_Gib.tscn", 100),
		("Entities/Physics_Objects/Arm_Gib.tscn", 100),
		("Entities/Physics_Objects/Arm_Gib.tscn", 100),
		("Entities/Physics_Objects/Head_Gib.tscn", 100),
		("Entities/Physics_Objects/ORG_Liver.tscn", 50),
		("Entities/Physics_Objects/ORG_Brain.tscn", 15),
		("Entities/Physics_Objects/ORG_Heart.tscn", 5),
		("Entities/Physics_Objects/ORG_Pancreas.tscn", 10),
		("Entities/Physics_Objects/ORG_Intestine.tscn", 4),
		("Entities/Physics_Objects/ORG_Stomach.tscn", 10),
		("Entities/Physics_Objects/ORG_Kidney.tscn", 50),
		("Entities/Physics_Objects/ORG_Appendix.tscn", 0.1f),
		("Entities/Physics_Objects/ORG_Spine.tscn", 1),
	];

	public static string GibModelPath( string scene ) => $"npcs/gibs/{System.IO.Path.GetFileNameWithoutExtension( scene ).ToLowerInvariant()}.vmdl";

	void RegisterGore( MountContext context )
	{
		foreach ( var scene in Gibs.Select( g => g.Scene ).Distinct() )
		{
			if ( GodotFiles.Load( scene ) is not null )
				context.Add( ResourceType.Model, GibModelPath( scene ), new GibModelLoader( scene ) { Flags = ResourceFlags.DeveloperOnly } );
		}

		context.Add( ResourceType.GameResource, BloodDecal, new BloodDecalLoader() );

		// DNA_Decal.tscn: vomit.png on a plane 0.19 m across, where a DNA scrambler round lands.
		context.Add( ResourceType.GameResource, DnaDecal, new BloodDecalLoader( "Textures/Decals/vomit.png", 0.19f ) );

		// BigHole.tscn: bighole.png on a 1 m plane, where a piercing round (the Lux's light) stops in a wall.
		context.Add( ResourceType.GameResource, BigHoleDecal, new BloodDecalLoader( "Textures/Decals/bighole.png", 1 ) );

		// The rocket's bomblet.
		if ( GodotFiles.Load( BombletScene ) is not null )
			context.Add( ResourceType.Model, BombletModelPath, new GibModelLoader( BombletScene ) { Flags = ResourceFlags.DeveloperOnly } );

		// The flower's acid ball.
		if ( GodotFiles.Load( AcidBallScene ) is not null )
			context.Add( ResourceType.Model, AcidBallModelPath, new GibModelLoader( AcidBallScene ) { Flags = ResourceFlags.DeveloperOnly } );

		// Cancerball.tscn: the flesh2.png ball the scrambler's tumours are built of.
		if ( GodotFiles.Load( CancerBallScene ) is not null )
			context.Add( ResourceType.Model, CancerBallModel, new GibModelLoader( CancerBallScene ) { Flags = ResourceFlags.DeveloperOnly } );
		context.Add( ResourceType.GameResource, BloodSplatterDecal, new BloodDecalLoader( "Textures/Decals/blood.png", 0.6f ) );

		// flesh_sound.tscn: flesh_slap at about -15 dB, heard over a couple of metres.
		context.Add( ResourceType.GameResource, FleshSlapSound, new CrueltySquadSoundLoader( "Sfx/Flesh/flesh_slap.wav", 0.4f, 0.8f, 1.2f ) );
	}

	SoundEvent _cancerSound;

	/// <summary>Cancerball.tscn's Audio: civilian_pain_2_alt, quiet (-18.7 dB at 23.6 m, never above -9.5 dB).</summary>
	public SoundEvent CancerSound => _cancerSound ??= GetSoundEvent( "Sfx/NPCs/Civilian/civilian_pain_2_alt.wav", MathF.Pow( 10, -9.534f / 20 ), 1, 80 * SboxSpace.InchesPerMetre, 8 * SboxSpace.InchesPerMetre );

	public const string BoreModelPath = "weapons/bore/bore_projectile.vmdl";
	public const string LaserDotModelPath = "weapons/laser_dot.vmdl";

	/// <summary>
	/// The bore and the laser dot as mount resources: a weapon is a prefab that gets cloned, and a model built at run time
	/// with no resource behind it doesn't survive the clone.
	/// </summary>
	public Model BoreModel => Model.Load( $"mount://{Ident}/{BoreModelPath}" );
	public Model LaserDotModel => Model.Load( $"mount://{Ident}/{LaserDotModelPath}" );

	/// <summary>New_Bore.tscn's mesh: a sphere 0.103 m across the middle in Enemy_Nude.png, no specular.</summary>
	internal Model BuildBoreModel( string name ) => CrueltySquadBore.BuildModel(
		GetMaterial( new MaterialInfo { Key = "Entities/Bullets/New_Bore.tscn::1", AlbedoTexture = "Textures/NPC/Enemy_Nude.png" } ), name );

	/// <summary>
	/// Laser_Dot.tscn: an unshaded green ball 0.066 m round (albedo 0, 1, 0.063) inside Laser_Dot2.tscn, a 0.099 m ball
	/// that subtracts pure red from what's behind it (blend_sub) — the same as multiplying by (0, 1, 1). Both dither away
	/// within 1.157 m of the camera (distance_fade_max).
	/// </summary>
	internal Model BuildLaserDotModel( string name )
	{
		{

			// Through the same path as the level's own materials: the exit's (alpha, unshaded, dithered) for the ball, and
			// the glass's (Godot's blend_sub, drawn as a multiply) for the halo.
			var dot = GetMaterial( new MaterialInfo
			{
				Key = "Entities/Laser_Dot.tscn::2", Unshaded = true, Transparent = true,
				AlbedoColor = new GdColor( 0, 1, 0.0627451f, 1 ), DitherFadeMax = 1.157f,
			} );
			var halo = GetMaterial( new MaterialInfo
			{
				Key = "Entities/Laser_Dot2.tscn::2", Unshaded = true, BlendMode = 2,
				AlbedoColor = new GdColor( 1, 0, 0, 1 ), DitherFadeMax = 1.157f,
			} );

			return Model.Builder.WithName( name )
				.AddMesh( CrueltySquadBore.SphereMesh( dot, 0.066f, 8, 8, false ) )
				.AddMesh( CrueltySquadBore.SphereMesh( halo, 0.099f, 8, 8, false ) )
				.Create();
		}
	}

	public Model CancerModel => Model.Load( $"mount://{Ident}/{CancerBallModel}" );

	/// <summary>Cancerball.gd's gibs: chest, leg, arm, head (GIBS 0, 1, 3 and 5).</summary>
	public List<Model> CancerGibs => new[] { 0, 1, 3, 5 }.Select( i => Model.Load( $"mount://{Ident}/{GibModelPath( Gibs[i].Scene )}" ) ).Where( m => m is not null ).ToList();

	/// <summary>A gib or organ: its mesh and a body to bounce on (the scene's sphere), centred on the scene's origin.</summary>
	public Model GetGibModel( string scene, string name )
	{
		try
		{
			var geometry = PropAssembler.Assemble( GodotFiles, scene );
			return geometry.Parts.Count > 0 ? PropModels.Build( this, name, geometry, movable: true ) : null;
		}
		catch ( Exception e )
		{
			Log.Warning( $"Cruelty Squad: gib {scene}: {e.Message}" );
			return null;
		}
	}
}

sealed class GibModelLoader( string scene ) : ResourceLoader<CrueltySquadMount>
{
	protected override object Load() => Host.GetGibModel( scene, Path );
}

/// <summary>The blood splat a flying gib leaves where it lands hard (FleshDecal1.tscn: blood3.png on a 2 m plane).</summary>
sealed class BloodDecalLoader( string texture = "Textures/Decals/blood3.png", float metres = 2 ) : ResourceLoader<CrueltySquadMount>
{
	protected override object Load() => new DecalDefinition
	{
		ColorTexture = Host.GetTexture( texture ),
		ColorMix = 1,
		Width = metres * 39.3701f,
		Height = metres * 39.3701f,
	};
}

sealed class BoreModelLoader : ResourceLoader<CrueltySquadMount>
{
	protected override object Load() => Host.BuildBoreModel( Path );
}

sealed class LaserDotModelLoader : ResourceLoader<CrueltySquadMount>
{
	protected override object Load() => Host.BuildLaserDotModel( Path );
}
