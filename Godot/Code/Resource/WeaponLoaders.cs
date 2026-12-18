using System;

namespace CrueltySquad;

/// <summary>A weapon's first-person model: the game's arm rig with only this weapon's meshes and animations.</summary>
sealed class WeaponViewModelLoader( CrueltySquadWeaponInfo weapon ) : ResourceLoader<CrueltySquadMount>
{
	protected override object Load() => Host.GetWeaponViewModel( weapon, Path );
}

/// <summary>A weapon's button picture (Textures/Menu/Weapon_Buttons), its toolbar and kill feed icon.</summary>
sealed class WeaponIconLoader( string texture ) : ResourceLoader<CrueltySquadMount>
{
	protected override object Load() => Host.GetTexture( texture );
}

/// <summary>A weapon's spinning part (the Bolt ACR's cylinder), turned by the view model.</summary>
sealed class WeaponSpinModelLoader( CrueltySquadWeaponInfo weapon ) : ResourceLoader<CrueltySquadMount>
{
	protected override object Load() => Host.GetWeaponSpinModel( weapon, Path );
}

/// <summary>A weapon on its own, posed as it's held and facing forward: the dropped and third-person model.</summary>
sealed class WeaponWorldModelLoader( CrueltySquadWeaponInfo weapon ) : ResourceLoader<CrueltySquadMount>
{
	protected override object Load() => Host.GetWeaponWorldModel( weapon, Path );
}

/// <summary>Base for the weapon prefabs: builds a prefab around a root GameObject with the engine's prefab builder.</summary>
abstract class WeaponPrefabLoader( CrueltySquadWeaponInfo weapon ) : ResourceLoader<CrueltySquadMount>
{
	protected CrueltySquadWeaponInfo Weapon { get; } = weapon;
	PrefabFile _prefab;

	protected virtual bool Listed => false;

	protected abstract void Build( GameObject root );

	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path );
		if ( Listed )
		{
			builder.WithMetadata( "Title", Weapon.Title )
				.WithMetadata( "Group", Host.Title )
				.WithMetadata( "PreviewModel", $"mount://{Host.Ident}/{CrueltySquadWeapons.WorldModelPath( Weapon )}" );
		}

		using ( builder.Scope() )
		{
			var root = new GameObject( true, Weapon.Title );
			// Keep gameplay callbacks dormant while assembling the prefab.
			root.Scene.Enabled = false;
			Build( root );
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

	protected Model LoadModel( string path ) => Model.Load( $"mount://{Host.Ident}/{path}" );

	/// <summary>A game sound at the game's volume (dB, as Godot's volume_db).</summary>
	protected SoundEvent Sound( string path, float volumeDb = 0 ) => path is null ? null : Host.GetSoundEvent( path, MathF.Pow( 10, volumeDb / 20 ) );
}

