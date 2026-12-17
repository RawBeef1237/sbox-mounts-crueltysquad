using CrueltySquad.Godot;

namespace CrueltySquad;

/// <summary>
/// The physics surfaces Cruelty Squad levels are made of, one per kind of material (glass, metal, wood...). Each takes
/// a copy of the engine surface of that kind (setting it as a base surface throws on a runtime surface), with its bullet impacts, decals, collision sounds and friction, but
/// keeps the game's footsteps: one sound on every floor (Sfx/wood01.wav at a random pitch), with no jump or landing
/// sound.
/// </summary>
sealed class CrueltySquadSurfaceLoader( string kind ) : ResourceLoader<CrueltySquadMount>
{
	/// <summary>The default kind keeps the original path, so scenes saved with it still find it.</summary>
	public static string PathFor( string kind ) => kind == MaterialSurfaces.Default ? "surfaces/crueltysquad.surface" : $"surfaces/crueltysquad_{kind}.surface";

	protected override object Load()
	{
		var engine = Surface.FindByName( kind );
		var footstep = Host.LoadSoundResource( CrueltySquadSoundLoader.Footstep );
		var sounds = engine?.SoundCollection;

		// Bullets leave the game's bullet hole and make its hit sound on everything but water.
		var prefabs = engine?.PrefabCollection ?? default;
		var bullet = sounds?.Bullet;
		if ( kind != "water" )
		{
			prefabs.BulletImpactDecal = GameObject.GetPrefab( $"mount://{Host.Ident}/{CrueltySquadMount.BulletHolePrefab}" ) ?? prefabs.BulletImpactDecal;
			bullet = Host.LoadSoundResource( CrueltySquadMount.BulletHitSound ) ?? bullet;
		}

		var surface = new Surface
		{
			Description = $"Cruelty Squad {kind} surface",
			Friction = engine?.Friction ?? 1,
			Elasticity = engine?.Elasticity ?? 0.1f,
			Density = engine?.Density ?? 1000,
			AudioSurface = engine?.AudioSurface ?? AudioSurface.Concrete,
			ImpactEffects = engine?.ImpactEffects ?? default,
			PrefabCollection = prefabs,
			Tags = $"crueltysquad {kind}",
			SoundCollection = new()
			{
				FootLeft = footstep,
				FootRight = footstep,
				FootLand = footstep,
				Bullet = bullet,
				ImpactHard = sounds?.ImpactHard,
				ImpactSoft = sounds?.ImpactSoft,
				ScrapeRough = sounds?.ScrapeRough,
				ScrapeSmooth = sounds?.ScrapeSmooth,
				Break = sounds?.Break,
			},
		};

		return surface;
	}
}

/// <summary>A .sound resource wrapping one of the game's sound files, so surfaces and scenes can refer to it by path.</summary>
sealed class CrueltySquadSoundLoader( string gamePath, float volume, float minPitch = 1, float maxPitch = 1 ) : ResourceLoader<CrueltySquadMount>
{
	public const string Footstep = "sounds/crueltysquad/footstep.sound";

	protected override object Load()
	{
		var file = SoundFile.Load( $"mount://{Host.Ident}/{gamePath}.vsnd" );
		if ( file is null )
			return null;

		return new SoundEvent
		{
			Sounds = [file],
			Volume = volume,
			Doppler = false, // the game has no doppler; with it on, music and ambience warp in pitch as you move
			Pitch = new RangedFloat( minPitch, maxPitch ),
			DistanceAttenuation = true,
			Distance = 800,
			OcclusionEnabled = false,
			ReverbEnabled = false,
		};
	}
}
