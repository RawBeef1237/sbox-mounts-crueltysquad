using System;

namespace CrueltySquad;

/// <summary>
/// A Cruelty Squad first-person weapon: the game's arm rig playing the weapon's animations. Idle loops; firing plays
/// the fire animation, then the weapon's cycle animation (shotgun pump, sniper bolt) if it has one. Reloading tips
/// the gun down and back, as the game's reload has the player drag the gun down until it refills.
/// It never turns with your looking or bobs with your stride: the game moves the camera around it instead
/// (CrueltySquadCameraSway), and pulls it back from walls in front of you.
/// </summary>
public sealed partial class CrueltySquadViewModel : BaseWeaponModel
{
	[Property] public string IdleAnimation { get; set; }
	[Property] public string FireAnimation { get; set; }
	[Property] public string CycleAnimation { get; set; }
	[Property] public float CycleRate { get; set; } = 1;
	[Property] public SoundEvent CycleSound { get; set; }
	[Property] public float CycleSoundPitch { get; set; } = 1;
	[Property] public float CycleSoundDelay { get; set; }
	[Property] public SoundEvent ReloadSound { get; set; }
	[Property] public float ReloadTime { get; set; } = 2;

	/// <summary>The casing thrown out on each shot (or on reload, for the revolver).</summary>
	[Property, Group( "Casings" )] public Model ShellModel { get; set; }
	[Property, Group( "Casings" )] public SoundEvent ShellSound { get; set; }

	/// <summary>The ejection port (Player_Weapon/ShellPosition) in the renderer's space.</summary>
	[Property, Group( "Casings" )] public Vector3 ShellPosition { get; set; }
	[Property, Group( "Casings" )] public float ShellDelay { get; set; }
	[Property, Group( "Casings" )] public bool ShellsOnReload { get; set; }

	/// <summary>The muzzle flash (Entities/Particles/muzzleflash.tscn), shown for a moment on each shot.</summary>
	[Property] public GameObject Flash { get; set; }

	/// <summary>The green muzzle light, which flares on each shot and fades (light_energy lerped by 0.7 a tick).</summary>
	[Property] public PointLight FlashLight { get; set; }

	/// <summary>
	/// A part the gun turns about its own pivot (the Bolt ACR's cylinder), drawn apart from the rig: its model in the
	/// pivot's space, the bone it rides on, and where the pivot sits on that bone.
	/// </summary>
	[Property, Group( "Spinner" )] public Model SpinModel { get; set; }
	[Property, Group( "Spinner" )] public string SpinBone { get; set; }
	[Property, Group( "Spinner" )] public Transform SpinOffset { get; set; }

	/// <summary>Aiming down (weapon.gd's zoom_flag): how far right Player_Weapon slides from -0.135, in Godot metres.</summary>
	public float AimSlide { get; set; }

	/// <summary>
	/// The camera's sway (from the gun while it's out). The view model is placed at the camera, so it's moved back by
	/// the camera's own offset and roll to stay where the game's gun stays, under Rotation_Helper.
	/// </summary>
	public CrueltySquadCameraSway Sway { get; set; }

	/// <summary>How far the player has dragged the gun down to reload, in degrees (0 to 75).</summary>
	public float DragTilt { get; set; }

	/// <summary>
	/// The drag topped the magazine up: the Minato's spent casings come out of the cylinder
	/// (spawn_shell(..., clamp(MAX_MAG − magazine, 1, 5), ...)).
	/// </summary>
	public void DragReloaded( int emptied )
	{
		if ( ShellModel is null || !ShellsOnReload )
			return;
		for ( var i = Math.Clamp( emptied, 1, 5 ); i > 0; i-- )
			EjectShell();
		_shotsSinceReload = 0;
	}

	/// <summary>Looking through a scope: player_weapon.hide().</summary>
	public bool Scoped { get; set; }

	float _aimSlide;

	/// <summary>Where Player_Weapon has slid to so far (eased towards <see cref="AimSlide"/>), in Godot metres.</summary>
	public float AimSlideNow => _aimSlide;

	float _shotRoll;

	/// <summary>
	/// A shot rolls the gun (weapon.gd: player_weapon.rotation.z = rand_range(...)), about Player_Weapon's own pivot and
	/// axis; it eases back by lerp(rotation.z, 0, 0.8) every physics tick.
	/// </summary>
	public void RollShot( float radians ) => _shotRoll = radians;

	/// <summary>Radians the spinner has turned about its pivot's z (the game's rotation.z).</summary>
	public float SpinAngle { get; set; }

	/// <summary>A light the gun glows with (the Bolt ACR's Radiation_Light), at <see cref="GlowColor"/> × <see cref="GlowEnergy"/>.</summary>
	[Property] public PointLight GlowLight { get; set; }
	[Property] public Color GlowColor { get; set; } = Color.White;
	public float GlowEnergy { get; set; }

