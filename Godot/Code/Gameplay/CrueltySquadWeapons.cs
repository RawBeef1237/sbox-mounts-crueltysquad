using System.Linq;
namespace CrueltySquad;

/// <summary>
/// Inventory classes, numbered as the engine's weapon slots are across the official mounts (melee 0, sidearm 1,
/// primary 2, shotgun or precision 3, explosive 4, equipment 5), so the toolbar groups them the same way.
/// </summary>
public enum CrueltySquadWeaponClass { Melee = 0, Sidearm = 1, Primary = 2, ShotgunOrPrecision = 3, Explosive = 4, Equipment = 5 }

/// <summary>
/// One Cruelty Squad weapon as the game's player weapon script (Scripts/weapon.gd) and rig (Entities/Weapon.tscn) set it
/// up: its meshes on the rig, its animations, its fire sound, and the numbers its fire function uses. Angles are in
/// radians and times in seconds, as in the game.
/// </summary>
public sealed record CrueltySquadWeaponInfo
{
	/// <summary>The game's weapon index (weapon.gd's W_* enum).</summary>
	public int Index { get; init; }
	public string Id { get; init; }
	public string Title { get; init; }
	public CrueltySquadWeaponClass Class { get; init; }

	/// <summary>The game's weapon button picture (Textures/Menu/Weapon_Buttons), the toolbar icon.</summary>
	public string Icon { get; init; }

	/// <summary>MeshInstance names on the rig that make up the weapon.</summary>
	public string[] Parts { get; init; }

	/// <summary>One of <see cref="Parts"/> the gun spins about its parent node (the Bolt ACR's cylinder), drawn on its own in first person.</summary>
	public string SpinPart { get; init; }

	/// <summary>
	/// The size of the flechette its rounds leave stuck in walls (weapon.gd's DECALS list: Entities/Decals/Flechette.tscn
	/// for the Balotelli, the AS15 and the Stern M17, three times as big for the Stern AWS), or 0 for none.
	/// </summary>
	/// <summary>
	/// The casing it throws out (weapon.gd's SHELLS list), or null: caseless rounds (the X20 and MCR), the BAG-82 and the
	/// nailer throw none.
	/// </summary>
	public string ShellScene => Id switch
	{
		"shotgun" or "autoshotgun" or "shock" => CrueltySquadMount.ShellScenes[1],
		"sniper" => CrueltySquadMount.ShellScenes[2],
		"ar" or "mkr" or "vag72" or "nailer" or "radgun" or "bore" or "tranq" or "flamethrower" or "light" => null,
		"dna" => CrueltySquadMount.ShellScenes[3],
		_ => CrueltySquadMount.ShellScenes[0],
	};

	/// <summary>Seconds after the shot the casing comes out: when the Balotelli is pumped and the bolt guns are worked.</summary>
	public float ShellDelay => Id switch
	{
		"shotgun" => 0.5f,
		"mauser" => 0.7f,
		"sniper" => 1.0f,
		_ => 0,
	};

	/// <summary>The revolver keeps its empties and drops them all when reloaded.</summary>
	public bool ShellsOnReload => Id == "nambu";

	public float FlechetteScale => Id switch
	{
		"shotgun" or "autoshotgun" or "steyr" or "shock" => 1,
		"sniper" => 3,
		_ => 0,
	};

	/// <summary>
	/// How the player model carries it (a <see cref="WeaponHolds"/> name, picking the citizen's pistol, SMG, rifle or
	/// shotgun animations): handguns one-handed, the SMGs as SMGs, shotguns as shotguns, everything long as a rifle.
	/// </summary>
	public string HoldType => Id switch
	{
		"pistol" or "nambu" or "zippy" or "vag72" or "nailer" or "dna" or "shock" or "tranq" => WeaponHolds.Pistol,
		"baton" => WeaponHolds.Melee,
		"rl" => WeaponHolds.Shoulder,
		"gas" => WeaponHolds.Shotgun,
		"smg" or "silenced_smg" => WeaponHolds.Smg,
		"shotgun" or "autoshotgun" => WeaponHolds.Shotgun,
		_ => WeaponHolds.Rifle,
	};

