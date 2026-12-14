using Quake.Mods.MachineGames;

namespace Quake;

partial class MapBuilder
{
	private void AddAmbientParticles( BSP.Entity entity, GameObject world )
	{
		var go = new GameObject( world, true, entity.TargetName ?? entity.TypeName ) { WorldPosition = entity.Position };
		var emitter = go.AddComponent<AmbientParticles>();
		bool tall = entity.TypeName == "particle_embers_tall";
		emitter.Pattern = entity.TypeName switch
		{
			"particle_tele_fountain" => AmbientParticles.Shape.Fountain,
			"particle_tele" => AmbientParticles.Shape.Shell,
			_ => AmbientParticles.Shape.Embers
		};
		bool shell = emitter.Pattern == AmbientParticles.Shape.Shell;
		bool fountain = emitter.Pattern == AmbientParticles.Shape.Fountain;
		emitter.Area = entity.GetVector( "size" );
		if ( emitter.Area == Vector3.Zero ) emitter.Area = new Vector3( 1, 1, 0 ) * (tall ? 40 : 128);
		emitter.Velocity = entity.GetVector( "velocity" );
		if ( emitter.Velocity == Vector3.Zero ) emitter.Velocity = new Vector3( 1, 1, fountain ? 6 : tall ? 2 : 1 );
		emitter.Radius = mg3Campaign ? entity.GetFloat( "distance", 64f ) : 64;
		if ( emitter.Radius == 0 ) emitter.Radius = 64;
		emitter.Interval = entity.GetFloat( "wait" );
		if ( emitter.Interval == 0 && !shell ) emitter.Interval = 0.05f;
		emitter.Jitter = entity.GetFloat( "delay" );
		if ( emitter.Jitter == 0 ) emitter.Jitter = 0.1f;
		emitter.Colors = PaletteBurst.Colors( Host.GetPalette( PakDir ), shell ? 0 : fountain ? 8 : 232, 8 );
		emitter.StartOnUse = fountain && (entity.SpawnFlags & 1) != 0;
		if ( emitter.StartOnUse )
		{
			go.NetworkMode = NetworkMode.Object;
			RegisterInput( entity.TargetName, emitter, nameof( emitter.Activate ) );
		}
		RegisterRemoval( entity.TargetName, emitter );
	}
}
