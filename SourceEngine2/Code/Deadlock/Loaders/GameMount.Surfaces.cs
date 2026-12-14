using Sandbox;
using System;
using SourceEngine2.Base;

namespace SourceEngine2.Deadlock;

sealed partial class GameMount
{
	internal override string[] SurfaceSoundBanks =>
		["base/citadel_base_events", "breakables"];

	// Citadel sound stacks store gain in decibels.
	internal override float SoundVolume( float volume ) => MathF.Pow( 10, volume / 20 );

	internal override void ApplySurfaceSounds( string name, SurfaceLibrary library, ref Surface.SurfaceSoundCollection sounds )
	{
		var material = name switch
		{
			"metalgrate" => "metal_grate",
			"metalpanel" => "metal_sheet",
			"woodpanel" => "wood_plank",
			"ice_slippery" => "ice",
			"default" or "metal" or "wood" or "concrete" or "glass" or "dirt" or "grass" or "foliage" or "carpet" or "ice" or "snow" or "marble" => name,
			_ => null
		};
		if ( material is null ) return;
		if ( material != "marble" )
		{
			sounds.FootLeft = library.Sound( "Base.Footsteps", sounds.FootLeft, $"footstep_{material}" );
			sounds.FootRight = sounds.FootLeft;
		}
		sounds.Bullet = library.Sound( "Base.Bullet.Impact", sounds.Bullet, $"impact_{material}" );
		sounds.ImpactHard = library.Sound( $"{material}.Prop.Impact", sounds.ImpactHard );
	}
}