	GameObject _spinner;

	/// <summary>The renderer's own rotation: the rig faces Godot +Z, s&box's forward is +X.</summary>
	static readonly Rotation Facing = Rotation.FromYaw( 180 );

	enum State { Idle, Firing, Cycling, Held }
	State _state;
	TimeSince _reloadStarted;
	bool _reloading;
	TimeUntil? _cycleSound;

	readonly List<TimeUntil> _pendingShells = [];
	int _shotsSinceReload;

	Transform? _flashRest;
	TimeUntil _flashHide;
	float _lightEnergy;

	// The pull back from a wall ahead.
	Vector3 _slide;

	/// <summary>The game shows the flash for one physics tick (1/60 s); a touch longer reads better at high frame rates.</summary>
	const float FlashTime = 0.035f;

	protected override void OnStart()
	{
		base.OnStart();
		if ( Renderer.IsValid() )
		{
			Renderer.UseAnimGraph = false;
			Renderer.LocalRotation = Facing;

			if ( SpinModel is not null && !string.IsNullOrEmpty( SpinBone ) )
			{
				_spinner = new GameObject( Renderer.GameObject, true, "spinner" ) { Flags = GameObjectFlags.NotSaved };
				var spin = _spinner.AddComponent<ModelRenderer>();
				spin.Model = SpinModel;
				spin.RenderType = ModelRenderer.ShadowRenderType.Off;
				spin.RenderOptions.Game = false;
				spin.RenderOptions.Overlay = true;
			}
		}
		Play( IdleAnimation, loop: true );
	}

	/// <summary>Puts the spinner on its bone, turned by <see cref="SpinAngle"/>, and sets the glow.</summary>
	void UpdateSpinner()
	{
		if ( GlowLight.IsValid() )
		{
			var on = GlowEnergy > 0.01f;
			if ( GlowLight.Enabled != on )
				GlowLight.Enabled = on;
			if ( on )
				GlowLight.LightColor = GlowColor * GlowEnergy;
		}

		if ( !_spinner.IsValid() || !Renderer.IsValid() || !Renderer.TryGetBoneTransform( SpinBone, out var bone ) )
			return;

		// The pivot's z is s&box -X in the model's axes (Godot (x, y, z) is s&box (-z, -x, y)).
		var pivot = bone.ToWorld( SpinOffset );
		_spinner.WorldTransform = pivot.WithRotation( pivot.Rotation * Rotation.FromAxis( new Vector3( -1, 0, 0 ), SpinAngle * 180f / MathF.PI ) );
	}

	public override void OnDeploy()
	{
		base.OnDeploy();
		SkipNextFireAnimation = false;
		_state = State.Idle;
		Play( IdleAnimation, loop: true );
	}

	/// <summary>The fire animation is already playing (started at the trigger, the shot coming later): don't restart it.</summary>
	public bool SkipNextFireAnimation { get; set; }

	public override void OnAttack( Vector3? hitPosition, Vector3? hitNormal )
	{
		base.OnAttack( hitPosition, hitNormal );
		_state = State.Firing;
		if ( SkipNextFireAnimation )
			SkipNextFireAnimation = false;
		else
			Play( FireAnimation, loop: false, restart: true );
		ShowFlash();

		_shotsSinceReload++;
		if ( ShellModel is not null && !ShellsOnReload )
			_pendingShells.Add( ShellDelay );
	}

	/// <summary>
	/// spawn_shell(): out of the ejection port at 10 / mass (3) = 3⅓ m/s, to the right and up at the angle of (5, -10)
	/// against the player's facing, with a little scatter.
	/// </summary>
	void EjectShell()
	{
		if ( ShellModel is null || !Renderer.IsValid() )
			return;

		var position = Renderer.WorldTransform.PointToWorld( ShellPosition );
		var facing = Rotation.FromYaw( WorldRotation.Yaw() );
		var dir = new Vector3( 0, -5, 10 ).Normal * (10f / 3f);
		var scatter = new Vector3( Random.Shared.Float( -0.1f, 0 ), Random.Shared.Float( -0.1f, 0 ), Random.Shared.Float( 0, 0.1f ) ) * (10f / 3f);
		var velocity = facing * (dir + scatter) * 39.3701f;
		CrueltySquadShell.Spawn( ShellModel, ShellSound, position, velocity, Scene );
	}

	/// <summary>As the game does on a shot: the flash spins to a random roll and takes a random 0.2–0.5 scale on each axis.</summary>
	/// <summary>Only the muzzle light flares (the Zippy 3000's shots and misfires show no flash).</summary>
	public void FlareLight()
	{
		_lightEnergy = 1;
		if ( FlashLight.IsValid() )
			FlashLight.GameObject.Enabled = true;
	}

