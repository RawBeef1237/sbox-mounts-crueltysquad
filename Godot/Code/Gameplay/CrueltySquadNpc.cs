using System;

namespace CrueltySquad;

/// <summary>
/// A Cruelty Squad enemy or civilian, ported from EnemyHandler.gd and E_Grunt_Movement_New.gd.
/// <list type="bullet">
/// <item>Idle, it looks about; half of them pace between where they stood and a spot 5 m off.</item>
/// <item>It spots a player it can see in front of it after 0.5 s, and hears gunfire within 20 m.</item>
/// <item>Once it has spotted you it runs at you over the navmesh until you're within its engage distance (or it feels
/// like shooting), then stops, turns to you and, after its reaction time, fires its gun: weapon.gd's damage and fire
/// rate with the enemy spread (±0.1 rad), in bursts if it bursts.</item>
/// <item>Melee attackers run you down and hit when in reach. Civilians and anyone below their flee health run away.</item>
/// <item>Shot, it cries out and alerts everyone within 7 m. A head shot kills outright. At zero health it plays a death
/// animation, drops its gun and stays as a corpse; far enough below (gib health) it bursts.</item>
/// <item>It forgets you after about 33 s out of sight.</item>
/// </list>
/// </summary>
public sealed partial class CrueltySquadNpc : Component, Component.IDamageable
{
	const float Inch = 39.3701f;
	const float Tick = 1 / 60f;

	[Property] public SkinnedModelRenderer Renderer { get; set; }
	[Property] public CharacterController Controller { get; set; }
	[Property] public Collider Hitbox { get; set; }

	[Property, Group( "Stats" )] public float Health { get; set; } = 100;
	public float MaxHealth => StartHealth;
	[Property, Group( "Stats" )] public float StartHealth { get; set; } = 100;
	[Property, Group( "Stats" )] public float Armor { get; set; }
	[Property, Group( "Stats" )] public bool Civilian { get; set; }
	[Property, Group( "Stats" )] public float FleeHealth { get; set; } = 25;
	[Property, Group( "Stats" )] public float GibHealth { get; set; } = -50;

	[Property, Group( "Behaviour" )] public float MoveSpeed { get; set; } = 4.5f;
	[Property, Group( "Behaviour" )] public float EngageDistance { get; set; } = 7;
	[Property, Group( "Behaviour" )] public float ReactionTime { get; set; } = 9;
	[Property, Group( "Behaviour" )] public bool Burst { get; set; }
	[Property, Group( "Behaviour" )] public int BurstSize { get; set; } = 15;
	[Property, Group( "Behaviour" )] public bool Melee { get; set; }
	[Property, Group( "Behaviour" )] public float MeleeDamage { get; set; } = 75;
	[Property, Group( "Behaviour" )] public float MeleeRange { get; set; } = 1.5f;
	[Property, Group( "Behaviour" )] public float HeadHeight { get; set; } = 1.5f;
	[Property, Group( "Behaviour" )] public float EyeHeight { get; set; } = 1.5f;

	[Property, Group( "Weapon" )] public bool Armed { get; set; }
	[Property, Group( "Weapon" )] public string WeaponId { get; set; }
	[Property, Group( "Weapon" )] public float WeaponDamage { get; set; } = 20;
	[Property, Group( "Weapon" )] public float WeaponDelay { get; set; } = 0.1f;
	[Property, Group( "Weapon" )] public int WeaponPellets { get; set; } = 1;

	/// <summary>The gun's index in the game (weapon.gd's W_* enum): what kind of shot it fires.</summary>
	[Property, Group( "Weapon" )] public int WeaponIndex { get; set; } = -1;
	[Property, Group( "Weapon" )] public bool DoubleMg { get; set; }
	[Property, Group( "Weapon" )] public Model FlechetteModel { get; set; }
	[Property, Group( "Weapon" )] public float FlechetteScale { get; set; }
	[Property, Group( "Weapon" )] public Texture RocketPuff { get; set; }
	[Property, Group( "Weapon" )] public SoundEvent RocketExplosionSound { get; set; }
	[Property, Group( "Weapon" )] public SoundEvent RocketFlyingSound { get; set; }
	[Property, Group( "Weapon" )] public Model BombletModel { get; set; }
	[Property, Group( "Weapon" )] public SoundEvent GasCloudSound { get; set; }
	[Property, Group( "Weapon" )] public SoundEvent RadiatorBurstSound { get; set; }

	CrueltySquadExplosionKit _kit;
	CrueltySquadExplosionKit ExplosionKit => _kit ??= new CrueltySquadExplosionKit
	{
		Puff = RocketPuff,
		Sound = RocketExplosionSound,
		FlyingSound = RocketFlyingSound,
		BombletModel = BombletModel,
	};

	float _radiatorVelocity;
	[Property, Group( "Weapon" )] public float WeaponPelletSpread { get; set; }

	[Property, Group( "Sounds" )] public SoundEvent FireSound { get; set; }
	[Property, Group( "Sounds" )] public SoundEvent PainSound { get; set; }
	[Property, Group( "Sounds" )] public SoundEvent AttackSound { get; set; }

	/// <summary>Acid_Spray_Weapon.gd (the flower): it lobs acid balls from this far ahead of it, every tick, instead of shooting.</summary>
	[Property, Group( "Behaviour" )] public bool AcidSpray { get; set; }
	[Property, Group( "Behaviour" )] public float AcidForward { get; set; }
	[Property, Group( "Behaviour" )] public Model AcidBallModel { get; set; }
	[Property, Group( "Behaviour" )] public Texture AcidTexture { get; set; }

	/// <summary>flesh_rat.gd's immortal (the zombies): it gets up again 200 ticks after it dies, with 50 health (Undie).</summary>
	[Property, Group( "Behaviour" )] public bool Immortal { get; set; }

	/// <summary>flesh_rat.gd: it walks (at this rate) after the player, rather than running; 0 for everyone else.</summary>
	[Property, Group( "Behaviour" )] public float WalkRate { get; set; }
	[Property, Group( "Sounds" )] public SoundEvent FootstepSound { get; set; }

	/// <summary>flesh_rat.gd's Chatter: the zombies' gurgle, over and over while alive and a player is within 20 m.</summary>
	[Property, Group( "Sounds" )] public SoundEvent ChatterSound { get; set; }

	SoundHandle _chatter;
	[Property, Group( "Sounds" )] public SoundEvent GibSound { get; set; }

	[Property] public List<string> Animations { get; set; } = [];

	/// <summary>The gun's muzzle flash (Body/Muzzleflash), shown for a moment on each shot.</summary>
	[Property, Group( "Gore" )] public GameObject Flash { get; set; }

	/// <summary>EnemyHandler.gd's GIBS and DROPS, with each one's chance in percent.</summary>
	[Property, Group( "Gore" )] public List<Model> GibModels { get; set; } = [];

	/// <summary>Enemies among its GIBS (prefab paths): they come out alive where the body burst, thrown like the gibs.</summary>
	[Property, Group( "Gore" )] public List<string> GibNpcs { get; set; } = [];

	/// <summary>A velocity it starts with (a fleshrat thrown out of a bursting fleshman).</summary>
	[Property] public Vector3 LaunchVelocity { get; set; }

	/// <summary>Its bite poisons the player (Enemy_Melee_Weapon.gd's toxic: set_toxic()).</summary>
	[Property, Group( "Combat" )] public bool ToxicBite { get; set; }

	/// <summary>
	/// Collisions/Head, Torso and Legs: boxes in the renderer's space (half sizes in inches), and which part each is
	/// (0 body, 1 head, 2 legs).
	/// </summary>
	[Property, Group( "Hitboxes" )] public List<Transform> HitboxTransforms { get; set; } = [];
	[Property, Group( "Hitboxes" )] public List<Vector3> HitboxExtents { get; set; } = [];
	[Property, Group( "Hitboxes" )] public List<int> HitboxParts { get; set; } = [];
	[Property, Group( "Gore" )] public List<float> GibChances { get; set; } = [];
	[Property, Group( "Gore" )] public SoundEvent SlapSound { get; set; }