/// <summary>The view model prefab: the rig on a SkinnedModelRenderer, driven by <see cref="CrueltySquadViewModel"/>.</summary>
sealed class WeaponViewPrefabLoader( CrueltySquadWeaponInfo weapon ) : WeaponPrefabLoader( weapon )
{
	protected override void Build( GameObject root )
	{
		root.NetworkMode = NetworkMode.Never;
		var view = root.AddComponent<CrueltySquadViewModel>();

		var renderer = new GameObject( root, true, "Viewmodel" ).AddComponent<SkinnedModelRenderer>();
		renderer.Model = LoadModel( CrueltySquadWeapons.ViewModelPath( Weapon ) );
		renderer.UseAnimGraph = false;
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		renderer.RenderOptions.Game = false;
		renderer.RenderOptions.Overlay = true;

		// The game's muzzle flash and its green light, on the rig where Weapon.tscn puts them, hidden until a shot.
		var placement = Host.MuzzleFlash;
		var flash = new GameObject( renderer.GameObject, false, "Muzzleflash" );
		flash.LocalTransform = placement.Flash.WithPosition( Host.GetMuzzleTip( Weapon ) ?? placement.Flash.Position );
		var flashRenderer = flash.AddComponent<ModelRenderer>();
		flashRenderer.Model = LoadModel( CrueltySquadMount.MuzzleFlashModelPath );
		flashRenderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		flashRenderer.RenderOptions.Game = false;
		flashRenderer.RenderOptions.Overlay = true;

		var light = new GameObject( renderer.GameObject, false, "Muzzlelight" );
		light.LocalPosition = placement.Light;
		var point = light.AddComponent<PointLight>();
		point.LightColor = new Color( 0.4f, 1f, 0.407843f );
		point.Radius = 9.9f * 39.3701f;
		point.Shadows = false;

		if ( Weapon.ShellScene is { } shellScene )
		{
			view.ShellModel = LoadModel( CrueltySquadMount.ShellModelPath( shellScene ) );
			view.ShellSound = Host.LoadSoundResource( CrueltySquadMount.ShellSound );
			view.ShellPosition = Host.ShellPosition;
			view.ShellDelay = Weapon.ShellDelay;
			view.ShellsOnReload = Weapon.ShellsOnReload;
		}

		view.Renderer = renderer;
		// rocket_launcher() shows no muzzle flash, nor does radiator().
		view.Flash = Weapon.Id is "rl" or "gas" or "radgun" or "zippy" or "bore" or "tranq" or "flamethrower" ? null : flash;

		if ( Host.GetWeaponSpinner( Weapon ) is { } spinner )
		{
			view.SpinModel = LoadModel( CrueltySquadWeapons.SpinModelPath( Weapon ) );
			view.SpinBone = spinner.Bone;
			view.SpinOffset = spinner.Offset;
		}

		if ( Weapon.Id == "radgun" )
		{
			// Radiation_Light: blue, 22.7 m, at energy cylinder_velocity × 10, on the rig's root.
			var glow = new GameObject( renderer.GameObject, true, "Radiation_Light" );
			glow.LocalPosition = PropModels.ToSbox( new Godot.GdVector3( -0.179956f, -0.0198434f, 0.794565f ) );
			var glowLight = glow.AddComponent<PointLight>();
			glowLight.Radius = 22.7f * 39.3701f;
			glowLight.Shadows = false;
			glowLight.Enabled = false;
			view.GlowLight = glowLight;
			view.GlowColor = new Color( 0, 0.25098f, 1 );
		}
		view.FlashLight = point;
		view.MuzzleEffect = null;
		view.TracerEffect = null;
		view.EjectBrass = null;
		view.IdleAnimation = Weapon.IdleAnimation;
		view.FireAnimation = Weapon.FireAnimation;
		view.CycleAnimation = Weapon.CycleAnimation;
		view.CycleRate = Weapon.CycleRate;
		view.CycleSound = Sound( Weapon.CycleSound );
		view.CycleSoundPitch = Weapon.CycleSoundPitch;
		view.CycleSoundDelay = Weapon.CycleSoundDelay;
		view.ReloadSound = Sound( CrueltySquadWeapons.ReloadSound );
		view.ReloadTime = Weapon.ReloadTime;
	}
}

/// <summary>The third-person model prefab, attached to the holder's hand.</summary>
sealed class WeaponWorldPrefabLoader( CrueltySquadWeaponInfo weapon ) : WeaponPrefabLoader( weapon )
{
	protected override void Build( GameObject root )
	{
		root.NetworkMode = NetworkMode.Never;
		var world = root.AddComponent<CrueltySquadWorldModel>();
		var renderer = new GameObject( root, true, "model" ).AddComponent<SkinnedModelRenderer>();
		renderer.Model = LoadModel( CrueltySquadWeapons.WorldModelPath( Weapon ) );
		renderer.UseAnimGraph = false;
		world.Renderer = renderer;
		world.MuzzleEffect = null;
		world.TracerEffect = null;
		world.EjectBrass = null;
	}
}

/// <summary>The spawnable weapon: the gun component, its dropped model with physics, and its view and world prefabs.</summary>
sealed class WeaponPrefabFileLoader( CrueltySquadWeaponInfo weapon ) : WeaponPrefabLoader( weapon )
{
	protected override bool Listed => true;

