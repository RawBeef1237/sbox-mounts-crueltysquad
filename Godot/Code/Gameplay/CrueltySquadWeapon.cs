using System;

namespace CrueltySquad;

/// <summary>
/// A Cruelty Squad gun on the engine's weapon base: hitscan volleys with the game's damage, timer between shots,
/// magazine and reload time. Recoil works as in weapon.gd: each shot deflects up to ± recoil on both axes, the
/// recoil grows by a per-weapon amount every shot and eases back to zero, and every shot tips the view up. Fire
/// sounds are pitched by how full the magazine is, as the game does.
/// </summary>
public sealed partial class CrueltySquadWeapon : BaseCombatWeapon
{
	[Property, Group( "Cruelty Squad" )] public int GameIndex { get; set; }
	[Property, Group( "Cruelty Squad" )] public float RecoilPerShot { get; set; }
	[Property, Group( "Cruelty Squad" )] public float PelletSpread { get; set; }
	[Property, Group( "Cruelty Squad" )] public float Kick { get; set; }

	/// <summary>Seconds from the trigger to the shot, the fire animation playing meanwhile (the New Safety M62).</summary>
	[Property, Group( "Cruelty Squad" )] public float FireDelay { get; set; }
	[Property, Group( "Cruelty Squad" )] public List<float> Burst { get; set; } = [];

	[Property, Group( "Cruelty Squad" )] public SoundEvent FireSound { get; set; }
	[Property, Group( "Cruelty Squad" )] public float FirePitch { get; set; } = 1;
	[Property, Group( "Cruelty Squad" )] public bool FireRandomPitch { get; set; }

	/// <summary>Pitch × (rounds / magazine + offset) per shot; negative to leave the pitch alone.</summary>
	[Property, Group( "Cruelty Squad" )] public float MagazinePitchOffset { get; set; } = 0.4f;

	/// <summary>The flechette each round leaves stuck where it hits (Entities/Decals/Flechette.tscn), if this gun fires them.</summary>
	[Property, Group( "Cruelty Squad" )] public Model FlechetteModel { get; set; }
	[Property, Group( "Cruelty Squad" )] public float FlechetteScale { get; set; } = 1;

	/// <summary>Loud guns bring every enemy within 20.7 m on the same floor running (weapon.gd's Alert area); the silenced and quiet ones don't.</summary>
	[Property, Group( "Cruelty Squad" )] public bool Loud { get; set; } = true;

	/// <summary>The model and collision shown while the gun lies in the world; hidden while it's held.</summary>
	[Property, Group( "Cruelty Squad" )] public GameObject Dropped { get; set; }

	/// <summary>
	/// The DNA scrambler (weapon.gd's cancer()): its rounds do no damage, leave a splat of vomit.png with a fleshy slap
	/// where they land, and scramble anyone they hit into tumours.
	/// </summary>
	[Property, Group( "Cruelty Squad" )] public bool Scrambler { get; set; }
	[Property, Group( "Cruelty Squad" )] public DecalDefinition ScramblerDecal { get; set; }
	[Property, Group( "Cruelty Squad" )] public SoundEvent ScramblerImpactSound { get; set; }

	/// <summary>What the scrambler turns other games' NPCs into: the same tumours a Cruelty Squad NPC grows.</summary>
	[Property, Group( "Cruelty Squad" )] public Model CancerModel { get; set; }
	[Property, Group( "Cruelty Squad" )] public SoundEvent CancerSound { get; set; }
	[Property, Group( "Cruelty Squad" )] public List<Model> CancerGibs { get; set; } = [];
	[Property, Group( "Cruelty Squad" )] public SoundEvent CancerSlapSound { get; set; }

	/// <summary>
	/// The expandable baton (weapon.gd's blackjack()): press to raise it, hold at least 0.4 s, let go to strike; let go
	/// sooner and it lowers again. A strike lands just before the swing ends, on whatever is within 3 m: no damage, but
	/// it knocks people out (tranq_timeout) unless they're armoured or have already spotted you.
	/// </summary>
	[Property, Group( "Cruelty Squad" )] public bool Baton { get; set; }
	[Property, Group( "Cruelty Squad" )] public SoundEvent BatonSwingSound { get; set; }
	[Property, Group( "Cruelty Squad" )] public SoundEvent BatonHitSound { get; set; }

	/// <summary>The anti-armour device: each shot launches a rocket (CrueltySquadRocket) instead of a hitscan round.</summary>
	[Property, Group( "Cruelty Squad" )] public bool RocketLauncher { get; set; }
	[Property, Group( "Cruelty Squad" )] public Texture RocketPuff { get; set; }
	[Property, Group( "Cruelty Squad" )] public SoundEvent RocketExplosionSound { get; set; }
	[Property, Group( "Cruelty Squad" )] public SoundEvent RocketFlyingSound { get; set; }
	[Property, Group( "Cruelty Squad" )] public Model BombletModel { get; set; }

	/// <summary>The Riot Pacifier: each shot fires a gas grenade (CrueltySquadGasGrenade) instead of a hitscan round.</summary>
	[Property, Group( "Cruelty Squad" )] public bool GasLauncher { get; set; }
	[Property, Group( "Cruelty Squad" )] public SoundEvent GasCloudSound { get; set; }

	CrueltySquadExplosionKit _kit;
	CrueltySquadExplosionKit ExplosionKit => _kit ??= new CrueltySquadExplosionKit
	{
		Puff = RocketPuff,
		Sound = RocketExplosionSound,
		FlyingSound = RocketFlyingSound,
		BombletModel = BombletModel,
	};

	/// <summary>
	/// The Bolt ACR (weapon.gd's radiator()): holding the trigger spins its cylinder up; past a speed it lets off a burst
	/// every 0.8 s. See <see cref="RadiatorTick"/>.
	/// </summary>
	[Property, Group( "Cruelty Squad" )] public bool Radiator { get; set; }
	[Property, Group( "Cruelty Squad" )] public SoundEvent RadiatorSpinSound { get; set; }
	[Property, Group( "Cruelty Squad" )] public SoundEvent RadiatorBurstSound { get; set; }

	/// <summary>The laser dot and green reticle of the pistol, Minato M9 and nailer (weapon.gd's process, Laser_Dot.tscn).</summary>
	[Property, Group( "Cruelty Squad" )] public bool LaserDot { get; set; }
	[Property, Group( "Cruelty Squad" )] public Model LaserDotModel { get; set; }
	GameObject _laserDot;

