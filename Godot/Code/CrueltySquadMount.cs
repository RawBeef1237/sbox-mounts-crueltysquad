using System;
using CrueltySquad.Godot;

namespace CrueltySquad;

/// <summary>
/// Mounts Cruelty Squad (Godot 3.5) content from the player's Steam install.
/// </summary>
public sealed partial class CrueltySquadMount : BaseGameMount
{
	public const long AppId = 1388770;

	const string GenericShader = "shaders/crueltysquad/csq_generic.shader";
	const string TranslucentShader = "shaders/crueltysquad/csq_translucent.shader";
	const string SkyShader = "shaders/sky.shader";

	public override string Ident => "crueltysquad";
	public override string Title => "Cruelty Squad";
	public override long? SteamAppId => AppId;

	BaseFileSystem _fileSystem;

	/// <summary>The game's resource pack.</summary>
	public PckArchive Pack { get; private set; }

	/// <summary>Every resource in the pack, by its original <c>res://</c> path.</summary>
	public GodotCatalog Catalog { get; private set; }

	/// <summary>Loads and caches Godot resource files (scenes, meshes, materials).</summary>
	public GodotResources GodotFiles { get; private set; }

	readonly object _cacheLock = new();
	readonly Dictionary<string, Texture> _textures = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, Material> _materials = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, Model> _propModels = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, string> _levelTitles = new( StringComparer.OrdinalIgnoreCase );
	HashSet<string> _propScenes = new( StringComparer.OrdinalIgnoreCase );

	protected override void Initialize( InitializeContext context )
	{
		if ( !context.IsAppInstalled( AppId ) )
			return;

		_fileSystem = context.GetFileSystem( AppId );
		if ( _fileSystem is null )
			return;

		foreach ( var candidate in PackCandidates() )
		{
			try
			{
				Pack = new PckArchive( _fileSystem.OpenRead( candidate ) );
				break;
			}
			catch ( Exception e )
			{
				Log.Warning( $"Cruelty Squad: {candidate} is not a readable Godot pack: {e.Message}" );
			}
		}

		if ( Pack is null )
			return;

		IsInstalled = true;
	}

	/// <summary>The separate .pck first, then the executable in case the pack is embedded in it.</summary>
	IEnumerable<string> PackCandidates()
	{
		if ( _fileSystem.FileExists( "crueltysquad.pck" ) )
			yield return "crueltysquad.pck";

		foreach ( var file in _fileSystem.FindFile( "", "*.pck", false ) )
		{
			if ( !file.Equals( "crueltysquad.pck", StringComparison.OrdinalIgnoreCase ) )
				yield return file;
		}

		if ( _fileSystem.FileExists( "crueltysquad.exe" ) )
			yield return "crueltysquad.exe";
	}

