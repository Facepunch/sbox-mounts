using Sandbox;

namespace SourceEngine2.CounterStrike2;

sealed partial class GameMount
{
	// CS2 positions its sky camera relative to the world origin, even when the reference is offset.
	protected override Vector3 SkyboxOrigin( MapLoader.ObjectEntry reference ) => Vector3.Zero;

	protected override bool ClampToWhite => true;

	protected override string ResolveMapEntity( string name ) => name switch
	{
		"info_player_counterterrorist" or "info_player_terrorist" => "info_player_start",
		"prop_physics_multiplayer" => "prop_physics",
		_ => name
	};
}