	void ShowFlash()
	{
		if ( Flash.IsValid() )
		{
			_flashRest ??= Flash.LocalTransform;
			var rest = _flashRest.Value;
			var random = Random.Shared;

			// Godot's rotation.x is about the flash's own X axis, which is s&box's -Y (left); its X/Y/Z scale are s&box's Y/Z/X.
			var roll = Rotation.FromAxis( Vector3.Left, random.Float( -180, 180 ) );
			Flash.LocalRotation = rest.Rotation * roll;
			Flash.LocalScale = new Vector3( random.Float( 0.2f, 0.5f ), random.Float( 0.2f, 0.5f ), random.Float( 0.2f, 0.5f ) ) * rest.Scale;
			Flash.Enabled = true;
			_flashHide = FlashTime;
		}

		_lightEnergy = 1;
		if ( FlashLight.IsValid() )
			FlashLight.GameObject.Enabled = true;
	}

	void UpdateFlash()
	{
		if ( Flash.IsValid() && Flash.Enabled && _flashHide )
			Flash.Enabled = false;

		if ( !FlashLight.IsValid() || FlashLight.GameObject is null )
			return;

		// lerp(energy, 0, 0.7) every 1/60 s tick, hidden below 0.1.
		_lightEnergy *= MathF.Pow( 0.3f, Time.Delta * 60 );
		var on = _lightEnergy >= 0.1f;
		if ( FlashLight.GameObject.Enabled != on )
			FlashLight.GameObject.Enabled = on;
		if ( on )
			FlashLight.LightColor = new Color( 0.4f, 1f, 0.407843f ) * _lightEnergy;
	}

	/// <summary>Play an animation once and stay on its last frame until told otherwise (the baton raised).</summary>
	public void PlayHeld( string name, float rate = 1 )
	{
		_state = State.Held;
		Play( name, loop: false, restart: true, rate: rate );
	}

	/// <summary>Play an animation once, then go back to idling (the baton's strike). Returns its length unscaled by rate.</summary>
	public float PlayOnce( string name, float rate = 1 )
	{
		_state = State.Firing;
		Play( name, loop: false, restart: true, rate: rate );
		try
		{
			return Renderer.IsValid() && Renderer.Sequence is { } sequence ? sequence.Duration : 0;
		}
		catch ( NullReferenceException )
		{
			return 0;
		}
	}

	/// <summary>The gun's own AudioStreamPlayers (Reload, Shotgun_Pump): flat, at full level, for the one holding it.</summary>
	SoundHandle PlayFlat( SoundEvent sound )
	{
		var handle = Sound.Play( sound, WorldPosition );
		if ( handle.IsValid() )
		{
			handle.SpacialBlend = 0;
			handle.DistanceAttenuation = false;
		}
		return handle;
	}

	/// <summary>Straight back to the idle loop.</summary>
	public void BackToIdle()
	{
		_state = State.Idle;
		Play( IdleAnimation, loop: true );
	}

	public override void OnReloadStart()
	{
		base.OnReloadStart();
		if ( ShellModel is not null && ShellsOnReload )
		{
			for ( var i = Math.Clamp( _shotsSinceReload, 1, 5 ); i > 0; i-- )
				EjectShell();
		}
		_shotsSinceReload = 0;
		_reloading = true;
		_reloadStarted = 0;
		if ( ReloadSound is not null )
			PlayFlat( ReloadSound );
	}

	public override void OnReloadFinish()
	{
		base.OnReloadFinish();
		_reloading = false;
	}