	protected override Task Mount( MountContext context )
	{
		Catalog = new GodotCatalog( Pack );
		GodotFiles = new GodotResources( Pack, Catalog );

		int textures = 0, sounds = 0, props = 0, levels = 0;

		foreach ( var asset in Catalog.Assets )
		{
			switch ( asset.Kind )
			{
				case GodotAssetKind.Texture:
					context.Add( ResourceType.Texture, asset.Name, new GodotTextureLoader( asset ) );
					textures++;
					break;

				case GodotAssetKind.Sound:
					context.Add( ResourceType.Sound, asset.Name, new GodotSoundLoader( asset ) );
					sounds++;
					break;
			}
		}

		_propScenes = new HashSet<string>( PropScenes.Find( Pack ), StringComparer.OrdinalIgnoreCase );
		foreach ( var scene in _propScenes.OrderBy( x => x, StringComparer.OrdinalIgnoreCase ) )
		{
			context.Add( ResourceType.Model, scene, new GodotPropLoader( scene ) );
			props++;
		}

		RegisterNpcs( context );
		RegisterGore( context );

		// Footsteps, as the game's player plays them: Sfx/wood01.wav at about -1 dB, pitched 0.8 +/- 0.2 per step,
		// on a surface every level collider uses.
		context.Add( ResourceType.GameResource, CrueltySquadSoundLoader.Footstep, new CrueltySquadSoundLoader( "Sfx/wood01.wav", 0.89f, 0.6f, 1.0f ) );

		// Bullet holes and their hit sound (Entities/Decals/Decal.tscn: bfh1_hit_01 at 0.98 ± 0.2 pitch, +2 dB).
		context.Add( ResourceType.GameResource, BulletHitSound, new CrueltySquadSoundLoader( "Sfx/bfh1_hit_01.ogg", 1.26f, 0.78f, 1.18f ) );
		context.Add( ResourceType.GameResource, BulletHoleDecal, new BulletHoleDecalLoader() );
		context.Add( ResourceType.PrefabFile, BulletHolePrefab, new BulletHolePrefabLoader() { Flags = ResourceFlags.DeveloperOnly } );
		context.Add( ResourceType.GameResource, ShellSound, new CrueltySquadSoundLoader( "Sfx/WeaponsPickups/ammo_shell_1.wav", 0.9f ) );
		foreach ( var kind in MaterialSurfaces.All )
			context.Add( ResourceType.GameResource, CrueltySquadSurfaceLoader.PathFor( kind ), new CrueltySquadSurfaceLoader( kind ) );

		foreach ( var text in CrueltySquadHudText.All )
			if ( Pack.Contains( text.Font ) )
				context.Add( ResourceType.Texture, text.Path, new HudTextLoader( text ) { Flags = ResourceFlags.DeveloperOnly } );

		// Weapons: each gun's first-person and world models, the prefabs around them, and the spawnable weapon.
		var weapons = 0;
		if ( Pack.Entries.Any( e => e.Path.Equals( CrueltySquadWeapons.RigScene, StringComparison.OrdinalIgnoreCase ) ) )
		{
			context.Add( ResourceType.Model, MuzzleFlashModelPath, new MuzzleFlashModelLoader() { Flags = ResourceFlags.DeveloperOnly } );
			context.Add( ResourceType.Model, BoreModelPath, new BoreModelLoader() { Flags = ResourceFlags.DeveloperOnly } );
			context.Add( ResourceType.Model, LaserDotModelPath, new LaserDotModelLoader() { Flags = ResourceFlags.DeveloperOnly } );
			context.Add( ResourceType.Model, FlechetteModelPath, new FlechetteModelLoader() { Flags = ResourceFlags.DeveloperOnly } );
			context.Add( ResourceType.Texture, DartPuffTexturePath, new WeaponIconLoader( "Textures/Particles/shine.png" ) { Flags = ResourceFlags.DeveloperOnly } );
			context.Add( ResourceType.Texture, FlameTexturePath, new WeaponIconLoader( "Textures/Particles/Explosion1.png" ) { Flags = ResourceFlags.DeveloperOnly } );
			context.Add( ResourceType.Texture, BloodFleckTexturePath, new WeaponIconLoader( "Textures/Decals/blood.png" ) { Flags = ResourceFlags.DeveloperOnly } );
			foreach ( var shell in ShellScenes )
				context.Add( ResourceType.Model, ShellModelPath( shell ), new ShellModelLoader( shell ) { Flags = ResourceFlags.DeveloperOnly } );
			foreach ( var weapon in CrueltySquadWeapons.All )
			{
				context.Add( ResourceType.Model, CrueltySquadWeapons.ViewModelPath( weapon ), new WeaponViewModelLoader( weapon ) { Flags = ResourceFlags.DeveloperOnly } );
				if ( weapon.Icon is not null )
					context.Add( ResourceType.Texture, CrueltySquadWeapons.IconPath( weapon ), new WeaponIconLoader( weapon.Icon ) );
				if ( weapon.SpinPart is not null )
					context.Add( ResourceType.Model, CrueltySquadWeapons.SpinModelPath( weapon ), new WeaponSpinModelLoader( weapon ) { Flags = ResourceFlags.DeveloperOnly } );
				context.Add( ResourceType.Model, CrueltySquadWeapons.WorldModelPath( weapon ), new WeaponWorldModelLoader( weapon ) );
				context.Add( ResourceType.PrefabFile, CrueltySquadWeapons.ViewPrefabPath( weapon ), new WeaponViewPrefabLoader( weapon ) { Flags = ResourceFlags.DeveloperOnly } );
				context.Add( ResourceType.PrefabFile, CrueltySquadWeapons.WorldPrefabPath( weapon ), new WeaponWorldPrefabLoader( weapon ) { Flags = ResourceFlags.DeveloperOnly } );
				var prefab = new WeaponPrefabFileLoader( weapon );
				prefab.Tags.Add( "weapon" );
				context.Add( ResourceType.PrefabFile, CrueltySquadWeapons.WeaponPrefabPath( weapon ), prefab );
				weapons++;
			}
		}

		// NPCs, health items and ammo for the spawn menu.
		var spawnNpcs = 0;
		var spawnItems = 0;
		RegisterSpawnables( context, ref spawnNpcs, ref spawnItems );
		RegisterGasProps( context, ref spawnItems );

		// Drivable vehicles for the spawn menu (the levels' own are placed by the level loader).
		var vehicles = 0;
		foreach ( var (scene, title) in VehicleInfo.Drivable )
		{
			if ( Catalog.Find( scene ) is null && !Pack.Entries.Any( e => e.Path.Equals( scene, StringComparison.OrdinalIgnoreCase ) ) )
				continue;

			var prefab = new VehiclePrefabLoader( scene, title );
			prefab.Tags.Add( "vehicle" );
			context.Add( ResourceType.PrefabFile, $"vehicles/{System.IO.Path.GetFileNameWithoutExtension( scene ).ToLowerInvariant()}.prefab", prefab );
			vehicles++;
		}

		foreach ( var entry in Pack.Entries )
		{
			if ( !entry.Path.StartsWith( "Levels/", StringComparison.OrdinalIgnoreCase ) || !entry.Path.EndsWith( ".tscn", StringComparison.OrdinalIgnoreCase ) )
				continue;

			// Real levels have a mission JSON; the test levels don't.
			var title = LevelAssembler.ReadTitle( Pack.ReadText( System.IO.Path.ChangeExtension( entry.Path, ".json" ) ) );
			_levelTitles[entry.Path] = title;
			context.Add( ResourceType.Scene, entry.Path, new GodotLevelLoader( entry.Path, developerOnly: title is null ) );
			levels++;
		}

		Log.Info( $"Cruelty Squad: mounted {levels} levels, {props} props, {weapons} weapons, {vehicles} vehicles, {spawnNpcs} NPCs, {spawnItems} health items, {textures} textures and {sounds} sounds (Godot {Pack.EngineMajor}.{Pack.EngineMinor}.{Pack.EnginePatch} pack)" );

		IsMounted = true;
		return Task.CompletedTask;
	}