	public string IdleAnimation { get; init; }
	public string FireAnimation { get; init; }

	/// <summary>Played once the fire animation ends while the next shot is still waiting (shotgun pump, sniper bolt).</summary>
	public string CycleAnimation { get; init; }
	public float CycleRate { get; init; } = 1;
	public string CycleSound { get; init; }
	public float CycleSoundPitch { get; init; } = 1;
	public float CycleSoundDelay { get; init; }

	public string Sound { get; init; }
	public float SoundVolumeDb { get; init; }
	public float SoundPitch { get; init; } = 1;

	/// <summary>The game's random pitch streams (AudioStreamRandomPitch, ±10%).</summary>
	public bool SoundRandomPitch { get; init; }

	/// <summary>The game pitches most shots by how full the magazine is: pitch × (rounds / magazine + offset).</summary>
	public float? MagazinePitchOffset { get; init; } = 0.4f;

	public float Damage { get; init; }
	public int Pellets { get; init; } = 1;

	/// <summary>Each pellet's random deflection (± on both axes) for shotguns.</summary>
	public float PelletSpread { get; init; }

	/// <summary>The weapon's timer between shots.</summary>
	public float Delay { get; init; }
	public bool Automatic { get; init; }

	/// <summary>Extra rounds of a burst and the time after the first each one fires (AR, BN-99).</summary>
	public float[] Burst { get; init; } = [];

	public int Magazine { get; init; }
	public int MaxAmmo { get; init; }
	public float ReloadTime { get; init; } = 2;

	/// <summary>Added to the weapon's recoil per shot; each shot deflects up to ± recoil, which eases back to 0 at 4/s.</summary>
	public float RecoilPerShot { get; init; }

	/// <summary>How far each shot tips the view up (the game takes it off the camera's pitch).</summary>
	public float Kick { get; init; }

	/// <summary>The kick is rand_range(0, Kick) a shot rather than all of it (the Lux).</summary>
	public bool RandomKick { get; init; }

	/// <summary>Each shot rolls the gun to a random ± this many radians (player_weapon.rotation.z), easing back at once.</summary>
	public float ShotRoll { get; init; }

	/// <summary>
	/// Whether a mesh on the rig is one of the weapon's: by its node name, or, for one whose name others share (the Lux's
	/// green dot, a plain "MeshInstance"), by the end of its path on the rig ("LIGHT/MeshInstance").
	/// </summary>
	public bool HasPart( Godot.SkinnedPart part ) => Parts.Contains( part.Node )
		|| Parts.Any( p => p.Contains( '/' ) && (part.Part.Source?.EndsWith( "/" + p, System.StringComparison.Ordinal ) ?? false) );

	/// <summary>
	/// Seconds between pulling the trigger and the shot going off, with the fire animation playing from the pull (the
	/// New Safety M62's nambu(): the shot, flash and kick come in nambu_fire() half a second later).
	/// </summary>
	public float FireDelay { get; init; }
}

/// <summary>The weapons the mount can make into s&box weapons so far: the game's hitscan guns.</summary>
public static class CrueltySquadWeapons
{
	const string Pistol = "Sfx/WeaponsPickups/Pistol/pistol_silenced_fire_1.wav";
	const string Revolver = "Sfx/WeaponsPickups/revolver_fire.wav";
	const string Shotgun = "Sfx/WeaponsPickups/Shotgun/shotgun_fire.wav";
	const string Pump = "Sfx/WeaponsPickups/Shotgun/shotgun_pump.wav";
	const string Vag = "Sfx/vag.wav";