	// weapon.gd's zoom_flag: Shift toggles it. The Stern AWS 3000 and Mowzer SP99 look through a scope at 10° (the
	// K&H X20 at 15°), with the gun put away, the picture turned grey and Scope.gd's red lines over it; anything else
	// slides to the middle of the view (Player_Weapon's x from -0.135 to 0.02) and zooms to 0.6 × the field of view.
	// Everything eases at 5 × delta. Reloading, putting the gun away and some shots (sniper(), mauser(), gas(),
	// bore()) end it.
	bool _zoom;
	float _fov;
	TimeSince _sinceCamera;
	ColorAdjustments _scopeGrey;

	public bool Zoomed => _zoom;
	bool Scoped => _zoom && WeaponId is "sniper" or "mauser" or "ar";
	float ScopeFov => WeaponId == "ar" ? 15 : 10;

	/// <summary>The Abscess Ironworks Lux (weapon.gd's light()): each shot is a piercing ball of light (CrueltySquadLightBullet).</summary>
	[Property, Group( "Cruelty Squad" )] public bool LightGun { get; set; }

	/// <summary>Where its light stops in a wall (BigHole.tscn).</summary>
	[Property, Group( "Cruelty Squad" )] public DecalDefinition LightHoleDecal { get; set; }

	/// <summary>The kick is rand_range(0, Kick) a shot rather than all of it.</summary>
	[Property, Group( "Cruelty Squad" )] public bool RandomKick { get; set; }

	/// <summary>Each shot rolls the gun to a random ± this many radians (player_weapon.rotation.z).</summary>
	[Property, Group( "Cruelty Squad" )] public float ShotRoll { get; set; }

	/// <summary>The RPO-80 (weapon.gd's flamethrower()): each shot is a ball of fire; the roar loops while the trigger's held.</summary>
	[Property, Group( "Cruelty Squad" )] public bool Flamethrower { get; set; }
	[Property, Group( "Cruelty Squad" )] public Texture FlameTexture { get; set; }
	[Property, Group( "Cruelty Squad" )] public SoundEvent CrackleSound { get; set; }
	SoundHandle _roar;

	/// <summary>FT_Sound: play it again whenever it's done while the trigger is held; stop it the moment it's let go.</summary>
	void UpdateFlamethrower()
	{
		if ( !Flamethrower )
			return;
		var firing = IsActive && !IsProxy && Input.Down( "attack1" ) && !Reloading && (!UsesPrimaryClip || Clip1 > 0);
		if ( firing && FireSound is not null && (!_roar.IsValid() || _roar.IsStopped) )
			_roar = PlayGunSound( FireSound, AimRay.Position );
		else if ( !firing && _roar.IsValid() )
		{
			_roar.Stop();
			_roar = default;
		}
	}

	/// <summary>The SNOOZEFEST (weapon.gd's tranq()): each shot is a tranquilizer dart, with a puff from the muzzle.</summary>
	[Property, Group( "Cruelty Squad" )] public bool Dart { get; set; }
	[Property, Group( "Cruelty Squad" )] public Model DartModel { get; set; }
	[Property, Group( "Cruelty Squad" )] public Texture DartPuffTexture { get; set; }

	/// <summary>The Cerebral Bore (weapon.gd's bore()): each shot launches a homing bore and costs the shooter 10 health.</summary>
	[Property, Group( "Cruelty Squad" )] public bool Bore { get; set; }
	[Property, Group( "Cruelty Squad" )] public Model BoreModel { get; set; }
	[Property, Group( "Cruelty Squad" )] public SoundEvent BoreWhirSound { get; set; }
	[Property, Group( "Cruelty Squad" )] public SoundEvent BoreDrillSound { get; set; }

	/// <summary>The Zippy 3000 (weapon.gd's zippy()): each pull fires, goes off in your hand, or does nothing, a third each.</summary>
	[Property, Group( "Cruelty Squad" )] public bool Zippy { get; set; }

	/// <summary>The game's weapon button picture, by its mount path: the toolbar icon (DisplayIcon) is loaded from it.</summary>
	[Property, Group( "Cruelty Squad" )] public string IconPath { get; set; }

	/// <summary>Which Cruelty Squad gun this is (CrueltySquadWeaponInfo.Id): guns alike share ammo.</summary>
	[Property, Group( "Cruelty Squad" )] public string WeaponId { get; set; }

	float _recoil;
	TimeSince _sinceFireSound = 10;

	/// <summary>The game never removes them; past this many the oldest go, so long fights don't bog the scene down.</summary>
	const int MaxFlechettes = 600;
	static readonly Queue<GameObject> Flechettes = new();

	// The game's reticle (Scripts/Reticle.gd): a red dot in a red seven-sided ring that jumps out when you fire, and a
	// green cross that jumps out when a shot hits something that can be hurt; both shrink back by a fifth a tick.
	float _shotRing;
	float _hitCross;
	readonly List<TimeUntil> _burst = [];

	/// <summary>Degrees: the game's recoil (± radians on each axis), or a shotgun's fixed pellet spread.</summary>
	public override Vector2 CurrentSpread
	{
		get
		{
			var radians = Ballistics.Pellets > 1 ? PelletSpread : _recoil;
			var degrees = radians * 180f / MathF.PI;
			return new Vector2( degrees, degrees ) * SpreadScale;
		}
	}

	bool _shotPending;
	TimeUntil _shotDue;

	protected override bool WantsPrimaryAttack() => !Baton && !Radiator && !_shotPending && !Reloading && base.WantsPrimaryAttack();

	// ---- The game's reload (weapon.gd's _input and process) ----
	// Hold the right mouse button (the game's 'reload' action) and the mouse turns the gun instead of the view: down tips it forward, from 0 to 75°. Past 45° with the
	// magazine not full, reload() tops it up from the reserve at once. Let go and it eases back up (rotation.x =
	// lerp(rotation.x, 0, 4 × delta) a physics tick). While R is held or the gun is past 5° it can't fire and the zoom
	// drops; a shot puts it straight back to 0. Over 1° generic_reload.wav plays, and the UI draws its reload gauge.
	float _dragAngle;
	bool _dragHeld;
	bool? _lookControls;
	SoundHandle _dragSound;

	/// <summary>Whether reloading keeps the gun from firing: a timed reload, the right button held, or the gun past 5°.</summary>
	bool Reloading => IsReloading || _dragHeld || _dragAngle > 5;

	/// <summary>Sandbox's own press-R reload is replaced by the drag.</summary>
	protected override bool WantsReload() => false;

	/// <summary>The right button is the reload drag, not a second attack.</summary>
	protected override bool WantsSecondaryAttack() => false;