	/// <summary>A texture by game path (<c>Textures/Props/toilet.png</c>), created once and shared.</summary>
	public Texture GetTexture( string path )
	{
		if ( string.IsNullOrEmpty( path ) )
			return null;

		lock ( _cacheLock )
		{
			if ( _textures.TryGetValue( path, out var cached ) )
				return cached;
		}

		Texture texture = null;
		if ( Catalog.Find( path ) is { Kind: GodotAssetKind.Texture } asset )
		{
			try
			{
				texture = GodotTextures.Create( asset.Name, asset, Pack.Read( asset.DataPath ), out var filtered );
				if ( filtered )
					lock ( _cacheLock )
						_filteredTextures.Add( path );
			}
			catch ( Exception e )
			{
				Log.Warning( $"Cruelty Squad: texture {path}: {e.Message}" );
			}
		}

		lock ( _cacheLock )
			_textures[path] = texture;

		return texture;
	}

	readonly HashSet<string> _filteredTextures = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Whether a texture is imported with Godot's filter flag (smooth sampling) rather than the game's usual nearest texel.</summary>
	public bool IsFiltered( string path )
	{
		if ( string.IsNullOrEmpty( path ) || GetTexture( path ) is null )
			return false;
		lock ( _cacheLock )
			return _filteredTextures.Contains( path );
	}