	protected override void Build( GameObject root )
	{
		root.NetworkMode = NetworkMode.Object;
		root.Tags.Add( "weapon" );

		var w = Weapon;
		var gun = root.AddComponent<CrueltySquadWeapon>();
		gun.GameIndex = w.Index;
		gun.DisplayName = w.Title;
		gun.HoldType = w.HoldType;
		// By its mount path, so the icon survives the prefab being copied (a texture made directly has no path to save).
		gun.IconPath = w.Icon is null ? null : $"mount://{Host.Ident}/{CrueltySquadWeapons.IconPath( w )}";
		gun.DisplayIcon = gun.IconPath is null ? null : Texture.Load( gun.IconPath );
		gun.PreferredSlot = (int)w.Class;
		gun.SlotOrder = w.Index;
		gun.ViewModelPrefab = GameObject.GetPrefab( $"mount://{Host.Ident}/{CrueltySquadWeapons.ViewPrefabPath( w )}" );
		gun.WorldModelPrefab = GameObject.GetPrefab( $"mount://{Host.Ident}/{CrueltySquadWeapons.WorldPrefabPath( w )}" );

		gun.PrimaryDelay = w.Delay;
		gun.PrimaryAutomatic = w.Automatic;
		gun.UsesAmmo = true;
		gun.UsesClips = true;
		gun.ClipMaxSize = w.Magazine;
		// A finite reserve per gun (weapon.gd's ammo[]): a gun comes with what's in its magazine, and more comes from
		// other guns like it.
		gun.PrimaryAmmoType = Host.GetAmmo( w );
		gun.StartingAmmo = 0;
		gun.WeaponId = w.Id;
		gun.ReloadTime = w.ReloadTime;
		gun.Ballistics = gun.Ballistics with { Damage = w.Damage, Pellets = w.Pellets, Range = 2000 * 39.3701f };

		gun.RecoilPerShot = w.RecoilPerShot;
		gun.PelletSpread = w.PelletSpread;
		gun.Kick = w.Kick;
		gun.RandomKick = w.RandomKick;
		gun.ShotRoll = w.ShotRoll;
		gun.FireDelay = w.FireDelay;
		// The trigger-to-trigger time stays the game's: part of it is the wait before the shot.
		if ( w.FireDelay > 0 )
			gun.PrimaryDelay = MathF.Max( w.Delay - w.FireDelay, 0.05f );
		// The pistol, Minato and nailer: weapon.gd puts Laser_Dot where the aim lands and greens the reticle.
		gun.LaserDot = w.Id is "pistol" or "silenced_smg" or "nailer";
		if ( gun.LaserDot )
			gun.LaserDotModel = Host.LaserDotModel;
		gun.Loud = w.Id is not ("pistol" or "silenced_smg" or "mauser" or "nambu" or "nailer" or "dna" or "baton" or "tranq");
		if ( w.Id == "rl" )
		{
			// The round goes nowhere (the rocket does the work); only the rocket and its blast hurt.
			gun.RocketLauncher = true;
			var kit = Host.ExplosionKit;
			gun.RocketPuff = kit.Puff;
			gun.RocketExplosionSound = kit.Sound;
			gun.RocketFlyingSound = kit.FlyingSound;
			gun.BombletModel = kit.BombletModel;
			gun.Ballistics = gun.Ballistics with { Damage = 0, Range = 1, Force = 0 };
		}

		if ( w.Id == "gas" )
		{
			// The round goes nowhere; the grenade and its gas do the work.
			gun.GasLauncher = true;
			var kit = Host.ExplosionKit;
			gun.RocketPuff = kit.Puff;
			gun.RocketFlyingSound = kit.FlyingSound;
			gun.BombletModel = kit.BombletModel;
			gun.GasCloudSound = Host.GasSound;
			gun.Ballistics = gun.Ballistics with { Damage = 0, Range = 1, Force = 0 };
		}

		if ( w.Id == "baton" )
		{
			// No ammo at all; the swing is its own thing.
			gun.Baton = true;
			gun.UsesAmmo = false;
			gun.UsesClips = false;
			gun.ClipMaxSize = 0;
			gun.PrimaryAmmoType = null;
			gun.PrimaryDelay = 0;

			// Kicksound2 (kickgrunt.wav, pitch 0.91) on the swing; Batonsound (kick.wav, +6.2 dB, pitch 2.43) on a hit.
			gun.BatonSwingSound = Host.GetSoundEvent( "Sfx/Player/kickgrunt.wav", MathF.Pow( 10, 1f / 20 ), 0.91f, 60 * 39.3701f, 5.7f * 39.3701f );
			gun.BatonHitSound = Host.GetSoundEvent( "Sfx/Player/kick.wav", MathF.Pow( 10, 6.169f / 20 ), 2.43f, 60 * 39.3701f, 5.7f * 39.3701f );
		}
		gun.Zippy = w.Id == "zippy";

		if ( w.Id == "flamethrower" )
		{
			gun.Flamethrower = true;
			gun.Ballistics = gun.Ballistics with { Damage = 0, Range = 1, Force = 0 };
			gun.FlameTexture = Host.FlameTexture;
			gun.CrackleSound = Host.CrackleSound;
		}

		if ( w.Id == "light" )
		{
			gun.LightGun = true;
			gun.Ballistics = gun.Ballistics with { Damage = 0, Range = 1, Force = 0 };
			gun.LightHoleDecal = GameResource.Load<DecalDefinition>( $"mount://{Host.Ident}/{CrueltySquadMount.BigHoleDecal}" );
		}

		if ( w.Id == "tranq" )
		{
			gun.Dart = true;
			gun.Ballistics = gun.Ballistics with { Damage = 0, Range = 1, Force = 0 };
			gun.DartModel = Model.Load( $"mount://{Host.Ident}/{CrueltySquadMount.FlechetteModelPath}" );
			gun.DartPuffTexture = Texture.Load( $"mount://{Host.Ident}/{CrueltySquadMount.DartPuffTexturePath}" );
			// The dart's Sound: missile_flying_loop.wav, unit size 8.2.
			gun.RocketFlyingSound = Host.GetSoundEvent( "Sfx/WeaponsPickups/Rocket launcher/missile_flying_loop.wav", 1, 1, 60 * 39.3701f, 8.2f * 39.3701f );
		}

		if ( w.Id == "bore" )
		{
			// No ammo (bore() takes 10 health a shot instead); the bore does the work, not the round.
			gun.Bore = true;
			gun.UsesAmmo = false;
			gun.UsesClips = false;
			gun.ClipMaxSize = 0;
			gun.PrimaryAmmoType = null;
			gun.Ballistics = gun.Ballistics with { Damage = 0, Range = 1, Force = 0 };
			gun.BoreModel = Host.BoreModel;
			// Sound (missile_flying_loop.wav, unit size 8.2), Boresound (boreflying.wav, pitch 1.53, unit size 9.5) and,
			// once it's in, Boresound2 (boredrilling.wav, unit size 9.5).
			gun.RocketFlyingSound = Host.GetSoundEvent( "Sfx/WeaponsPickups/Rocket launcher/missile_flying_loop.wav", 1, 1, 60 * 39.3701f, 8.2f * 39.3701f );
			gun.BoreWhirSound = Host.GetSoundEvent( "Sfx/WeaponsPickups/boreflying.wav", 1, 1.53f, 60 * 39.3701f, 9.5f * 39.3701f );
			gun.BoreDrillSound = Host.GetSoundEvent( "Sfx/WeaponsPickups/boredrilling.wav", 1, 1, 60 * 39.3701f, 9.5f * 39.3701f );
		}

		if ( w.Id == "radgun" )
		{
			// No ammo; radiator() spins up and fires from OnControl, not through the engine's primary attack.
			gun.Radiator = true;
			gun.UsesAmmo = false;
			gun.UsesClips = false;
			gun.ClipMaxSize = 0;
			gun.PrimaryAmmoType = null;
			gun.PrimaryDelay = 0;
			gun.Ballistics = gun.Ballistics with { Damage = 0, Range = 1, Force = 0 };

			// Rad_Sound (mechsound.wav, -10.3 dB, pitched by the spin) and Rad_Sound2 (Implant_Equip.wav, +1.6 dB, pitch 0.84).
			gun.RadiatorSpinSound = Host.GetSoundEvent( "Sfx/mechsound.wav", MathF.Pow( 10, -10.322f / 20 ) );
			gun.RadiatorBurstSound = Host.GetSoundEvent( "Sfx/UI/Implant_Equip.wav", MathF.Pow( 10, 1.588f / 20 ), 0.84f );
		}

		if ( w.Id == "dna" )
		{
			gun.Scrambler = true;
			gun.ScramblerDecal = GameResource.Load<DecalDefinition>( $"mount://{Host.Ident}/{CrueltySquadMount.DnaDecal}" );
			gun.ScramblerImpactSound = GameResource.Load<SoundEvent>( $"mount://{Host.Ident}/{CrueltySquadMount.FleshSlapSound}" );
			gun.Ballistics = gun.Ballistics with { Force = 0 };
			gun.CancerModel = Host.CancerModel;
			gun.CancerSound = Host.CancerSound;
			gun.CancerGibs = Host.CancerGibs;
			gun.CancerSlapSound = gun.ScramblerImpactSound;
		}
		gun.FlechetteScale = w.FlechetteScale;
		gun.FlechetteModel = w.FlechetteScale > 0 ? LoadModel( CrueltySquadMount.FlechetteModelPath ) : null;
		gun.Burst = [.. w.Burst];
		gun.AttackSound = null;
		gun.FireSound = Sound( w.Sound, w.SoundVolumeDb );
		gun.FirePitch = w.SoundPitch;
		gun.FireRandomPitch = w.SoundRandomPitch;
		gun.MagazinePitchOffset = w.MagazinePitchOffset ?? -1;
		gun.DryFireSound = Sound( CrueltySquadWeapons.EmptySound );

		// The gun as it lies in the world: hidden while held.
		var dropped = new GameObject( root, true, "dropped" );
		var model = LoadModel( CrueltySquadWeapons.WorldModelPath( w ) );
		dropped.AddComponent<ModelRenderer>().Model = model;
		dropped.AddComponent<ModelCollider>().Model = model;
		gun.Dropped = dropped;
		dropped.AddComponent<CrueltySquadGunAmmo>().Gun = gun;

		root.AddComponent<Rigidbody>();

		// Loose in the world it falls and settles like the game's pickups, out of the physics engine's hands.
		root.AddComponent<CrueltySquadDroppedGun>();
	}
}

/// <summary>The third-person weapon model; the engine's presentation is enough.</summary>
public sealed class CrueltySquadWorldModel : BaseWeaponModel
{
}