	[Property, Group( "Gore" )] public bool HasHead { get; set; }
	[Property, Group( "Gore" )] public Model HeadlessModel { get; set; }

	/// <summary>
	/// EnemyHandler.gd's poison_death (knifers, bioslaves, narcs): a second after it dies the body bursts in a cloud of
	/// toxic gas (Poison_Gas.tscn) and is gibbed.
	/// </summary>
	[Property, Group( "Gore" )] public bool PoisonDeath { get; set; }

	/// <summary>EnemyHandler.gd's cancer_immunity: the DNA scrambler does nothing to it.</summary>
	[Property, Group( "Gore" )] public bool CancerImmune { get; set; }

	/// <summary>The ball (Cancerball.tscn) its tumours are made of when it's scrambled, and their cry.</summary>
	[Property, Group( "Gore" )] public Model CancerModel { get; set; }
	[Property, Group( "Gore" )] public SoundEvent CancerSound { get; set; }
	[Property, Group( "Gore" )] public Texture GasTexture { get; set; }
	[Property, Group( "Gore" )] public SoundEvent GasSound { get; set; }

	bool _headOff;
	TimeUntil _flashHide;
	Transform? _flashRest;
	Rotation[] _flashRests;
	DamageInfo _lastDamage;

	public bool IsDead { get; private set; }

	// State, after the game's script.
	GameObject _target;
	bool _spotted, _inSight, _sightPotential, _alerted, _fleeing, _shootMode, _gibbed;

	// Knocked out (set_tranquilized): lying in its first death animation until it wakes and plays it back to get up.
	bool _knockedOut, _gettingUp;
	TimeUntil _wakeUp, _upAgain;

	/// <summary>Its name in the kill feed (the spawn menu's title for it).</summary>
	[Property] public string DisplayName { get; set; } = "Cruelty Squad NPC";

	// Who last hurt it and with what, for the kill feed.
	GameObject _killer, _killWeapon;
	string _killTags = "";

	/// <summary>Whether it's lying knocked out.</summary>
	public bool IsKnockedOut => _knockedOut;
	float _spotTime = 0.5f, _reaction, _burst, _lookYaw, _footstep;
	bool _burstReloading;
	int _time = Random.Shared.Next( 1, 100 ), _outOfSight;
	readonly int _alertness = Random.Shared.Next( 50, 200 );
	float _speed;
	Vector3 _velocity;
	List<Vector3> _path = [];
	Vector3? _patrolA, _patrolB;
	bool _patrolFlag;
	TimeUntil _nextShot, _nextMelee;
	SoundHandle _pain;
	string _anim;
	float _tickAccumulator;

	static readonly List<CrueltySquadNpc> All = [];

	protected override void OnEnabled()
	{
		All.Add( this );
	}

	protected override void OnDisabled()
	{
		All.Remove( this );
	}

	protected override void OnStart()
	{
		// The game jitters each enemy's speed by a metre a second either way.
		_speed = MoveSpeed != 0 ? MoveSpeed + Random.Shared.Float( -1, 1 ) : 0;
		_lookYaw = WorldRotation.Yaw();

		if ( Random.Shared.Int( 0, 1 ) == 0 && _speed != 0 )
		{
			_patrolA = WorldPosition;
			_patrolB = WorldPosition + Rotation.FromYaw( Random.Shared.Float( 0, 360 ) ).Forward * 5 * Inch;
		}

		// The level has no baked navmesh: build one the first time an NPC wakes. Until it's ready they run straight.
		if ( !Scene.NavMesh.IsEnabled )
		{
			Scene.NavMesh.IsEnabled = true;
			_ = Scene.NavMesh.Generate( Scene.PhysicsWorld );
		}

		Play( "Idle" );
		_velocity += LaunchVelocity;
	}

	/// <summary>Gunfire: everyone within <paramref name="radius"/> (and on about the same floor) comes to look.</summary>
	public static void AlertAround( Vector3 position, float radius, float height )
	{
		foreach ( var npc in All.ToArray() )
		{
			if ( !npc.IsValid() || npc.IsDead )
				continue;
			var offset = npc.WorldPosition - position;
			if ( offset.WithZ( 0 ).Length <= radius && MathF.Abs( offset.z ) <= height )
				npc.Alert( position );
		}
	}

	/// <summary>alert(): head (with a little scatter) for a disturbance, crying out, unless already busy.</summary>
	public void Alert( Vector3 position )
	{
		// Alerts come from players' gunfire and hits, which no target hides.
		if ( IsDead || NoTarget )
			return;

		// Civilians bolt from gunfire and hits, and calm down a while after.
		if ( Civilian )
		{
			Frighten();
			return;
		}

		if ( _spotted || _alerted )
			return;

		var goal = position + new Vector3( Random.Shared.Float( -3, 3 ), Random.Shared.Float( -3, 3 ), 0 ) * Inch;
		if ( !PathTo( goal ) )
			return;

		_alerted = true;
		PlayPain();
	}

	public void OnDamage( in DamageInfo damage )
	{
		if ( IsDead && _gibbed )
			return;

		// Set alight some other way (Sandbox's FireDamage, tagged fire and burn): it burns the way the RPO-80's fire
		// makes it burn instead (a Fire_Child on the body), and the other fire goes out.
		if ( (damage.Tags?.Has( "fire" ) ?? false) || (damage.Tags?.Has( "burn" ) ?? false) )
		{
			if ( !(damage.Tags?.Has( CrueltySquadBurn.Tag ) ?? false) )
			{
				foreach ( var other in GameObject.Root.Components.GetAll<FireDamage>( FindMode.EverythingInSelfAndDescendants ).ToArray() )
				{
					if ( other.GameObject != GameObject.Root && other.GameObject != GameObject )
						other.GameObject.Destroy();
					else
						other.Destroy();
				}
				Ignite( damage.Attacker, damage.Weapon );
				return;
			}
		}

		var amount = damage.Damage;
		var poison = damage.Tags?.Has( "poison" ) ?? false;
		if ( !poison )
			_lastDamage = damage;

		// Blood_Particle and Blood_Particle3 at the wound (gas eats away at it without a wound to spray from).
		if ( amount > 0.5f && !_gibbed && !poison )
		{
			CrueltySquadGore.Spray( Scene, damage.Position, damage.Position - damage.Origin );
			CrueltySquadGore.Splatter( Scene, damage.Position, damage.Position - damage.Origin, GameObject );
		}

		// Enemy_Torso.gd: which hitbox the hit found. The head passes on twice the damage and, on anything alive with a
		// head, pops it and kills outright (head_health = -1, soul.die()), armour or no armour; the legs pass on half.
		// Once dead it's Dead_Body and Dead_Head, which pass it all on and can't lose the head.
		var part = poison || IsDead ? HitPart.Body : PartHit( damage );
		var headshot = part == HitPart.Head && amount > 0.5f && !_bored;
		amount *= part switch { HitPart.Head => 2, HitPart.Legs => 0.5f, _ => 1 };

		// Armour turns bullets away entirely (soul.damage() returns); it only gives to piercing rounds (piercing_damage:
		// the Lux's light). Gas gets through. A head shot still kills.
		var piercing = damage.Tags?.Has( "piercing" ) ?? false;
		if ( Armor > 0 && !poison && !piercing )
		{
			AlertNearby();
			if ( !headshot )
				return;
			if ( damage.Attacker.IsValid() && !IsDead )
			{
				_killer = damage.Attacker;
				_killWeapon = damage.Weapon;
				_killTags = (damage.Tags?.ToString() ?? "") + " head";
			}
			if ( !_headOff )
				BlowHeadOff( damage );
			if ( !IsDead )
				Die();
			return;
		}

		if ( !IsDead && amount > 0.5f )
		{
			if ( !_alerted )
			{
				AlertNearby();
				_alerted = true;
			}
			PlayPain();

			// add_velocity(): a hit turns it on whoever fired (unless no target hides the player who did).
			if ( damage.Attacker.IsValid() && !(NoTarget && IsPlayer( damage.Attacker )) )
			{
				_target = damage.Attacker.Root;
				if ( !_spotted )
				{
					_spotted = true;
					_lookYaw = Rotation.LookAt( (_target.WorldPosition - WorldPosition).WithZ( 0 ) ).Yaw();
				}
			}
		}

		if ( Civilian && (amount > 0.5f || poison) )
			Frighten();

		Health -= amount;

		if ( damage.Attacker.IsValid() && !IsDead )
		{
			_killer = damage.Attacker;
			_killWeapon = damage.Weapon;
			_killTags = (damage.Tags?.ToString() ?? "") + (headshot ? " head" : "");
		}

		if ( headshot && !_headOff )
			BlowHeadOff( damage );

		if ( Health <= FleeHealth && (amount > 0.5f || poison) )
			_fleeing = true;

		if ( (Health <= 0 || headshot) && !IsDead )
			Die();

		// Burning (Fire_Child's 20.6 a time) kills but never bursts a body.
		if ( Health <= GibHealth && !_gibbed && amount != 20.6f )
			Gib();
	}