	/// <summary>An s&box material for a Godot material, created once per source material and shared.</summary>
	const string PsxShader = "shaders/crueltysquad/csq_psx.shader";
	const string PsxWorldShader = "shaders/crueltysquad/csq_psx_world.shader";

	/// <summary>
	/// A material on the PSX shader (vertex snapping and affine texturing), for the first-person arms. Translucent
	/// materials keep their usual shader.
	/// </summary>
	public Material GetPsxMaterial( MaterialInfo info ) => GetPsxMaterial( info, snapInWorld: false );

	/// <param name="snapInWorld">
	/// Snap after animation on a fixed world grid, so the mesh jitters as it moves and animates (characters, as the game
	/// does); otherwise snap in the model's own space, steady however it moves (the first-person arms).
	/// </param>
	/// <param name="plain">
	/// No snapping or affine texturing: just the shader's lighting, for the gun in your hands (lit the way the arms are,
	/// so it isn't left dark in Quake and Half-Life maps).
	/// </param>
	public Material GetPsxMaterial( MaterialInfo info, bool snapInWorld, bool plain = false )
	{
		info ??= MaterialInfo.Default;
		if ( info.IsTranslucent )
			return GetMaterial( info );

		var key = info.Key + (plain ? "#lit" : snapInWorld ? "#psxworld" : "#psx");
		lock ( _cacheLock )
		{
			if ( _materials.TryGetValue( key, out var cached ) )
				return cached;
		}

		var material = Material.Create( $"crueltysquad/{key}", snapInWorld ? PsxWorldShader : PsxShader );
		if ( material is not null )
		{
			var color = info.AlbedoColor;
			material.Set( "Color", GetTexture( info.AlbedoTexture ) ?? Texture.White );
			material.Set( "Filtered", IsFiltered( info.AlbedoTexture ) ? 1f : 0f );
			material.Set( "Tint", new Vector4( color.R, color.G, color.B, 1 ) );
			// The material's own snapRes (50 on characters), else the game's weapon materials' 200 (Materials/W_*_Mat.tres).
			material.Set( "SnapResolution", plain ? 0f : info.SnapResolution ?? 200f );
			if ( snapInWorld && !plain )
				CrueltySquadPsx.Track( material );
			material.Set( "Affine", plain ? 0f : 1f );
			// realpsx.shader materials (those with a snapRes) are ambient_light_disabled.
			material.Set( "NoAmbient", !plain && info.SnapResolution.HasValue ? 1f : 0f );
			material.Set( "Unshaded", info.Unshaded ? 1f : 0f );
			var emission = info.EmissionEnabled ? info.Emission : new GdColor( 0, 0, 0, 1 );
			material.Set( "EmissionColor", new Vector3( emission.R, emission.G, emission.B ) * info.EmissionEnergy );
			material.Set( "AlphaCutoff", info.AlphaScissor ? Math.Clamp( info.AlphaScissorThreshold, 0.01f, 0.99f ) : 0f );
			TrackAnimation( material, info );
			if ( !info.Unshaded )
				CrueltySquadProbeLighting.Track( material );
		}

		lock ( _cacheLock )
			_materials[key] = material;
		return material;
	}

	const string LightmappedShader = "shaders/crueltysquad/csq_lightmapped.shader";

