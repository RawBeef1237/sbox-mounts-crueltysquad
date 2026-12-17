using System;

namespace CrueltySquad;

/// <summary>
/// A drivable Cruelty Squad vehicle (Scripts/new_vehicle.gd). Use it to get in: the driver is held in the seat and
/// drives with the movement keys, jump to brake, use again to get out by the side door. It handles the way the game's
/// does: speed builds by one unit a tick up to the top speed (half that in reverse) and bleeds off, the body eases
/// toward that speed, it only accelerates and steers with a wheel on the ground, steering builds up and settles, and
/// at speed it runs over anything that can be hurt for 200 damage. The engine drones with its pitch rising with speed.
/// As in the game the driver is hidden (player.hide()) and the view is the vehicle's own camera (Car/Camera.current).
/// </summary>
public sealed partial class CrueltySquadVehicle : Component, Component.IPressable, ICameraModifier
{
	const float Unit = 39.3701f; // inches per metre: the game's numbers are metres

	[Property] public Vector3 Seat { get; set; }
	[Property] public Vector3 Exit { get; set; }

	/// <summary>Car/Camera in the vehicle's space, and its fov (Godot's, up and down: 121.4° for the car, 86° for the forklift).</summary>
	[Property] public global::Transform Camera { get; set; }
	[Property] public bool HasCamera { get; set; }
	[Property] public float CameraFov { get; set; } = 70;
	[Property] public List<Vector3> GroundProbes { get; set; } = [];
	[Property] public float GroundProbeLength { get; set; } = Unit;
	[Property] public float MaxSpeed { get; set; } = 30;
	[Property] public SoundEvent EngineSound { get; set; }
	[Property] public Rigidbody Body { get; set; }

	PlayerController _driver;
	BaseInventoryItem _holstered;
	TimeSince _entered;
	float _speed;       // metres a second along the vehicle's forward
	float _turn;        // new_vehicle.gd's rot_target
	SoundHandle _engine;

	public bool InUse => _driver.IsValid();

	bool IPressable.CanPress( IPressable.Event e ) => !InUse && Driver( e ) is not null;

	bool IPressable.Press( IPressable.Event e )
	{
		if ( InUse || Driver( e ) is not { } driver )
			return false;

		_driver = driver;
		_entered = 0;
		_speed = 0;
		_turn = 0;

		// Hold the driver still in the seat: no walking, no looking about (the game drives from a camera fixed to
		// the car), no body, no collision with the vehicle, and the gun put away.
		driver.UseInputControls = false;
		driver.UseLookControls = false;
		if ( Inventory( driver ) is { } inventory )
		{
			_holstered = inventory.ActiveItem;
			if ( _holstered.IsValid() )
				inventory.Switch( null, true );
		}
		if ( driver.Body.IsValid() )
			driver.Body.MotionEnabled = false;
		if ( driver.ColliderObject.IsValid() )
			driver.ColliderObject.Enabled = false;
		SetDriverHidden( driver, true );

		return true;
	}

	readonly List<ModelRenderer> _hidden = [];

	/// <summary>player.hide() and its parent's (the arms and gun): the driver isn't seen at all while driving.</summary>
	void SetDriverHidden( PlayerController driver, bool hidden )
	{
		if ( hidden )
		{
			foreach ( var renderer in driver.GameObject.Root.Components.GetAll<ModelRenderer>( FindMode.EnabledInSelfAndDescendants ) )
			{
				renderer.Enabled = false;
				_hidden.Add( renderer );
			}
		}
		else
		{
			foreach ( var renderer in _hidden )
				if ( renderer.IsValid() )
					renderer.Enabled = true;
			_hidden.Clear();
		}
	}

	int ICameraModifier.CameraOrder => 10000;

	/// <summary>Car/Camera.current = true: the driver sees from the vehicle's own camera, fixed to it.</summary>
	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( !InUse || _driver.IsProxy || !HasCamera )
			return;

		view.Position = WorldTransform.PointToWorld( Camera.Position );
		view.Rotation = WorldRotation * Camera.Rotation;

		// Godot's fov is up and down (keep_height); s&box's is across.
		var aspect = Screen.Height > 0 ? Screen.Width / Screen.Height : 16f / 9f;
		view.FieldOfView = (2 * MathF.Atan( MathF.Tan( CameraFov.DegreeToRadian() / 2 ) * aspect )).RadianToDegree();
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => new IPressable.Tooltip( "Drive", "directions_car", "", true, this );

	static BaseInventoryComponent Inventory( PlayerController driver ) =>
		driver.GameObject.Root.Components.Get<BaseInventoryComponent>( FindMode.EverythingInSelfAndDescendants );

	static PlayerController Driver( IPressable.Event e ) =>
		e.Source?.GameObject?.Root?.Components.Get<PlayerController>( FindMode.EverythingInSelfAndDescendants );

