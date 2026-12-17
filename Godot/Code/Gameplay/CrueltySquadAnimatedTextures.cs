using System;

namespace CrueltySquad;

/// <summary>
/// Godot's AnimatedTexture, for materials whose albedo is one (the TV static, Maps/textures/base/noise.tres: three
/// noise frames at 23 a second). Each material's colour texture is swapped to the current frame every frame.
/// </summary>
public static class CrueltySquadAnimatedTextures
{
	sealed record Entry( Material Material, Texture[] Frames, float Fps )
	{
		public int Shown = -1;
	}

	static readonly List<Entry> Entries = [];

	public static void Track( Material material, Texture[] frames, float fps )
	{
		if ( material is null || frames.Length < 2 )
			return;
		lock ( Entries )
			Entries.Add( new Entry( material, frames, fps > 0 ? fps : 4 ) );
	}

	/// <summary>Move every animated material to its frame for now.</summary>
	public static void Update()
	{
		var now = RealTime.Now;
		lock ( Entries )
		{
			foreach ( var entry in Entries )
			{
				var frame = (int)(now * entry.Fps) % entry.Frames.Length;
				if ( frame == entry.Shown )
					continue;
				entry.Shown = frame;
				try
				{
					entry.Material.Set( "Color", entry.Frames[frame] );
				}
				catch ( Exception )
				{
					// The material went with its mount.
				}
			}
		}
	}
}

/// <summary>
/// Keeps a Cruelty Squad level's animated textures moving, and sets up how it's lit and reflected: the ambient light the
/// PSX characters leave out (csq_shading.hlsl).
/// </summary>
public sealed partial class CrueltySquadLevelAnimator : Component
{
	/// <summary>The level's ambient light as its light probes carry it (linear).</summary>
	[Property] public Vector3 Ambient { get; set; }

	/// <summary>Whether the level's Godot environment has screen-space reflections; without them shiny surfaces reflect only the sky.</summary>
	[Property] public bool ScreenSpaceReflections { get; set; }

	protected override void OnUpdate()
	{
		CrueltySquadAnimatedTextures.Update();
		CrueltySquadProbeLighting.Update( Scene );

		Scene.RenderAttributes.Set( "CsqLevelAmbient", Ambient );
		Scene.RenderAttributes.Set( "CsqPsxNoReflections", 1f );
		Scene.RenderAttributes.Set( "CsqNoScreenReflections", ScreenSpaceReflections ? 0f : 1f );
	}
}
