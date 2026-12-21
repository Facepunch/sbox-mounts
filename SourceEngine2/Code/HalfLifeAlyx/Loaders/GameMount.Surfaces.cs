using Sandbox;
using SourceEngine2.Base;

namespace SourceEngine2.HalfLifeAlyx;

sealed partial class GameMount
{
	internal override string[] SurfaceSoundBanks =>
		["soundevents_footsteps_player",
		 "soundevents_physics_surfaces",
		 "soundevents_physics_props",
		 "soundevents_physics_npc",
		 "soundevents_world",
		 "soundevents_physics_breaking",
		 "soundevents_physics_bullet_impacts"];

	internal override void ApplySurfaceSounds( string name, SurfaceLibrary library, ref Surface.SurfaceSoundCollection sounds )
	{
		var material = name.Split( '.' )[^1] switch
		{
			"metal" => "metal_solid",
			"metal_grate" => "metal_walkway",
			"sheetmetal" => "metal_panel",
			"wood" or "wood_floor" => "wood_floor_old",
			"concrete" or "tile_floor" => "concrete_plain",
			var kind => kind
		};

		var step = $"Step_Player.{material}";
		sounds.FootLeft = library.Sound( step, sounds.FootLeft, "step" );
		sounds.FootRight = library.Sound( step, sounds.FootRight, "step" );
		sounds.FootLand = library.Sound( step, sounds.FootLand, "landing" );
	}
}
