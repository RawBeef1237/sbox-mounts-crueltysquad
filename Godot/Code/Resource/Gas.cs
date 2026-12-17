using System;
using CrueltySquad.Godot;

namespace CrueltySquad;

public sealed partial class CrueltySquadMount
{
	/// <summary>The toilet: a physics object that bursts into gas.</summary>
	public const string ToiletScene = "Entities/Props/Toilet.tscn";

	readonly Dictionary<string, bool> _gasProps = new( StringComparer.OrdinalIgnoreCase );
	Texture _gasTexture;
	SoundEvent _gasSound;

	/// <summary>Poison_Gas.tscn's puff (Explosion1.png).</summary>
	public Texture GasTexture => _gasTexture ??= GetTexture( "Textures/Particles/Explosion1.png" );

	/// <summary>Poison_Gas.tscn's poison_mist.wav: unit_db 4, unit_size 6.5.</summary>
	public SoundEvent GasSound => _gasSound ??= GetSoundEvent( "Sfx/NPCs/Melee mutant/poison_mist.wav", MathF.Pow( 10, 4f / 20 ), 1, 65 * SboxSpace.InchesPerMetre, 6.5f * SboxSpace.InchesPerMetre );

	/// <summary>Whether a prop scene is a Kinematic_Physics_Object.gd with gas on (the toilet), which bursts into gas.</summary>
	public bool IsGasProp( string scenePath )
	{
		scenePath = GodotPath.Normalize( scenePath );
		lock ( _cacheLock )
		{
			if ( _gasProps.TryGetValue( scenePath, out var cached ) )
				return cached;
		}

		var gas = false;
		try
		{
			var root = PackedSceneReader.Nodes( GodotFiles.Load( scenePath ) ).FirstOrDefault();
			gas = root is not null && root["gas"] is true && root.Type == "KinematicBody";
		}
		catch ( Exception e )
		{
			Log.Warning( $"Cruelty Squad: prop {scenePath}: {e.Message}" );
		}

		lock ( _cacheLock )
			_gasProps[scenePath] = gas;
		return gas;
	}

	/// <summary>A gas-filled physics prop: drawn, solid and loose, and bursting into gas when shot or thrown hard.</summary>
	public void BuildGasProp( GameObject go, Model model )
	{
		go.AddComponent<ModelRenderer>().Model = model;
		go.AddComponent<ModelCollider>().Model = model;
		go.AddComponent<Rigidbody>().StartAsleep = false;

		var gas = go.AddComponent<CrueltySquadGasProp>();
		gas.GasTexture = GasTexture;
		gas.GasSound = GasSound;
	}

	void RegisterGasProps( MountContext context, ref int items )
	{
		if ( GodotFiles.Load( ToiletScene ) is null )
			return;
		var prefab = new GasPropPrefabLoader( ToiletScene, "Toilet" );
		prefab.Tags.Add( "item" );
		context.Add( ResourceType.PrefabFile, "items/toilet.prefab", prefab );
		items++;
	}
}

/// <summary>The toilet for the spawn menu: a loose toilet that lets out toxic gas when it breaks.</summary>
sealed class GasPropPrefabLoader( string scenePath, string title ) : ResourceLoader<CrueltySquadMount>
{
	PrefabFile _prefab;

	protected override object Load()
	{
		var modelPath = $"mount://{Host.Ident}/{scenePath}.vmdl";
		var builder = new PrefabBuilder().WithName( Path )
			.WithMetadata( "Title", title )
			.WithMetadata( "Group", $"{Host.Title} Items" )
			.WithMetadata( "PreviewModel", modelPath );

		using ( builder.Scope() )
		{
			var root = new GameObject( false, title );
			root.Scene.Enabled = false;
			root.NetworkMode = NetworkMode.Object;
			Host.BuildGasProp( root, Model.Load( modelPath ) );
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
