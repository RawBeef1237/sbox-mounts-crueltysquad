namespace CrueltySquad;

/// <summary>
/// The kinds of usable door in Cruelty Squad levels. Both are built as the engine's own
/// <see cref="Sandbox.Mapping.Door"/>, which handles use, the interact prompt, movement and networking.
/// </summary>
public enum CrueltySquadDoorKind
{
	/// <summary>An ordinary door (Scripts/Door.gd): swings 90° on a hinge at one end, toggled by use.</summary>
	Swing,

	/// <summary>An elevator door (Scripts/Elevator_Door.gd): slides sideways along its width, closes after 5 seconds.</summary>
	Slide,

	/// <summary>A down door (Scripts/down_door.gd): sinks into the floor by its height, closes after 5 seconds.</summary>
	SlideDown,

	/// <summary>A switch-only down door (Scripts/down_switch_door.gd): only a nearby switch opens it, and it stays open.</summary>
	SwitchOnly,
}
