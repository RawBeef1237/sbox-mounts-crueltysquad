using System;
using CrueltySquad.Godot;

namespace CrueltySquad;

public sealed partial class CrueltySquadMount
{
	readonly Dictionary<string, VehicleInfo> _vehicles = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, bool> _dynamicProps = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// Whether a prop scene moves in the game: a RigidBody, or a KinematicBody run by the game's physics-object scripts
	/// (Kinematic_Physics_Object*.gd). Trees, bushes, plants on a plain body and fixtures stay where they're placed.
	/// </summary>
	public bool IsDynamicProp( string scenePath )
	{
		scenePath = GodotPath.Normalize( scenePath );
		lock ( _cacheLock )
		{
			if ( _dynamicProps.TryGetValue( scenePath, out var cached ) )
				return cached;
		}

		var dynamic = false;
		try
		{
			var file = GodotFiles.Load( scenePath );
			var root = PackedSceneReader.Nodes( file ).FirstOrDefault();
			if ( root is not null )
			{
				var script = root["script"] is GdResourceRef { External: true } s ? s.Path : "";
				dynamic = root.Type == "RigidBody"
					|| (root.Type == "KinematicBody" && script.Contains( "Physics_Object", StringComparison.OrdinalIgnoreCase ));
			}
		}
		catch ( Exception e )
		{
			Log.Warning( $"Cruelty Squad: prop {scenePath}: {e.Message}" );
		}

		lock ( _cacheLock )
			_dynamicProps[scenePath] = dynamic;
		return dynamic;
	}

	/// <summary>A drivable vehicle scene's seat, exit, ground probes, speed and engine sound, read once.</summary>
	public VehicleInfo GetVehicleInfo( string scenePath )
	{
		scenePath = GodotPath.Normalize( scenePath );
		lock ( _cacheLock )
		{
			if ( _vehicles.TryGetValue( scenePath, out var cached ) )
				return cached;
		}

		VehicleInfo info = null;
		try
		{
			info = VehicleInfo.Read( GodotFiles, scenePath );
		}
		catch ( Exception e )
		{
			Log.Warning( $"Cruelty Squad: vehicle {scenePath}: {e.Message}" );
		}

		lock ( _cacheLock )
			_vehicles[scenePath] = info;
		return info;
	}

	/// <summary>
	/// Makes <paramref name="go"/> (disabled, placed where the vehicle goes) into a drivable vehicle: its model, a
	/// moving collider, a rigidbody kept upright, and <see cref="CrueltySquadVehicle"/>. Returns false if the scene
	/// can't be driven.
	/// </summary>
	public bool BuildVehicle( GameObject go, string scenePath )
	{
		var info = GetVehicleInfo( scenePath );
		var model = Model.Load( $"mount://{Ident}/{GodotPath.Normalize( scenePath )}.vmdl" );
		if ( info is null || model is null || model.IsError )
			return false;

		go.Tags.Add( "vehicle" );
		go.AddComponent<ModelRenderer>().Model = model;

		var collider = go.AddComponent<ModelCollider>();
		collider.Model = model;
		collider.Static = false;

		var body = go.AddComponent<Rigidbody>();
		body.MassOverride = 800; // the game's car
		body.Locking = new PhysicsLock { Pitch = true, Roll = true };

		var vehicle = go.AddComponent<CrueltySquadVehicle>();
		vehicle.Body = body;
		vehicle.Seat = PropModels.ToSbox( info.Seat );
		vehicle.Exit = PropModels.ToSbox( info.Exit );
		vehicle.Camera = PropModels.ToSbox( info.Camera );
		vehicle.CameraFov = info.CameraFov;
		vehicle.HasCamera = info.HasCamera;
		vehicle.GroundProbes = info.GroundProbes.Select( PropModels.ToSbox ).ToList();
		vehicle.GroundProbeLength = info.GroundProbeLength * SboxSpace.InchesPerMetre;
		vehicle.MaxSpeed = info.MaxSpeed;
		if ( info.EngineSound is not null )
		{
			vehicle.EngineSound = GetSoundEvent( info.EngineSound, MathF.Pow( 10, info.EngineVolumeDb / 20 ), 1,
				info.EngineUnitSize * 40 * SboxSpace.InchesPerMetre, info.EngineUnitSize * SboxSpace.InchesPerMetre );
		}

		return true;
	}
}

/// <summary>A drivable vehicle for the spawn menu.</summary>
sealed class VehiclePrefabLoader( string scenePath, string title ) : ResourceLoader<CrueltySquadMount>
{
	PrefabFile _prefab;

	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path )
			.WithMetadata( "Title", title )
			.WithMetadata( "Group", Host.Title )
			.WithMetadata( "PreviewModel", $"mount://{Host.Ident}/{GodotPath.Normalize( scenePath )}.vmdl" );

		using ( builder.Scope() )
		{
			var root = new GameObject( false, title );
			root.Scene.Enabled = false;
			root.NetworkMode = NetworkMode.Object;
			if ( !Host.BuildVehicle( root, scenePath ) )
				throw new InvalidOperationException( $"{scenePath} can't be driven." );
			root.Enabled = true;
		}

		_prefab = builder.Create() ?? throw new InvalidOperationException( $"{Path}: could not create the prefab." );
		return _prefab;
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( _prefab );
		_prefab = null;
		base.Shutdown();
	}
}