	void UpdateDragReload()
	{
		var held = IsActive && !IsProxy && Owner is { } owner && owner.IsValid();
		var controller = held ? Owner.GameObject.Components.GetInDescendantsOrSelf<PlayerController>() : null;
		_dragHeld = held && Input.Down( "attack2" );

		if ( _dragHeld )
		{
			// The look stops while the button is down: the mouse's pitch goes into the gun (rotate_x(relative.y × sensitivity)).
			if ( controller.IsValid() )
			{
				_lookControls ??= controller.UseLookControls;
				controller.UseLookControls = false;
			}
			_dragAngle = Math.Clamp( _dragAngle + Input.AnalogLook.pitch, 0, 75 );

			if ( _dragAngle > 45 && UsesPrimaryClip && Clip1 < PrimaryClipSize && PrimaryAmmoType is not null && GetReserveAmmo( PrimaryAmmoType ) > 0 )
			{
				var shells = PrimaryClipSize - Clip1;
				DragReloadHost();
				if ( ViewModel.IsValid() && ViewModel.GetComponent<CrueltySquadViewModel>() is { } model )
					model.DragReloaded( shells );
			}
		}
		else
		{
			RestoreLook( controller );
			_dragAngle += (0 - _dragAngle) * (1 - MathF.Pow( 1 - 4 / 30f, Time.Delta * 30 ));
			if ( _dragAngle < 0.001f )
				_dragAngle = 0;
		}

		if ( ViewModel.IsValid() && ViewModel.GetComponent<CrueltySquadViewModel>() is { } view )
		{
			view.DragTilt = _dragAngle;

			// reload_sound.play() while past 1° (the game also seeks it to angle / 45 of the way through, each frame).
			if ( held && _dragAngle > 1 && view.ReloadSound is not null )
			{
				if ( !_dragSound.IsValid() || _dragSound.IsStopped )
				{
					_dragSound = PlayGunSound( view.ReloadSound, AimRay.Position );
					if ( _dragSound.IsValid() )
						_dragSound.Pitch = 0.92f;
				}
			}
			else if ( _dragSound.IsValid() )
			{
				_dragSound.Stop();
				_dragSound = default;
			}
		}
	}

	void RestoreLook( PlayerController controller )
	{
		if ( _lookControls is { } look )
		{
			if ( controller.IsValid() )
				controller.UseLookControls = look;
			else if ( Owner?.GameObject?.Components.GetInDescendantsOrSelf<PlayerController>() is { } c && c.IsValid() )
				c.UseLookControls = look;
		}
		_lookControls = null;
	}

	/// <summary>reload(): the magazine filled from the reserve, all at once.</summary>
	[Rpc.Host]
	void DragReloadHost()
	{
		if ( !UsesPrimaryClip || Clip1 >= PrimaryClipSize || PrimaryAmmoType is null )
			return;
		Clip1 += TakeReserveAmmo( PrimaryAmmoType, PrimaryClipSize - Clip1 );
	}

	protected override void OnAwake()
	{
		base.OnAwake();
		AutoReload = false; // the game never reloads by itself
		// The toolbar and kill feed show DisplayIcon; a copy of the prefab can come without it, so load it again.
		if ( (DisplayIcon is null || !DisplayIcon.IsValid()) && !string.IsNullOrEmpty( IconPath ) )
			DisplayIcon = Texture.Load( IconPath );
	}

	public override void PrimaryAttack()
	{
		if ( Zippy && !(UsesPrimaryClip && Clip1 <= 0) && !Reloading )
		{
			switch ( Random.Shared.Next( 3 ) )
			{
				case 2:
					return; // nothing happens
				case 1:
					ZippyMisfire();
					return;
			}
		}

		// nambu(): the trigger starts the fire animation; the shot itself goes off FireDelay later (see OnUpdate).
		if ( FireDelay > 0 && !_shotPending && !(UsesPrimaryClip && Clip1 <= 0) && !Reloading )
		{
			_shotPending = true;
			_shotDue = FireDelay;
			if ( ViewModel.IsValid() && ViewModel.GetComponent<CrueltySquadViewModel>() is { } view )
			{
				view.PlayOnce( view.FireAnimation );
				view.SkipNextFireAnimation = true;
			}
			return;
		}

		FireNow();
	}

	/// <summary>
	/// zippy()'s second outcome: a round gone, the fire sound and the muzzle light, rotation.x -= 0.1 on the view (ten
	/// times a shot's kick), and 5 damage to whoever's holding it. No bullet.
	/// </summary>
	void ZippyMisfire()
	{
		if ( UsesPrimaryClip )
			Clip1 -= 1;

		if ( FireSound is not null )
			PlayGunSound( FireSound, AimRay.Position );

		if ( ViewModel.IsValid() && ViewModel.GetComponent<CrueltySquadViewModel>() is { } view )
			view.FlareLight();

		if ( Owner is { } owner && owner.IsValid() )
		{
			if ( !owner.IsProxy )
				owner.EyeAngles = owner.EyeAngles.WithPitch( owner.EyeAngles.pitch - 0.1f * 180f / MathF.PI );

			var body = owner.GameObject.Components.GetAll<IDamageable>( FindMode.EverythingInSelfAndDescendants ).FirstOrDefault();
			body?.OnDamage( new DamageInfo { Damage = 5, Position = AimRay.Position, Origin = AimRay.Position, Attacker = owner.GameObject, Weapon = GameObject } );
		}
	}

	void FireNow()
	{
		var rounds = Clip1;
		base.PrimaryAttack();
		if ( Clip1 == rounds && UsesPrimaryClip )
			return; // didn't fire

		AfterShot();

		foreach ( var delay in Burst )
			_burst.Add( delay );
	}

