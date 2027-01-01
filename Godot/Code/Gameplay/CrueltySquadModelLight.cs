namespace CrueltySquad;

/// <summary>
/// Lights a Cruelty Squad level's models (NPCs, props, guns) with its baked grid of light samples. The volume is made as
/// the level starts: a built level is saved and loaded again before it's played, and a texture made for it doesn't last
/// through that.
/// </summary>
[Hide]
public sealed partial class CrueltySquadModelLight : Component, Component.ExecuteInEditor
{
	/// <summary>The level's scene in the game's pack.</summary>
	[Property] public string Level { get; set; }

	/// <summary>The box the grid fills.</summary>
	[Property] public BBox Bounds { get; set; }

	GameObject _volume;

	protected override void OnStart()
	{
		var probes = LevelLightmaps.ProbesOf( Level );
		if ( !probes.IsValid() || probes.IsError )
		{
			Log.Warning( $"Cruelty Squad: no light samples for {Level}, so its models only get ambient light" );
			return;
		}

		_volume = new GameObject( GameObject, false, "baked model lighting" ) { Flags = GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked, WorldPosition = Bounds.Center };
		var volume = _volume.AddComponent<LightProbeVolume>();
		volume.Bounds = new BBox( Bounds.Mins - Bounds.Center, Bounds.Maxs - Bounds.Center );
		volume.Texture = probes;
		_volume.Enabled = true;
		Log.Info( $"Cruelty Squad: models lit from {probes.Width}x{probes.Height}x{probes.Depth} light samples, box {Bounds.Mins} to {Bounds.Maxs}" );
	}

	protected override void OnDestroy() => _volume?.Destroy();
}