	enum HitPart { Body, Head, Legs }

	/// <summary>
	/// The hitbox a hit found: the first box the shot's line (from where it came, through where it landed) goes into,
	/// near where it landed. The body's own collider is rounder than the boxes, so a hit that grazes past them all
	/// counts by height: the legs below their top, the body above, and the head only if it was really in the head's
	/// box. Hits with no line (a fire on the body) are on the body.
	/// </summary>
	HitPart PartHit( in DamageInfo damage )
	{
		if ( HitboxTransforms.Count == 0 || !Renderer.IsValid() )
			return IsHeadHit( damage.Position ) ? HitPart.Head : HitPart.Body;

		var line = damage.Position - damage.Origin;
		var space = Renderer.GameObject.WorldTransform;
		var best = float.MaxValue;
		var found = HitPart.Body;
		var anyHit = false;
		var count = Math.Min( HitboxTransforms.Count, Math.Min( HitboxExtents.Count, HitboxParts.Count ) );

		if ( line.Length > 1 )
		{
			var direction = line.Normal;
			var from = damage.Origin;
			var length = line.Length + 2 * Inch;
			for ( var i = 0; i < count; i++ )
			{
				var box = space.ToWorld( HitboxTransforms[i] );
				if ( !RayBox( box, HitboxExtents[i], from, direction, length, out var t ) )
					continue;
				// Only boxes about where the shot landed (not ones it passed on its way, behind another body part).
				if ( (from + direction * t).Distance( damage.Position ) > 0.6f * Inch )
					continue;
				if ( t < best )
				{
					best = t;
					found = (HitPart)HitboxParts[i];
					anyHit = true;
				}
			}
		}
		if ( anyHit )
			return found;

		// By height, never the head.
		var local = space.PointToLocal( damage.Position );
		for ( var i = 0; i < count; i++ )
		{
			if ( HitboxParts[i] != (int)HitPart.Legs )
				continue;
			var top = HitboxTransforms[i].Position.z + MathF.Abs( HitboxExtents[i].z );
			if ( local.z <= top )
				return HitPart.Legs;
		}
		return HitPart.Body;
	}

	/// <summary>A ray against a box (half sizes <paramref name="extents"/> in its own space): the distance in, if it goes in.</summary>
	static bool RayBox( Transform box, Vector3 extents, Vector3 from, Vector3 direction, float length, out float t )
	{
		t = 0;
		var scale = box.Scale.x != 0 ? box.Scale.x : 1;
		var o = box.Rotation.Inverse * (from - box.Position) / scale;
		var d = box.Rotation.Inverse * direction / scale;
		var e = extents;
		float near = 0, far = length / scale;
		for ( var axis = 0; axis < 3; axis++ )
		{
			var oa = o[axis];
			var da = d[axis];
			var ea = MathF.Abs( e[axis] );
			if ( MathF.Abs( da ) < 1e-6f )
			{
				if ( oa < -ea || oa > ea )
					return false;
				continue;
			}
			var t1 = (-ea - oa) / da;
			var t2 = (ea - oa) / da;
			if ( t1 > t2 )
				(t1, t2) = (t2, t1);
			near = MathF.Max( near, t1 );
			far = MathF.Min( far, t2 );
			if ( near > far )
				return false;
		}
		t = near * scale;
		return true;
	}

	TimeUntil _calm;

	void Frighten()
	{
		if ( !_fleeing )
			PlayPain();
		_fleeing = true;
		_calm = 15;
	}

	/// <summary>
	/// Whether a hit is on the head (Collisions/Head, which follows the head bone): within its sphere around the head
	/// bone as the body is posed now, or, without a head bone, the top of the body.
	/// </summary>
	/// <summary>The middle of the head: a hand's breadth above the head bone (at the base of the skull), or the top of the body.</summary>
	public Vector3 HeadCentre => Renderer.IsValid() && Renderer.TryGetBoneTransform( "head", out var head )
		? head.Position + head.Rotation.Up * 0.12f * Inch
		: WorldPosition + Vector3.Up * HeadHeight * Inch;

	/// <summary>Whether a Cerebral Bore can go for this head: it's alive, the head's on and nothing's in it yet.</summary>
	public bool CanBeBored => !IsDead && !_headOff && !_gibbed && !_bored;

	bool _bored;
	int _boreHealth;
	float _boreAccumulator;
	SoundHandle _drill;
	GameObject _borer, _boreWeapon;

	/// <summary>
	/// _on_Bore_entered(): a bore's in the head. Boresound2 (boredrilling.wav) moves to the head and plays, and every
	/// tick (30 a second) the head loses 2 of its 50 (Enemy_Torso.gd takes one in _physics_process and one more in the
	/// damage(0) it calls) with blood spurting out of the top, until it pops: a head shot from whoever fired the bore.
	/// </summary>
	public void Bore( SoundEvent drill, GameObject attacker, GameObject weapon )
	{
		if ( !CanBeBored )
			return;
		_bored = true;
		_boreHealth = 50;
		_boreAccumulator = 0;
		_borer = attacker;
		_boreWeapon = weapon;
		if ( drill is not null )
			_drill = Sound.Play( drill, HeadCentre );
	}

	void UpdateBore()
	{
		if ( !_bored )
			return;

		if ( IsDead || _headOff || _gibbed )
		{
			StopBore();
			return;
		}

		_boreAccumulator += Time.Delta;
		while ( _boreAccumulator >= 1 / 30f && _bored )
		{
			_boreAccumulator -= 1 / 30f;
			_boreHealth -= 2;

			var head = HeadCentre;
			CrueltySquadGore.Spurt( Scene, head + Vector3.Up * 0.1f * Inch );

			if ( _boreHealth < 0 )
			{
				StopBore();
				// head_health below 0: die, and the head comes off as Head_Gib (Enemy_Torso.gd's damage()).
				OnDamage( new DamageInfo { Damage = 1, Position = head, Origin = head - Vector3.Up * Inch, Normal = Vector3.Up, Attacker = _borer, Weapon = _boreWeapon } );
			}
		}
	}

	void StopBore()
	{
		_bored = false;
		if ( _drill.IsValid() )
			_drill.Stop();
		_drill = default;
	}

	bool IsHeadHit( Vector3 position )
	{
		if ( _headOff )
			return false;

		if ( Renderer.IsValid() && Renderer.TryGetBoneTransform( "head", out var head ) )
		{
			// The bone sits at the base of the skull; the head's middle is a hand's breadth above it.
			var centre = head.Position + head.Rotation.Up * 0.12f * Inch;
			return position.Distance( centre ) <= 0.24f * Inch || position.z >= centre.z;
		}

		return position.z - WorldPosition.z >= HeadHeight * Inch;
	}