	/// <summary>
	/// A level surface's material on its baked lightmap page (csq_lightmapped), one per source material and page.
	/// <paramref name="pageKey"/> names the level and page.
	/// </summary>
	public Material GetLightmappedMaterial( MaterialInfo info, Texture lightmap, string pageKey, bool screenReflections )
	{
		info ??= MaterialInfo.Default;
		var key = $"{info.Key}#lm/{pageKey}";
		lock ( _cacheLock )
		{
			if ( _materials.TryGetValue( key, out var cached ) )
				return cached;
		}

		var material = Material.Create( $"crueltysquad/{key}", LightmappedShader );
		if ( material is not null )
		{
			var color = info.AlbedoColor;
			var emission = info.EmissionEnabled ? info.Emission : new GdColor( 0, 0, 0, 1 );
			material.Set( "Color", GetTexture( info.AlbedoTexture ) ?? Texture.White );
			material.Set( "Filtered", IsFiltered( info.AlbedoTexture ) );
			material.Set( "LightmapTexture", lightmap );
			material.Set( "Tint", new Vector4( color.R, color.G, color.B, 1 ) );
			material.Set( "UvScroll", new Vector2( info.UvScroll.X, info.UvScroll.Y ) );
			material.Set( "Ripple", new Vector4( info.RippleAmplitude.X, info.RippleAmplitude.Y, info.RippleFrequency, info.RippleSpeed ) );
			material.Set( "RipplePhase", info.RipplePhase );
			material.Set( "EmissionColor", new Vector3( emission.R, emission.G, emission.B ) * info.EmissionEnergy );
			// csq_lightmapped's UseAlphaTest field is its own feature, named after the field (as csq_generic's).
			material.SetFeature( "UseAlphaTest", info.AlphaScissor ? 1 : 0 );
			material.Set( "UseAlphaTest", info.AlphaScissor );
			material.Set( "AlphaCutoff", Math.Clamp( info.AlphaScissorThreshold, 0.01f, 0.99f ) );
			material.Set( "ScreenReflections", screenReflections );
			// The game's own values: its marble floors and mirrored windows are metallic 1, roughness 0-0.1.
			material.Set( "SurfaceRoughness", Math.Clamp( info.Roughness, 0, 1 ) );
			material.Set( "SurfaceMetalness", Math.Clamp( info.Metallic, 0, 1 ) );
			TrackAnimation( material, info );
		}

		lock ( _cacheLock )
			_materials[key] = material;
		return material;
	}

	/// <summary>An animated albedo (AnimatedTexture) flips through its frames while a level runs.</summary>
	void TrackAnimation( Material material, MaterialInfo info )
	{
		if ( info.AnimationFrames is not { Length: > 1 } frames )
			return;
		var textures = frames.Select( f => GetTexture( f ) ?? Texture.White ).ToArray();
		CrueltySquadAnimatedTextures.Track( material, textures, info.AnimationFps );
	}