	public override void OnReloadCancel()
	{
		base.OnReloadCancel();
		_reloading = false;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		UpdateFlash();
		UpdateSpinner();
		CrueltySquadProbeLighting.Update( Scene );

		for ( var i = _pendingShells.Count - 1; i >= 0; i-- )
		{
			if ( !_pendingShells[i] )
				continue;
			_pendingShells.RemoveAt( i );
			EjectShell();
		}

		// Through a scope the gun is put out of sight (player_weapon.hide()) but keeps animating, so a shot's animation
		// carries on when the scope comes down. Shrunk away rather than switched off: a switched-off renderer stops
		// animating, and the renderer is also switched off (by the weapon) while it's being put away.
		if ( Renderer.IsValid() )
			Renderer.LocalScale = Scoped ? 0.0001f : 1;

		// While the weapon is being put away the renderer is switched off and has no animation to ask about.
		if ( !Renderer.IsValid() || !Renderer.Active )
			return;

		bool finished;
		try
		{
			var sequence = Renderer.Sequence;
			finished = sequence is null || sequence.IsFinished || sequence.Duration <= 0;
		}
		catch ( NullReferenceException )
		{
			return;
		}

		switch ( _state )
		{
			case State.Firing when finished:
				if ( !string.IsNullOrEmpty( CycleAnimation ) )
				{
					_state = State.Cycling;
					Play( CycleAnimation, loop: false, restart: true, rate: CycleRate );
					if ( CycleSound is not null )
						_cycleSound = CycleSoundDelay;
				}
				else
				{
					_state = State.Idle;
					Play( IdleAnimation, loop: true );
				}
				break;

			case State.Cycling when finished:
				_state = State.Idle;
				Play( IdleAnimation, loop: true );
				break;
		}

		if ( _cycleSound is { } due && due )
		{
			_cycleSound = null;
			var handle = PlayFlat( CycleSound );
			if ( handle.IsValid() ) handle.Pitch = CycleSoundPitch;
		}

		// Reload: the Weapon node's rotation.x, which the player drags down to as far as 75° (CrueltySquadWeapon).
		var tilt = DragTilt;
		if ( _reloading && ReloadTime > 0 )
		{
			var t = Math.Clamp( _reloadStarted / ReloadTime, 0, 1 );
			tilt = MathF.Max( tilt, 75 * MathF.Sin( t * MathF.PI ) );
		}

		// Player_Weapon's x = lerp(x, target, 5 × delta), along the rig's own x.
		_aimSlide += (AimSlide - _aimSlide) * Math.Clamp( 5 * Time.Delta, 0, 1 );
		var rotation = Rotation.FromPitch( tilt ) * Facing;
		var position = Slide() + rotation * PropModels.ToSbox( new Godot.GdVector3( _aimSlide, 0, 0 ) );

		// The shot's roll, about Player_Weapon's origin (-0.135, -0.078, 0.312 on the rig, slid by the aim) and its z.
		_shotRoll *= MathF.Pow( 0.2f, Math.Max( Time.Delta, 0 ) * 30 );
		if ( MathF.Abs( _shotRoll ) > 0.0001f )
		{
			var pivot = PropModels.ToSbox( new Godot.GdVector3( -0.135f + _aimSlide, -0.078f, 0.312f ) );
			var axis = PropModels.ToSbox( new Godot.GdVector3( 0, 0, 1 ) ).Normal;
			var roll = Rotation.FromAxis( axis, _shotRoll * 180f / MathF.PI );
			position += rotation * (pivot - roll * pivot);
			rotation *= roll;
		}

		// Undo the camera's sway: the gun sits where the camera would be without it.
		if ( Sway is { } sway )
		{
			var unroll = Rotation.FromRoll( -sway.Roll );
			position = unroll * (position - new Vector3( sway.Forward, 0, sway.Up ));
			rotation = unroll * rotation;
		}

		Renderer.LocalPosition = position;
		Renderer.LocalRotation = rotation;
	}

	/// <summary>
	/// How far the gun has slid this frame, in its own space (+X forward): weapon.gd's Collision_Ray, a metre out ahead
	/// of the view, pulls Player_Weapon back by however much of that metre a wall takes up (z = 0.312 − (1 − distance)),
	/// easing at 30 × delta. The game's gun doesn't sway with your moving: the camera does (CrueltySquadCameraSway).
	/// </summary>
	Vector3 Slide()
	{
		var dt = Math.Max( Time.Delta, 0 );
		var pull = 0f;
		var owner = GameObject.Components.GetInAncestors<PlayerController>();
		var root = owner.IsValid() ? owner.GameObject.Root : GameObject.Root;
		var tr = Scene.Trace.Ray( WorldPosition, WorldPosition + WorldRotation.Forward * Inch )
			.IgnoreGameObjectHierarchy( root )
			.WithoutTags( "trigger", "water", "debris", "player" )
			.Run();
		if ( tr.Hit && !tr.StartedSolid )
			pull = Inch - tr.Distance;

		_pull += (pull - _pull) * Math.Clamp( dt * 30, 0, 1 );
		return _slide = new Vector3( -_pull, 0, 0 );
	}

	float _pull;
	const float Inch = 39.3701f;

	void Play( string name, bool loop, bool restart = false, float rate = 1 )
	{
		if ( string.IsNullOrEmpty( name ) || !Renderer.IsValid() || !Renderer.Active )
			return;

		try
		{
			var sequence = Renderer.Sequence;
			if ( sequence is null )
				return;

			if ( restart || sequence.Name != name )
			{
				sequence.Name = name;
				sequence.Time = 0;
			}

			sequence.Looping = loop;
			sequence.PlaybackRate = rate;
		}
		catch ( NullReferenceException )
		{
			// Put away mid-call: nothing to animate.
		}
	}
}