	void AlertNearby()
	{
		var at = _target.IsValid() ? _target.WorldPosition : WorldPosition;
		foreach ( var npc in All.ToArray() )
		{
			if ( npc != this && npc.IsValid() && !npc.IsDead && npc.WorldPosition.Distance( WorldPosition ) <= 7 * Inch )
				npc.Alert( at );
		}
	}

	void PlayPain()
	{
		if ( PainSound is null || (_pain.IsValid() && _pain.IsPlaying) )
			return;
		_pain = Sound.Play( PainSound, WorldPosition + Vector3.Up * EyeHeight * Inch );
	}

	/// <summary>
	/// EnemyHandler.gd's tranq_timeout() from the baton: knocked out cold for a minute (E_Grunt's tranqtimer), unless
	/// it's armoured or poisonous, or (not being a civilian) has already spotted you. Returns whether it went down.
	/// </summary>
	/// <summary>
	/// EnemyHandler.add_velocity(): unless armoured, the body's velocity changes by <paramref name="velocity"/> (the
	/// walk eases it away again), and it's alerted to the player and, if it hadn't spotted them, turns straight to them.
	/// </summary>
	public void Push( Vector3 velocity, GameObject by )
	{
		if ( IsDead || Armor > 0 )
			return;
		_velocity += velocity;

		if ( Civilian )
		{
			Frighten();
			return;
		}
		if ( !by.IsValid() || NoTarget || _knockedOut )
			return;
		if ( !_alerted )
		{
			AlertNearby();
			_alerted = true;
		}
		_target = by.Root;
		if ( !_spotted )
		{
			_spotted = true;
			_lookYaw = Rotation.LookAt( (_target.WorldPosition - WorldPosition).WithZ( 0 ) ).Yaw();
		}
	}

	// ---- Fire (EnemyHandler's on_fire, Fire_Child.gd) ----
	[Property, Group( "Fire" )] public Material GrilledMaterial { get; set; }
	[Property, Group( "Fire" )] public SoundEvent BurnPainSound { get; set; }
	[Property, Group( "Fire" )] public Texture FlameTexture { get; set; }
	[Property, Group( "Fire" )] public SoundEvent CrackleSound { get; set; }

	/// <summary>on_fire: once it's caught it stays caught, and nothing lights it again.</summary>
	public bool OnFire { get; private set; }
	bool _grilled;

	/// <summary>A fire touched it: unless it's burning already, a Fire_Child goes on the body, half a metre up from the middle of it, twice as tall.</summary>
	public void Ignite( GameObject attacker, GameObject weapon )
	{
		if ( OnFire || IsDead )
			return;
		OnFire = true;
		CrueltySquadBurn.Attach( GameObject, WorldPosition + Vector3.Up * 0.5f * Inch, 2, attacker, weapon, FlameTexture, CrackleSound, playerFire: false );
	}

	/// <summary>Fire_Child's 20.6 every 25 ticks: the cry becomes firedeath2.wav, and the first burn chars the body (grilled.tres).</summary>
	public void BurnDamage( float amount, GameObject attacker, GameObject weapon, Vector3 at )
	{
		if ( BurnPainSound is not null )
			PainSound = BurnPainSound;
		if ( !_grilled && GrilledMaterial is not null && Renderer.IsValid() )
		{
			Renderer.MaterialOverride = GrilledMaterial;
			_grilled = true;
		}
		OnDamage( CrueltySquadBurn.Damage( amount, at, attacker, weapon ) );
	}

	/// <summary>
	/// set_tranquilized(dart): the tranquilizer dart's in. EnemyHandler's tranqtimer (re)starts, and when its 2 s are up
	/// tranq_timeout(true) knocks it out, seen or not (unless it's armoured, dying of poison or dead by then).
	/// </summary>
	public void Tranquilize()
	{
		if ( IsDead )
			return;
		_tranqTimer = 2;
		_tranqPending = true;
	}

	bool _tranqPending;
	TimeUntil _tranqTimer;

	void UpdateTranquilizer()
	{
		if ( !_tranqPending || !_tranqTimer )
			return;
		_tranqPending = false;
		KnockOut( dart: true );
	}

	/// <summary>tranq_timeout(dart): a baton (dart false) only drops one that hasn't seen you; a dart drops anything.</summary>
	public bool KnockOut( bool dart = false )
	{
		if ( IsDead || Armor > 0 || PoisonDeath )
			return false;
		if ( !Civilian && !dart && (_spotted || _inSight) )
			return false;
		if ( _knockedOut )
			return true;

		_knockedOut = true;
		_gettingUp = false;
		_wakeUp = 60;
		_path.Clear();
		_velocity = _velocity.WithX( 0 ).WithY( 0 );
		Play( "Death1", loop: false, restart: true );
		return true;
	}

	/// <summary>Lying there; after a minute, tranq_timeout() plays the fall backwards and it's back on its feet.</summary>
	void UpdateKnockedOut( float dt )
	{
		_velocity = _velocity.WithX( 0 ).WithY( 0 );
		Move( dt );

		if ( !_gettingUp && _wakeUp )
		{
			_gettingUp = true;
			var length = PlayBackwards( "Death1" );
			_upAgain = length > 0 ? length : 1;
		}
		else if ( _gettingUp && _upAgain )
		{
			_knockedOut = _gettingUp = false;
			_fleeing = false;
			Play( "Idle", restart: true );
		}
	}

	/// <summary>An animation from its end to its start; returns how long that takes.</summary>
	float PlayBackwards( string name )
	{
		if ( !Renderer.IsValid() || !Animations.Contains( name ) )
			return 0;
		try
		{
			var sequence = Renderer.Sequence;
			if ( sequence is null )
				return 0;
			sequence.Name = name;
			_anim = name;
			sequence.Looping = false;
			var length = sequence.Duration;
			sequence.Time = length;
			sequence.PlaybackRate = -1;
			return length;
		}
		catch ( NullReferenceException )
		{
			return 0;
		}
	}

	/// <summary>
	/// flesh_rat.gd: while it's alive and the player is within 20 m, the chatter starts again whenever it's finished; it
	/// follows the body around and stops when it dies.
	/// </summary>
	void UpdateChatter()
	{
		if ( ChatterSound is null )
			return;

		if ( _chatter.IsValid() )
			_chatter.Position = WorldPosition + Vector3.Up * EyeHeight * 0.8f * Inch;

		if ( IsDead )
		{
			if ( _chatter.IsValid() && !_chatter.IsStopped )
				_chatter.Stop();
			return;
		}

		if ( _chatter.IsValid() && _chatter.IsPlaying )
			return;

		var near = Scene.GetAllComponents<PlayerController>().Any( p => p.WorldPosition.Distance( WorldPosition ) < 20 * Inch );
		if ( near )
			_chatter = Sound.Play( ChatterSound, WorldPosition + Vector3.Up * EyeHeight * 0.8f * Inch );
	}

	protected override void OnDestroy()
	{
		StopBore();
		if ( _chatter.IsValid() )
			_chatter.Stop();
		base.OnDestroy();
	}

	void Die()
	{
		CrueltySquadKillFeed.Report( Scene, DisplayName, _killer, _killWeapon, _killTags );
		IsDead = true;
		_undying = false;
		// immortal_death_time: 200 ticks.
		_reviveAt = 200 / 30f;
		_knockedOut = _gettingUp = false;
		Play( Random.Shared.Int( 0, 1 ) == 0 ? "Death1" : "Death2", loop: false );
		_velocity = Vector3.Zero;

		// The corpse stays, and can still be shot (to gib it), but no longer blocks.
		if ( Controller.IsValid() )
			Controller.Enabled = false;
		if ( Hitbox.IsValid() )
		{
			// The body lies down: keep a low hitbox for gibbing it, out of the way of what falls on it.
			Hitbox.Tags.Add( "debris" );
			if ( Hitbox is CapsuleCollider capsule )
			{
				_standingEnd ??= capsule.End;
				capsule.End = capsule.Start + Vector3.Up * 0.1f;
			}
		}
		GameObject.Tags.Add( "debris" );

		DropWeapon();

		if ( PoisonDeath )
			Invoke( 1, PoisonBurst );
	}

