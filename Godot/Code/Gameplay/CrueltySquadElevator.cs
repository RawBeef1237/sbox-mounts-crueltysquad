using System;
using System.Collections.Generic;
using System.Linq;
using CrueltySquad.Godot;

namespace CrueltySquad;

/// <summary>
/// A Cruelty Squad elevator (Scripts/Elevator.gd): a platform the player sets moving with Use. It travels at 2 m/s
/// (down at first), through anything in its way, until it touches an elevator stopper (elevator_stopper.gd); there it
/// stops with Elevator_Bell.wav and turns round, so the next use takes it back. Elevator_Move.wav loops while it moves.
///
/// As in Godot, a stopper it already touches when the level starts counts as touched at once: an elevator built resting
/// on its lower stopper rings and turns to go up before anyone uses it.
/// </summary>
public sealed partial class CrueltySquadElevator : Component, Component.IPressable
{
	const float Speed = 2 * SboxSpace.InchesPerMetre;

	/// <summary>The stoppers' volumes, in world space.</summary>
	[Property] public List<BBox> Stoppers { get; set; } = [];

	/// <summary>The elevator's collision bounds, relative to its position.</summary>
	[Property] public BBox LocalBounds { get; set; }

	/// <summary>Where its sounds play from (the entity's origin), relative to its position.</summary>
	[Property] public Vector3 SoundOffset { get; set; }

	[Property] public SoundEvent BellSound { get; set; }
	[Property] public SoundEvent MoveSound { get; set; }

	bool _stopped = true;
	float _direction = -1;
	readonly HashSet<int> _touching = [];
	SoundHandle _move;

	bool IPressable.CanPress( IPressable.Event e ) => true;

	bool IPressable.Press( IPressable.Event e )
	{
		Use();
		return true;
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => new IPressable.Tooltip( "Use", "elevator", "", true, this );

	/// <summary>use(): it moves (again).</summary>
	[Rpc.Broadcast]
	void Use() => _stopped = false;

	protected override void OnFixedUpdate()
	{
		if ( !_stopped )
			WorldPosition += Vector3.Up * _direction * Speed * Time.Delta;

		// body_entered on a stopper: stop(), and turn round.
		var bounds = LocalBounds.Translate( WorldPosition );
		for ( var i = 0; i < Stoppers.Count; i++ )
		{
			var touching = bounds.Overlaps( Stoppers[i] );
			if ( touching && _touching.Add( i ) )
				Stop();
			else if ( !touching )
				_touching.Remove( i );
		}
	}

	void Stop()
	{
		_stopped = true;
		_direction = -_direction;
		if ( BellSound is not null )
			Sound.Play( BellSound, WorldPosition + SoundOffset );
		if ( _move.IsValid() )
			_move.Stop();
		_move = default;
	}

	protected override void OnUpdate()
	{
		if ( _stopped )
			return;

		// if not move_audio.playing: move_audio.play()
		if ( !_move.IsValid() || _move.IsStopped )
		{
			if ( MoveSound is not null )
				_move = Sound.Play( MoveSound, WorldPosition + SoundOffset );
		}
		else
		{
			_move.Position = WorldPosition + SoundOffset;
		}
	}

	protected override void OnDestroy()
	{
		if ( _move.IsValid() )
			_move.Stop();
	}
}
