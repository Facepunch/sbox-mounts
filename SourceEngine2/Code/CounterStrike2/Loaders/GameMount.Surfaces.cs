using Sandbox;
using SourceEngine2.Base;

namespace SourceEngine2.CounterStrike2;

sealed partial class GameMount
{
	internal override string[] SurfaceSoundBanks =>
		["game_sounds_footsteps",
		 "game_sounds_physics",
		 "ambience/game_sounds_inferno"];

	internal override void ApplySurfaceSounds( string name, SurfaceLibrary library, ref Surface.SurfaceSoundCollection sounds )
	{
		var step = $"CT_{name}.StepLeft";
		sounds.FootLeft = library.Sound( step, sounds.FootLeft );
		sounds.FootRight = library.Sound( step, sounds.FootRight );
		sounds.FootLand = library.Sound( $"Land_{name}.StepLeft", sounds.FootLand );
	}
}
