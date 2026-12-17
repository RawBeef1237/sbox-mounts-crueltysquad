using Sandbox.Mapping;

namespace CrueltySquad;

/// <summary>
/// A Cruelty Squad wall switch (Switch.gd): using it opens every door inside its volume, with the elevator bell.
/// If no door is there it plays the game's error blip instead.
/// </summary>
public sealed class CrueltySquadSwitch : Component, Component.IPressable
{
	[Property] public List<Door> Doors { get; set; } = [];
	[Property] public SoundEvent PressSound { get; set; }
	[Property] public SoundEvent ErrorSound { get; set; }

	bool IPressable.CanPress( IPressable.Event e ) => true;

	bool IPressable.Press( IPressable.Event e )
	{
		var opened = false;

		foreach ( var door in Doors )
		{
			if ( !door.IsValid() )
				continue;

			if ( door.State is Door.DoorState.Closed or Door.DoorState.Closing )
				door.Open( e.Source?.GameObject );

			opened = true;
		}

		var sound = opened ? PressSound : ErrorSound;
		if ( sound is not null )
			Sound.Play( sound, WorldPosition );

		return true;
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => new IPressable.Tooltip( "Press", "touch_app", "", true, this );
}