	Vector3? _standingEnd;
	TimeUntil _reviveAt;
	TimeUntil _undieDone;
	bool _undying;

	/// <summary>
	/// flesh_rat.gd, immortal and dead for 200 ticks: dead = false, the dead body's collision off and the torso's on,
	/// health 50, and Undie. Until Undie is over it doesn't move or attack.
	/// </summary>
	void Revive()
	{
		IsDead = false;
		Health = 50;
		_velocity = Vector3.Zero;
		if ( Controller.IsValid() )
			Controller.Enabled = true;
		if ( Hitbox.IsValid() )
		{
			Hitbox.Tags.Remove( "debris" );
			if ( Hitbox is CapsuleCollider capsule && _standingEnd is { } end )
				capsule.End = end;
		}
		GameObject.Tags.Remove( "debris" );

		_undying = true;
		var length = 1f;
		Play( "Undie", loop: false, restart: true );
		try
		{
			if ( Renderer.IsValid() && Renderer.Sequence is { } sequence && _anim == "Undie" )
				length = MathF.Max( sequence.Duration, 0.1f );
		}
		catch ( NullReferenceException )
		{
		}
		_undieDone = length;
	}

	/// <summary>
	/// Enemy_Torso.gd's cancer(), when a DNA scrambler round hits it: unless it's armoured or immune, six tendrils of
	/// tumour burst out of its chest in every direction and the body is simply gone. Returns whether it happened.
	/// </summary>
	public bool Scramble( GameObject attacker = null, GameObject weapon = null )
	{
		if ( IsDead || CancerImmune || Armor > 0 || !GameObject.IsValid() )
			return false;

		CrueltySquadKillFeed.Report( Scene, DisplayName, attacker, weapon, "" );

		var torso = WorldPosition + Vector3.Up * EyeHeight * 0.7f * Inch;

		// Cancerball.gd's gibs: chest, leg, arm, head (EnemyHandler.gd's GIBS 0, 1, 3 and 5).
		var gibs = new List<Model>();
		foreach ( var i in new[] { 0, 1, 3, 5 } )
		{
			if ( i < GibModels.Count && GibModels[i] is { } m )
				gibs.Add( m );
		}

		CrueltySquadCancer.Burst( Scene, torso, CancerModel, CancerSound, gibs, SlapSound );

		IsDead = true;
		GameObject.Destroy();
		return true;
	}

	/// <summary>poison_timeout(): Poison_Gas.tscn at the body, then damage(500) bursts it.</summary>
	void PoisonBurst()
	{
		if ( !GameObject.IsValid() )
			return;

		// The gas comes out even if the body was already blown apart.
		var at = WorldPosition + Vector3.Up * EyeHeight * 0.5f * Inch;
		CrueltySquadGas.Spawn( Scene, at, GasTexture, GasSound, ignore: GameObject );
		if ( _gibbed )
			return;

		_lastDamage = new DamageInfo { Damage = 25, Position = at, Origin = at - Vector3.Up * Inch };
		Health = MathF.Min( Health, GibHealth ) - 500;
		Gib();
	}

	/// <summary>The gun it carried, as a Cruelty Squad pickup (Gun_Pickup.tscn), a metre above it.</summary>
	void DropWeapon()
	{
		if ( string.IsNullOrEmpty( WeaponId ) )
			return;

		var prefab = GameObject.GetPrefab( $"mount://crueltysquad/weapons/{WeaponId}.prefab" );
		if ( prefab is null )
			return;

		try
		{
			// Gun_Pickup.tscn falls and tumbles; wake its body and toss it a little.
			var gun = prefab.Clone( new Transform( WorldPosition + Vector3.Up * Inch, WorldRotation ) );
			if ( gun.Components.Get<Rigidbody>( FindMode.EverythingInSelfAndDescendants ) is { } body )
			{
				body.Enabled = true;
				body.MotionEnabled = true;
				body.Gravity = true;
				body.StartAsleep = false;
				body.Velocity = (Vector3.Up * 3 + Vector3.Random.WithZ( 0 ) * 2) * Inch;
				body.AngularVelocity = Vector3.Random * 6;
			}

			// It falls and settles the way the game's pickups do (CrueltySquadDroppedGun), not on the physics engine.
			if ( gun.Components.Get<CrueltySquadDroppedGun>( FindMode.EverythingInSelfAndDescendants ) is { } loose )
				loose.Toss( (Vector3.Up * 3 + Vector3.Random.WithZ( 0 ) * 2) * Inch );
		}
		catch ( Exception e )
		{
			Log.Warning( $"Cruelty Squad: dropping {WeaponId}: {e.Message}" );
		}
	}

	void Gib()
	{
		_gibbed = true;
		SpawnGibs();
		SpawnGibNpcs();
		if ( GibSound is not null )
			Sound.Play( GibSound, WorldPosition + Vector3.Up * Inch );
		if ( Renderer.IsValid() )
			Renderer.Enabled = false;
		if ( Hitbox.IsValid() )
			Hitbox.Enabled = false;
		if ( !IsDead )
			Die();
		Invoke( 25, () => { if ( GameObject.IsValid() ) GameObject.Destroy(); } );
	}

	/// <summary>
	/// spawn_gib() for the enemies in GIBS (the fleshman's fleshrat): each comes out where the killing blow landed and
	/// flies away from it at the damage plus up to 10 m/s (new_gib.body.velocity).
	/// </summary>
	void SpawnGibNpcs()
	{
		if ( GibNpcs.Count == 0 || IsProxy )
			return;

		var at = _lastDamage.Position == default ? WorldPosition + Vector3.Up * Inch : _lastDamage.Position;
		var away = (_lastDamage.Position - _lastDamage.Origin).Normal;
		if ( away.IsNearlyZero() )
			away = Vector3.Up;

		foreach ( var prefab in GibNpcs )
		{
			try
			{
				var npc = GameObject.Clone( prefab, new Transform( at, Rotation.FromYaw( Random.Shared.Float( 0, 360 ) ) ) );
				if ( !npc.IsValid() )
					continue;
				if ( npc.Components.Get<CrueltySquadNpc>( FindMode.EverythingInSelfAndDescendants ) is { } rat )
					rat.LaunchVelocity = away * (_lastDamage.Damage + Random.Shared.Float( 0, 10 )) * Inch;
				if ( Networking.IsActive )
					npc.NetworkSpawn();
			}
			catch ( Exception e )
			{
				Log.Warning( $"Cruelty Squad: couldn't bring {prefab} out of {GameObject.Name}: {e.Message}" );
			}
		}
	}

	/// <summary>
	/// Enemy_Torso.gd on the head: a head shot pops the head off (it flies away from the shooter as Head_Gib) and the
	/// neck sprays.
	/// </summary>
	void BlowHeadOff( in DamageInfo damage )
	{
		if ( !HasHead || !Renderer.IsValid() )
			return;
		_headOff = true;

		var head = WorldPosition + Vector3.Up * HeadHeight * Inch;
		if ( Renderer.TryGetBoneTransform( "head", out var bone ) )
			head = bone.Position;

		// The headless body, carrying on with whatever it was doing.
		if ( HeadlessModel is not null && !HeadlessModel.IsError )
		{
			var sequence = _anim;
			Renderer.Model = HeadlessModel;
			_anim = null;
			if ( sequence is not null )
				Play( sequence, loop: !IsDead && !sequence.StartsWith( "Death" ) );
		}

		var away = (damage.Position - damage.Origin).Normal;
		if ( away.IsNearlyZero() )
			away = Vector3.Up;

		// Head_Gib.damage(damage, ...): under 3 it just drops; otherwise velocity -= collision_n × damage / mass (1),
		// straight away from the shot at the shot's own damage, in m/s.
		var headGib = GibModels.Count > 5 ? GibModels[5] : null;
		var speed = damage.Damage < 3 ? 0 : damage.Damage;
		CrueltySquadGib.Spawn( headGib, head, away * speed * Inch, SlapSound, Scene );

		for ( var i = 0; i < 4; i++ )
			CrueltySquadGore.Spray( Scene, head + Vector3.Random * 2, Vector3.Up + Vector3.Random * 0.5f );
		CrueltySquadGore.Splatter( Scene, head, away, GameObject );
	}

