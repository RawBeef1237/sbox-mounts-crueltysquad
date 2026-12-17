using System;
using System.Collections.Generic;

namespace CrueltySquad;

/// <summary>
/// Reticle.gd's shooter line: when something shoots you, set_shooter_pos() keeps where you were relative to it
/// (your position − theirs, in metres) and the line from the middle of the screen starts 50 times that long, then
/// eases back by a fifth each physics tick (30 a second).
/// </summary>
public static class CrueltySquadReticle
{
	const float Tick = 1 / 30f;
	static readonly Dictionary<GameObject, (Vector3 Away, RealTimeSince Since)> _shots = new();

	/// <summary>Someone at <paramref name="from"/> shot whatever <paramref name="victim"/> is part of.</summary>
	public static void Shot( GameObject victim, Vector3 from )
	{
		if ( !victim.IsValid() )
			return;
		var root = victim.Root;
		if ( !root.Components.GetInDescendantsOrSelf<PlayerController>().IsValid() )
			return;
		_shots[root] = (root.WorldPosition - from, 0);
	}

	/// <summary>The line for <paramref name="player"/>: the offset (inches) and how many pixels a metre of it is.</summary>
	public static bool ShooterLine( GameObject player, out Vector3 away, out float length )
	{
		away = default;
		length = 0;
		if ( !player.IsValid() || !_shots.TryGetValue( player, out var shot ) )
			return false;
		length = 50 * MathF.Pow( 0.8f, shot.Since / Tick );
		if ( length <= 0.05f )
		{
			_shots.Remove( player );
			return false;
		}
		away = shot.Away;
		return true;
	}
}
