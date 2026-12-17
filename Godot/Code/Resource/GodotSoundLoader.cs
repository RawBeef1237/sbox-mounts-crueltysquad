using CrueltySquad.Godot;

namespace CrueltySquad;

/// <summary>Loads a Godot audio stream (.sample, .oggstr, .mp3str, or raw .wav/.ogg/.mp3) as an s&box sound.</summary>
sealed class GodotSoundLoader( GodotAsset asset ) : ResourceLoader<CrueltySquadMount>
{
	public GodotAsset Asset { get; } = asset;

	protected override object Load()
	{
		var data = Host.Pack.Read( Asset.DataPath );
		if ( data is null )
			return null;

		var sound = GodotSound.Read( Asset.DataPath, data );

		// Honour the game's own loop setting (ambience and machinery loops; one-shots don't). The game's songs always
		// loop, so they're loaded looping, as the Quake mount loads its music tracks.
		var music = Asset.Name.StartsWith( "Sfx/Music/", System.StringComparison.OrdinalIgnoreCase );
		var options = new SoundFile.LoadOptions { Loop = sound.Loops || music };

		return sound.Kind switch
		{
			GodotSoundKind.Ogg => SoundFile.FromOgg( Path, sound.Data, options ),
			GodotSoundKind.Mp3 => SoundFile.FromMp3( Path, sound.Data, options ),
			_ => SoundFile.FromWav( Path, sound.Data, options ),
		};
	}
}
