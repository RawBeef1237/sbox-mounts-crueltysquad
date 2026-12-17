using System;

namespace CrueltySquad;

/// <summary>
/// The green half of Levels/strobe.gd (Bonus4's flashing lights): every sixth physics tick (the game runs physics at
/// 30 Hz) the light turns green at energy 3 + 3 sin(t / 100). The other five ticks it's a negative white light, which
/// s&box can't draw, so that darkening is baked into the level's lightmaps instead.
/// </summary>
public sealed partial class CrueltySquadStrobe : Component
{
	[Property] public PointLight Light { get; set; }

	double _time;
	int _tick;

	protected override void OnUpdate()
	{
		if ( !Light.IsValid() )
			return;
		_time += Time.Delta;
		while ( _time >= 1 / 30.0 )
		{
			_time -= 1 / 30.0;
			_tick++;
		}
		var on = _tick % 6 == 0;
		Light.Enabled = on;
		if ( on )
			Light.LightColor = new Color( 0, 1, 0 ) * (3 + MathF.Sin( _tick * 0.01f ) * 3);
	}
}
