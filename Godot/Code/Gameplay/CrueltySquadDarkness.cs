using System;
using System.Collections.Generic;
using System.Linq;
using CrueltySquad.Godot;

namespace CrueltySquad;

/// <summary>
/// Night_Cycle.gd's darkness (the level's sun has darkness on: Paradise). Every physics tick (30 a second), while the
/// player is below -0.5 m (under the street) the Music bus fades towards -80 dB (lerp 0.05) and the sun's energy, the
/// ambient light's energy and the fog's colour go to black (lerp 0.2). Back above, they return the same way until the
/// ambient light is back (is_equal_approx), and the music stops coming back with it, a little short of where it was.
/// While above, the clock's fog colour is put back every 60 ticks.
///
/// The mount bakes the sun and the ambient light into the level's lightmaps and probes, so with them baked their share
/// is taken back out in the shaders (CsqDarkAmbient, CsqDarkSun, CsqDarkSunDir: the sun casts no shadows, so its share
/// is the ambient plus the sun's lambert on each surface); otherwise the sun lights and ambient light are dimmed.
/// </summary>
public sealed partial class CrueltySquadDarkness : Component
{
	const float Tick = 1f / 30;
	const float Below = -0.5f;

	[Property] public Fog Fog { get; set; }
	/// <summary>The environment's own fog colour (init_fog), before the clock darkens it.</summary>
	[Property] public Color FogColor { get; set; }
	[Property] public AmbientLight Ambient { get; set; }
	[Property] public Color AmbientColor { get; set; }

	/// <summary>Whether the sun and ambient are in the lightmaps; then these are their baked share (linear, s&box axes).</summary>
	[Property] public bool Baked { get; set; }
	[Property] public Vector3 BakedAmbient { get; set; }
	[Property] public Vector3 BakedSun { get; set; }
	[Property] public Vector3 SunDirection { get; set; }

	readonly List<(DirectionalLight Light, Color Color)> _suns = [];
	Tonemapping _exposure;
	float _maxExposure;
	float _sun = 1, _ambient = 1, _musicDb;
	Color _fog;
	int _t;
	float _time;

	protected override void OnStart()
	{
		_fog = Fog.IsValid() ? Fog.Color : FogColor;
		foreach ( var light in GameObject.Components.GetAll<DirectionalLight>( FindMode.EverythingInSelfAndDescendants ) )
			_suns.Add( (light, light.LightColor) );
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer )
			return;

		var player = Scene.GetAllComponents<PlayerController>().FirstOrDefault( p => !p.IsProxy );
		_time += Time.Delta;
		var steps = 0;
		while ( _time >= Tick && steps++ < 8 )
		{
			_time -= Tick;
			Step( player.IsValid() && player.WorldPosition.z / SboxSpace.InchesPerMetre < Below );
		}
		if ( _time >= Tick )
			_time = 0;

		Apply( player );
	}

	void Step( bool under )
	{
		if ( under )
		{
			_musicDb = MathX.Lerp( _musicDb, -80, 0.05f, false );
			_sun = MathX.Lerp( _sun, 0, 0.2f, false );
			_ambient = MathX.Lerp( _ambient, 0, 0.2f, false );
			_fog = Color.Lerp( _fog, Color.Black, 0.2f, false );
			return;
		}

		if ( MathF.Abs( _ambient - 1 ) >= 0.00001f )
		{
			_musicDb = MathX.Lerp( _musicDb, 0, 0.05f, false );
			_sun = MathX.Lerp( _sun, 1, 0.2f, false );
			_ambient = MathX.Lerp( _ambient, 1, 0.2f, false );
			_fog = Color.Lerp( _fog, FogColor, 0.2f, false );
		}

		if ( _t % 60 != 0 && _t != 0 )
		{
			_t++;
			return;
		}
		_t++;
		var night = LevelLightBaker.NightCycleLight( DateTime.Now.Hour );
		_fog = new Color( FogColor.r * night, FogColor.g * night, FogColor.b * night );
	}

	void Apply( PlayerController player )
	{
		if ( Fog.IsValid() )
		{
			Fog.Color = _fog;
			if ( Fog.HeightEnabled )
				Fog.HeightColor = _fog.WithAlpha( 1 );
		}

		if ( Ambient.IsValid() )
			Ambient.Color = AmbientColor * _ambient;
		foreach ( var (light, color) in _suns )
			if ( light.IsValid() )
				light.LightColor = color * _sun;

		if ( Baked )
		{
			Scene.RenderAttributes.Set( "CsqDarkAmbient", BakedAmbient * (1 - _ambient) );
			Scene.RenderAttributes.Set( "CsqDarkSun", BakedSun * (1 - _sun) );
			Scene.RenderAttributes.Set( "CsqDarkSunDir", SunDirection );
		}

		foreach ( var music in Scene.GetAllComponents<CrueltySquadMusic>() )
			music.VolumeDb = _musicDb;

		HoldExposure( 1 - _ambient );
	}

	/// <summary>
	/// Godot has no auto exposure here, but s&box cameras often do (the sandbox camera brightens up to 3×), which would lift
	/// the black back up. As it goes dark the camera's exposure is held to its minimum; its own limit is put back after.
	/// </summary>
	void HoldExposure( float dark )
	{
		var tonemapping = Scene.Camera.IsValid() ? Scene.Camera.Components.Get<Tonemapping>() : null;
		if ( _exposure != tonemapping )
		{
			RestoreExposure();
			if ( tonemapping.IsValid() && dark > 0.001f )
			{
				_exposure = tonemapping;
				_maxExposure = tonemapping.MaximumExposure;
			}
		}
		if ( !_exposure.IsValid() )
			return;
		if ( dark <= 0.001f )
		{
			RestoreExposure();
			return;
		}
		_exposure.MaximumExposure = MathX.Lerp( _maxExposure, MathF.Min( _exposure.MinimumExposure, _maxExposure ), dark );
	}

	void RestoreExposure()
	{
		if ( _exposure.IsValid() )
			_exposure.MaximumExposure = _maxExposure;
		_exposure = null;
	}

	protected override void OnDisabled()
	{
		RestoreExposure();
		Scene.RenderAttributes.Set( "CsqDarkAmbient", Vector3.Zero );
		Scene.RenderAttributes.Set( "CsqDarkSun", Vector3.Zero );
	}
}