	void AfterShot()
	{
		if ( WeaponId is "sniper" or "mauser" or "gas" or "bore" )
			_zoom = false;

		_recoil += RecoilPerShot;
		_shotRing = 1;
		_dragAngle = 0; // rotation.x = initrot.x before shoot()

		var aim = AimRay;
		var tr = Scene.Trace.Ray( aim, Ballistics.Range ).IgnoreGameObjectHierarchy( GameObject.Root ).Run();
		if ( tr.Hit && tr.GameObject?.Components.GetInAncestorsOrSelf<IDamageable>() is not null )
			_hitCross = 1;

		if ( Scrambler )
			Scramble( aim );

		// gas(): a grenade at 60 m/s along the aim.
		if ( GasLauncher && !IsProxy )
			CrueltySquadGasGrenade.Throw( Scene, aim.Position + aim.Forward * 24, aim.Forward * 60 * Inch, BombletModel, RocketPuff,
				GasCloudSound, RocketFlyingSound, Owner?.GameObject ?? GameObject.Root, false );

		// flamethrower(): at 40 m/s plus the player's own velocity. The game starts it at the muzzle flash, 0.73 m out,
		// which on the RPO-80 is still inside its 1.03 m barrel; here it starts at the barrel's end (0.18 m right, 0.13 m
		// down), or short of it where a wall is closer.
		if ( Flamethrower && !IsProxy )
		{
			var look = Rotation.LookAt( aim.Forward );
			var muzzle = aim.Position + aim.Forward * 1.029f * Inch + look.Right * 0.179f * Inch + look.Down * 0.126f * Inch;
			var reach = Scene.Trace.Ray( aim.Position, muzzle ).IgnoreGameObjectHierarchy( GameObject.Root ).WithoutTags( "trigger", "water", "debris", "player" ).Run();
			if ( reach.Hit )
				muzzle = reach.EndPosition - aim.Forward * 2;
			var carry = Owner?.GameObject.Components.GetInDescendantsOrSelf<PlayerController>() is { } pc && pc.IsValid() ? pc.Velocity : Vector3.Zero;
			CrueltySquadFire.Shoot( Scene, muzzle, aim.Forward * 40 * Inch + carry, Owner?.GameObject ?? GameObject.Root, GameObject, true, FlameTexture, CrackleSound );
		}

		// tranq(): the dart from the gun (the Weapon node, at the eye) along the aim, and DART_mesh's Particles. The
		// puff comes out at the gun's muzzle, about half a metre ahead, a little right and down.
		if ( Dart )
		{
			if ( !IsProxy )
				CrueltySquadDart.Fire( Scene, aim.Position, aim.Forward, DartModel, RocketFlyingSound, Owner?.GameObject ?? GameObject.Root );
			var look = Rotation.LookAt( aim.Forward );
			var muzzle = aim.Position + aim.Forward * 0.55f * Inch + look.Right * 0.13f * Inch + look.Down * 0.09f * Inch;
			CrueltySquadDart.Puff( Scene, muzzle, aim.Forward, DartPuffTexture );
		}

		// bore(): the bore from the gun along the aim, and 10 damage to whoever fired it.
		if ( Bore )
		{
			if ( !IsProxy )
				CrueltySquadBore.Fire( Scene, aim.Position + aim.Forward * 12, aim.Forward, BoreModel, RocketFlyingSound, BoreWhirSound, BoreDrillSound,
					Owner?.GameObject ?? GameObject.Root, GameObject );
			if ( Owner is { } shooter && shooter.IsValid() )
			{
				var body = shooter.GameObject.Components.GetAll<IDamageable>( FindMode.EverythingInSelfAndDescendants ).FirstOrDefault();
				body?.OnDamage( new DamageInfo { Damage = 10, Position = aim.Position, Origin = aim.Position, Attacker = shooter.GameObject, Weapon = GameObject } );
			}
		}

		// light(): from LIGHT/Position3D (0.97 m ahead, 0.15 m right, 0.23 m down; the gun slides left while aiming) at
		// 60 m/s towards Front_Pos_Helper, 55.3 m out along the aim, so the rounds close in on the middle of the view.
		// Where a wall is nearer than the muzzle, it starts at the wall.
		if ( LightGun && !IsProxy )
		{
			var look = Rotation.LookAt( aim.Forward );
			var slide = ViewModel.IsValid() && ViewModel.GetComponent<CrueltySquadViewModel>() is { } lightView ? lightView.AimSlideNow : 0;
			var muzzle = aim.Position + aim.Forward * 0.966f * Inch + look.Right * (0.153f - slide) * Inch + look.Down * 0.231f * Inch;
			var reach = Scene.Trace.Ray( aim.Position, muzzle ).IgnoreGameObjectHierarchy( GameObject.Root ).WithoutTags( "trigger", "water", "debris", "player" ).Run();
			if ( reach.Hit )
				muzzle = reach.EndPosition - aim.Forward * 2;
			var target = aim.Position + aim.Forward * 55.3106f * Inch;
			CrueltySquadLightBullet.Fire( Scene, muzzle, (target - muzzle).Normal * 60 * Inch, Owner?.GameObject ?? GameObject.Root, GameObject, true,
				LightHoleDecal ?? GameResource.Load<DecalDefinition>( $"mount://crueltysquad/{CrueltySquadMount.BigHoleDecal}" ) );
		}

		// player_weapon.rotation.z = rand_range(-roll, roll).
		if ( ShotRoll > 0 && ViewModel.IsValid() && ViewModel.GetComponent<CrueltySquadViewModel>() is { } rollView )
			rollView.RollShot( Random.Shared.Float( -ShotRoll, ShotRoll ) );

		// rocket_launcher(): from the gun, straight along the aim.
		if ( RocketLauncher && !IsProxy )
			CrueltySquadRocket.Fire( Scene, aim.Position + aim.Forward * 24, aim.Forward, ExplosionKit, Owner?.GameObject ?? GameObject.Root );

		// rotation.x -= kick on the game's camera: the view tips up and stays there.
		if ( Kick > 0 && Owner is { } owner && owner.IsValid() && !owner.IsProxy )
		{
			var kick = RandomKick ? Random.Shared.Float( 0, Kick ) : Kick;
			owner.EyeAngles = owner.EyeAngles.WithPitch( owner.EyeAngles.pitch - kick * 180f / MathF.PI );
		}
	}

	protected override void OnEnabled()
	{
		base.OnEnabled();
		_shotPending = false;
		ShowDropped();
	}

	void ShowDropped()
	{
		var show = !IsHeld;
		if ( Dropped.IsValid() && Dropped.Enabled != show )
			Dropped.Enabled = show;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		ShowDropped();
		UpdateLaserDot();
		UpdateDragReload();
		UpdateFlamethrower();
		UpdateZoom();

		// lerp(radius, min, 0.2) per physics tick (30 a second), for the reticle's ring, hit cross and shooter line
		var shrink = 1 - MathF.Pow( 0.8f, Time.Delta * 30 );
		_shotRing -= _shotRing * shrink;
		_hitCross -= _hitCross * shrink;

		// recoil = lerp(recoil, 0, 4 * delta)
		_recoil += (0 - _recoil) * Math.Clamp( 4 * Time.Delta, 0, 1 );

		// nambu_fire(): the delayed shot, if the gun is still out.
		if ( _shotPending && _shotDue )
		{
			_shotPending = false;
			if ( !IsProxy && IsActive && !Reloading && !(UsesPrimaryClip && Clip1 <= 0) )
				FireNow();
		}

		// The rest of a burst fires on its own timers, while there are rounds.
		for ( var i = _burst.Count - 1; i >= 0; i-- )
		{
			if ( !_burst[i] )
				continue;

			_burst.RemoveAt( i );
			if ( IsProxy || (UsesPrimaryClip && Clip1 <= 0) || Reloading )
				continue;

			var rounds = Clip1;
			base.PrimaryAttack();
			if ( Clip1 != rounds || !UsesPrimaryClip )
				AfterShot();
		}
	}