	/// <summary>
	/// spawn_gib(): each gib (and each organ that passes its chance) flies from the wound away from the shooter at the
	/// damage done plus up to 10, in metres a second.
	/// </summary>
	void SpawnGibs()
	{
		var at = _lastDamage.Position == default ? WorldPosition + Vector3.Up * EyeHeight * 0.6f * Inch : _lastDamage.Position;
		var away = (_lastDamage.Position - _lastDamage.Origin).Normal;
		if ( away.IsNearlyZero() )
			away = Vector3.Up;

		var speed = Math.Clamp( _lastDamage.Damage, 5, 40 );
		for ( var i = 0; i < GibModels.Count; i++ )
		{
			var chance = i < GibChances.Count ? GibChances[i] : 100;
			if ( i == 5 && _headOff )
				continue; // the head's already gone
			if ( Random.Shared.Float( 0, 100 ) >= chance )
				continue;

			var velocity = (away + Vector3.Random * 0.5f + Vector3.Up * 0.3f).Normal * (speed + Random.Shared.Float( 0, 10 )) * Inch;
			CrueltySquadGib.Spawn( GibModels[i], at, velocity, SlapSound, Scene );
		}

		for ( var i = 0; i < 3; i++ )
			CrueltySquadGore.Spray( Scene, at + Vector3.Random * 10, Vector3.Random );
	}

	protected override void OnUpdate()
	{
		CrueltySquadPsx.Update( Scene );
		CrueltySquadProbeLighting.Update( Scene );
		UpdateChatter();
		if ( _drill.IsValid() )
			_drill.Position = HeadCentre;

		if ( Flash.IsValid() && Flash.Enabled && _flashHide )
			Flash.Enabled = false;
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy )
			return;

		UpdateBore();
		UpdateTranquilizer();

		// The game thinks in 60 Hz ticks; keep its counters on that clock whatever the physics rate.
		_tickAccumulator += Time.Delta;
		var ticks = 0;
		while ( _tickAccumulator >= Tick && ticks < 4 )
		{
			_tickAccumulator -= Tick;
			ticks++;
			_time++;
			if ( _time % 55 == 0 )
				_shootMode = Random.Shared.Int( 0, 1 ) == 1;
		}

		var dt = Time.Delta;
		if ( IsDead )
		{
			FallOnly( dt );
			if ( Immortal && !_gibbed && _reviveAt )
				Revive();
			return;
		}

		// Getting up (Undie): velocity *= 0.9 a tick, and nothing else until it's over.
		if ( _undying )
		{
			_velocity = _velocity.WithX( _velocity.x * MathF.Pow( 0.9f, dt * 30 ) ).WithY( _velocity.y * MathF.Pow( 0.9f, dt * 30 ) );
			Move( dt );
			if ( _undieDone )
			{
				_undying = false;
				Play( "Idle", restart: true );
			}
			return;
		}

		if ( _knockedOut )
		{
			UpdateKnockedOut( dt );
			return;
		}

		// Sandbox's NPCs menu: with AI off they drop everything and stand idle (still falling, still shootable).
		if ( !Sandbox.Npcs.NpcConVars.Enabled )
		{
			_path.Clear();
			_velocity = _velocity.WithX( 0 ).WithY( 0 );
			Play( "Idle" );
			Move( dt );
			return;
		}

		FindTarget();
		if ( _target is null )
		{
			Idle( dt );
			Move( dt );
			return;
		}

		if ( Civilian && _fleeing && _calm && Health > FleeHealth )
		{
			_fleeing = false;
			_path.Clear();
		}

		var distance = _target.WorldPosition.Distance( WorldPosition ) / Inch;
		if ( distance > 100 )
		{
			Move( dt );
			return;
		}

		if ( ticks > 0 && _time % 5 == 0 )
			Look( dt * 5 );

		if ( ticks > 0 && _time % 20 == 0 && distance < 30 )
			CheckDoor();

		if ( !_spotted && !_fleeing )
		{
			Idle( dt );
		}
		else if ( _fleeing || Civilian )
		{
			Flee( dt );
		}
		else
		{
			if ( !_inSight )
			{
				if ( ++_outOfSight > 2000 )
				{
					_spotted = false;
					_outOfSight = 0;
				}
			}
			else
			{
				_outOfSight = 0;
			}

			// Repath to the player now and then.
			if ( _time % 100 == 0 )
				PathTo( _target.WorldPosition );

			var chase = _path.Count > 0 && ((distance > EngageDistance && (!_shootMode || Melee)) || !_inSight);
			if ( chase && _speed != 0 )
				FollowPath( dt, run: true );
			else if ( _inSight )
				Engage( dt, distance );
			else
			{
				_reaction = Math.Clamp( _reaction, 0, ReactionTime + 1 ) - 5 * dt;
				if ( _speed != 0 && _path.Count == 0 )
					PathTo( _target.WorldPosition );
				Play( "Idle" );
			}
		}