	public Material GetMaterial( MaterialInfo info )
	{
		info ??= MaterialInfo.Default;

		lock ( _cacheLock )
		{
			if ( _materials.TryGetValue( info.Key, out var cached ) )
				return cached;
		}

		// Translucent materials blend: by alpha, adding, or (Godot's subtract and multiply, the game's glass) multiplying
		// what's behind. Everything else is drawn opaque or cut out.
		var translucent = info.IsTranslucent;
		var material = Material.Create( $"crueltysquad/{info.Key}", translucent ? TranslucentShader : GenericShader );
		if ( material is not null )
		{
			var color = info.AlbedoColor;
			var emission = info.EmissionEnabled ? info.Emission : new GdColor( 0, 0, 0, 1 );
			var emissionColor = new Vector3( emission.R, emission.G, emission.B ) * info.EmissionEnergy;

			// Parameter names follow the fields of csq_generic / csq_translucent.
			material.Set( "Color", GetTexture( info.AlbedoTexture ) ?? Texture.White );
			material.Set( "Filtered", IsFiltered( info.AlbedoTexture ) );

			// s&box has no subtractive blend. Subtracting c × a from what's behind is drawn as multiplying it by
			// 1 - c × a: the same where the scene is bright or c is 0 or 1 (glass1 takes out all the green and
			// almost none of the red), a little lighter in dark areas otherwise.
			var tint = info.BlendMode switch
			{
				2 => new Vector4( 1 - color.R * color.A, 1 - color.G * color.A, 1 - color.B * color.A, 1 ),
				3 => new Vector4( color.R, color.G, color.B, 1 ),
				_ => new Vector4( color.R, color.G, color.B, color.A ),
			};
			material.Set( "Tint", tint );
			material.Set( "UvScroll", new Vector2( info.UvScroll.X, info.UvScroll.Y ) );
			material.Set( "Ripple", new Vector4( info.RippleAmplitude.X, info.RippleAmplitude.Y, info.RippleFrequency, info.RippleSpeed ) );
			material.Set( "RipplePhase", info.RipplePhase );
			material.Set( "Unshaded", info.Unshaded );
			material.Set( "EmissionColor", emissionColor );
			TrackAnimation( material, info );

			if ( translucent )
			{
				// csq_translucent's BlendKind feature: 0 alpha, 1 additive, 2 multiply.
				var blend = info.BlendMode switch { 1 => 1, 2 or 3 => 2, _ => 0 };
				material.SetFeature( "BlendKind", blend );
				material.Set( "BlendKind", blend );
				material.Set( "AlphaFromColor", info.AlphaFromColor );
				material.Set( "DitherFade", new Vector2( info.DitherFadeMin, info.DitherFadeMax ) * 39.3701f );
				if ( !info.Unshaded )
					CrueltySquadProbeLighting.Track( material );

				// csq_translucent culls back faces like Godot unless the material is cull_disabled.
				material.SetFeature( "DoubleSided", info.DoubleSided ? 1 : 0 );
				material.Set( "DoubleSided", info.DoubleSided );
			}
			else
			{
				// csq_generic's UseAlphaTest field is its own feature, named after the field.
				material.SetFeature( "UseAlphaTest", info.AlphaScissor ? 1 : 0 );
				material.Set( "UseAlphaTest", info.AlphaScissor );
				material.Set( "AlphaCutoff", Math.Clamp( info.AlphaScissorThreshold, 0.01f, 0.99f ) );
				// The game's own values: polished floors are mirrors in it too (metallic 1, roughness 0-0.1).
				material.Set( "Roughness", Math.Clamp( info.Roughness, 0, 1 ) );
				material.Set( "Metalness", Math.Clamp( info.Metallic, 0, 1 ) );
				if ( info.EmissionEnabled && GetTexture( info.EmissionTexture ) is { } glow )
				{
					material.Set( "EmissionTexture", glow );
					material.Set( "EmissionFiltered", IsFiltered( info.EmissionTexture ) );
					material.Set( "EmissionTextureEnergy", info.EmissionEnergy );
				}
				if ( !info.Unshaded )
					CrueltySquadProbeLighting.Track( material );
			}
		}

		lock ( _cacheLock )
			_materials[info.Key] = material;

		return material;
	}

	/// <summary>True for entity scenes that are registered as spawnable props.</summary>
	public bool IsPropScene( string scenePath ) => scenePath is not null && _propScenes.Contains( GodotPath.Normalize( scenePath ) );

	/// <summary>The mission name for a level, from its JSON file.</summary>
	public string GetLevelTitle( string scenePath ) => _levelTitles.TryGetValue( scenePath, out var title ) ? title : null;