	/// <summary>
	/// Where the gun's RayCast (2000 m out from the eye) lands, the dot sits. It's dithered away within 1.157 m of the
	/// camera (by its material), and its vertices shake by up to a centimetre every frame.
	/// </summary>
	void UpdateLaserDot()
	{
		var show = LaserDot && LaserDotModel is not null && IsActive && Owner is { } owner && owner.IsValid();
		SceneTraceResult tr = default;
		if ( show )
		{
			var aim = AimRay;
			tr = Scene.Trace.Ray( aim, 2000 * 39.3701f )
				.IgnoreGameObjectHierarchy( Owner.GameObject.Root )
				.WithoutTags( "trigger", "water", "debris" )
				.Run();
			show = tr.Hit;
		}

		if ( !show )
		{
			if ( _laserDot.IsValid() )
				_laserDot.Enabled = false;
			return;
		}

		if ( !_laserDot.IsValid() )
		{
			_laserDot = Scene.CreateObject( true );
			_laserDot.Name = "laser dot";
			_laserDot.NetworkMode = NetworkMode.Never;
			var renderer = _laserDot.AddComponent<ModelRenderer>();
			renderer.Model = LaserDotModel;
			renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		}
		_laserDot.Enabled = true;
		_laserDot.WorldPosition = tr.HitPosition + Vector3.Random * 0.01f * 39.3701f;
		_laserDot.WorldScale = 1 + Random.Shared.Float( -0.1f, 0.1f );
	}

	void UpdateZoom()
	{
		var held = IsActive && !IsProxy && Owner is { } owner && owner.IsValid();
		if ( !held || Reloading )
			_zoom = false;
		else if ( Input.Pressed( "run" ) )
			_zoom = !_zoom;

		if ( held && ViewModel.IsValid() && ViewModel.GetComponent<CrueltySquadViewModel>() is { } view )
		{
			view.Scoped = Scoped;
			view.Sway = _lastCamera < 0.5f ? _cameraSway : null;
			view.AimSlide = !_zoom ? 0 : WeaponId == "ar" ? 0.135f : WeaponId is "sniper" or "mauser" ? 0 : 0.155f;
		}

		// PaletteLimiter.shader's scope: the picture in shades of grey (there, of red × 1.5).
		var scope = held && Scoped;
		var camera = Scene.Camera;
		if ( scope && camera.IsValid() && !_scopeGrey.IsValid() )
		{
			_scopeGrey = camera.GameObject.AddComponent<ColorAdjustments>();
			_scopeGrey.Flags |= ComponentFlags.NotSaved | ComponentFlags.NotNetworked;
			_scopeGrey.Saturation = 0;
			_scopeGrey.Brightness = 1.3f;
		}
		if ( _scopeGrey.IsValid() )
			_scopeGrey.Enabled = scope;
	}

	protected override void OnDisabled()
	{
		base.OnDisabled();
		_zoom = false;
		RestoreLook( null );
		if ( _roar.IsValid() )
			_roar.Stop();
		_dragHeld = false;
		_dragAngle = 0;
		if ( _dragSound.IsValid() )
			_dragSound.Stop();
		if ( _scopeGrey.IsValid() )
			_scopeGrey.Enabled = false;
		if ( _laserDot.IsValid() )
			_laserDot.Enabled = false;
	}

	protected override void OnDestroy()
	{
		base.OnDestroy();
		if ( _scopeGrey.IsValid() )
			_scopeGrey.Destroy();
		if ( _laserDot.IsValid() )
			_laserDot.Destroy();
	}

	public override void DrawCrosshair( Painter painter, Vector2 center )
	{
		// Scope.gd: two red lines swinging in to the middle, and one across it (its time goes up by 1 a physics tick,
		// 30 a second; sin(t × 0.02) + 1 × 0.5 is sin + 0.5).
		if ( Scoped )
		{
			var size = Screen.Size;
			var a = Time.Now * 30 * 0.02f;
			painter.Fill = Fill.None;
			painter.Stroke = Stroke.Solid( new Color( 1, 0, 0 ), 1 );
			painter.Line( new Vector2( (MathF.Sin( a ) + 0.5f) * size.x, (MathF.Cos( a ) + 0.5f) * size.y ), size * 0.5f );
			painter.Line( new Vector2( (MathF.Cos( a ) + 0.5f) * size.x, (MathF.Sin( a ) + 0.5f) * size.y ), size * 0.5f );
			painter.Line( new Vector2( 0, size.y / 2 ), new Vector2( size.x, size.y / 2 ) );
		}

		DrawReticle( painter, center );
		DrawReloadGauge( painter );
	}

	/// <summary>
	/// Reticle.gd, in screen pixels (the game draws it on the window, unscaled): a filled dot 2 px round; the shot ring,
	/// its radius (r, r) from 5 px out to height/20 on a shot, drawn as draw_empty_circle's open 7-sided ring (corners
	/// at 0°, 1°, 52°, 103° ... 358° from the bottom right, so it's √2 r across); the green hit cross, height/10 at a
	/// hit, its two strokes 1° off straight; and the shooter line, pointing away from whoever just shot you. All of it
	/// eases back by a fifth each physics tick.
	/// </summary>
	void DrawReticle( Painter painter, Vector2 center )
	{
		var height = Screen.Height;
		// reticle_color: (0, 1, 0, 0.5) while a laser-dot gun is out, red otherwise.
		var color = LaserDot ? new Color( 0, 1, 0, 0.5f ) : new Color( 1, 0, 0 );

		painter.Stroke = Stroke.None;
		painter.Fill = color;
		painter.Circle( center, 2 );

		painter.Fill = Fill.None;
		painter.Stroke = Stroke.Solid( color, 1 );
		var ring = 5 + (height / 20f - 5) * _shotRing;
		DrawEmptyCircle( painter, center, new Vector2( ring, ring ), 7 );

		var cross = height / 10f * _hitCross;
		if ( cross > 0.05f )
		{
			painter.Stroke = Stroke.Solid( new Color( 0, 1, 0 ), 1 );
			DrawEmptyCircle( painter, center, new Vector2( 0, cross ), 2 );
			DrawEmptyCircle( painter, center, new Vector2( cross, 0 ), 2 );
		}

		// shot_line(): from the middle by (your position − theirs), turned into your view (x right, y back), times 50.
		if ( Owner is { } owner && owner.IsValid() && CrueltySquadReticle.ShooterLine( owner.GameObject.Root, out var away, out var length ) )
		{
			var eye = owner.GameObject.Root.WorldRotation;
			if ( owner.GameObject.Components.GetInDescendantsOrSelf<PlayerController>() is { } pc && pc.IsValid() )
				eye = Rotation.FromYaw( pc.EyeAngles.yaw );
			var offset = new Vector2( away.Dot( eye.Right ), -away.Dot( eye.Forward ) ) / Inch;
			painter.Stroke = Stroke.Solid( color, 1 );
			painter.Line( center, center + offset * length );
		}
	}