	public static readonly CrueltySquadWeaponInfo[] All =
	[
		new()
		{
			Index = 0, Id = "pistol", Class = CrueltySquadWeaponClass.Sidearm, Icon = "Textures/Menu/Weapon_Buttons/Pistol.png", Title = "Parasonic D2 Silenced Pistol", Parts = ["Pistol"],
			IdleAnimation = "Pistol_Idle", FireAnimation = "Pistol_Fire", Sound = Pistol,
			Damage = 20, Delay = 0.07f, Magazine = 12, MaxAmmo = 100, Kick = 0.01f,
		},
		new()
		{
			Index = 1, Id = "smg", Class = CrueltySquadWeaponClass.Primary, Icon = "Textures/Menu/Weapon_Buttons/SMG.png", Title = "K&H R5", Parts = ["SMG"],
			IdleAnimation = "SMG_Idle", FireAnimation = "SMG_Fire", Sound = "Sfx/WeaponsPickups/SMG/SMG_fire_1.wav", SoundPitch = 0.84f,
			Damage = 20, Delay = 0.07f, Automatic = true, Magazine = 30, MaxAmmo = 150, RecoilPerShot = 0.02f, Kick = 0.01f,
		},
		new()
		{
			Index = 4, Id = "shotgun", Class = CrueltySquadWeaponClass.ShotgunOrPrecision, Icon = "Textures/Menu/Weapon_Buttons/Shotgun.png", Title = "Balotelli Hypernova", Parts = ["Shotgun", "Shotgun_Pump"],
			IdleAnimation = "Shotgun_Idle", FireAnimation = "Shotgun_Fire",
			CycleAnimation = "Shotgun_Reload", CycleRate = 0.6f, CycleSound = Pump, CycleSoundPitch = 0.74f,
			Sound = Shotgun, SoundVolumeDb = -6.192f,
			Damage = 20, Pellets = 12, PelletSpread = 0.05f, Delay = 0.7f, Magazine = 5, MaxAmmo = 50, ReloadTime = 1, Kick = 0.1f,
		},
		new()
		{
			// rocket_launcher(): a rocket (Missile_Kinematic.tscn) straight ahead at 30 m/s; no hitscan, no flash.
			Index = 5, Id = "rl", Class = CrueltySquadWeaponClass.Explosive, Icon = "Textures/Menu/Weapon_Buttons/RL.png", Title = "Security Systems Anti-Armor Device", Parts = ["Rocket_Launcher"],
			IdleAnimation = "Rocket_Launcher_Idle", FireAnimation = "Rocket_Launcher_Fire", Sound = "Sfx/WeaponsPickups/Rocket launcher/rocketlauncher_fire.wav", MagazinePitchOffset = null,
			Damage = 0, Delay = 0.7f, Magazine = 1, MaxAmmo = 5, ReloadTime = 3,
		},
		new()
		{
			// gas(): a gas grenade (Grenade.tscn) at 60 m/s along the aim, one every 3 s; no hitscan, no flash.
			Index = 10, Id = "gas", Class = CrueltySquadWeaponClass.Explosive, Icon = "Textures/Menu/Weapon_Buttons/Gas_Launcher.png", Title = "Riot Pacifier", Parts = ["Gas", "Gas_Barrel", "Gas_Shell", "Gas_Grenade"],
			IdleAnimation = "Gas_Idle", FireAnimation = "Gas_Fire", Sound = "Sfx/WeaponsPickups/Rocket launcher/rocketlauncher_fire.wav", MagazinePitchOffset = null,
			Damage = 0, Delay = 3, Magazine = 5, MaxAmmo = 10,
		},
		new()
		{
			Index = 6, Id = "sniper", Class = CrueltySquadWeaponClass.ShotgunOrPrecision, Icon = "Textures/Menu/Weapon_Buttons/Sniper.png", Title = "Stern AWS 3000", Parts = ["Sniper", "Sniper_Barrel", "Sniper_Bolt"],
			IdleAnimation = "Sniper_Idle", FireAnimation = "Sniper_Fire",
			CycleAnimation = "Sniper_Bolt", CycleSound = Pump, CycleSoundPitch = 0.4f, CycleSoundDelay = 0.4f,
			Sound = "Sfx/427598__michorvath__ar15-pistol-shot.wav", SoundPitch = 0.3f, MagazinePitchOffset = null,
			Damage = 100, Delay = 1.5f, Magazine = 4, MaxAmmo = 20, ReloadTime = 1.5f, Kick = 0.1f,
		},
		new()
		{
			Index = 7, Id = "ar", Class = CrueltySquadWeaponClass.Primary, Icon = "Textures/Menu/Weapon_Buttons/AR.png", Title = "K&H X20", Parts = ["AR"],
			IdleAnimation = "AR_Idle", FireAnimation = "AR_Fire", Sound = "Sfx/WeaponsPickups/AR/AR_fire.wav", SoundVolumeDb = 5.117f, SoundPitch = 1.45f,
			Damage = 20, Delay = 0.2f, Burst = [0.05f, 0.1f], Magazine = 45, MaxAmmo = 135, RecoilPerShot = 0.01f, Kick = 0.01f,
		},
		new()
		{
			Index = 8, Id = "silenced_smg", Class = CrueltySquadWeaponClass.Primary, Icon = "Textures/Menu/Weapon_Buttons/S_SMG.png", Title = "Minato M9", Parts = ["S_SMG"],
			IdleAnimation = "S_SMG_idle", FireAnimation = "S_SMG_fire", Sound = "Sfx/WeaponsPickups/S_SMG/fire.wav", SoundVolumeDb = 3.529f, SoundPitch = 0.95f,
			Damage = 20, Delay = 0.03f, Automatic = true, Magazine = 25, MaxAmmo = 150, RecoilPerShot = 0.01f, Kick = 0.01f,
		},
		new()
		{
			Index = 9, Id = "nambu", Class = CrueltySquadWeaponClass.Sidearm, Icon = "Textures/Menu/Weapon_Buttons/Nambu.png", Title = "New Safety M62", Parts = ["Cube", "Cube001", "Cylinder", "Cylinder001"],
			IdleAnimation = "Nambu_Idle", FireAnimation = "Nambu_Fire", Sound = Revolver,
			Damage = 60, Delay = 1, Magazine = 5, MaxAmmo = 25, Kick = 0.1f, FireDelay = 0.5f,
		},
		new()
		{
			Index = 11, Id = "mg3", Class = CrueltySquadWeaponClass.Primary, Icon = "Textures/Menu/Weapon_Buttons/MG3.png", Title = "AMG4", Parts = ["MG3"],
			IdleAnimation = "MG3_Idle", FireAnimation = "MG3_Fire", Sound = "Sfx/mg42.wav", SoundVolumeDb = 0.791f, MagazinePitchOffset = null,
			Damage = 20, Delay = 0.04f, Automatic = true, Magazine = 150, MaxAmmo = 150, RecoilPerShot = 0.001f, Kick = 0.005f,
		},
		new()
		{
			Index = 12, Id = "autoshotgun", Class = CrueltySquadWeaponClass.ShotgunOrPrecision, Icon = "Textures/Menu/Weapon_Buttons/Autoshotgun.png", Title = "Precise Industries AS15", Parts = ["Cube002"],
			IdleAnimation = "Autoshotgun_Idle", FireAnimation = "Autoshotgun_Fire", Sound = Shotgun, SoundVolumeDb = -6.192f, MagazinePitchOffset = null,
			Damage = 15, Pellets = 12, PelletSpread = 0.05f, Delay = 0.15f, Automatic = true, Magazine = 10, MaxAmmo = 50, Kick = 0.05f,
		},
		new()
		{
			Index = 13, Id = "mauser", Class = CrueltySquadWeaponClass.ShotgunOrPrecision, Icon = "Textures/Menu/Weapon_Buttons/Mauser.png", Title = "Mowzer SP99", Parts = ["Cube003", "Cylinder002"],
			IdleAnimation = "Mauser_Idle", FireAnimation = "Mauser_Fire", Sound = Pistol, MagazinePitchOffset = 0,
			Damage = 60, Delay = 1, Magazine = 3, MaxAmmo = 9, Kick = 0.05f,
		},
		new()
		{
			Index = 15, Id = "mkr", Class = CrueltySquadWeaponClass.Primary, Icon = "Textures/Menu/Weapon_Buttons/MKR.png", Title = "Spectacular Dynamics MCR Carbine", Parts = ["MKR"],
			IdleAnimation = "AR_Idle", FireAnimation = "AR_Fire", Sound = Revolver,
			Damage = 10, Delay = 0.03f, Automatic = true, Magazine = 50, MaxAmmo = 100, RecoilPerShot = 0.01f, Kick = 0.005f,
		},
		new()
		{
			// zippy(): one pull in three fires (and hits twice: do_damage is called twice), one in three goes off in your hand
			// (5 damage to you and a hard kick, no shot), one in three does nothing. No muzzle flash, only the light.
			Index = 18, Id = "zippy", Class = CrueltySquadWeaponClass.Sidearm, Icon = "Textures/Menu/Weapon_Buttons/zippy.png", Title = "Zippy 3000", Parts = ["Zippy"],
			IdleAnimation = "Pistol_Idle", FireAnimation = "Pistol_Fire", Sound = Revolver,
			Damage = 20, Delay = 0.07f, Magazine = 10, MaxAmmo = 200, RecoilPerShot = 0.01f, Kick = 0.01f,
		},
		new()
		{
			Index = 19, Id = "an94", Class = CrueltySquadWeaponClass.Primary, Icon = "Textures/Menu/Weapon_Buttons/AN94.png", Title = "BN-99", Parts = ["AN94"],
			IdleAnimation = "AR_Idle", FireAnimation = "AR_Fire", Sound = Vag, SoundRandomPitch = true, MagazinePitchOffset = null,
			Damage = 25, Delay = 0.15f, Burst = [0.04f], Magazine = 30, MaxAmmo = 90, RecoilPerShot = 0.01f, Kick = 0.01f,
		},
		new()
		{
			Index = 20, Id = "vag72", Class = CrueltySquadWeaponClass.Sidearm, Icon = "Textures/Menu/Weapon_Buttons/vag72.png", Title = "BAG-82", Parts = ["Vag72"],
			IdleAnimation = "Pistol_Idle", FireAnimation = "Pistol_Fire", Sound = Vag, SoundRandomPitch = true, MagazinePitchOffset = null,
			Damage = 30, Delay = 0.07f, Magazine = 24, MaxAmmo = 72, Kick = 0.01f,
		},
		new()
		{
			Index = 21, Id = "steyr", Class = CrueltySquadWeaponClass.Primary, Icon = "Textures/Menu/Weapon_Buttons/steyr.png", Title = "Stern M17", Parts = ["STEYR"],
			IdleAnimation = "AR_Idle", FireAnimation = "AR_Fire", Sound = "Sfx/WeaponsPickups/steyr.wav", MagazinePitchOffset = null,
			Damage = 17, Delay = 0.2f, Automatic = true, Magazine = 24, MaxAmmo = 72, Kick = 0.005f,
		},
		new()
		{
			// shock(): a semi-automatic shotgun held like a pistol: 40 pellets of 20 each in ±0.1 rad, a flechette where each
			// lands, and a kick of 0.3 rad (three times the Balotelli's).
			Index = 27, Id = "shock", Class = CrueltySquadWeaponClass.ShotgunOrPrecision, Icon = "Textures/Menu/Weapon_Buttons/shockwave.png",
			Title = "Raymond Shocktroop Tactical", Parts = ["Shockwave"],
			IdleAnimation = "Pistol_Idle", FireAnimation = "Pistol_Fire", Sound = Shotgun, SoundVolumeDb = -6.192f,
			Damage = 20, Pellets = 40, PelletSpread = 0.1f, Delay = 0.01f, Magazine = 5, MaxAmmo = 20, Kick = 0.3f,
		},
		new()
		{
			// flamethrower(): no bullet. Every 0.025 s, while there's fuel, a ball of fire (CrueltySquadFire) from the
			// muzzle at 40 m/s plus your own speed. 250 in the tank and no reserve. FT_Sound (flamethrower.wav, which
			// doesn't loop) starts again whenever it's finished while the trigger's held, and stops when it's let go.
			// No animation (AR_Idle for both), no flash, no shell.
			Index = 24, Id = "flamethrower", Class = CrueltySquadWeaponClass.Primary, Icon = "Textures/Menu/Weapon_Buttons/flamethrower.png",
			Title = "RPO-80 Sanitization System", Parts = ["FLAMETHROWER"],
			IdleAnimation = "AR_Idle", FireAnimation = "AR_Idle", Sound = "Sfx/WeaponsPickups/flamethrower.wav", MagazinePitchOffset = null,
			Damage = 0, Delay = 0.025f, Automatic = true, Magazine = 250, MaxAmmo = 0,
		},
		new()
		{
			// tranq(): no bullet. A tranquilizer dart (tranquilizer_dart.tscn on Grenade.gd, tranq) leaves at 90 m/s,
			// falls at 22 m/s² and is gone on whatever it touches; a body it hits is out cold 2 s later
			// (EnemyHandler's tranqtimer), seen or not. One in the gun, five spare; quiet (no alert), no flash, no
			// shell. Dart_Sound: dartgun.wav at -1.725 dB, pitch 1.32 give or take 10% (AudioStreamRandomPitch).
			Index = 2, Id = "tranq", Class = CrueltySquadWeaponClass.Sidearm, Icon = "Textures/Menu/Weapon_Buttons/tranq.png",
			Title = "SNOOZEFEST Animal Control Pistol", Parts = ["Dartgun"],
			IdleAnimation = "Pistol_Idle", FireAnimation = "Pistol_Fire", Sound = "Sfx/WeaponsPickups/dartgun.wav", SoundVolumeDb = -1.725f,
			SoundPitch = 1.32f, SoundRandomPitch = true, MagazinePitchOffset = null,
			Damage = 0, Delay = 0.05f, Magazine = 1, MaxAmmo = 5,
		},
		new()
		{
			// bore(): no ammo; each shot costs the shooter 10 health instead. Once every 2 s it lets loose a bore
			// (New_Bore.tscn on Grenade.gd) at 30 m/s that falls at 5 m/s², bounces off walls, homes in on the first head
			// that comes within 2.24 m, and drills into it until the head pops (CrueltySquadBore). No hitscan, no flash.
			Index = 14, Id = "bore", Class = CrueltySquadWeaponClass.Explosive, Icon = "Textures/Menu/Weapon_Buttons/Bore.png",
			Title = "Security Systems Cerebral Bore", Parts = ["bore"],
			IdleAnimation = "Bore_Idle", FireAnimation = "Bore_Idle", Sound = Shotgun, SoundVolumeDb = -6.192f, MagazinePitchOffset = null,
			Damage = 0, Delay = 2, Magazine = 0, MaxAmmo = 0,
		},
		new()
		{
			// radiator(): no ammo, no reloading. Holding the trigger spins the cylinder up; once it's turning fast enough it
			// lets off a burst every 0.8 s: 50 to everything in a 7 m beam ahead (through walls) and six lingering
			// radiation clouds 4-9 m out that hurt anyone in them, the holder included (CrueltySquadWeapon.Radiator).
			Index = 16, Id = "radgun", Class = CrueltySquadWeaponClass.Primary, Icon = "Textures/Menu/Weapon_Buttons/radgun.png", Title = "Bolt ACR",
			Parts = ["RADGUN", "cylinder"], SpinPart = "cylinder",
			IdleAnimation = "AR_Idle", FireAnimation = "AR_Idle", MagazinePitchOffset = null,
			Damage = 50, Delay = 0.8f, Magazine = 0, MaxAmmo = 0,
		},
		new()
		{
			// blackjack(): press to raise it (Baton_Fire), hold at least 0.4 s, let go to strike (Baton_Fire2 at 1.5×);
			// letting go sooner lowers it again. No damage: it knocks people out (CrueltySquadWeapon.Baton).
			Index = 3, Id = "baton", Class = CrueltySquadWeaponClass.Melee, Icon = "Textures/Menu/Weapon_Buttons/baton.png", Title = "Expandable Baton", Parts = ["Cylinder003"],
			IdleAnimation = "Baton_Idle", FireAnimation = "Baton_Fire", MagazinePitchOffset = null,
			Damage = 0, Delay = 0.4f, Magazine = 0, MaxAmmo = 0,
		},
		new()
		{
			// cancer(): no damage at all; whoever it hits (unarmoured) is turned inside out into tumours (Scramble).
			Index = 22, Id = "dna", Class = CrueltySquadWeaponClass.Sidearm, Icon = "Textures/Menu/Weapon_Buttons/dna.png", Title = "Parasonic C3 DNA Scrambler", Parts = ["Dna"],
			IdleAnimation = "Pistol_Idle", FireAnimation = "Pistol_Fire", Sound = "Sfx/WeaponsPickups/flamethrower.wav", MagazinePitchOffset = null,
			Damage = 0, Delay = 0.2f, Magazine = 6, MaxAmmo = 18, Kick = 0.01f,
		},
		new()
		{
			Index = 26, Id = "nailer", Class = CrueltySquadWeaponClass.Sidearm, Icon = "Textures/Menu/Weapon_Buttons/nailer.png", Title = "Parasonic MP-1 Nailer", Parts = ["Nailer"],
			IdleAnimation = "Pistol_Idle", FireAnimation = "Pistol_Fire", Sound = Pistol, SoundPitch = 3.59f, MagazinePitchOffset = null,
			Damage = 10, Delay = 0.01f, Automatic = true, Magazine = 100, MaxAmmo = 200, RecoilPerShot = 0.002f, Kick = 0.001f,
		},
		new()
		{
			// light(): no bullet. Every 0.1 s while the trigger's held, a ball of light (Light_Bullet.tscn on
			// MissileKinematic.gd, piercing) leaves the gun's LIGHT/Position3D at 60 m/s for the point 55 m out on the aim
			// (Front_Pos_Helper), and does 150 through armour to each body in its way, up to ten (CrueltySquadLightBullet).
			// Each shot tips the view up by 0-0.03 rad and rolls the gun ±0.1 rad. Its animations are "Nogun", which the
			// rig doesn't have, so the gun holds still; no flash, no shell. Light_Sound: lightgun.wav.
			Index = 28, Id = "light", Class = CrueltySquadWeaponClass.Primary, Icon = "Textures/Menu/Weapon_Buttons/light.png",
			Title = "Abscess Ironworks Lux ff374f727ce9d6d6e93be0793733c321", Parts = ["LIGHT", "LIGHT/MeshInstance"],
			Sound = "Sfx/lightgun.wav", MagazinePitchOffset = null,
			Damage = 0, Delay = 0.1f, Automatic = true, Magazine = 30, MaxAmmo = 90, Kick = 0.03f, RandomKick = true, ShotRoll = 0.1f,
		},
	];