	/// <summary>The model for a prop scene, built once and shared between the spawn menu and levels.</summary>
	public Model GetPropModel( string scenePath, string name = null )
	{
		scenePath = GodotPath.Normalize( scenePath );

		lock ( _cacheLock )
		{
			if ( _propModels.TryGetValue( scenePath, out var cached ) )
				return cached;
		}

		Model model = null;
		try
		{
			var geometry = PropAssembler.Assemble( GodotFiles, scenePath );
			foreach ( var warning in geometry.Warnings )
				Log.Warning( $"Cruelty Squad: {warning}" );

			if ( geometry.Parts.Count > 0 )
				model = PropModels.Build( this, name ?? $"crueltysquad/{scenePath}.vmdl", geometry, movable: true );
		}
		catch ( Exception e )
		{
			Log.Warning( $"Cruelty Squad: prop {scenePath}: {e.Message}" );
		}

		lock ( _cacheLock )
			_propModels[scenePath] = model;

		return model;
	}

	/// <summary>A sky material from a panorama texture, projected onto a cube map.</summary>
	public Material GetSkyMaterial( string panoramaPath, GdBasis orientation )
	{
		var key = $"sky:{panoramaPath}:{orientation}";

		lock ( _cacheLock )
		{
			if ( _materials.TryGetValue( key, out var cached ) )
				return cached;
		}

		Material material = null;
		try
		{
			var pixels = GetPixels( panoramaPath );
			if ( pixels is { } p )
			{
				const int size = 512;
				var faces = SkyCube.FromPanorama( p.Rgba, p.Width, p.Height, size, orientation );
				material = CreateSkyMaterial( $"crueltysquad/sky/{panoramaPath}", size, faces );
			}
		}
		catch ( Exception e )
		{
			Log.Warning( $"Cruelty Squad: sky {panoramaPath}: {e.Message}" );
		}

		lock ( _cacheLock )
			_materials[key] = material;

		return material;
	}

	/// <summary>A plain-colour sky, for levels whose background is a colour.</summary>
	public Material GetSolidSkyMaterial( GdColor color )
	{
		var key = $"sky:solid:{color}";

		lock ( _cacheLock )
		{
			if ( _materials.TryGetValue( key, out var cached ) )
				return cached;
		}

		const int size = 4;
		var faces = new byte[size * size * 4 * 6];
		for ( var i = 0; i < faces.Length; i += 4 )
		{
			faces[i] = (byte)Math.Clamp( color.R * 255, 0, 255 );
			faces[i + 1] = (byte)Math.Clamp( color.G * 255, 0, 255 );
			faces[i + 2] = (byte)Math.Clamp( color.B * 255, 0, 255 );
			faces[i + 3] = 255;
		}

		var material = CreateSkyMaterial( $"crueltysquad/sky/solid_{faces[0]:x2}{faces[1]:x2}{faces[2]:x2}", size, faces );

		lock ( _cacheLock )
			_materials[key] = material;

		return material;
	}

	static Material CreateSkyMaterial( string name, int size, byte[] faces )
	{
		var texture = Texture.CreateCube( size, size, ImageFormat.RGBA8888 )
			.WithName( name )
			.WithData( faces )
			.Finish();

		// Named with a material extension so the scene can resolve SkyBox2D.SkyMaterial by name again.
		var material = Material.Create( $"{name}.vmat", SkyShader, false );
		material?.Set( "g_tSkyTexture", texture );
		material?.Set( "SkyTexture", texture );
		return material;
	}

