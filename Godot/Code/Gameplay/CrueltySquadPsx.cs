namespace CrueltySquad;

/// <summary>
/// Feeds the characters' PSX shader (csq_psx_world.shader) the camera's axes each frame, so it can snap their vertices
/// in view space as the game does: the shader's vertex stage only knows where the camera is, not which way it faces.
/// </summary>
public static class CrueltySquadPsx
{
	static readonly List<Material> Materials = [];
	static int _lastFrame = -1;

	public static void Track( Material material )
	{
		lock ( Materials )
		{
			if ( material is not null && !Materials.Contains( material ) )
				Materials.Add( material );
		}
	}

	/// <summary>Once a frame, whoever asks first: point the shaders at the scene camera.</summary>
	public static void Update( Scene scene )
	{
		var frame = Time.Now.GetHashCode();
		if ( frame == _lastFrame || scene?.Camera is not { } camera || !camera.IsValid() )
			return;
		_lastFrame = frame;

		var rotation = camera.WorldRotation;
		var forward = rotation.Forward;
		var up = rotation.Up;
		lock ( Materials )
		{
			foreach ( var material in Materials )
			{
				material.Set( "CameraForward", forward );
				material.Set( "CameraUp", up );
			}
		}
	}
}
