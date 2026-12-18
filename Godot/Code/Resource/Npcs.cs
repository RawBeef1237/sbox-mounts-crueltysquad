using System;
using CrueltySquad.Godot;

namespace CrueltySquad;

public sealed partial class CrueltySquadMount
{
	readonly Dictionary<string, NpcInfo> _npcInfo = new( StringComparer.OrdinalIgnoreCase );
	List<string> _npcScenes = [];

	public IReadOnlyList<string> NpcScenes => _npcScenes;

	public static string NpcModelPath( string scene ) => $"npcs/{System.IO.Path.GetFileNameWithoutExtension( scene ).ToLowerInvariant()}.vmdl";

	/// <summary>The same body without its head, swapped in when a head shot blows the head off.</summary>
	public static string NpcHeadlessModelPath( string scene ) => $"npcs/{System.IO.Path.GetFileNameWithoutExtension( scene ).ToLowerInvariant()}_headless.vmdl";

	void RegisterNpcs( MountContext context )
	{
		_npcScenes = Pack.Entries.Select( e => e.Path )
			.Where( p => p.EndsWith( ".tscn", StringComparison.OrdinalIgnoreCase ) && NpcInfo.IsNpcScene( p ) )
			.OrderBy( p => p, StringComparer.OrdinalIgnoreCase )
			.ToList();

		foreach ( var scene in _npcScenes )
		{
			context.Add( ResourceType.Model, NpcModelPath( scene ), new NpcModelLoader( scene ) { Flags = ResourceFlags.DeveloperOnly } );
			context.Add( ResourceType.Model, NpcHeadlessModelPath( scene ), new NpcModelLoader( scene, headless: true ) { Flags = ResourceFlags.DeveloperOnly } );
		}
	}

	public bool IsNpcScene( string scenePath ) => scenePath is not null && NpcInfo.IsNpcScene( scenePath ) && _npcScenes.Contains( GodotPath.Normalize( scenePath ), StringComparer.OrdinalIgnoreCase );

	/// <summary>The enemy's numbers, without level overrides (cached).</summary>
	public NpcInfo GetNpcInfo( string scenePath )
	{
		scenePath = GodotPath.Normalize( scenePath );
		lock ( _cacheLock )
		{
			if ( _npcInfo.TryGetValue( scenePath, out var cached ) )
				return cached;
		}

		NpcInfo info = null;
		try
		{
			info = NpcInfo.Read( GodotFiles, scenePath );
		}
		catch ( Exception e )
		{
			Log.Warning( $"Cruelty Squad: NPC {scenePath}: {e.Message}" );
		}

		lock ( _cacheLock )
			_npcInfo[scenePath] = info;
		return info;
	}

	/// <summary>
	/// The enemy's body (the meshes on its Nemesis skeleton, with its gun) and its animations (Idle, Run, Walk, Attack,
	/// Death1/2...), on the PSX shader as the game draws its characters. The logic-only Body and Collisions nodes, and
	/// meshes the scene hides, are left out.
	/// </summary>
	public Model GetNpcModel( string scenePath, string name, bool headless = false )
	{
		try
		{
			var geometry = SkinnedAssembler.Assemble( GodotFiles, scenePath );
			foreach ( var warning in geometry.Warnings.Take( 5 ) )
				Log.Warning( $"Cruelty Squad: {warning}" );

			bool Include( SkinnedPart part ) => part.Visible
				&& !(part.Part.Source ?? "").StartsWith( "Body/", StringComparison.Ordinal )
				&& !(part.Part.Source ?? "").StartsWith( "Collisions/", StringComparison.Ordinal )
				&& !(headless && part.Node == "Head_Mesh");

			if ( !geometry.Parts.Any( Include ) )
				return null;

			var animations = geometry.Animations.Select( a => a.Name ).ToHashSet();
			static bool Loops( string anim ) =>
				anim.StartsWith( "Idle", StringComparison.OrdinalIgnoreCase ) || anim.StartsWith( "Run", StringComparison.OrdinalIgnoreCase )
				|| anim.StartsWith( "Walk", StringComparison.OrdinalIgnoreCase );

			return SkinnedModels.Build( this, name, geometry, Include, animations, Loops, ( _, info ) => GetPsxMaterial( info, snapInWorld: true ) );
		}
		catch ( Exception e )
		{
			Log.Warning( $"Cruelty Squad: NPC model {scenePath}: {e.Message}" );
			return null;
		}
	}