	/// <summary>Top-level RGBA8 pixels of a texture in the pack, decoding PNG, DXT and raw formats.</summary>
	(int Width, int Height, byte[] Rgba)? GetPixels( string path )
	{
		if ( Catalog.Find( path ) is not { Kind: GodotAssetKind.Texture } asset )
			return null;

		var data = Pack.Read( asset.DataPath );
		if ( data is null )
			return null;

		byte[] encoded = data;
		if ( asset.DataPath.EndsWith( ".stex", StringComparison.OrdinalIgnoreCase ) )
		{
			var texture = StreamTexture.Read( data );
			if ( texture.BlockCompressed is { } bc )
				return (texture.Width, texture.Height, BlockDecoder.Decode( texture.Format, texture.Width, texture.Height, bc ));
			if ( texture.Rgba is { } rgba )
				return (texture.Width, texture.Height, rgba);
			encoded = texture.EncodedImage;
		}

		using var bitmap = Bitmap.CreateFromBytes( encoded );
		if ( bitmap is null )
			return null;

		var pixels = bitmap.GetPixels32();
		var bytes = new byte[pixels.Length * 4];
		for ( var i = 0; i < pixels.Length; i++ )
		{
			bytes[i * 4] = pixels[i].r;
			bytes[i * 4 + 1] = pixels[i].g;
			bytes[i * 4 + 2] = pixels[i].b;
			bytes[i * 4 + 3] = pixels[i].a;
		}

		return (bitmap.Width, bitmap.Height, bytes);
	}

	readonly Dictionary<string, SoundEvent> _soundEvents = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// A sound event playing one of the game's sounds by game path (<c>Sfx/Environment/doorkick.wav</c>), or null
	/// if the pack doesn't have it. Distance is in inches; 0 plays it everywhere at once.
	/// </summary>
	/// <param name="minDistance">Radius of full volume (Godot's unit_size); beyond it the sound falls off physically. 0 lets s&box pick.</param>
	public SoundEvent GetSoundEvent( string path, float volume = 1, float pitch = 1, float distance = 1500, float minDistance = 0 )
	{
		path = GodotPath.Normalize( path );
		var key = $"{path}|{volume:0.###}|{pitch:0.###}|{distance:0}|{minDistance:0}";

		lock ( _cacheLock )
		{
			if ( _soundEvents.TryGetValue( key, out var cached ) )
				return cached;
		}

		SoundEvent soundEvent = null;
		if ( Catalog.Find( path ) is { Kind: GodotAssetKind.Sound } )
		{
			var file = SoundFile.Load( $"mount://{Ident}/{path}.vsnd" );
			if ( file is not null )
			{
				soundEvent = new SoundEvent
				{
					Sounds = [file],
					Volume = volume,
					Doppler = false, // the game has no doppler; with it on, music and ambience warp in pitch as you move
					Pitch = pitch,
					DistanceAttenuation = distance > 0,
					Distance = distance > 0 ? distance : 1500,
					OcclusionEnabled = false,
					ReverbEnabled = false,
					AirAbsorption = false,
				};

				if ( distance > 0 && minDistance > 0 )
				{
					soundEvent.FalloffMode = SoundFalloffMode.Physical;
					soundEvent.MinDistance = minDistance;
				}

				// Lets scenes that hold the event serialize it without a .sound file on disk.
				soundEvent.EmbeddedResource = new Sandbox.Resources.EmbeddedResource { ResourceCompiler = "embed" };
			}
		}

		lock ( _cacheLock )
			_soundEvents[key] = soundEvent;

		return soundEvent;
	}

	/// <summary>A .sound resource this mount registered (path relative to the mount), or null.</summary>
	public SoundEvent LoadSoundResource( string path ) => GameResource.Load<SoundEvent>( $"mount://{Ident}/{path}" );

	/// <summary>The surface level geometry uses: the game's footsteps, or the engine default if it can't load.</summary>
	public Surface LevelSurface => SurfaceFor( MaterialSurfaces.Default );

	/// <summary>The level surface for a kind of material (see <see cref="MaterialSurfaces"/>).</summary>
	public Surface SurfaceFor( string kind ) =>
		GameResource.Load<Surface>( $"mount://{Ident}/{CrueltySquadSurfaceLoader.PathFor( kind )}" ) ?? (kind == MaterialSurfaces.Default ? null : SurfaceFor( MaterialSurfaces.Default ));
}
