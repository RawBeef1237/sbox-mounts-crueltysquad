using System;
using CrueltySquad.Godot;

namespace CrueltySquad;

/// <summary>Where the first-person muzzle flash and its light sit, in the view model's space (before it's turned to face forward).</summary>
public sealed record MuzzleFlashPlacement( Transform Flash, Vector3 Light );

public sealed partial class CrueltySquadMount
{
	public const string MuzzleFlashScene = "Entities/Particles/muzzleflash.tscn";
	public const string MuzzleFlashModelPath = "weapons/muzzleflash.vmdl";
	public const string FlechetteScene = "Entities/Decals/Flechette.tscn";
	public const string FlechetteModelPath = "weapons/flechette.vmdl";

	/// <summary>shine.png, the SNOOZEFEST's muzzle puff, as a texture resource (a game .png path goes to the image loader).</summary>
	public const string DartPuffTexturePath = "weapons/particles/shine.vtex";

	/// <summary>Explosion1.png, Fire.tres's flame.</summary>
	public const string FlameTexturePath = "weapons/particles/explosion1.vtex";

	/// <summary>blood.png: the flecks a hit throws (Blood_Particle.tscn).</summary>
	public const string BloodFleckTexturePath = "gore/particles/blood.vtex";
	public Texture FlameTexture => Texture.Load( $"mount://{Ident}/{FlameTexturePath}" );

	/// <summary>Fire_Child's crackle: fire1.wav, unit size 8.3.</summary>
	public SoundEvent CrackleSound => GetSoundEvent( "Sfx/Environment/fire1.wav", 1, 1, 60 * 39.3701f, 8.3f * 39.3701f );

	/// <summary>The dart flechette rounds leave sticking out of what they hit (flechette.obj in Elevator1 metal), pointing down Godot -Z.</summary>
	public Model GetFlechetteModel( string name )
	{
		var geometry = PropAssembler.Assemble( GodotFiles, FlechetteScene );
		foreach ( var warning in geometry.Warnings )
			Log.Warning( $"Cruelty Squad: {warning}" );
		return geometry.Parts.Count > 0 ? PropModels.Build( this, name, geometry, movable: true ) : null;
	}

	MuzzleFlashPlacement _muzzleFlash;

	/// <summary>The game's muzzle flash: crossed additive planes (muzzleflashside1/front2), in its own space.</summary>
	public Model GetMuzzleFlashModel( string name )
	{
		var geometry = PropAssembler.Assemble( GodotFiles, MuzzleFlashScene );
		foreach ( var warning in geometry.Warnings )
			Log.Warning( $"Cruelty Squad: {warning}" );
		return geometry.Parts.Count > 0 ? PropModels.Build( this, name, geometry, movable: true ) : null;
	}

	/// <summary>
	/// The Muzzleflash node (under Player_Weapon) and the OmniLight in Entities/Weapon.tscn, in the rig's root space:
	/// the same space the view model is built in, so they line up with the gun.
	/// </summary>
	public MuzzleFlashPlacement MuzzleFlash
	{
		get
		{
			lock ( _cacheLock )
			{
				if ( _muzzleFlash is not null )
					return _muzzleFlash;
			}

			var placement = new MuzzleFlashPlacement( Transform.Zero, Vector3.Zero );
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

				var flash = world.TryGetValue( "Player_Weapon/Muzzleflash", out var f ) ? f : GdMath.Identity;
				var light = world.TryGetValue( "OmniLight", out var l ) ? l.Origin : flash.Origin;
				placement = new MuzzleFlashPlacement( PropModels.ToSbox( flash ), PropModels.ToSbox( light ) );
			}
			catch ( Exception e )
			{
				Log.Warning( $"Cruelty Squad: muzzle flash placement: {e.Message}" );
			}

			lock ( _cacheLock )
				_muzzleFlash = placement;
			return placement;
		}
	}
}

sealed class FlechetteModelLoader : ResourceLoader<CrueltySquadMount>
{
	protected override object Load() => Host.GetFlechetteModel( Path );
}

sealed class MuzzleFlashModelLoader : ResourceLoader<CrueltySquadMount>
{
	protected override object Load() => Host.GetMuzzleFlashModel( Path );
}
