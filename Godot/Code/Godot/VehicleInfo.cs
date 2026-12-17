using System;

namespace CrueltySquad.Godot;

/// <summary>
/// A drivable vehicle scene (Scripts/new_vehicle.gd: the car and the forklift), read for what driving it needs: where
/// the driver sits, where they get out, the ground probes, its top speed and its engine sound. Positions are in the
/// scene's own space (Godot units and axes).
/// </summary>
public sealed class VehicleInfo
{
	public string ScenePath { get; init; }

	/// <summary>The driver's feet while driving (Car/Player_Pos).</summary>
	public GdVector3 Seat { get; init; }

	/// <summary>The camera the game drives from (Car/Camera, looking down its -Z), and its vertical field of view.</summary>
	public GdTransform Camera { get; init; } = GdMath.Identity;
	public float CameraFov { get; init; } = 70;
	public bool HasCamera { get; init; }

	/// <summary>Where the driver is put when they get out (ExitPos).</summary>
	public GdVector3 Exit { get; init; }

	/// <summary>Start points of the downward ground rays (RayCasts/*) and how far down they reach.</summary>
	public List<GdVector3> GroundProbes { get; } = [];
	public float GroundProbeLength { get; init; } = 1;

	/// <summary>new_vehicle.gd's max_speed (metres a second; 30 unless the scene sets it) and turn_amount.</summary>
	public float MaxSpeed { get; init; } = 30;

	public string EngineSound { get; init; }
	public float EngineVolumeDb { get; init; }
	public float EngineUnitSize { get; init; } = 1;

	/// <summary>The vehicle scenes the mount knows how to drive, with their spawn menu titles.</summary>
	public static readonly (string Path, string Title)[] Drivable =
	[
		("Entities/Vehicles/New_Car.tscn", "Car"),
		("Entities/Vehicles/New_Forklift.tscn", "Forklift"),
	];

	public static bool IsDrivable( string scenePath ) =>
		Drivable.Any( d => d.Path.Equals( GodotPath.Normalize( scenePath ), StringComparison.OrdinalIgnoreCase ) );

	public static VehicleInfo Read( GodotResources resources, string scenePath )
	{
		var nodes = SceneFlattener.Flatten( resources, scenePath );
		if ( nodes.Count == 0 )
			return null;

		var world = new Dictionary<string, GdTransform>();
		foreach ( var node in nodes )
		{
			var parent = node.Parent is not null && world.TryGetValue( node.Parent, out var pw ) ? pw : GdMath.Identity;
			var local = node.Parent is not null && node["transform"] is GdTransform t ? t : GdMath.Identity;
			world[node.Path] = GdMath.Multiply( parent, local );
		}

		GdVector3 At( string name ) => nodes.FirstOrDefault( n => n.Name == name ) is { } n ? world[n.Path].Origin : new GdVector3();

		var root = nodes[0];
		var engine = nodes.FirstOrDefault( n => n.Name == "SFX_Engine" );
		var engineStream = engine?["stream"] is GdResourceRef { External: true } streamRef ? streamRef.Path : null;

		var camera = nodes.FirstOrDefault( n => n.Type == "Camera" );
		var info = new VehicleInfo
		{
			Camera = camera is not null ? world[camera.Path] : GdMath.Identity,
			CameraFov = Number( camera?["fov"], 70 ),
			HasCamera = camera is not null,
			ScenePath = GodotPath.Normalize( scenePath ),
			Seat = At( "Player_Pos" ),
			Exit = At( "ExitPos" ),
			MaxSpeed = Number( root["max_speed"], 30 ),
			EngineSound = engineStream,
			EngineVolumeDb = Number( engine?["unit_db"], 0 ),
			EngineUnitSize = Number( engine?["unit_size"], 1 ),
		};

		foreach ( var ray in nodes.Where( n => n.Type == "RayCast" && n.Parent is { } p && p.EndsWith( "RayCasts" ) ) )
			info.GroundProbes.Add( world[ray.Path].Origin );

		return info;
	}

	static float Number( object value, float fallback ) => value switch
	{
		float f => f,
		int i => i,
		long l => l,
		double d => (float)d,
		_ => fallback,
	};
}