	void GetOut()
	{
		var driver = _driver;
		_driver = null;
		StopEngine();

		if ( !driver.IsValid() )
			return;

		driver.WorldPosition = WorldTransform.PointToWorld( Exit );
		driver.UseInputControls = true;
		driver.UseLookControls = true;
		SetDriverHidden( driver, false );

		var holstered = _holstered;
		_holstered = null;
		if ( holstered.IsValid() && Inventory( driver ) is { } inventory )
			inventory.Switch( holstered, false );
		if ( driver.ColliderObject.IsValid() )
			driver.ColliderObject.Enabled = true;
		if ( driver.Body.IsValid() )
		{
			driver.Body.MotionEnabled = true;
			driver.Body.Velocity = Vector3.Zero;
		}
	}

	protected override void OnDisabled()
	{
		if ( InUse )
			GetOut();
	}

	protected override void OnUpdate()
	{
		if ( !InUse )
			return;

		// Use again to get out (not on the press that got us in).
		if ( _entered > 0.25f && !_driver.IsProxy && Input.Pressed( "use" ) )
		{
			GetOut();
			return;
		}

		_driver.WorldPosition = WorldTransform.PointToWorld( Seat );

		// Face where the vehicle faces (its forward is s&box -X), level: where the gun points on getting out.
		_driver.EyeAngles = new Angles( 0, WorldRotation.Backward.EulerAngles.yaw, 0 );

		UpdateEngine();
	}

	protected override void OnFixedUpdate()
	{
		if ( !Body.IsValid() )
			return;

		var dt = Time.Delta;
		var grounded = OnGround();
		var velocity = Body.Velocity;

		if ( InUse && !_driver.IsProxy )
		{
			var ticks = dt * 60; // the game adds per 60 Hz physics tick

			if ( grounded )
			{
				if ( Input.Down( "jump" ) ) _speed = Lerp( _speed, 0, dt * 5 );
				if ( Input.Down( "forward" ) ) _speed = Math.Clamp( _speed + ticks, -MaxSpeed, MaxSpeed );
				if ( Input.Down( "backward" ) ) _speed = Math.Clamp( _speed - ticks, -MaxSpeed / 2, MaxSpeed );
			}

			_speed = Lerp( _speed, 0, dt );

			// The vehicle's forward is Godot +Z, which is s&box -X.
			var target = WorldRotation.Backward * _speed * Unit;
			var flat = velocity.WithZ( 0 );
			flat = flat.LerpTo( target.WithZ( 0 ), Math.Clamp( dt * 3, 0, 1 ) );
			velocity = flat.WithZ( velocity.z );

			if ( grounded )
			{
				if ( Input.Down( "left" ) ) _turn += _speed * dt * 0.1f;
				else if ( Input.Down( "right" ) ) _turn -= _speed * dt * 0.1f;
				_turn = Lerp( _turn, 0, dt * 2 );
				Body.AngularVelocity = Vector3.Up * _turn * 3;
			}

			Body.Velocity = velocity;

			if ( flat.Length > 15 * Unit )
				RunOver( flat );
		}
		else
		{
			// velocity = lerp(velocity, 0, delta * 3), gravity aside.
			var flat = velocity.WithZ( 0 ).LerpTo( Vector3.Zero, Math.Clamp( dt * 3, 0, 1 ) );
			Body.Velocity = flat.WithZ( velocity.z );
			if ( grounded )
				Body.AngularVelocity = Vector3.Zero;
		}
	}

	bool OnGround()
	{
		if ( GroundProbes.Count == 0 )
			return true;

		foreach ( var probe in GroundProbes )
		{
			var start = WorldTransform.PointToWorld( probe );
			var tr = Scene.Trace.Ray( start, start + WorldRotation.Down * GroundProbeLength ).IgnoreGameObjectHierarchy( GameObject ).Run();
			if ( tr.Hit )
				return true;
		}

		return false;
	}

	/// <summary>_on_Area_body_entered: at speed, anything hurtable in front takes 200 damage.</summary>
	void RunOver( Vector3 velocity )
	{
		var bounds = GameObject.GetBounds();
		var ahead = bounds.Translate( velocity.Normal * 16 );

		foreach ( var go in Scene.FindInPhysics( ahead ) )
		{
			if ( go.Root == GameObject.Root || (_driver.IsValid() && go.Root == _driver.GameObject.Root) )
				continue;

			foreach ( var target in go.Components.GetAll<IDamageable>( FindMode.EnabledInSelf ) )
			{
				var damage = new DamageInfo { Damage = 200, Position = go.WorldPosition, Origin = WorldPosition, Attacker = _driver?.GameObject };
				target.OnDamage( damage );
			}
		}
	}

	void UpdateEngine()
	{
		if ( EngineSound is null )
			return;

		if ( !_engine.IsValid() )
			_engine = Sound.Play( EngineSound, WorldPosition );

		if ( _engine.IsValid() )
		{
			_engine.Position = WorldPosition;
			_engine.Pitch = Math.Max( 0.05f, (MathF.Abs( _speed ) + 0.01f) * 0.1f );
		}
	}

	void StopEngine()
	{
		if ( _engine.IsValid() )
			_engine.Stop();
		_engine = default;
	}

	static float Lerp( float a, float b, float t ) => a + (b - a) * Math.Clamp( t, 0, 1 );
}