	readonly Dictionary<string, Vector3?> _npcGunTips = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// The end of the gun in the enemy's hand (the meshes on its hand's BoneAttachment) as it stands shooting, in its
	/// Idle pose, in model space: where its muzzle flash goes.
	/// </summary>
	public Vector3? GetNpcGunTip( string scenePath )
	{
		scenePath = GodotPath.Normalize( scenePath );
		lock ( _cacheLock )
		{
			if ( _npcGunTips.TryGetValue( scenePath, out var cached ) )
				return cached;
		}

		Vector3? tip = null;
		try
		{
			var geometry = SkinnedAssembler.Assemble( GodotFiles, scenePath );
			var idle = geometry.Animations.FirstOrDefault( a => a.Name == "Idle" );
			var pose = PoseAt( geometry, idle, 0 );
			var points = new List<GdVector3>();
			foreach ( var part in geometry.Parts.Where( p => p.Visible && (p.Part.Source ?? "").Contains( "/BoneAttachment", StringComparison.Ordinal ) ) )
			{
				for ( var v = 0; v < part.Part.Positions.Length; v++ )
					points.Add( GdMath.Apply( pose[part.Bones[v * 4]], part.Part.Positions[v] ) );
			}

			if ( points.Count > 0 )
			{
				// Godot faces -Z: the gun's front is its lowest Z.
				var front = points.Min( p => p.Z );
				var end = points.Where( p => p.Z < front + 0.01f ).ToList();
				tip = PropModels.ToSbox( new GdVector3( end.Average( p => p.X ), end.Average( p => p.Y ), front ) );
			}
		}
		catch ( Exception e )
		{
			Log.Warning( $"Cruelty Squad: gun tip of {scenePath}: {e.Message}" );
		}

		lock ( _cacheLock )
			_npcGunTips[scenePath] = tip;
		return tip;
	}