	/// <summary>
	/// Reticle.gd's draw_empty_circle(): from centre + radius, a line to the radius turned 1°, then on by 360 / resolution
	/// degrees (whole numbers) for each step, and a last line on from there. Godot's y runs down the screen, as here.
	/// </summary>
	static void DrawEmptyCircle( Painter painter, Vector2 center, Vector2 radius, int resolution )
	{
		static Vector2 Turn( Vector2 v, float degrees )
		{
			var a = degrees.DegreeToRadian();
			var (sin, cos) = (MathF.Sin( a ), MathF.Cos( a ));
			return new Vector2( v.x * cos - v.y * sin, v.x * sin + v.y * cos );
		}

		var counter = 1;
		var origin = center + radius;
		for ( var i = 0; i < resolution; i++ )
		{
			var end = center + Turn( radius, counter );
			painter.Line( origin, end );
			counter += 360 / resolution;
			origin = end;
		}
		painter.Line( origin, center + Turn( radius, counter ) );
	}

	/// <summary>
	/// UI.gd's draw_reload(). The UI layer is a 1280 × 720 canvas scaled to the screen (rect_scale = resolution / 1280 by
	/// 720) and set in by an eighth of the width and a tenth of the height (its margins), so the gauge sits right of
	/// middle: a green line down from the top of the canvas, a 40-wide tick across it at 360 with "Reload" in the game's
	/// font after it, and a tick at the gun's angle / 75 of the screen's height in pixels (on the canvas, so it runs off
	/// the bottom well before 75°, as in the game). Shown while the button is held or the gun is past 5°.
	/// </summary>
	void DrawReloadGauge( Painter painter )
	{
		if ( !_dragHeld && _dragAngle <= 5 )
			return;

		var size = Screen.Size;
		var scale = new Vector2( size.x / 1280f, size.y / 720f );
		var margin = new Vector2( size.x / 8f, size.y / 10f );
		Vector2 At( float x, float y ) => margin + new Vector2( x * scale.x, y * scale.y );
		var green = new Color( 0, 1, 0, 1 );
		var x = 1280 / 2f;
		var tip = _dragAngle / 75 * size.y;

		painter.Fill = Fill.None;
		painter.Stroke = Stroke.Solid( green, MathF.Max( 1, scale.y ) );
		painter.Line( At( x, 0 ), At( x, 720 ) );
		painter.Line( At( x - 20, 360 ), At( x + 20, 360 ) );
		painter.Line( At( x - 20, tip ), At( x + 20, tip ) );

		// draw_string() puts the baseline at (x, 360): gamefont, 16 px with 4 px between letters (Notification_Label's).
		painter.Stroke = Stroke.None;
		painter.Fill = green;
		painter.TextStyle = TextStyle.Default with { FontName = "gamefont", FontSize = 16 * scale.y, LetterSpacing = 4 * scale.x, Color = green };
		painter.Text( "Reload", new Rect( At( x, 360 - 14 ), new Vector2( 200 * scale.x, 20 * scale.y ) ) );
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		StickFlechette( shot );

		// A volley comes through here once per pellet: one bang per trigger pull. The flamethrower's roar runs by itself.
		if ( FireSound is null || _sinceFireSound < 0.02f || Flamethrower )
			return;
		_sinceFireSound = 0;

		if ( Loud && !IsProxy )
			CrueltySquadNpc.AlertAround( WorldPosition, 20.68f * 39.3701f, 1.37f * 39.3701f );

		var pitch = FirePitch;
		if ( MagazinePitchOffset >= 0 && PrimaryClipSize > 0 )
			pitch *= (float)(Clip1 + 1) / PrimaryClipSize + MagazinePitchOffset;
		if ( FireRandomPitch )
			pitch *= Random.Shared.Float( 0.9f, 1.1f );

		var handle = PlayGunSound( FireSound, WorldPosition );
		if ( handle.IsValid() )
			handle.Pitch = pitch;
	}

	/// <summary>
	/// The game's gun sounds are plain AudioStreamPlayers on the player's Weapon node: heard at full level, not placed
	/// in the world. For whoever holds the gun they play flat (no distance, no panning); everyone else hears them from
	/// where the gun is.
	/// </summary>
	SoundHandle PlayGunSound( SoundEvent sound, Vector3 at )
	{
		var handle = Sound.Play( sound, at );
		if ( handle.IsValid() && !IsProxy )
		{
			handle.SpacialBlend = 0;
			handle.DistanceAttenuation = false;
		}
		return handle;
	}

	enum BatonState { Ready, Raising, Swinging }
	BatonState _baton;
	TimeSince _batonRaised;
	TimeUntil _batonStrike, _batonDone;
	bool _strikePending;
	float _fovPunch;

	const float Inch = 39.3701f;

	// The baton doesn't fire (see WantsPrimaryAttack): its swing is driven from OnControl.

	protected override void OnControl()
	{
		base.OnControl();
		if ( Baton )
			BatonControl();
		if ( Radiator )
			RadiatorControl();
	}

	// radiator() and the weapon's physics tick (30 a second, the game's physics rate).
	float _cylinderVelocity;
	float _cylinderAngle;
	float _radiatorTicks;
	TimeUntil _radiatorReady;
	SoundHandle _radiatorSpin;

