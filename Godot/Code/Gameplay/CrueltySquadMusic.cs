using System;

namespace CrueltySquad;

/// <summary>
/// A Cruelty Squad level's music, played the way the Quake mount plays a map's CD track (MapMusic): a component on the
/// level's own networked object, whose track the host chooses and every client hears. It plays the track's sound file
/// as it is (the game's songs are loaded looping): heard where you are, with no position, falloff, doppler or reverb,
/// on s&box's Music mixer (so its music volume applies), from when the level is enabled until it goes.
/// </summary>
[Hide]
public sealed partial class CrueltySquadMusic : Component
{
	/// <summary>The track's sound file, e.g. mount://crueltysquad/Sfx/Music/space.ogg.vsnd.</summary>
	[Property, Sync( SyncFlags.FromHost ), Change( nameof( OnTrackChanged ) )] public string Track { get; set; }

	/// <summary>The Music bus's volume on top of s&box's music volume, in decibels (Night_Cycle's darkness takes it down to -80).</summary>
	public float VolumeDb { get; set; }

	float Volume => VolumeDb <= -80 ? 0 : MathF.Pow( 10, VolumeDb / 20 );

	SoundHandle _playback;
	bool _started;

	/// <summary>
	/// The one track playing. Levels are built in a scene of their own that's thrown away once saved; a track started
	/// there would never be stopped and would play alongside the level's own, out of step (doubled, heavy bass). So it
	/// starts only once the level runs (OnStart), and a new one always ends the last.
	/// </summary>
	static SoundHandle s_playing;

	protected override void OnStart()
	{
		_started = true;
		Play( Track );
	}

	protected override void OnEnabled()
	{
		if ( _started )
			Play( Track );
	}

	/// <summary>Changes the level's track, for everyone (on the host).</summary>
	public void SelectTrack( string track )
	{
		if ( Networking.IsHost && Track != track )
			Track = track;
	}

	void OnTrackChanged( string previous, string current )
	{
		if ( _started )
			Play( current );
	}

	internal void Play( string track )
	{
		if ( Application.IsHeadless || Scene.IsEditor || !Active )
			return;
		_playback?.Stop();
		s_playing?.Stop();
		_playback = PlayNonSpatial( track );
		s_playing = _playback;
		if ( _playback is null )
			return;
		_playback.ReverbEnabled = false;
		_playback.TargetMixer = Sandbox.Audio.Mixer.FindMixerByName( "Music" ) ?? Sandbox.Audio.Mixer.Default;
		_playback.Volume = Volume;
	}

	static SoundHandle PlayNonSpatial( string path )
	{
		if ( Application.IsHeadless || string.IsNullOrEmpty( path ) || SoundFile.Load( path ) is not { } file )
			return null;
		var sound = Sound.PlayFile( file );
		if ( !sound.IsValid() )
			return null;
		sound.ListenLocal = true;
		sound.SpacialBlend = 0;
		sound.DopplerScale = 0;
		sound.DistanceAttenuation = false;
		return sound;
	}

	protected override void OnUpdate()
	{
		if ( _playback is not null && _playback.IsValid() )
			_playback.Volume = Volume;
	}

	protected override void OnDisabled()
	{
		_playback?.Stop();
		if ( s_playing == _playback )
			s_playing = null;
		_playback = null;
	}
}
