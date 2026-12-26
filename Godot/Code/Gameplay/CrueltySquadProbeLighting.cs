namespace CrueltySquad;

/// <summary>
/// Lights the mount's models from the map's light probe volumes where it has them. Quake and Half-Life maps light
/// their models only through probes (their mounts flag model materials with NeedsLightProbe and
/// UsesBakedLightingFromProbe); without the flags a model gets just the scene's ambient light, which is black there.
/// Cruelty Squad levels have a volume of their own (<see cref="CrueltySquadModelLight"/>). In a map with none the second
/// flag is cleared, leaving models the ambient light.
/// </summary>
public static class CrueltySquadProbeLighting
{
	static readonly List<Material> Materials = [];
	static bool? _applied;
	static Scene _scene;
	static RealTimeSince _checked;

	public static void Track( Material material )
	{
		if ( material is null )
			return;
		lock ( Materials )
		{
			if ( Materials.Contains( material ) )
				return;
			Materials.Add( material );
			// From the start: an object asks for a probe or not by its materials as they are when it's made.
			material.Attributes.Set( "NeedsLightProbe", true );
			if ( _applied is { } on )
				Apply( material, on );
		}
	}

	/// <summary>Called each frame by the mount's characters and view model; looks at the scene about once a second.</summary>
	public static void Update( Scene scene )
	{
		if ( scene is null || (scene == _scene && _checked < 1f) )
			return;
		_scene = scene;
		_checked = 0;

		var probes = scene.GetAllComponents<LightProbeVolume>().Any();
		if ( _applied == probes )
			return;
		_applied = probes;
		lock ( Materials )
		{
			foreach ( var material in Materials )
				Apply( material, probes );
		}
	}

	static void Apply( Material material, bool on )
	{
		material.Attributes.Set( "UsesBakedLightingFromProbe", on );
	}
}