	void RadiatorControl()
	{
		_radiatorTicks += Time.Delta * 30;
		var held = Input.Down( "attack1" ) && !Reloading;
		while ( _radiatorTicks >= 1 )
		{
			_radiatorTicks -= 1;
			RadiatorTick( held );
		}

		if ( ViewModel.IsValid() && ViewModel.GetComponent<CrueltySquadViewModel>() is { } view )
		{
			view.SpinAngle = _cylinderAngle;
			view.GlowEnergy = _cylinderVelocity * 10;
		}

		if ( _radiatorSpin is { IsValid: true } )
			_radiatorSpin.Position = AimRay.Position;
	}

	/// <summary>
	/// One physics tick. Held: the spin sound plays on (pitch clamp(v × 10 + 0.01, 2, 4)), v += 0.005, and from v 0.1 a
	/// burst goes off whenever the 0.8 s timer has run out. Always: the cylinder turns by v, the light glows at v × 10, and
	/// v eases back to 0 by a hundredth.
	/// </summary>
	void RadiatorTick( bool held )
	{
		if ( held )
		{
			if ( RadiatorSpinSound is not null && _radiatorSpin is not { IsValid: true, IsPlaying: true } )
				_radiatorSpin = PlayGunSound( RadiatorSpinSound, AimRay.Position );
			if ( _radiatorSpin is { IsValid: true } )
				_radiatorSpin.Pitch = Math.Clamp( _cylinderVelocity * 10 + 0.01f, 2, 4 );

			_cylinderVelocity += 0.005f;
			if ( _cylinderVelocity >= 0.1f && _radiatorReady )
			{
				_radiatorReady = 0.8f;
				RadiatorBurst();
			}
		}

		_cylinderAngle -= _cylinderVelocity;
		_cylinderVelocity -= _cylinderVelocity * 0.01f;
	}

	/// <summary>
	/// The burst: Rad_Sound2, the beam (Radiation_Area: a 7 m cylinder of radius 0.53 m from 0.67 m ahead, which hurts
	/// everything in it by 50 whatever's in the way), its shimmering cone, and six radiation clouds at 4 to 9 m.
	/// </summary>
	void RadiatorBurst()
	{
		var aim = AimRay;
		var attacker = Owner?.GameObject ?? GameObject.Root;
		if ( RadiatorBurstSound is not null )
			PlayGunSound( RadiatorBurstSound, aim.Position );

		_shotRing = 1;
		if ( CrueltySquadRadiation.Beam( Scene, aim, attacker, this ) > 0 )
			_hitCross = 1;
		for ( var r = 0; r < 6; r++ )
			CrueltySquadRadiation.Cloud( Scene, aim.Position + aim.Forward * (r + 4) * Inch, attacker, this );
	}

	CrueltySquadViewModel BatonView => ViewModel.IsValid() ? ViewModel.GetComponent<CrueltySquadViewModel>() : null;

	void BatonControl()
	{
		switch ( _baton )
		{
			case BatonState.Ready:
				if ( Input.Pressed( "attack1" ) )
				{
					// blackjack(): timer.start(0.4) and Baton_Fire, raising it.
					_baton = BatonState.Raising;
					_batonRaised = 0;
					BatonView?.PlayHeld( "Baton_Fire" );
				}
				break;

			case BatonState.Raising:
				if ( Input.Down( "attack1" ) )
					break;

				if ( _batonRaised < 0.4f )
				{
					// Let go too soon: timer.stop(), back to Baton_Idle.
					_baton = BatonState.Ready;
					BatonView?.BackToIdle();
					break;
				}

				// Baton_Fire2 at 1.5×, Kicksound2, and the strike lands at the animation's length less 0.2 s.
				_baton = BatonState.Swinging;
				var length = BatonView?.PlayOnce( "Baton_Fire2", 1.5f ) ?? 0;
				if ( length <= 0 )
					length = 0.6f;
				_batonStrike = MathF.Max( length - 0.2f, 0.05f );
				_batonDone = MathF.Max( length / 1.5f, length - 0.2f ) + 0.05f;
				_strikePending = true;
				if ( BatonSwingSound is not null )
					PlayGunSound( BatonSwingSound, AimRay.Position );
				break;

			case BatonState.Swinging:
				if ( _strikePending && _batonStrike )
				{
					_strikePending = false;
					BatonStrike();
				}
				if ( !_strikePending && _batonDone )
					_baton = BatonState.Ready;
				break;
		}
	}

	/// <summary>blackjack_timeout(): whatever's within 3 m of the swing gets it.</summary>
	void BatonStrike()
	{
		var aim = AimRay;
		var tr = Scene.Trace.Ray( aim, 3 * Inch ).UseHitboxes().IgnoreGameObjectHierarchy( GameObject.Root )
			.WithoutTags( "trigger", "debris" ).Run();
		if ( !tr.Hit || !tr.GameObject.IsValid() )
			return;

		// Batonsound sits on the Weapon node, 1.3 m ahead and 0.46 m down: it's heard from beside you, not from the hit.
		if ( BatonHitSound is not null )
			Sound.Play( BatonHitSound, aim.Position + aim.Forward * 1.30754f * Inch + Vector3.Down * 0.455319f * Inch );

		// player_view.fov *= 1.02, easing back.
		_fovPunch = 0.02f;
		_hitCross = 1;

		// col_n = (origin + DOWN − (Front_Pos_Helper + UP × 3)).normalized(): back along the aim from the helper 55.3 m
		// ahead, tipped down. The player is thrown back along it at 5 m/s; what was hit gets add_velocity(5, col_n), so
		// it's thrown the other way (forward, a little up) unless armoured, and turns on the player.
		var knock = (-aim.Forward * 55.3106f + Vector3.Down * 4).Normal;
		if ( Owner is { } owner && owner.IsValid()
			&& owner.GameObject.Components.GetInDescendantsOrSelf<PlayerController>() is { } controller && controller.Body.IsValid() )
			controller.Body.Velocity += knock * 5 * Inch;

		if ( tr.GameObject.Components.GetInAncestorsOrSelf<CrueltySquadNpc>() is { } npc )
		{
			npc.KnockOut();
			npc.Push( -knock * 5 * Inch, Owner?.GameObject ?? GameObject.Root );
		}
	}

	readonly CrueltySquadCameraSway _cameraSway = new();
	/// <summary>The camera's sway this frame, for the view model to stay put under it.</summary>
	public CrueltySquadCameraSway CameraSway => _cameraSway;

	RealTimeSince _lastCamera = 999;

	/// <summary>
	/// The game's camera sway while this gun is out (CrueltySquadCameraSway): strafing rolls the view, walking moves
	/// it ahead of the gun and falling drops it a little (it only moves the picture; aim is untouched). Runs every
	/// frame on the holder's client.
	/// </summary>
	protected override void ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		base.ModifyCamera( camera, ref view );

