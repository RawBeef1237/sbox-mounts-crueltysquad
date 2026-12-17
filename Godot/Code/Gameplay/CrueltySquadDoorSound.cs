using System;

namespace CrueltySquad;

/// <summary>
/// The game's door sound for moving doors (elevator and down doors): door_concrete.wav plays over and over while the
/// door moves and stops the moment it's fully open or closed, as Elevator_Door.gd and down_door.gd do. Movement is
/// read from the door itself moving, so it works however the door is driven, on every client.
/// </summary>
public sealed partial class CrueltySquadDoorSound : Component
{
	[Property] public Sandbox.Mapping.Door Door { get; set; }
	[Property] public SoundEvent Sound { get; set; }

	SoundHandle _handle;
	TimeSince _played;
	TimeSince _lastMoved = 10;
	Vector3 _lastPosition;
	Rotation _lastRotation;
	float _duration;

	protected override void OnStart()
	{
		_lastPosition = WorldPosition;
		_lastRotation = WorldRotation;
	}

	/// <summary>How long one play of the sound lasts, once the sound file has loaded (until then, a second).</summary>
	float Duration
	{
		get
		{
			if ( _duration > 0 )
				return _duration;

			try
			{
				var length = Sound?.Sounds?.FirstOrDefault()?.Duration ?? 0;
				if ( length > 0.05f )
					return _duration = length;
			}
			catch ( NullReferenceException )
			{
				// The sound file isn't loaded yet.
			}

			return 1;
		}
	}

	protected override void OnUpdate()
	{
		var moved = (WorldPosition - _lastPosition).Length > 0.001f || _lastRotation.Distance( WorldRotation ) > 0.001f;
		_lastPosition = WorldPosition;
		_lastRotation = WorldRotation;
		if ( moved )
			_lastMoved = 0;

		// A frame or two without movement mid-slide shouldn't cut the sound.
		var moving = _lastMoved < 0.1f;

		if ( moving && Sound is not null )
		{
			if ( !_handle.IsValid() || _played >= Duration )
			{
				_handle = Sandbox.Sound.Play( Sound, WorldPosition );
				_played = 0;
			}
			else
			{
				_handle.Position = WorldPosition;
			}
		}
		else if ( !moving && _handle.IsValid() )
		{
			_handle.Stop();
			_handle = default;
		}
	}

	protected override void OnDisabled()
	{
		if ( _handle.IsValid() )
			_handle.Stop();
	}
}