	/// <summary>
	/// An enemy or civilian placed in a level: its model and animations, a body that walks and collides, a hitbox
	/// bullets find, and <see cref="CrueltySquadNpc"/> to think. Level properties override the scene's (health and so on).
	/// </summary>
	public bool BuildNpc( GameObject go, string scenePath, IReadOnlyDictionary<string, object> overrides )
	{
		var baseInfo = GetNpcInfo( scenePath );
		if ( baseInfo is null )
			return false;

		var info = overrides is { Count: > 0 } ? NpcInfo.Read( GodotFiles, scenePath, overrides ) ?? baseInfo : baseInfo;

		var model = Model.Load( $"mount://{Ident}/{NpcModelPath( scenePath )}" );
		if ( model is null || model.IsError )
			return false;

		const float inch = 39.3701f;
		go.Tags.Add( "npc" );

		// The game's enemy scenes have their origin at the hips; the controller stands on its origin, so lift the body
		// by how far its feet hang below, and start that much lower so it doesn't drop in.
		var feet = MathF.Min( model.Bounds.Mins.z, 0 );
		go.WorldPosition += Vector3.Up * feet;

		var body = new GameObject( go, true, "body" );
		body.LocalPosition = Vector3.Up * -feet;
		var renderer = body.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = false;
		renderer.CreateBoneObjects = false;

		// Body/Muzzleflash: the game's flash on the enemy's gun, hidden until it fires.
		GameObject flash = null;
		if ( info.MuzzleFlash is { } flashTransform && info.Weapon is not null )
		{
			flash = new GameObject( body, false, "Muzzleflash" );
			var flashModel = Model.Load( $"mount://{Ident}/{MuzzleFlashModelPath}" );
			if ( info.MuzzleFlashes.Count > 0 )
			{
				// A holder of several flashes (the necromechs' two guns): each where the scene puts it.
				var flashNumber = 0;
				foreach ( var each in info.MuzzleFlashes )
				{
					var child = new GameObject( flash, true, $"Muzzleflash{++flashNumber}" ) { LocalTransform = PropModels.ToSbox( each ) };
					var childRenderer = child.AddComponent<ModelRenderer>();
					childRenderer.Model = flashModel;
					childRenderer.RenderType = ModelRenderer.ShadowRenderType.Off;
				}
			}
			else
			{
				// Body/Muzzleflash's angle, at the end of the gun as the enemy holds it to shoot.
				var placed = PropModels.ToSbox( flashTransform );
				flash.LocalTransform = placed.WithPosition( GetNpcGunTip( scenePath ) ?? placed.Position );
				var flashRenderer = flash.AddComponent<ModelRenderer>();
				flashRenderer.Model = flashModel;
				flashRenderer.RenderType = ModelRenderer.ShadowRenderType.Off;
			}
		}

		var controller = go.AddComponent<CharacterController>();
		controller.Radius = info.Radius * inch;
		controller.Height = info.Height * inch;
		controller.StepHeight = 0.3f * inch;
		controller.IgnoreLayers.Add( "npc" );
		controller.IgnoreLayers.Add( "debris" );

		var hitbox = go.AddComponent<CapsuleCollider>();
		hitbox.Radius = info.Radius * inch;
		hitbox.Start = Vector3.Up * info.Radius * inch;
		hitbox.End = Vector3.Up * MathF.Max( info.Height - info.Radius, info.Radius ) * inch;
		hitbox.Static = false;

		var weapon = info.Weapon is { } index ? CrueltySquadWeapons.All.FirstOrDefault( w => w.Index == index ) : null;

		var npc = go.AddComponent<CrueltySquadNpc>();
		npc.Renderer = renderer;
		npc.Controller = controller;
		npc.Hitbox = hitbox;
		npc.Health = info.Health;
		npc.StartHealth = info.Health;
		npc.Armor = info.Armor;
		npc.Civilian = info.Civilian;
		npc.FleeHealth = info.FleeHealth;
		npc.GibHealth = info.GibHealth;
		npc.MoveSpeed = info.MoveSpeed;
		// flesh_rat.gd stops for nothing short of its attack_distance.
		npc.EngageDistance = info.AttackDistance ?? info.EngageDistance;
		npc.WalkRate = info.AttackDistance is not null ? info.WalkRate : 0;
		npc.Immortal = info.Immortal;
		if ( info.AcidSpray )
		{
			npc.AcidSpray = true;
			npc.AcidForward = info.AcidForward;
			npc.AcidBallModel = Model.Load( $"mount://{Ident}/{AcidBallModelPath}" );
			npc.AcidTexture = FlameTexture;
		}
		npc.ReactionTime = info.ReactionTime;
		npc.Burst = info.Burst;
		npc.BurstSize = info.BurstSize;
		npc.Melee = info.Melee;
		npc.MeleeDamage = info.MeleeDamage;
		npc.MeleeRange = info.MeleeRange;
		npc.HeadHeight = info.HeadHeight;
		npc.EyeHeight = info.Height * 0.85f;
		npc.Armed = info.Weapon is not null;
		npc.WeaponId = weapon?.Id;
		npc.WeaponDamage = weapon?.Damage ?? 20;
		npc.WeaponDelay = MathF.Max( weapon?.Delay ?? 0.3f, 0.07f );
		npc.WeaponPellets = weapon?.Pellets ?? 1;
		npc.WeaponPelletSpread = weapon?.PelletSpread ?? 0;
		npc.WeaponIndex = info.Weapon ?? -1;
		npc.DoubleMg = info.DoubleMg && weapon?.Id == "mg3";
		if ( weapon is not null )
		{
			npc.FlechetteScale = weapon.FlechetteScale;
			npc.FlechetteModel = weapon.FlechetteScale > 0 ? Model.Load( $"mount://{Ident}/{FlechetteModelPath}" ) : null;
			if ( weapon.Id is "rl" or "gas" )
			{
				var kit = ExplosionKit;
				npc.RocketPuff = kit.Puff;
				npc.RocketExplosionSound = kit.Sound;
				npc.RocketFlyingSound = kit.FlyingSound;
				npc.BombletModel = kit.BombletModel;
				npc.GasCloudSound = GasSound;
			}
			if ( weapon.Id == "radgun" )
				npc.RadiatorBurstSound = GetSoundEvent( "Sfx/UI/Implant_Equip.wav", MathF.Pow( 10, 1.588f / 20 ), 0.84f, 40 * inch, 5 * inch );
		}
		npc.ToxicBite = info.ToxicBite;
		npc.GibNpcs = info.GibNpcs.Select( scene => $"mount://{Ident}/npcs/{System.IO.Path.GetFileNameWithoutExtension( scene ).ToLowerInvariant()}.prefab" ).ToList();

		// Collisions/Head, Torso and Legs, in the renderer's space (the skeleton and the hitboxes both hang off Body).
		foreach ( var (part, transform, extents) in info.Hitboxes )
		{
			npc.HitboxTransforms.Add( PropModels.ToSbox( transform ) );
			// Godot x, y, z are s&box -y, z, -x: the half sizes swap round to match.
			npc.HitboxExtents.Add( new Vector3( extents.Z, extents.X, extents.Y ) * inch );
			npc.HitboxParts.Add( part switch { "Head" => 1, "Legs" => 2, _ => 0 } );
		}

		npc.Animations = [.. info.Animations];
		npc.Flash = flash;
		npc.HasHead = info.HasHead;
		npc.HeadlessModel = info.HasHead ? Model.Load( $"mount://{Ident}/{NpcHeadlessModelPath( scenePath )}" ) : null;
		npc.GibModels = Gibs.Select( g => Model.Load( $"mount://{Ident}/{GibModelPath( g.Scene )}" ) ).ToList();
		npc.GibChances = Gibs.Select( g => g.Chance ).ToList();
		npc.SlapSound = LoadSoundResource( FleshSlapSound );

		var fire = info.FireSound ?? weapon?.Sound;
		if ( fire is not null )
			npc.FireSound = GetSoundEvent( fire, 1, info.FireSound is not null ? info.FirePitch : weapon.SoundPitch, MathF.Max( info.FireUnitSize, 4 ) * 10 * inch, info.FireUnitSize * inch );
		if ( info.PainSound is not null )
			npc.PainSound = GetSoundEvent( info.PainSound, 1, info.PainPitch, 100 * inch, 10 * inch );
		if ( info.AttackSound is not null )
			npc.AttackSound = GetSoundEvent( info.AttackSound, 1, info.AttackPitch, 60 * inch, 5 * inch );
		if ( info.ChatterSound is not null )
		{
			// Heard to 20 m (the game's max_distance), full loudness within its unit size.
			npc.ChatterSound = GetSoundEvent( info.ChatterSound, MathF.Min( 1, MathF.Pow( 10, info.ChatterMaxDb / 20 ) ), info.ChatterPitch,
				20 * inch, MathF.Max( info.ChatterUnitSize, 1 ) * inch );
		}
		npc.FootstepSound = LoadSoundResource( CrueltySquadSoundLoader.Footstep );
		npc.GibSound = GetSoundEvent( "Sfx/Flesh/gibbing_3.wav", 1, 1, 60 * inch, 5 * inch );

		// Fire: grilled.tres (realpsx, gib_grilled.png) once it burns, firedeath2.wav for its cries, Fire.tres flames.
		npc.GrilledMaterial = GetPsxMaterial( new MaterialInfo { Key = "Materials/grilled.tres", AlbedoTexture = "Textures/Misc/gib_grilled.png" }, snapInWorld: true );
		npc.BurnPainSound = GetSoundEvent( "Sfx/NPCs/firedeath2.wav", 1, 1, 100 * inch, 10 * inch );
		npc.FlameTexture = FlameTexture;
		npc.CrackleSound = CrackleSound;
		npc.CancerImmune = info.CancerImmunity || overrides?.GetValueOrDefault( "cancer_immunity" ) is true;
		npc.DisplayName = NpcTitle( scenePath );
		npc.CancerModel = CancerModel;
		npc.CancerSound = CancerSound;
		npc.PoisonDeath = info.PoisonDeath || overrides?.GetValueOrDefault( "poison_death" ) is true;
		if ( npc.PoisonDeath )
		{
			npc.GasTexture = GasTexture;
			npc.GasSound = GasSound;
		}
		return true;
	}
}

sealed class NpcModelLoader( string scene, bool headless = false ) : ResourceLoader<CrueltySquadMount>
{
	protected override object Load() => Host.GetNpcModel( scene, Path, headless );
}