		Move( dt );
	}

	/// <summary>
	/// The velocity ray (Body/Velocity_Ray, every 20 ticks): a door in its way gets kicked in if it's after you or has
	/// been alerted (Door.gd's destroy()), and opened like anyone would if it's just walking about. Doors that can't be
	/// broken (lift doors) are always opened.
	/// </summary>
	void CheckDoor()
	{
		var horizontal = _velocity.WithZ( 0 );
		if ( horizontal.Length < 0.2f * Inch )
			return;

		var from = WorldPosition + Vector3.Up * EyeHeight * 0.6f * Inch;
		var tr = Scene.Trace.Ray( from, from + horizontal.Normal * 1.2f * Inch ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "npc", "debris", "trigger", "player" ).Run();
		if ( !tr.Hit || !tr.GameObject.IsValid() )
			return;

		var door = tr.GameObject.Components.GetInAncestorsOrSelf<Sandbox.Mapping.Door>();
		if ( !door.IsValid() )
			return;

		var breakable = door.GetComponent<CrueltySquadBreakable>();
		if ( breakable.IsValid() && (_spotted || _alerted || _fleeing) && !Civilian )
		{
			breakable.Break( tr.HitPosition, horizontal.Normal );
			return;
		}

		if ( door.State is Sandbox.Mapping.Door.DoorState.Closed or Sandbox.Mapping.Door.DoorState.Closing )
			door.Open( GameObject );
	}

	/// <summary>The nearest living player.</summary>
	void FindTarget()
	{
		// No target: players go unnoticed, and anyone already after one loses track of them.
		if ( NoTarget )
		{
			if ( _target is not null && (!_target.IsValid() || IsPlayer( _target )) )
				ForgetTarget();
			return;
		}

		if ( _target.IsValid() && _target.Enabled )
			return;

		_target = null;
		var best = float.MaxValue;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			var d = player.WorldPosition.DistanceSquared( WorldPosition );
			if ( d < best )
			{
				best = d;
				_target = player.GameObject;
			}
		}
	}

	static bool NoTarget => Sandbox.Npcs.NpcConVars.NoTarget;

	static bool IsPlayer( GameObject go ) => go.IsValid() && go.Root.Components.Get<PlayerController>( FindMode.EverythingInSelfAndDescendants ) is not null;

	/// <summary>Back to minding its own business: nobody spotted, nothing heard, nowhere to go.</summary>
	void ForgetTarget()
	{
		_target = null;
		_spotted = false;
		_inSight = false;
		_sightPotential = false;
		_alerted = false;
		_spotTime = 0.5f;
		_outOfSight = 0;
		_reaction = 0;
		_path.Clear();
	}

	Vector3 Eye => WorldPosition + Vector3.Up * EyeHeight * Inch;

	Vector3 AimPoint
	{
		get
		{
			var player = _target.GetComponent<PlayerController>();
			return player.IsValid() ? player.EyePosition - Vector3.Up * 6 : _target.WorldPosition + Vector3.Up * 50;
		}
	}

	/// <summary>track_player(): can it see the player, in front of it, and for long enough to be sure?</summary>
	void Look( float dt )
	{
		var aim = AimPoint;
		var tr = Scene.Trace.Ray( Eye, aim ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "npc", "debris", "trigger" ).Run();
		var sees = !tr.Hit || (tr.GameObject.IsValid() && tr.GameObject.Root == _target.Root);

		if ( !sees )
		{
			_inSight = false;
			_sightPotential = false;
			return;
		}

		_sightPotential = true;
		var toPlayer = (aim - Eye).Normal;
		var inFront = Rotation.FromYaw( _lookYaw ).Forward.Dot( toPlayer.WithZ( 0 ).Normal ) > 0;
		var notOverhead = toPlayer.z < 0.8f;
		if ( inFront && notOverhead || _spotted )
		{
			_spotTime -= dt;
			if ( _spotTime < 0 )
			{
				_inSight = true;
				if ( !Civilian )
					_spotted = true;
			}
		}
	}

	void Idle( float dt )
	{
		if ( _path.Count > 0 && _speed != 0 )
		{
			FollowPath( dt, run: false );
			return;
		}

		Play( "Idle" );
		_velocity = _velocity.WithX( 0 ).WithY( 0 );

		// Someone right next to them gets looked at.
		if ( _target.IsValid() && _target.WorldPosition.Distance( WorldPosition ) < 4 * Inch )
		{
			FaceTarget();
			_idleYaw = _lookYaw;
			return;
		}

		if ( _time % _alertness == 0 )
		{
			_alerted = false;
			if ( _patrolA is { } a && _patrolB is { } b && Random.Shared.Int( 0, 4 ) == 1 )
			{
				PathTo( _patrolFlag ? b : a );
				_patrolFlag = !_patrolFlag;
			}
			_idleYaw = _lookYaw + Random.Shared.Float( -180, 180 );
		}

		_lookYaw = LerpYaw( _lookYaw, _idleYaw, 0.6f * dt );
		WorldRotation = Rotation.FromYaw( _lookYaw );
	}

	float _idleYaw;
	TimeUntil _stuckCheck = 1;
	Vector3 _stuckFrom;

	/// <summary>active(): stand, face the player and, once it has reacted, shoot (or strike).</summary>
	void Engage( float dt, float distance )
	{
		_velocity = _velocity.WithX( 0 ).WithY( 0 );
		FaceTarget();

		if ( Melee )
		{
			// flesh_rat.gd keeps playing Attack while the player's in reach; other melee enemies stand idle between blows.
			if ( WalkRate > 0 && Animations.Contains( "Attack" ) )
			{
				if ( _anim != "Attack" )
					Play( "Attack" );
			}
			else
				Play( "Idle" );
			if ( distance <= MeleeRange + 0.5f && _nextMelee )
				Strike();
			return;
		}

		if ( _burst >= BurstSize )
			_burstReloading = true;
		if ( _burst <= 0 )
			_burstReloading = false;
		if ( _burstReloading )
			_burst -= dt * 10;

		_reaction = Math.Clamp( _reaction, 0, ReactionTime + 1 ) + 15 * dt;
		if ( _reaction > ReactionTime && Armed && (!Burst || !_burstReloading) )
		{
			if ( Burst )
				_burst += dt * 10;
			Shoot();
		}

		Play( "Idle" );
	}

	/// <summary>look_at(player.global_transform.origin): straight round to face them, in one go.</summary>
	void FaceTarget()
	{
		_lookYaw = Rotation.LookAt( (_target.WorldPosition - WorldPosition).WithZ( 0 ) ).Yaw();
		WorldRotation = Rotation.FromYaw( _lookYaw );
	}

	/// <summary>AI_shoot(): one shot (or volley) of its gun at the player's aim point with the enemy spread.</summary>
	void Shoot()
	{
		// weapon.gd only fires these for the player (their branches need a mouse click): an enemy holding one never shoots.
		if ( WeaponIndex is 2 or 3 or 14 or 17 or 18 or 23 )
			return;

		var origin = Eye;
		var aim = Rotation.LookAt( AimPoint - origin );

		// radiator(): every call spins it up; past 0.1 it lets off a burst every 0.8 s.
		if ( WeaponId == "radgun" )
		{
			_radiatorVelocity += 0.005f * Time.Delta * 30;
			if ( _radiatorVelocity < 0.1f || !_nextShot )
				return;
			_nextShot = 0.8f;
			var ray = new Ray( origin, aim.Forward );
			if ( RadiatorBurstSound is not null )
				Sound.Play( RadiatorBurstSound, origin );
			CrueltySquadRadiation.Beam( Scene, ray, GameObject, this );
			for ( var r = 0; r < 6; r++ )
				CrueltySquadRadiation.Cloud( Scene, origin + aim.Forward * (r + 4) * Inch, GameObject, this );
			return;
		}

		if ( !_nextShot )
			return;
		_nextShot = WeaponDelay;

		// Acid_Spray_Weapon.gd's AI_shoot(), every physics tick: Attack (if it has one) and an Acid_Ball.tscn from the
		// weapon, along the aim, at 10 m/s.
		if ( AcidSpray )
		{
			_nextShot = 1 / 30f;
			Play( "Attack" );
			var from = origin + Rotation.FromYaw( _lookYaw ).Forward * AcidForward * Inch;
			CrueltySquadAcidBall.Throw( Scene, from, Rotation.LookAt( AimPoint - from ), GameObject, AcidBallModel, AcidTexture );
			return;
		}

		// flamethrower(): a ball of fire every 0.025 s from the gun at 40 m/s plus the body's own speed.
		if ( WeaponId == "flamethrower" )
		{
			_nextShot = 0.025f;
			CrueltySquadFire.Shoot( Scene, origin + aim.Forward * 0.5f * Inch, aim.Forward * 40 * Inch + _velocity, GameObject, GameObject, false, FlameTexture, CrackleSound );
			return;
		}

		// rocket_launcher() and gas(): a rocket at 30 m/s, a gas grenade at 60 m/s, instead of bullets.
		if ( WeaponId is "rl" or "gas" )
		{
			if ( WeaponId == "rl" )
				CrueltySquadRocket.Fire( Scene, origin + aim.Forward * 24, aim.Forward, ExplosionKit, GameObject );
			else
				CrueltySquadGasGrenade.Throw( Scene, origin + aim.Forward * 24, aim.Forward * 60 * Inch, BombletModel, RocketPuff, GasCloudSound, RocketFlyingSound, GameObject, false );
			if ( FireSound is not null )
				Sound.Play( FireSound, origin );
			return;
		}

		for ( var i = 0; i < Math.Max( WeaponPellets, 1 ); i++ )
		{
			var spread = 0.1f + WeaponPelletSpread;
			var dir = (aim * Rotation.From( Random.Shared.Float( -spread, spread ) * 57.2958f, Random.Shared.Float( -spread, spread ) * 57.2958f, 0 )).Forward;
			var tr = Scene.Trace.Ray( origin, origin + dir * 200 * Inch ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "debris", "trigger" ).Run();
			if ( !tr.Hit )
				continue;

			var target = tr.GameObject?.Components.GetInAncestorsOrSelf<Component.IDamageable>();
			target?.OnDamage( new DamageInfo { Damage = WeaponDamage, Position = tr.HitPosition, Origin = origin, Normal = tr.Normal, Attacker = GameObject } );
			if ( target is not null )
				CrueltySquadReticle.Shot( tr.GameObject, WorldPosition );
			// mg3() with double_mg: the same round lands again (and leaves a second hole) a frame later.
			if ( DoubleMg )
			{
				target?.OnDamage( new DamageInfo { Damage = WeaponDamage, Position = tr.HitPosition, Origin = origin, Normal = tr.Normal, Attacker = GameObject } );
				if ( target is null )
					BaseCombatWeapon.ImpactEffect( tr );
			}

			// The surface's bullet hole and hit sound, and the shotguns' flechettes (weapon.gd's flechette()).
			if ( target is null )
				BaseCombatWeapon.ImpactEffect( tr );
			CrueltySquadWeapon.StickFlechette( tr.GameObject, tr.HitPosition, tr.Normal, origin, FlechetteModel, FlechetteScale );
		}

		if ( FireSound is not null )
			Sound.Play( FireSound, origin );

		// muzzleflash.gd: shown for the frame, spun to a random roll.
		if ( Flash.IsValid() )
		{
			if ( Flash.Children.Count > 0 )
			{
				// Several flashes (the necromechs' two guns): each spun on its own.
				_flashRests ??= Flash.Children.Select( c => c.LocalRotation ).ToArray();
				for ( var k = 0; k < Flash.Children.Count && k < _flashRests.Length; k++ )
					Flash.Children[k].LocalRotation = _flashRests[k] * Rotation.FromAxis( Vector3.Left, Random.Shared.Float( -180, 180 ) );
			}
			else
			{
				_flashRest ??= Flash.LocalTransform;
				Flash.LocalRotation = _flashRest.Value.Rotation * Rotation.FromAxis( Vector3.Left, Random.Shared.Float( -180, 180 ) );
			}
			Flash.Enabled = true;
			_flashHide = 0.05f;
		}
	}

	/// <summary>Enemy_Melee_Weapon.gd: a hit if the player is in reach in front, then half a second's pause.</summary>
	void Strike()
	{
		_nextMelee = 0.5f;
		Play( "Attack", loop: false, rate: 2, restart: true );
		if ( AttackSound is not null )
			Sound.Play( AttackSound, Eye );

		var tr = Scene.Trace.Ray( Eye, Eye + Rotation.FromYaw( _lookYaw ).Forward * (MeleeRange + 0.5f) * Inch ).Radius( 8 )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "debris", "trigger" ).Run();
		if ( tr.Hit && tr.GameObject.IsValid() && tr.GameObject.Root == _target.Root )
		{
			// toxic and collider.has_method('set_toxic'): the poison goes in before the bite's damage.
			if ( ToxicBite )
				CrueltySquadToxic.Poison( _target );
			_target.Components.GetInDescendantsOrSelf<Component.IDamageable>()?.OnDamage( new DamageInfo { Damage = MeleeDamage, Position = tr.HitPosition, Origin = Eye, Attacker = GameObject } );
			CrueltySquadReticle.Shot( _target, WorldPosition );
		}
	}

	/// <summary>Civilians, and enemies too hurt to fight, run from the player.</summary>
	void Flee( float dt )
	{
		if ( _speed == 0 )
		{
			Play( "Idle" );
			return;
		}

		if ( _path.Count == 0 || _time % 60 == 0 )
		{
			var away = (WorldPosition - _target.WorldPosition).WithZ( 0 ).Normal;
			if ( away.IsNearlyZero() )
				away = Rotation.FromYaw( Random.Shared.Float( 0, 360 ) ).Forward;
			var goal = WorldPosition + (away + new Vector3( Random.Shared.Float( -0.5f, 0.5f ), Random.Shared.Float( -0.5f, 0.5f ), 0 )).Normal * 10 * Inch;
			PathTo( goal );
		}

		FollowPath( dt, run: true );
	}

	bool PathTo( Vector3 goal )
	{
		var nav = Scene.NavMesh;
		if ( nav is null || !nav.IsEnabled || nav.IsGenerating )
		{
			_path = [goal];
			return true;
		}

		var path = nav.CalculatePath( new Sandbox.Navigation.CalculatePathRequest { Start = WorldPosition, Target = goal } );
		if ( path.IsValid && path.Points.Count > 0 )
		{
			_path = path.Points.Select( p => p.Position ).ToList();
			if ( _path.Count > 1 )
				_path.RemoveAt( 0 );
			return true;
		}

		_path = [goal];
		return true;
	}

	/// <summary>find_path(): run (or, unalerted, amble at a third of the speed) to the next point and on.</summary>
	void FollowPath( float dt, bool run )
	{
		if ( _path.Count == 0 || _speed == 0 )
		{
			Play( "Idle" );
			return;
		}

		var next = _path[0];
		var flat = (next - WorldPosition).WithZ( 0 );
		if ( flat.Length < 1 * Inch )
		{
			_path.RemoveAt( 0 );
			return;
		}

		// Running into a wall (no navmesh yet, or a goal it can't reach): give up on this path after a second stuck.
		if ( _stuckCheck )
		{
			_stuckCheck = 1;
			var moved = WorldPosition.Distance( _stuckFrom );
			_stuckFrom = WorldPosition;
			if ( moved < _speed * 0.15f * Inch )
			{
				_path.Clear();
				Play( "Idle" );
				return;
			}
		}

		var dir = flat.Normal;
		var multiplier = _spotted || run ? 1f : 0.33f;
		var want = dir * _speed * multiplier * Inch;
		_velocity = _velocity.WithX( 0 ).WithY( 0 ) + Vector3.Lerp( _velocity.WithZ( 0 ), want, Math.Clamp( 5 * dt, 0, 1 ) );

		_lookYaw = LerpYaw( _lookYaw, Rotation.LookAt( dir ).Yaw(), Math.Clamp( 5 * dt, 0, 1 ) );
		WorldRotation = Rotation.FromYaw( _lookYaw );

		// flesh_rat.gd walks after the player: Walk at its anim_speed.
		if ( WalkRate > 0 && Animations.Contains( "Walk" ) )
			Play( "Walk", rate: WalkRate );
		else
		{
			var walk = !_spotted && !run && Animations.Contains( "Walk" );
			Play( walk ? "Walk" : "Run", rate: _spotted ? 2 : 1 );
		}

		_footstep += dt;
		if ( _footstep > 0.35f && FootstepSound is not null )
		{
			_footstep = 0;
			var step = Sound.Play( FootstepSound, WorldPosition );
			if ( step.IsValid() )
				step.Pitch = 1 + Random.Shared.Float( -0.2f, 0.2f );
		}
	}

	void Move( float dt )
	{
		if ( !Controller.IsValid() || !Controller.Enabled )
			return;

		if ( Controller.IsOnGround && _velocity.z < 0 )
			_velocity = _velocity.WithZ( 0 );
		_velocity.z -= 22 * Inch * dt;

		Controller.Velocity = _velocity;
		Controller.Move();
		_velocity = Controller.Velocity;
	}

	void FallOnly( float dt )
	{
		// Corpses don't move; the controller is off.
	}

	static float LerpYaw( float from, float to, float t )
	{
		var delta = ((to - from) % 360 + 540) % 360 - 180;
		return from + delta * t;
	}

	void Play( string name, bool loop = true, float rate = 1, bool restart = false )
	{
		if ( !Renderer.IsValid() || string.IsNullOrEmpty( name ) )
			return;

		if ( !Animations.Contains( name ) )
		{
			if ( name == "Walk" ) name = "Run";
			if ( !Animations.Contains( name ) )
				return;
		}

		try
		{
			var sequence = Renderer.Sequence;
			if ( sequence is null )
				return;

			if ( restart || _anim != name )
			{
				sequence.Name = name;
				sequence.Time = 0;
				_anim = name;
			}

			sequence.Looping = loop;
			sequence.PlaybackRate = rate;
		}
		catch ( NullReferenceException )
		{
		}
	}
}