		// Brought out again after a while: start level rather than carry on from where it was put away.
		if ( _lastCamera > 0.5f )
			_cameraSway.Reset();
		_lastCamera = 0;

		// fov = lerp(fov, target, 5 × delta), in Godot's vertical degrees; s&box's field of view is across.
		var aspect = Screen.Height > 0 ? Screen.Width / Screen.Height : 16f / 9f;
		var normal = 2 * MathF.Atan( MathF.Tan( view.FieldOfView.DegreeToRadian() / 2 ) / aspect ).RadianToDegree();
		if ( _sinceCamera > 0.5f || _fov <= 0 )
			_fov = normal;
		_sinceCamera = 0;
		var target = !_zoom ? normal : Scoped ? ScopeFov : normal * 0.6f;
		_fov += (target - _fov) * Math.Clamp( 5 * Time.Delta, 0, 1 );
		view.FieldOfView = (2 * MathF.Atan( MathF.Tan( _fov.DegreeToRadian() / 2 ) * aspect )).RadianToDegree();

		var controller = GameObject.Components.GetInAncestors<PlayerController>();
		var velocity = controller.IsValid() ? controller.Velocity : Vector3.Zero;
		// The camera moves under the gun, which stays where the view would be without it (CrueltySquadViewModel).
		_cameraSway.Step( velocity, Input.AnalogMove );
		view.Position += view.Rotation.Forward * _cameraSway.Forward + view.Rotation.Up * _cameraSway.Up;
		if ( _cameraSway.Roll != 0 )
			view.Rotation *= Rotation.FromRoll( _cameraSway.Roll );

		// The baton's hit widens the view a touch (fov lerps back at 5 × delta).
		if ( _fovPunch > 0.0001f )
		{
			view.FieldOfView *= 1 + _fovPunch;
			_fovPunch *= MathF.Exp( -5 * Time.Delta );
		}
	}

	/// <summary>
	/// The scrambler's round: a Cruelty Squad NPC scrambles itself (armour and immunity permitting); any other living
	/// NPC (the engine's NPCs: Sandbox's citizens, soldiers and the like) bursts into the same six tumours and is gone.
	/// </summary>
	void Scramble( Ray aim )
	{
		var tr = Scene.Trace.Ray( aim, Ballistics.Range ).UseHitboxes().IgnoreGameObjectHierarchy( GameObject.Root )
			.WithoutTags( "trigger", "debris" ).Run();
		if ( !tr.Hit || !tr.GameObject.IsValid() )
			return;

		if ( tr.GameObject.Components.GetInAncestorsOrSelf<CrueltySquadNpc>() is { } ours )
		{
			ours.Scramble( Owner?.GameObject ?? GameObject.Root, GameObject );
			return;
		}

		if ( tr.GameObject.Components.GetInAncestorsOrSelf<Sandbox.Npcs.BaseNpc>() is { } npc && npc.IsValid() && npc.Health >= 1 )
		{
			var feet = npc.WorldPosition;
			var torso = feet + (npc.EyePosition - feet) * 0.75f;
			CrueltySquadCancer.Burst( Scene, torso, CancerModel, CancerSound, CancerGibs, CancerSlapSound );
			CrueltySquadKillFeed.Report( Scene, npc.DisplayName, Owner?.GameObject ?? GameObject.Root, GameObject, "" );
			npc.GameObject.Destroy();
		}
	}

	/// <summary>The DNA scrambler leaves DNA_Decal.tscn (and its slap) instead of a bullet hole.</summary>
	protected override void OnShootImpact( in ShotEffect shot )
	{
		if ( RocketLauncher || GasLauncher || Bore || Dart || Flamethrower || LightGun )
			return; // the rocket, the grenade, the bore, the dart, the fire and the light make their own mess

		if ( !Scrambler )
		{
			base.OnShootImpact( in shot );
			return;
		}

		if ( !shot.Hit )
			return;

		if ( ScramblerImpactSound is not null )
			Sound.Play( ScramblerImpactSound, shot.HitPosition );

		if ( ScramblerDecal is null || (shot.HitObject.IsValid() && (shot.HitObject.Components.GetInAncestorsOrSelf<CrueltySquadNpc>() is not null
			|| shot.HitObject.Components.GetInAncestorsOrSelf<Sandbox.Npcs.BaseNpc>() is not null)) )
			return;

		var go = new GameObject( true, "dna splat" );
		go.NetworkMode = NetworkMode.Never;
		go.WorldPosition = shot.HitPosition + shot.Normal * 0.5f;
		go.WorldRotation = Rotation.LookAt( -shot.Normal ) * Rotation.FromRoll( Random.Shared.Float( 0, 360 ) );
		var decal = go.AddComponent<Decal>();
		decal.Decals = [ScramblerDecal];
		decal.Depth = 4;
		if ( shot.HitObject.IsValid() && !shot.HitObject.Tags.Has( "debris" ) )
			go.SetParent( shot.HitObject, true );
	}

	/// <summary>
	/// weapon.gd's flechette(): a dart left in what the pellet hit, at the hit point and pointing back at the shooter,
	/// parented to it so it rides along with doors and props. The game only leaves them in level geometry and props,
	/// not in people.
	/// </summary>
	void StickFlechette( ShotEffect shot )
	{
		if ( shot.Hit )
			StickFlechette( shot.HitObject, shot.HitPosition, shot.Normal, AimRay.Position, FlechetteModel, FlechetteScale );
	}

	/// <summary>A flechette stuck where a pellet hit (the player's and the enemies' guns alike).</summary>
	public static void StickFlechette( GameObject hit, Vector3 at, Vector3 normal, Vector3 from, Model model, float scale )
	{
		if ( model is null || scale <= 0 || !hit.IsValid() )
			return;

		var damageable = hit.Components.GetInAncestorsOrSelf<IDamageable>();
		if ( damageable is not null and not CrueltySquadBreakable )
			return;

		var toShooter = from - at;
		if ( toShooter.Length < 0.01f )
			toShooter = normal;

		var dart = new GameObject( true, "flechette" );
		dart.NetworkMode = NetworkMode.Never;
		dart.WorldTransform = new Transform( at, Rotation.LookAt( toShooter.Normal ), scale );
		var renderer = dart.AddComponent<ModelRenderer>();
		renderer.Model = model;
		dart.SetParent( hit, true );

		Flechettes.Enqueue( dart );
		while ( Flechettes.Count > MaxFlechettes )
		{
			var oldest = Flechettes.Dequeue();
			if ( oldest.IsValid() )
				oldest.Destroy();
		}
	}
}