	/// <summary>The arms every view model shows.</summary>
	public static readonly string[] Arms = ["Left_Arm", "Right_Arm"];

	public const string RigScene = "Entities/Weapon.tscn";
	public const string ReloadSound = "Sfx/WeaponsPickups/generic_reload.wav";
	public const string EmptySound = "Sfx/UI/UI_selection.wav";

	public static string ViewModelPath( CrueltySquadWeaponInfo w ) => $"weapons/{w.Id}/{w.Id}_view.vmdl";
	public static string SpinModelPath( CrueltySquadWeaponInfo w ) => $"weapons/{w.Id}/{w.Id}_spin.vmdl";

	/// <summary>The weapon's button picture as a texture resource (a .png name goes to the image loader, which can't read the mount).</summary>
	public static string IconPath( CrueltySquadWeaponInfo w ) => $"weapons/icons/{w.Id}.vtex";
	public static string WorldModelPath( CrueltySquadWeaponInfo w ) => $"weapons/{w.Id}/{w.Id}.vmdl";
	public static string ViewPrefabPath( CrueltySquadWeaponInfo w ) => $"weapons/{w.Id}/{w.Id}_view.prefab";
	public static string WorldPrefabPath( CrueltySquadWeaponInfo w ) => $"weapons/{w.Id}/{w.Id}_world.prefab";
	public static string WeaponPrefabPath( CrueltySquadWeaponInfo w ) => $"weapons/{w.Id}.prefab";
}
